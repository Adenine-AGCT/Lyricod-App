using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Lyricod.Core;

/// <summary>
/// The AMLL TTML DB (community word-by-word lyrics, CC0). Songs are matched against its index, kept
/// on disk, so no title or artist goes to its hosts; only the lyrics file of a match is fetched.
/// </summary>
public sealed partial class LyricsProvider
{
    // GitHub first; jsDelivr and a mirror for where GitHub is slow or blocked.
    static readonly string[] AmllHosts =
    [
        "https://raw.githubusercontent.com/amll-dev/amll-ttml-db/main/",
        "https://cdn.jsdelivr.net/gh/amll-dev/amll-ttml-db@main/",
        "https://amll-ttml-db.gbclstudio.cn/",
    ];
    const string AmllSource = "AMLL TTML DB";
    static readonly TimeSpan AmllIndexAge = TimeSpan.FromHours(6);
    /// <summary>After a download that reached no host: offline, or every host blocked.</summary>
    static readonly TimeSpan AmllRetry = TimeSpan.FromMinutes(30);
    static readonly TimeSpan AmllFileTimeout = TimeSpan.FromSeconds(4);

    /// <summary>One lyrics file in the index, with its names normalised for matching.</summary>
    /// <param name="WholeTitles">Its titles in full, bracketed parts included (see <see cref="Whole"/>).</param>
    /// <param name="WholeArtists">Its artists in full, each name of a joint credit on its own.</param>
    /// <param name="MatchTitles">Its titles and their bracketed parts, normalised as the other sources' are.</param>
    internal sealed record AmllEntry(string File, List<string> Titles, List<string> Artists, List<string> Albums,
        HashSet<string> WholeTitles, HashSet<string> WholeArtists, HashSet<string> MatchTitles, string MatchText, HashSet<string> MatchAlbums);

    readonly Lock _amllLock = new();
    /// <summary>The host that answered last, tried first: where GitHub is blocked, asking it first would cost its timeout every time.</summary>
    int _amllHost;
    Task<List<AmllEntry>?>? _amllIndex;
    Task? _amllRefresh;
    DateTime _amllNextCheck;

    // Beside the lyrics, out of reach of their trimming.
    string AmllDir => Path.Combine(_cacheDir, "amll");
    string AmllIndexFile => Path.Combine(AmllDir, "raw-lyrics-index.jsonl");
    string AmllETagFile => Path.Combine(AmllDir, "raw-lyrics-index.etag");

    /// <summary>
    /// The index on disk, refreshed in the background at most every 6 hours. Nothing waits for the
    /// download: where GitHub is blocked that would hold every song's lyrics behind the timeouts, so
    /// with no copy yet the index is empty until one arrives.
    /// </summary>
    internal async Task<List<AmllEntry>> AmllIndex(CancellationToken ct)
    {
        Task<List<AmllEntry>?> current;
        lock (_amllLock) current = _amllIndex ??= Task.Run(ReadAmllIndex);
        var index = await current.WaitAsync(ct).ConfigureAwait(false);
        lock (_amllLock)
            if (_amllRefresh == null && DateTime.UtcNow >= _amllNextCheck) _amllRefresh = Task.Run(() => RefreshAmllIndex(index != null));
        return index ?? [];
    }

