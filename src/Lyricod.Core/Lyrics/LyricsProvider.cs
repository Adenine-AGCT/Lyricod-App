using System.Collections.Concurrent;
using System.Text.Json;

namespace Lyricod.Core;

/// <summary>
/// Finds lyrics for a track: the player's own platform first, then NetEase (best coverage for
/// Chinese music, with translations and word timing), QQ Music and LRCLIB. When none has synced
/// lyrics whose title matches, the AMLL TTML DB, if the song is clearly in it (the same title in
/// full and the same artist); and its word-by-word copy of lyrics another source has without word
/// timing (see WordTimed). Cached on disk.
/// </summary>
public sealed partial class LyricsProvider
{
    readonly HttpClient _http;
    readonly string _cacheDir;
    /// <summary>An artist's other names, by the name a player shows (see <see cref="WithAliases"/>).</summary>
    readonly ConcurrentDictionary<(string Artist, bool AllowGuess), IReadOnlyList<string>> _aliasCache = new();
    /// <summary>LRCLIB search results carry the lyrics too; kept so picking one needs no second request.</summary>
    readonly ConcurrentDictionary<string, RawLyrics> _lrclibSeen = new();

    static readonly JsonSerializerOptions CacheJson = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <param name="cacheDir">Where fetched lyrics are kept (one JSON file per song).</param>
    /// <param name="appVersion">Sent in the User-Agent: LRCLIB asks clients to name themselves.</param>
    public LyricsProvider(string cacheDir, string appVersion, HttpMessageHandler? handler = null)
    {
        _http = handler != null ? new HttpClient(handler) : new HttpClient();
        _http.Timeout = TimeSpan.FromSeconds(8);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) Lyricod/{appVersion} (+https://github.com/Indarkdust/Lyricod-App)");
        _cacheDir = cacheDir;
        Directory.CreateDirectory(cacheDir);
        Trim(cacheDir);
    }


