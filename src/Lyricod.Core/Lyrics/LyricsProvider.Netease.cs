using System.Text.Json.Nodes;
using System.Globalization;

namespace Lyricod.Core;

public sealed partial class LyricsProvider
{
    static HttpRequestMessage NeteaseRequest(HttpMethod method, string url)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Referrer = new Uri("https://music.163.com/");
        return req;
    }

    /// <param name="minScore">How well the best search result must match: 3 takes a likely
    /// match, 7 needs title, artist and length to agree.</param>
    async Task<RawLyrics?> FromNetease(Track track, bool requireTitle, CancellationToken ct, LyricsSearch search, double minScore = 3)
    {
        // Player titles carry suffixes like "(Theme Song from …)" that bury the real match, so also
        // search the bare title and keep the best across queries.
        var bare = TrackMatcher.BareTitle(track.Title);
        // Also under the artist's other name, and that name alone: an English title may only
        // exist in Chinese, where the artist and an exact length still identify it.
        var native = track.ArtistAliases.FirstOrDefault(a => a.Any(c => c > '⺀'));
        var queries = new List<string> { $"{bare} {track.Artist}", $"{track.Title} {track.Artist}", bare };
        if (native != null) queries.AddRange([$"{bare} {native}", native]);
        queries = queries.Distinct().ToList();

        LyricsCandidate? best = null;
        foreach (var query in queries)
        {
            foreach (var c in await NeteaseSearch(query, track, requireTitle, ct, search))
                if (c.Score > (best?.Score ?? 0)) best = c;
            if (best is { Score: >= 7 }) break; // title + artist + duration all agree
        }
        if (best is not { } b || b.Score < minScore || !search.Accepts(b.Score, b.TitleMatched)) return null;
        if (await Fetch(b.Id, ct) is { } raw && raw.Parse() != null) return raw.Matched(b.Score, b.TitleMatched);
        var others = (await NeteaseSearch(queries[0], track, requireTitle, ct, search))
            .Where(c => c.Id != b.Id && c.Score >= Math.Max(b.Score - 1.5, minScore) && search.Accepts(c.Score, c.TitleMatched));
        // When the best entry names the requested recording, a retry must keep that edition too.
        var notes = VideoTitle.RecordingNotes(track.Title);
        if (notes.Count > 0 && notes.SetEquals(VideoTitle.RecordingNotes(b.Title)))
            others = others.Where(c => notes.SetEquals(VideoTitle.RecordingNotes(c.Title)));
        foreach (var c in others.Take(3))
            if (await Fetch(c.Id, ct) is { } r && r.Parse() != null) return r.Matched(c.Score, c.TitleMatched);
        return null;
    }

    public async Task<RawLyrics?> FetchNetease(long id, CancellationToken ct = default)
    {
        var req = NeteaseRequest(HttpMethod.Get, "https://interface3.music.163.com/api/song/lyric/v1?" +
            Query(("id", id.ToString(CultureInfo.InvariantCulture)), ("lv", "1"), ("tv", "1"), ("yv", "1"), ("rv", "1")));
        req.Headers.Add("Cookie", "os=pc");
        var res = await GetJson(req, ct);
        if (res == null) return null;
        var roma = Str(Field(res, "romalrc", "lyric"));
        return new RawLyrics
        {
            Source = "NetEase", Lrc = Str(Field(res, "lrc", "lyric")), Translation = Str(Field(res, "tlyric", "lyric")),
            Yrc = Str(Field(res, "yrc", "lyric")), Romanization = string.IsNullOrEmpty(roma) ? null : roma, Ref = LyricsRef.Netease(id),
        };
    }

    async Task<List<LyricsCandidate>> NeteaseSearch(string query, Track track, bool requireTitle, CancellationToken ct, LyricsSearch search) =>
        search.Observe(await NeteaseCandidates(query, track, ct))
            .Where(c => c.TitleMatched || !requireTitle).ToList();

    /// <summary>NetEase search results scored against <paramref name="track"/>, best first.</summary>
    public Task<List<LyricsCandidate>> NeteaseCandidates(string query, Track track, CancellationToken ct = default) => NeteaseCandidates(query, [track], ct);

    /// <summary>NetEase search results scored against whichever of <paramref name="tracks"/> each matches best, best first.</summary>
    public async Task<List<LyricsCandidate>> NeteaseCandidates(string query, IReadOnlyList<Track> tracks, CancellationToken ct = default)
    {
        var res = await GetJson(NeteaseRequest(HttpMethod.Post,
            "https://music.163.com/api/cloudsearch/pc?" + Query(("s", query), ("type", "1"), ("limit", "20"))), ct);
        var songs = new List<(long Id, string Name, List<string> Titles, List<string> Translated, List<string> Artists, List<string> Lead, string Artist, string Album, double Duration)>();
        foreach (var song in Arr(Field(res, "result", "songs")))
        {
            if (Long(Field(song, "id")) is not { } id || Str(Field(song, "name")) is not { } name) continue;
            var ar = Arr(Field(song, "ar")).ToList();
            // Players often use romanised artist names, so aliases and translated titles count as matches too.
            static List<string> NamesOf(IEnumerable<JsonNode?> credited) => credited
                .SelectMany(a => new[] { Str(Field(a, "name")) }.Concat(Arr(Field(a, "alias")).Select(Str)).Concat(Arr(Field(a, "tns")).Select(Str)))
                .Where(s => s != null).Select(s => s!).ToList();
            var artists = NamesOf(ar);
            var translated = Arr(Field(song, "tns")).Select(Str).Where(s => !string.IsNullOrEmpty(s)).Select(s => s!).ToList();
            var titles = new[] { name }.Concat(Arr(Field(song, "alia")).Select(Str).Where(s => s != null).Select(s => s!)).Concat(translated).ToList();
            songs.Add((id, name, titles, translated, artists, NamesOf(ar.Take(1)), string.Join(", ", ar.Select(a => Str(Field(a, "name"))).Where(s => s != null)),
                Str(Field(song, "al", "name")) ?? "", (Num(Field(song, "dt")) ?? 0) / 1000));
        }
        // A result with the playing title and artist names the song in other ways too: its translated
        // titles find the other versions (YouTube Music's "Dream lantern" is 夢灯籠, which NetEase lists
        // only under the English version, as 梦灯笼).
        Track Learn(Track track)
        {
            var wanted = TrackMatcher.WantedTitles(track);
            var learned = songs.Where(s => s.Titles.Concat(s.Titles.SelectMany(TrackMatcher.Bracketed)).Any(t => wanted.Contains(TrackMatcher.Normalize(t)))
                                           && TrackMatcher.ArtistMatches(s.Artists, track))
                .SelectMany(s => s.Translated).Where(t => !wanted.Contains(TrackMatcher.Normalize(t))).Distinct().ToList();
            return learned.Count > 0 ? track with { TitleAliases = [.. track.TitleAliases, .. learned] } : track;
        }
        tracks = [.. tracks.Select(Learn)];
        return Ranked(songs.Select(s =>
            {
                var (score, titleMatched) = Rate(tracks, s.Titles, s.Artists, s.Duration, s.Album, s.Lead);
                return new LyricsCandidate(LyricsRef.Netease(s.Id), s.Name, s.Artist, s.Album, s.Duration, score, titleMatched);
            }), tracks);
    }
}