    List<AmllEntry>? ReadAmllIndex()
    {
        try
        {
            var index = ParseAmllIndex(File.ReadAllText(AmllIndexFile));
            if (index.Count == 0) return null;
            lock (_amllLock) _amllNextCheck = File.GetLastWriteTimeUtc(AmllIndexFile) + AmllIndexAge;
            return index;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    async Task RefreshAmllIndex(bool haveCopy)
    {
        List<AmllEntry>? fresh = null;
        bool reached = false;
        try
        {
            string? etag = null;
            try { if (haveCopy) etag = File.ReadAllText(AmllETagFile).Trim(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            foreach (int host in AmllHostOrder())
            {
                var (status, text, newTag) = await AmllGet(AmllHosts[host] + "metadata/raw-lyrics-index.jsonl", etag, _http.Timeout, 4 * LyricData.MaxBytes, CancellationToken.None).ConfigureAwait(false);
                if (status == HttpStatusCode.NotModified)
                {
                    reached = true;
                    _amllHost = host;
                    File.SetLastWriteTimeUtc(AmllIndexFile, DateTime.UtcNow);
                    break;
                }
                // A captive portal or an error page answers 200 too.
                if (status != HttpStatusCode.OK || text == null || ParseAmllIndex(text) is not { Count: > 0 } index) continue;
                reached = true;
                _amllHost = host;
                fresh = index;
                Directory.CreateDirectory(AmllDir);
                var tmp = AmllIndexFile + ".tmp";
                await File.WriteAllTextAsync(tmp, text).ConfigureAwait(false);
                File.Move(tmp, AmllIndexFile, overwrite: true);
                if (newTag != null) await File.WriteAllTextAsync(AmllETagFile, newTag).ConfigureAwait(false);
                else File.Delete(AmllETagFile);
                break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally
        {
            lock (_amllLock)
            {
                if (fresh != null) _amllIndex = Task.FromResult<List<AmllEntry>?>(fresh);
                _amllNextCheck = DateTime.UtcNow + (reached ? AmllIndexAge : AmllRetry);
                _amllRefresh = null;
            }
        }
    }

    IEnumerable<int> AmllHostOrder()
    {
        int first = _amllHost;
        return Enumerable.Range(0, AmllHosts.Length).Select(i => (first + i) % AmllHosts.Length);
    }

    /// <summary>
    /// A GET with gzip always asked for: the hosts' ETags differ by encoding. Status 0 when no answer came.
    /// </summary>
    async Task<(HttpStatusCode Status, string? Text, string? ETag)> AmllGet(string url, string? etag, TimeSpan timeout, int maxBytes, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
            if (etag != null && EntityTagHeaderValue.TryParse(etag, out var tag)) req.Headers.IfNoneMatch.Add(tag);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (res.StatusCode != HttpStatusCode.OK) return (res.StatusCode, null, null);
            using var body = await res.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var input = res.Content.Headers.ContentEncoding.Contains("gzip") ? new GZipStream(body, CompressionMode.Decompress) : body;
            using var output = new MemoryStream();
            var buffer = new byte[16384];
            int count;
            while ((count = await input.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
            {
                if (output.Length + count > maxBytes) throw new InvalidDataException("Too large");
                output.Write(buffer, 0, count);
            }
            return (res.StatusCode, Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length), res.Headers.ETag?.ToString());
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            return (0, null, null);
        }
    }

    /// <summary>
    /// The index's lines, without the ones a newer upload replaced: the same song shares a platform
    /// id or ISRC, and the newest file name wins as the database's own builder decides. Uploads copy
    /// ids from other songs, so a line stays while it is the newest for any one of its ids.
    /// </summary>
    internal static List<AmllEntry> ParseAmllIndex(string jsonl)
    {
        var rows = new List<(AmllEntry Entry, List<string> Keys)>();
        foreach (var line in jsonl.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonNode? node;
            try { node = JsonNode.Parse(line); }
            catch (JsonException) { continue; }
            if (Str(Field(node, "rawLyricFile")) is not { Length: > 0 } file) continue;
            var meta = new Dictionary<string, List<string>>();
            foreach (var pair in Arr(Field(node, "metadata")))
                if (pair is JsonArray { Count: 2 } kv && Str(kv[0]) is { } key)
                    meta[key] = [.. Arr(kv[1]).Select(Str).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!)];
            List<string> Values(string key) => meta.GetValueOrDefault(key) ?? [];
            var titles = Values("musicName");
            var artists = Values("artists");
            var albums = Values("album");
            var entry = new AmllEntry(file, titles, artists, albums,
                titles.Select(Whole).Where(s => s.Length > 0).ToHashSet(),
                artists.SelectMany(ArtistNames).ToHashSet(),
                titles.Concat(titles.SelectMany(TrackMatcher.Bracketed)).Select(TrackMatcher.TitleKey).Where(s => s.Length > 0).ToHashSet(),
                string.Concat(titles.Concat(artists).Concat(albums).Select(TrackMatcher.Normalize)),
                albums.Select(TrackMatcher.Normalize).Where(s => s.Length > 0).ToHashSet());
            var keys = new[] { "ncmMusicId", "qqMusicId", "appleMusicId", "spotifyId", "isrc" }.SelectMany(k => Values(k).Select(v => k + ":" + v)).ToList();
            rows.Add((entry, keys));
        }
        var newest = new Dictionary<string, string>();
        foreach (var (entry, keys) in rows)
            foreach (var key in keys)
                if (!newest.TryGetValue(key, out var other) || AmllNewer(entry.File, other)) newest[key] = entry.File;
        return [.. rows.Where(r => r.Keys.Count == 0 || r.Keys.Any(k => newest[k] == r.Entry.File)).Select(r => r.Entry)];
    }

    /// <summary>Upload time, then uploader and the random part: TIMESTAMP-AUTHORID-RANDOM.ttml.</summary>
    static bool AmllNewer(string a, string b)
    {
        static (ulong Time, string Author, string Random) Parts(string file)
        {
            var p = Path.GetFileNameWithoutExtension(file).Split('-', 3);
            return p.Length == 3 && ulong.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? (t, p[1], p[2]) : (0, file, "");
        }
        var (x, y) = (Parts(a), Parts(b));
        int c = x.Time.CompareTo(y.Time);
        if (c == 0) c = string.CompareOrdinal(x.Author, y.Author);
        if (c == 0) c = string.CompareOrdinal(x.Random, y.Random);
        return c > 0;
    }

    static LyricsCandidate AmllCandidate(AmllEntry e, Track track)
    {
        var (score, titleMatched) = Rate(track, e.Titles, e.Artists, 0, string.Join(" / ", e.Albums));
        return new(new LyricsRef(LyricsSource.Amll, e.File), e.Titles.FirstOrDefault() ?? "", string.Join(", ", e.Artists), e.Albums.FirstOrDefault() ?? "", 0, score, titleMatched);
    }

    /// <summary>
    /// A name for comparing whole: Simplified Chinese, lower case, letters and digits, but unlike
    /// <see cref="TrackMatcher.Normalize"/> with its bracketed parts and " - " suffix, which name another version.
    /// </summary>
    static string Whole(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var r in ToolGood.Words.WordsHelper.ToSimplifiedChinese(s).ToLowerInvariant().EnumerateRunes())
            if (TrackMatcher.IsAlphanumeric(r)) sb.Append(r.ToString());
        return sb.ToString();
    }

    [GeneratedRegex(@"\s*(?:[,&/、;×]|[\s(（](?:x|feat\.?|ft\.?|with)\s)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex ArtistSeparator();

    /// <summary>A credit as a whole and each name in it ("A feat. B" is also A, and B).</summary>
    static IEnumerable<string> ArtistNames(string credit) =>
        ArtistSeparator().Split(credit).Prepend(credit).Select(Whole).Where(s => s.Length > 0);

    /// <summary>
    /// Whether an entry is the playing song by name: one of its titles is the playing one in full
    /// ("Hello (Live)" is another recording, "Song (Reprise)" another song), and one of its artists
    /// is the playing one by name ("Ari" is not "MARiA").
    /// </summary>
    static bool AmllNamed(AmllEntry e, Track track) =>
        AmllTitled(e, track) && e.WholeArtists.Overlaps(ArtistNames(track.Artist).Concat(track.ArtistAliases.Select(Whole)));

    static bool AmllTitled(AmllEntry e, Track track) => e.WholeTitles.Overlaps(new[] { track.Title }.Concat(track.TitleAliases).Select(Whole));

    /// <summary>Whether the database has any song of this title: saved lyrics it could replace are worth a check.</summary>
    async Task<bool> AmllHasTitle(Track track, CancellationToken ct) => (await AmllIndex(ct).ConfigureAwait(false)).Any(e => AmllTitled(e, track));

    /// <summary>
    /// Whether an entry is surely the playing song, as the other sources can't be sure without a
    /// length: the playing song by name, with no other version named in its album.
    /// </summary>
    internal static bool AmllSure(AmllEntry e, Track track, LyricsCandidate scored) => AmllNamed(e, track) && scored.Score >= 6;

    /// <summary>
    /// Index entries for Choose lyrics, scored against <paramref name="track"/>, best first: those
    /// whose title is in <paramref name="query"/> (or holds it), or that hold every word of it.
    /// </summary>
    public async Task<List<LyricsCandidate>> AmllCandidates(string query, Track track, CancellationToken ct = default)
    {
        var index = await AmllIndex(ct).ConfigureAwait(false);
        var q = TrackMatcher.Normalize(query);
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(TrackMatcher.Normalize).Where(t => t.Length > 0).ToList();
        if (q.Length == 0 && terms.Count == 0) return [];
        return [.. index.Where(e => e.MatchTitles.Any(t => q.Length > 0 && (t.Length >= 2 && q.Contains(t) || t.Contains(q)))
                || terms.Count > 0 && terms.All(e.MatchText.Contains))
            .Select(e => AmllCandidate(e, track)).OrderByDescending(c => c.Score)];
    }

    /// <summary>As above for a video read more than one way: each entry scored as the reading it fits best.</summary>
    public async Task<List<LyricsCandidate>> AmllCandidates(string query, IReadOnlyList<Track> tracks, CancellationToken ct = default)
    {
        var best = new Dictionary<LyricsRef, LyricsCandidate>();
        foreach (var track in tracks)
            foreach (var c in await AmllCandidates(query, track, ct).ConfigureAwait(false))
                if (!best.TryGetValue(c.Id, out var seen) || c.Score > seen.Score) best[c.Id] = c;
        return [.. best.Values.OrderByDescending(c => c.Score)];
    }

    /// <summary>Only asked on the pass that needs the title to match: the index can't check a length.</summary>
    async Task<RawLyrics?> FromAmll(Track track, bool requireTitle, CancellationToken ct, LyricsSearch search)
    {
        if (!requireTitle) return null;
        var index = await AmllIndex(ct).ConfigureAwait(false);
        var wanted = TrackMatcher.WantedTitles(track);
        var album = TrackMatcher.Normalize(track.Album);
        var best = index.Where(e => e.MatchTitles.Overlaps(wanted))
            .Select(e => (Entry: e, Candidate: AmllCandidate(e, track)))
            .Where(x => AmllSure(x.Entry, track, x.Candidate))
            .OrderByDescending(x => x.Candidate.Score).ThenByDescending(x => x.Entry.MatchAlbums.Contains(album))
            // Two uploads of a song that share no id: the newer one.
            .ThenByDescending(x => x.Entry.File, Comparer<string>.Create((a, b) => AmllNewer(a, b) ? 1 : AmllNewer(b, a) ? -1 : 0))
            .FirstOrDefault().Candidate;
        if (best == null) return null;
        search.Observe(best.Score);
        if (!search.Accepts(best.Score, best.TitleMatched)) return null;
        return Fits(await FetchAmll(best.Id.Id, ct).ConfigureAwait(false), track)?.Matched(best.Score, best.TitleMatched);
    }

    /// <summary>
    /// The database's copy of lyrics another source has without word timing: an entry that is the
    /// playing song by name, better timed, within the song's length, and with the same lyrics
    /// (<see cref="SameLyrics"/>): where those are timed, they tell the recording as a length would.
    /// It takes the place of <paramref name="raw"/>, accepted as that was. Null too when it would
    /// cost a translation.
    /// </summary>
    async Task<RawLyrics?> AmllWords(Track track, RawLyrics raw, Lyrics found, CancellationToken ct)
    {
        var index = await AmllIndex(ct).ConfigureAwait(false);
        var album = TrackMatcher.Normalize(track.Album);
        // Uploads of a song that share no id, or other recordings under its name: a few, the likeliest first.
        foreach (var entry in index.Where(e => AmllNamed(e, track)).OrderByDescending(e => e.MatchAlbums.Contains(album))
            .ThenByDescending(e => e.File, Comparer<string>.Create((a, b) => AmllNewer(a, b) ? 1 : AmllNewer(b, a) ? -1 : 0)).Take(3))
        {
            if (Fits(await FetchAmll(entry.File, ct).ConfigureAwait(false), track) is not { } words || words.Parse() is not { } parsed) continue;
            if (!(parsed.IsWordSynced || parsed.IsSynced && !found.IsSynced) || !SameLyrics(found, parsed)) continue;
            if (found.Lines.Any(l => l.Translation != null) && !parsed.Lines.Any(l => l.Translation != null)) continue;
            var copy = words.Copy();
            copy.MatchScore = raw.MatchScore;
            copy.TitleMatched = raw.TitleMatched;
            return copy;
        }
        return null;
    }

    /// <summary>
    /// Whether two copies are the lyrics of one recording: each has most of the other's text, and
    /// where both are timed, the lines of the one with fewer start where the other's same lines do.
    /// Line breaks differ between copies, so text is compared in runs of four characters. Over 330
    /// pairs of copies: two songs share under a fifth of their runs, a version with other words
    /// under half, the same words three quarters or more; and another recording of the same words
    /// (live, sped up, another master) starts few of its lines within half a second. The lines must
    /// be the same ones: verses come at even intervals, and a copy a line or two late would land on
    /// its neighbours' starts.
    /// </summary>
    internal static bool SameLyrics(Lyrics found, Lyrics other)
    {
        static List<(double Start, string Text)> Sung(Lyrics l) =>
            [.. l.Lines.Where(x => !x.IsCredit).Select(x => (x.Start, Whole(x.Text))).Where(x => x.Item2.Length > 0)];
        static IEnumerable<string> Runs(string text) => text.Length < 4 ? [text] : Enumerable.Range(0, text.Length - 3).Select(i => text.Substring(i, 4));
        var (a, b) = (Sung(found), Sung(other));
        if (a.Count == 0 || b.Count == 0) return false;
        HashSet<string> ra = [.. Runs(string.Concat(a.Select(x => x.Text)))], rb = [.. Runs(string.Concat(b.Select(x => x.Text)))];
        if (ra.Count(rb.Contains) < 0.7 * Math.Max(ra.Count, rb.Count)) return false;
        if (!found.IsSynced || !other.IsSynced) return true;
        var (few, many) = a.Count <= b.Count ? (a, b) : (b, a);
        // A line too short for a run is the same line when the other holds it.
        static bool Shared(string x, string y) =>
            Math.Min(x.Length, y.Length) < 4 ? x.Contains(y, StringComparison.Ordinal) || y.Contains(x, StringComparison.Ordinal) : Runs(x).Intersect(Runs(y)).Any();
        return few.Count(x => many.Any(y => Math.Abs(y.Start - x.Start) <= 0.5 && Shared(x.Text, y.Text))) >= 0.8 * few.Count;
    }

    /// <summary>Null when the lyrics run past the end of the song: another recording.</summary>
    static RawLyrics? Fits(RawLyrics? raw, Track track) =>
        raw?.Parse() is { } lyrics && !(track.Duration > 0 && lyrics.Lines.LastOrDefault(l => !l.IsCredit)?.Start > track.Duration) ? raw : null;

    /// <summary>One lyrics file by name, from the first host that has it.</summary>
    public async Task<RawLyrics?> FetchAmll(string file, CancellationToken ct = default)
    {
        foreach (int host in AmllHostOrder())
        {
            var (status, text, _) = await AmllGet(AmllHosts[host] + "raw-lyrics/" + Uri.EscapeDataString(file), null, AmllFileTimeout, LyricData.MaxBytes, ct).ConfigureAwait(false);
            if (status != HttpStatusCode.OK || text == null) continue;
            var raw = new RawLyrics { Source = AmllSource, Ttml = text, Ref = new LyricsRef(LyricsSource.Amll, file) };
            if (raw.Parse() == null) continue;
            _amllHost = host;
            return raw;
        }
        return null;
    }
}
