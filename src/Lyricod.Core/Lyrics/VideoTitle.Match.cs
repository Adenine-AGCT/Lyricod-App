using System.Text.RegularExpressions;
using ToolGood.Words;

namespace Lyricod.Core;

public static partial class VideoTitle
{
    /// <summary>The most a result can score when it can't be told to be the video's song: under what is shown.</summary>
    const double Unsure = LyricsSearch.ConfidentScore - 1;

    [GeneratedRegex(@"\s*[/／&,，、;×]\s*|\s(?:x|feat\.?|ft\.?|featuring|with)(?=\s)", RegexOptions.IgnoreCase)]
    internal static partial Regex CreditSeparator();

    // Words for another recording when nothing more exact names it: "(Remake Ver.)", "(Demo)", "(网友改编)", "(女声版)",
    // "(抖音DJ)". Latin words end at Latin letters: to \b a Chinese character beside one is part of the word.
    [GeneratedRegex(@"(?<![a-z])(?:ver(?:\.|sion)?|versi[oó]n|vers[aã]o|demo|edit|dj|cover|remix|mix|live)(?![a-z])|版|改编|原唱|片段|串烧|女声|男声|童声|合唱|独唱|对唱|纯享|说唱|混音|重制|试听|铃声|弦乐|吉他|变调|升调|降调|慢速|倍速")]
    internal static partial Regex OtherTake();

    // Words that describe a release without naming another recording: a note made only of them says nothing.
    [GeneratedRegex(@"(?<![a-z])(?:the|official|lyrics?|video|music\s*video|m/?v|audio|visuali[sz]er|full|hd|4k|original|album|single|studio|explicit|clean|deluxe|edition|bonus\s+track|stereo|mono|ver(?:\.|sion)?|(?:\d{4}\s+)?remaster(?:ed)?(?:\s+\d{4})?)(?![a-z])|官方|完整|高清|高画质|动态歌词|歌词|字幕|中字|原|正式|无损|版")]
    internal static partial Regex PlainWord();

    // Who else is on it or where it is from, to the note's end: "(feat. X)", "(feat.初音ミク)", "(Duet with X)", "(From "Frozen")".
    const string Lead = @"^\s*(?:(?:feat|ft|prod)\.|(?:feat|ft|featuring|with|duet\s+with|prod|produced\s+by|from|music\s+from)\s)";
    [GeneratedRegex(Lead)]
    internal static partial Regex Names();

    // A guest or a tie-in: those, and "(电影《你好》主题曲)".
    [GeneratedRegex(Lead + @"|主题曲|主题歌|片尾曲|片头曲|插曲|推广曲|宣传曲|《|(?<![a-z])ost(?![a-z])|soundtrack|theme\s+(?:song|from)")]
    internal static partial Regex Credit();

    /// <summary>
    /// How well a search result matches one reading of a video. A video's length is not its song's (an intro, a live
    /// take), and sources list covers, fan uploads and other versions under the artist's name, so a result is the
    /// video's song only when its first credit is the playing artist, it names the same recording (see
    /// <see cref="Notes"/>) and it isn't a clip of it or the whole of a clip. Then a title and artist that both came
    /// from the video's title are enough: two things the uploader wrote agree, as good as title, artist and length
    /// agreeing (7), the closest length first, up to an exact match's 8.5. Read by the channel alone, the ordinary
    /// score decides. Anything else stays under what is shown.
    /// </summary>
    /// <param name="lead">The first credited artist's names, when <paramref name="artists"/> doesn't start with them all.</param>
    public static double Score(IEnumerable<string> titles, IEnumerable<string> artists, double duration, Track track, string? album = null, IEnumerable<string>? lead = null) =>
        Rate(titles.ToList(), artists.ToList(), duration, track, album, lead).Score;