    /// <param name="search">The player's acceptance bar and this lookup's best score.</param>
    /// <param name="pinned">Lyrics the user chose for this track; skips searching.</param>
    /// <param name="onCached">Saved lyrics to show now while a word-by-word copy is looked for; the result
    /// is then this same object unless one was found.</param>
    /// <param name="onFirstSynced">Newly found line timing to show while a better-timed copy is looked for.</param>
    public async Task<Lyrics?> GetLyrics(Track track, bool ignoreCache = false, LyricsRef? pinned = null, CancellationToken ct = default, Action<Lyrics>? onCached = null, LyricsSearch? search = null, Action<Lyrics>? onFirstSynced = null)
    {
        search ??= new LyricsSearch(isMusicPlayer: true);
        var file = CacheFile(CacheKey(track));
        var readings = search.Readings(track);
        // A video that says it has no vocals: nothing to look up, and nothing saved for it before is shown.
        if (readings.Count == 0 && pinned == null) return null;
        if (!ignoreCache && ReadCache(file) is { } cachedRaw && (pinned == null || cachedRaw.SongRef == pinned)
            && (pinned != null || !search.AutomaticLookupAllowed || search.Accepts(cachedRaw.MatchScore, cachedRaw.TitleMatched))
            && cachedRaw.Parse() is { } cached) // cached junk (e.g. credits only) is fetched again
        {
            search.Observe(cachedRaw.MatchScore);
            cached.Saved = true;
            if (!search.AutomaticLookupAllowed || pinned != null || !NeedsWordCheck(cachedRaw, cached) || !WordCheckDue(file)) return cached;
            // Searched as the reading that found it; saved without one (before readings, or by a music player
            // with the same title), as the track was searched then.
            var song = cachedRaw.Reading is { } r && r >= 0 && r < readings.Count ? readings[r] : search.Prepare(track);
            // Only the database can better these, and it is looked through here: most songs then ask nobody.
            if (!OtherPlatformMayHaveWords(cachedRaw, cached) && !await AmllHasTitle(song, ct)) return cached;
            onCached?.Invoke(cached);
            ct.ThrowIfCancellationRequested();
            var words = await WordTimed(await WithAliases(song, ct, allowGuess: search.IsMusicPlayer), cachedRaw, cached, requireTitle: true, ct, search);
            ct.ThrowIfCancellationRequested();
            if (words?.Parse() is not { } upgraded)
            {
                // Not this time (no word-by-word copy, or nobody answered): try again tomorrow.
                try { File.SetLastWriteTimeUtc(file, DateTime.UtcNow); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                return cached;
            }
            if (cachedRaw.Reading != null) { words = words.Copy(); words.Reading = cachedRaw.Reading; }
            WriteCache(file, words);
            return upgraded;
        }
        if (!search.AutomaticLookupAllowed && pinned == null) return null;
        RawLyrics? raw = null;
        Lyrics? parsed = null;
        if (pinned != null) raw = await Fetch(pinned, ct);
        else
        {
            // A video's next reading only when the one before finds nothing it can use.
            for (int i = 0; i < readings.Count; i++)
            {
                var song = await WithAliases(readings[i], ct, allowGuess: search.IsMusicPlayer);
                if (await Search(song, ct, search, onFirstSynced) is not { } result
                    || !search.Accepts(result.Raw.MatchScore, result.Raw.TitleMatched)) continue;
                (raw, parsed) = result;
                if (search.IsBrowser) { raw = raw.Copy(); raw.Reading = i; }
                break;
            }
        }
        if (raw == null || (parsed ??= raw.Parse()) == null) return null;
        ct.ThrowIfCancellationRequested();
        WriteCache(file, raw);
        return parsed;
    }

    /// <summary>
    /// The player's own platform comes first: its translation is the one its listeners know.
    /// Timed lyrics from any source beat untimed ones from an earlier source; untimed is the
    /// last resort. Word timing beats line timing: see WordTimed.
    /// Results whose title matches come first, from every source; one that only has the artist
    /// and length (an English title for a song listed only in Chinese) is a fallback. A player
    /// can report the wrong length (QQ Music did), and another song of the artist's with that
    /// length would otherwise win from the first source searched.
    /// </summary>
    async Task<(RawLyrics Raw, Lyrics Parsed)?> Search(Track track, CancellationToken ct, LyricsSearch search, Action<Lyrics>? onFirstSynced)
    {
        foreach (bool requireTitle in search.IsMusicPlayer ? new[] { true, false } : new[] { true })
        {
            (RawLyrics Raw, Lyrics Parsed)? pick = null;
            bool neteaseMiss = false;
            foreach (var (platform, source) in new (LyricsSource Source, Func<Track, bool, CancellationToken, Task<RawLyrics?>> Find)[]
            {
                (LyricsSource.Netease, (t, r, c) => FromNetease(t, r, c, search)),
                (LyricsSource.Qq, (t, r, c) => FromQq(t, r, c, search: search)),
                (LyricsSource.Lrclib, (t, r, c) => FromLrclib(t, r, c, search)),
                (LyricsSource.Amll, (t, r, c) => FromAmll(t, r, c, search)),
            }.OrderBy(s => s.Source == search.PlayerSource ? 0 : 1))
            {
                var found = await source(track, requireTitle, ct);
                if (platform == LyricsSource.Netease) neteaseMiss = found == null;
                if (found?.Parse() is not { } candidate) continue;
                if (candidate.IsSynced) { pick = (found, candidate); break; }
                pick ??= (found, candidate);
            }
            if (pick is not { } first) continue;
            if (!NeedsWordCheck(first.Raw, first.Parsed)) return first;
            if (first.Parsed.IsSynced && search.Accepts(first.Raw.MatchScore, first.Raw.TitleMatched))
            {
                ct.ThrowIfCancellationRequested();
                onFirstSynced?.Invoke(first.Parsed);
                ct.ThrowIfCancellationRequested();
            }
            var words = await WordTimed(track, first.Raw, first.Parsed, requireTitle, ct, search, neteaseMiss);
            return words?.Parse() is { } upgraded ? (words, upgraded) : first;
        }
        return null;
    }

    /// <summary>Lyrics without word timing: another source may have the song word by word. The database's own are as it has them.</summary>
    static bool NeedsWordCheck(RawLyrics raw, Lyrics parsed) => !parsed.IsWordSynced && raw.SongRef?.Source != LyricsSource.Amll;

    /// <summary>NetEase or QQ Music lyrics with line timing only: the other of the two may have the song word by word.</summary>
    static bool OtherPlatformMayHaveWords(RawLyrics raw, Lyrics parsed) =>
        raw.SongRef?.Source is LyricsSource.Netease or LyricsSource.Qq && parsed.IsSynced;

    /// <summary>
    /// Saved lyrics without word timing are checked for a word-by-word copy at most once a day; a failed
    /// check (offline, throttled) is tried again. The file's date marks the last try.
    /// </summary>
    static bool WordCheckDue(string file) => DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromHours(24);

    /// <summary>
    /// Many songs have line timing on one platform and word by word on the other. When the other
    /// platform's copy is clearly this recording (title, artist and length agree, or the exact song
    /// QQ Music is playing), its lines and words with <paramref name="raw"/>'s translation. Failing
    /// that, and for LRCLIB's lyrics and untimed ones, the AMLL TTML DB's copy when its lyrics are
    /// these (<see cref="AmllWords"/>); else null.
    /// </summary>
    async Task<RawLyrics?> WordTimed(Track track, RawLyrics raw, Lyrics lines, bool requireTitle, CancellationToken ct, LyricsSearch search, bool neteaseMiss = false)
    {
        if (OtherPlatformMayHaveWords(raw, lines) && !neteaseMiss)
        {
            var other = raw.SongRef?.Source == LyricsSource.Netease
                ? await FromQq(track, requireTitle, ct, minScore: 7, search: search)
                : await FromNetease(track, requireTitle, ct, search, minScore: 7);
            ct.ThrowIfCancellationRequested();
            if (other?.Parse() is { IsWordSynced: true } && WithTranslation(other, raw) is { } merged) return merged;
        }
        return await AmllWords(track, raw, lines, ct);
    }

    /// <summary>
    /// <paramref name="words"/> (word-by-word lyrics) with <paramref name="first"/>'s translation in place
    /// of its own, each translated line going to the nearest line. When most don't land (lines split
    /// differently), the words' own translation stays, or with none, null: <paramref name="first"/> stays
    /// as it is. The pronunciation goes with the words, as it reads their text (the first's if they have none).
    /// </summary>
    internal static RawLyrics? WithTranslation(RawLyrics words, RawLyrics first)
    {
        static int Translated(Lyrics? l) => l?.Lines.Count(x => x.Translation != null) ?? 0;
        if (string.IsNullOrEmpty(first.Translation) || Translated(first.Parse()) is not (> 0 and var wanted))
            return words;
        var merged = words.Copy();
        merged.Translation = first.Translation;
        merged.TranslationRef = first.SongRef;
        merged.Romanization ??= first.Romanization;
        merged.Source = $"{words.Source} + {first.Source}";
        if (Translated(merged.Parse()) * 5 >= wanted * 4) return merged;
        return Translated(words.Parse()) > 0 ? words : null;
    }

    public Task<RawLyrics?> Fetch(LyricsRef r, CancellationToken ct = default) => r.Source switch
    {
        LyricsSource.Netease when long.TryParse(r.Id, out var id) => FetchNetease(id, ct),
        LyricsSource.Netease => Task.FromResult<RawLyrics?>(null),
        LyricsSource.Qq => FetchQqSong(r.Id, r.QqId, ct),
        LyricsSource.Lrclib => FetchLrclib(r.Id, ct),
        LyricsSource.Amll => FetchAmll(r.Id, ct),
        _ => Task.FromResult<RawLyrics?>(null),
    };

    /// <summary>A result's score against whichever of the song's readings it matches best.</summary>
    static (double Score, bool TitleMatched) Rate(IReadOnlyList<Track> tracks, List<string> titles, List<string> artists, double duration, string? album, IEnumerable<string>? lead = null) =>
        tracks.Select(t => (Score(titles, artists, duration, t, album, lead), TrackMatcher.TitleMatches(titles, t))).MaxBy(r => r.Item1);

    /// <summary>A result's score for a track: a video's reading has its own rules (<see cref="VideoTitle.Score"/>).</summary>
    static double Score(IEnumerable<string> titles, IEnumerable<string> artists, double duration, Track track, string? album, IEnumerable<string>? lead = null) =>
        track.RawTitle != null ? VideoTitle.Score(titles, artists, duration, track, album, lead) : TrackMatcher.Score(titles, artists, duration, track, album);

    /// <summary>
    /// Results best first; of equally good ones, those titled as the song is in full come first. A bracket the
    /// scoring doesn't know can still name another recording: "泡沫 (G.E.M.重生版)" is sung anew, with 泡沫's
    /// title, artist and length.
    /// </summary>
    static List<LyricsCandidate> Ranked(IEnumerable<LyricsCandidate> results, IReadOnlyList<Track> tracks)
    {
        var whole = tracks.SelectMany(t => t.TitleAliases.Prepend(t.Title)).Select(Whole).ToHashSet();
        return [.. results.OrderByDescending(c => c.Score).ThenByDescending(c => whole.Contains(Whole(c.Title)))];
    }

    /// <summary>
    /// Search results from every source for Choose Lyrics, scored against whichever of <paramref name="songs"/>
    /// (a video's readings, or just the track) each matches best, best first. Among good matches,
    /// <paramref name="preferred"/> sources come first: LRCLIB alone often has a dozen uploads of one song.
    /// </summary>
    public async Task<List<LyricsCandidate>> Candidates(string query, IReadOnlyList<Track> songs, IReadOnlyList<LyricsSource> preferred, CancellationToken ct = default)
    {
        var tracks = new List<Track>();
        foreach (var song in songs) tracks.Add(await WithAliases(song, ct));
        var netease = NeteaseCandidates(query, tracks, ct);
        var qq = QqCandidates(query, tracks, ct);
        var lrclib = LrclibCandidates(query, tracks, ct);
        var amll = AmllCandidates(query, tracks, ct);
        var all = (await netease).Concat(await qq).Concat((await lrclib).Take(10)).Concat((await amll).Take(10)).ToList();
        static int Tier(LyricsCandidate c) => c.Score >= 7 ? 2 : c.Score >= 3 ? 1 : 0;
        int Rank(LyricsCandidate c) { var i = preferred.ToList().IndexOf(c.Id.Source); return i < 0 ? preferred.Count : i; }
        return all.Select((c, i) => (c, i))
            .OrderByDescending(x => Tier(x.c)).ThenBy(x => Rank(x.c)).ThenByDescending(x => x.c.Score).ThenBy(x => x.i)
            .Select(x => x.c).ToList();
    }
}