    internal static (double Score, bool TitleMatched) Rate(IReadOnlyList<string> titleList, IReadOnlyList<string> artistList, double duration, Track track, string? album, IEnumerable<string>? lead)
    {
        var (score, titleMatched) = TrackMatcher.Rate(titleList, artistList, duration, track, album);
        bool lengths = track.Duration > 0 && duration > 0;
        bool clip = lengths && (duration < track.Duration / 2 || track.Duration < duration / 2);
        // What the video shows of its own: its title and other names, its brackets, and what follows a " - ".
        string[] own = [track.Title, track.RawTitle ?? ""];
        var shown = own.SelectMany(Bracketed).Concat(own.Select(t => t.Contains(" - ") ? t[(t.IndexOf(" - ", StringComparison.Ordinal) + 3)..] : ""))
            .Select(TrackMatcher.Letters).Concat(own.Concat(track.TitleAliases).Select(TrackMatcher.Normalize)).Where(t => t.Length > 0).ToHashSet();
        var playing = Notes(own, null, afterDash: false);
        var offered = Notes(titleList, shown, afterDash: true);
        offered.UnionWith(TrackMatcher.Versions(album ?? "").Where(v => v.StartsWith("lang:", StringComparison.Ordinal)));
        if (clip || !Credited(lead ?? artistList.Take(1), track) || !playing.SetEquals(offered)) return (Math.Min(score, Unsure), titleMatched);
        // The title itself, or the name a result gives beside it in another script ("봄날 (Spring Day)"): not a
        // bracketed note ("Tour Diary (Paris)" isn't Paris, "Commentary (Lover)" isn't Lover).
        var names = titleList.SelectMany(t => TrackMatcher.BracketedTitles(t).Where(b => Script(b) != Script(TrackMatcher.BareTitle(t))).Append(t))
            .Select(TrackMatcher.Normalize).ToHashSet();
        if (track.ArtistFromTitle && new[] { track.Title }.Concat(track.TitleAliases).Select(TrackMatcher.Normalize).Any(t => t.Length > 0 && names.Contains(t)))
            return (7 + (lengths ? 15 / (10 + Math.Abs(duration - track.Duration)) : 0), titleMatched);
        // By the channel alone, the lengths have to agree too: without both there is nothing to go by.
        return (lengths ? score : Math.Min(score, Unsure), titleMatched);
    }

    /// <summary>Whether the credits open with the playing artist, under a name the video gives: "Ysabelle Cuevas, BTS" is her cover.</summary>
    static bool Credited(IEnumerable<string> lead, Track track)
    {
        var playing = new[] { track.Artist }.Concat(track.ArtistAliases).Select(TrackMatcher.Normalize).Where(s => s.Length > 0).ToHashSet();
        // A credit can be one string ("MAN WITH A MISSION, milet", "Lil Nas X feat. Billy Ray Cyrus", "AC/DC"): whole,
        // then up to each separator, since a name can hold one.
        return lead.SelectMany(a => CreditSeparator().Matches(a).Select(m => a[..m.Index]).Prepend(a))
            .Any(a => playing.Contains(TrackMatcher.Normalize(a)));
    }

    static IEnumerable<string> Bracketed(string title) => TrackMatcher.Bracketed(WordsHelper.ToSimplifiedChinese(title).ToLowerInvariant());

    /// <summary>
    /// The recording some titles name besides the song: another language, no vocals, a take ("live", "remix"), or
    /// any other kind of version by its whole note ("(Remake Ver.)", "(网友改编)"). A video's other brackets are
    /// decoration. A result's (<paramref name="shown"/> given: what the video shows) count too, by their text,
    /// unless the video shows the same, or they are a guest, a tie-in, or the title in another script.
    /// </summary>
    static HashSet<string> Notes(IReadOnlyList<string> titles, HashSet<string>? shown, bool afterDash)
    {
        var notes = titles.SelectMany(TrackMatcher.Versions).Where(v => v != "variant").ToHashSet();
        foreach (var title in titles)
        {
            var s = WordsHelper.ToSimplifiedChinese(title).ToLowerInvariant();
            int dash = afterDash ? s.IndexOf(" - ", StringComparison.Ordinal) : -1;
            var main = TrackMatcher.BareTitle(dash >= 0 ? s[..dash] : s);
            foreach (var part in TrackMatcher.Bracketed(s).Append(dash >= 0 ? s[(dash + 3)..] : ""))
            {
                var kinds = TrackMatcher.Versions($"({part})");
                var takes = TrackMatcher.Takes(part);
                if (kinds.Count > 0 || takes.Count > 0) { notes.UnionWith(kinds.Where(v => v != "variant")); notes.UnionWith(takes); continue; }
                var text = TrackMatcher.Letters(part);
                if (text.Length == 0 || TrackMatcher.Letters(PlainWord().Replace(part, " ")).Length == 0) continue;
                if (OtherTake().IsMatch(part)) { notes.Add("note:" + text); continue; }
                if (shown != null && !shown.Contains(text) && !Credit().IsMatch(part) && Script(part) == Script(main)) notes.Add("note:" + text);
            }
        }
        return notes;
    }

    /// <summary>Kana, hangul, other wide letters, or none of them: "夜に駆ける (向夜晚奔去)" and "봄날 (Spring Day)" give a title twice.</summary>
    internal static int Script(string s) =>
        s.Any(c => c is >= '\u3040' and <= '\u30ff') ? 3 : s.Any(c => c is >= '\uac00' and <= '\ud7a3') ? 2 : s.Any(c => c >= '⺀' && char.IsLetter(c)) ? 1 : 0;
}
