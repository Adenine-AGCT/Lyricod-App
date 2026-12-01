using System.Globalization;
using System.Text.RegularExpressions;

namespace Lyricod.Core;

/// <summary>A song read out of a video's title.</summary>
/// <param name="Artists">The singers, each under every name the title gives them; the first is the one to search with.</param>
/// <param name="TitleAliases">The title's other names ("Sunny Day" for 晴天).</param>
/// <param name="ArtistFromTitle">The artists were written in the title, not only taken from the channel's name.</param>
public sealed record VideoReading(string Title, IReadOnlyList<string> Artists, IReadOnlyList<string> TitleAliases, bool ArtistFromTitle);

/// <summary>
/// What song a video is, from the title and channel a browser reports for it. The channel is only a hint:
/// it may be the artist, a label ("Hopeless Records") or a show ("THE FIRST TAKE").
/// </summary>
public static partial class VideoTitle
{
    // A page can report any title; real ones are far shorter.
    const int MaxTitle = 300, MaxChannel = 100;

    [GeneratedRegex(@"\s*(-\s*topic|vevo|official\s*youtube\s*channel|youtube\s*channel|official\s*channel|official|公式|チャンネル|ちゃんねる|channel)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ChannelSuffix();

    // What describes the video, not the song: "(Official Music Video)", "[4K]", "【歌詞】", "(…主題歌)".
    [GeneratedRegex(@"official|music\s*video|lyric|video|audio|\bm/?v\b|visuali[sz]er|\b4k\b|\bhd\b|歌詞|歌词|中字|官方|完整版|主題歌|主题歌|主題曲|主题曲|片頭曲|片尾曲|插曲|theme\s*song|\bost\b", RegexOptions.IgnoreCase)]
    private static partial Regex Decoration();

    // A talk about a song, not the song: its readings need the length to agree too.
    // "Behind" and "making" only after MV or before film: "Behind Blue Eyes" is a song.
    [GeneratedRegex(@"\b(?:react(?:s|ion|ions|ing)?|tutorial|lesson|rehearsal|behind\s+the\s+scenes|(?:m/?v|music\s+video)\s+(?:making|behind)|making\s+(?:film|of)|shooting\s+sketch|interview|speech|monologue|review|teaser|meaning|breakdown|explained|vocal\s+coach)\b|解説|リアクション|メイキング|花絮|幕后|采访|教学|教程", RegexOptions.IgnoreCase)]
    private static partial Regex Talk();

    // Its own song (a parody), or not one song at all (a film about it, an album's snippets, a medley): read whole, by the channel.
    [GeneratedRegex(@"\b(?:parod(?:y|ies)|making\s+(?:film|of)|spoilers?|medley|album\s+sampler)\b|恶搞|替え歌|メドレー|串烧", RegexOptions.IgnoreCase)]
    private static partial Regex Whole();

    // A " - " that adds a release note to the song's own title, as music services write them: "Bohemian Rhapsody - Remastered 2011",
    // "Levels - Radio Edit".
    [GeneratedRegex(@"^(?:\d{4}\s+)?remaster(?:ed)?\b|^(?:\d{4}\s+)?(?:mono|stereo)\b|^from\s|\b(?:version|edit)$", RegexOptions.IgnoreCase)]
    private static partial Regex SongNote();

    [GeneratedRegex(@"[\(（\[［【『〈]([^\(（\[［【『〈\)）\]］】』〉]*)[\)）\]］】』〉]")]
    private static partial Regex Bracket();

    // A run of decoration words, unbracketed: "… Official HD MV", "怪獣の花唄 / Vaundy ： MUSIC VIDEO". Latin words
    // stand apart ("Official髭男dism" is a name); Chinese ones run together ("官方完整版"). Atomic: "lyric video" can
    // be read two ways, and a title repeating it would otherwise be retried every way.
    const string Words = @"(?>(?<![A-Za-z0-9])(?:official|full|hd|4k|music\s*video|lyric\s*video|video|audio|m/v|mv|visuali[sz]er|lyrics?)(?![\p{L}\p{N}])|官方|完整版|高畫質|高画质|歌詞|歌词|中字)";
    const string Separators = @"[\s\-–—:：|/★]";
    [GeneratedRegex(@"(?:" + Separators + "*" + Words + @")+" + Separators + "*$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingWords();
    [GeneratedRegex(@"^" + Separators + "*(?:" + Words + Separators + "*)+", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingWords();
    // At the very start of a title only when a separator or bracket follows: "MV - …", but "Video Games" is a song.
    [GeneratedRegex(@"^(?:" + Words + @"\s*)+(?:[\-–—:：|/★]+\s*|(?=[\(（\[［【「『《]))", RegexOptions.IgnoreCase)]
    private static partial Regex OpeningWords();

    // A title set off after (or before) its artist: 「…」, 『…』, 【…】, 《…》, or K-pop's 'Title', closed by the same kind of quote.
    [GeneratedRegex(@"「(?<t>[^」]+)」|『(?<t>[^』]+)』|【(?<t>[^】]+)】|《(?<t>[^》]+)》|〈(?<t>[^〉]+)〉|(?<q>(?<=^|\s)(?:""(?<t>[^""]{2,})""|“(?<t>[^”]{2,})”|'(?<t>.{2,}?)'|‘(?<t>.{2,}?)’)(?![\p{L}\p{N}]))")]
    private static partial Regex Marked();

    [GeneratedRegex(@"\s+[-–—|_｜]\s+")]
    private static partial Regex Dash();

    [GeneratedRegex(@"\s+[/／]\s+")]
    private static partial Regex Slash();

    [GeneratedRegex(@"\s*[:：]\s+")]
    private static partial Regex Colon();

    [GeneratedRegex(@"\s*[\(（\[［]\s*(?:feat\.?|ft\.?|featuring|with)\s+([^\)）\]］]+)[\)）\]］]|\s+(?:feat\.?|ft\.?|featuring)\s+([^\(（\[［]+?)(?=\s*[\(（\[［]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Featuring();

    [GeneratedRegex(@"\s*(?:×|\s[xX]\s|&|,|、|\s(?i:feat\.?|ft\.?|featuring)\s|\swith\s)\s*")]
    private static partial Regex ArtistSeparator();

    /// <summary>The channel as an artist: "Neck Deep - Topic", "TheWeekndVEVO", "milet Official YouTube Channel" → the name.</summary>
    public static string Artist(string channel)
    {
        string name = channel.Trim(), before;
        do { before = name; name = ChannelSuffix().Replace(name, "").Trim(); } while (name != before);
        return name.Length > 0 ? name : channel.Trim();
    }

    /// <summary>
    /// Up to three readings of a video, likeliest first: the song as the title names it; the whole title by the
    /// channel, unless the channel is already one of its artists (a music service in the browser reports
    /// "Bohemian Rhapsody - Remastered 2011" by Queen); then "A - B" the other way round.
    /// </summary>
    public static List<VideoReading> Read(string title, string channel)
    {
        if (title.Length > MaxTitle) title = title[..MaxTitle];
        if (channel.Length > MaxChannel) channel = channel[..MaxChannel];
        var hint = Artist(channel);
        var text = Clean(title);
        if (Whole().IsMatch(title)) return [new VideoReading(text, Channel(hint), [], false)];
        var readings = FromTitle(text, hint);
        if (!readings.Any(r => r.Artists.Any(a => IsChannel(a, hint)) || r.Title == text && !r.ArtistFromTitle))
            readings.Insert(Math.Min(1, readings.Count), new VideoReading(text, Channel(hint), [], false));
        // A reaction or a lesson names the song it's about; only the channel can say it is the song.
        return Talk().IsMatch(title)
            ? [.. readings.Where(r => !r.ArtistFromTitle || r.Artists.Any(a => IsChannel(a, hint))).Select(r => r with { ArtistFromTitle = false })]
            : readings;
    }

    static List<VideoReading> FromTitle(string text, string hint)
    {
        foreach (Match m in Marked().Matches(text))
        {
            var marked = m.Groups["t"].Value.Trim();
            // 'Let It Go - From "Frozen"' credits the film.
            if (Regex.IsMatch(text[..m.Index], @"\bfrom\s*$", RegexOptions.IgnoreCase)) continue;
            // "【Live】", "【伴奏】" name a version of the title, not the title.
            if (TrackMatcher.OnlyVersion(marked)) continue;
            var before = text[..m.Index].Trim().TrimEnd('-', '–', '—', ':', '：', '|', '/').Trim();
            var after = text[(m.Index + m.Length)..];
            // "【Ado】うっせぇわ", "夜に駆ける＠歌ってみた【まふまふ】": the channel's name marks the singer.
            if (IsChannel(marked, hint))
                return [Reading(before.Length > 0 ? before : Ends(LeadingWords().Replace(after, "")), [marked], fromTitle: true)];
            var artists = Names(before);
            // What follows is a singer only up to the next bracket or separator ("…【江南】官方完整版 MV", "《孤勇者》陳奕迅"),
            // and after a quoted title only when nothing before it named one ("LUNARIS 'Fire' M/V Teaser").
            if (!m.Groups["q"].Success || artists.Count == 0)
                artists.AddRange(Names(Ends(LeadingWords().Replace(Regex.Split(after, @"[\(（\[［【★|]|\s[\-–—/]|[\-–—/]\s")[0], ""))));
            // "「Hello」(English Ver.)": a version after the title is still the title's.
            var song = string.Join(' ', [marked, .. Bracket().Matches(after).Select(v => v.Value).Where(v => TrackMatcher.Versions(v).Count > 0)]);
            return [artists.Count > 0 ? Reading(song, artists, fromTitle: true) : Reading(song, Channel(hint), fromTitle: false)];
        }

        if (Split(text, Dash()) is (var left, var right))
        {
            if (TrackMatcher.OnlyVersion(right) || SongNote().IsMatch(right) && !Dash().IsMatch(right)) return [Reading(text, Channel(hint), fromTitle: false)];
            // "LiSA - 炎 / THE FIRST TAKE": after the song comes the show or the occasion.
            if (Split(right, Slash()) is (var song, _)) right = song;
            return Either(left, right, hint);
        }
        // "怪獣の花唄 / Vaundy": Japanese uploads put the title first.
        if (Split(text, Slash()) is (var first, var second)) return Either(second, first, hint);
        // "Paramore: Misery Business", only when the channel says which side is the artist.
        if (Split(text, Colon()) is (var a, var b) && (SameArtist(a, hint) || SameArtist(b, hint))) return Either(a, b, hint);
        return [Reading(text, Channel(hint), fromTitle: false)];
    }

    /// <summary>The channel as artists: its whole name, then each name in it.</summary>
    static List<string> Channel(string hint) => [.. Names(hint).Prepend(hint).Where(n => TrackMatcher.Normalize(n).Length > 0).Distinct()];

    /// <summary>"artist - title" first, then the other way round, unless the channel names one side.</summary>
    static List<VideoReading> Either(string artist, string song, string hint)
    {
        if (SameArtist(artist, hint)) return [Reading(song, Names(artist), fromTitle: true)];
        if (SameArtist(song, hint)) return [Reading(artist, Names(song), fromTitle: true)];
        return [Reading(song, Names(artist), fromTitle: true), Reading(artist, Names(song), fromTitle: true)];
    }

    static VideoReading Reading(string title, List<string> artists, bool fromTitle)
    {
        var features = new List<string>();
        title = Featuring().Replace(title, m => { features.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value); return ""; });
        title = title.Trim().Trim('\'', '"', '“', '”', '‘', '’', '「', '」').Trim();
        // "晴天 Sunny Day (Live)" keeps its version whole.
        List<string> names = TrackMatcher.Versions(title).Count > 0 ? [title] : TwoScripts(title, needSpace: true);
        return new VideoReading(names[0], [.. artists.Concat(features.SelectMany(Names)).Distinct()], [.. names.Skip(1)], fromTitle);
    }

    /// <summary>Decoration taken out: describing brackets and words at the ends; versions and everything else stay.</summary>
    static string Clean(string title)
    {
        var text = Bracket().Replace(title, m =>
            Decoration().IsMatch(m.Groups[1].Value) && TrackMatcher.Versions(m.Value).Count == 0 ? " " : m.Value);
        // "【伴奏】周杰倫 - 晴天": a version at the start goes with the song at the end.
        if (Bracket().Match(text) is { Success: true, Index: var at } first && text[..at].Trim().Length == 0 && TrackMatcher.OnlyVersion(first.Groups[1].Value))
            text = text[(at + first.Length)..] + " " + first.Value;
        text = OpeningWords().Replace(Regex.Replace(text, @"\s+", " ").Trim(), "");
        var cleaned = Ends(text);
        return cleaned.Length > 0 ? cleaned : title.Trim();
    }

    static string Ends(string s) => TrailingWords().Replace(s, "").Trim();

    /// <summary>The text either side of the first separator outside brackets ("泡沫 (Pao Mo / Bubble)" has none).</summary>
    static (string, string)? Split(string s, Regex separator)
    {
        foreach (Match m in separator.Matches(s))
        {
            var before = s[..m.Index];
            if (before.Count(c => "(（[［【「『《〈".Contains(c)) != before.Count(c => ")）]］】」』》〉".Contains(c))) continue;
            string left = Ends(before), right = Ends(s[(m.Index + m.Length)..]);
            return left.Length > 0 && right.Length > 0 ? (left, right) : null;
        }
        return null;
    }

    /// <summary>
    /// Everyone named in an artist credit, each under every name given: "MAN WITH A MISSION×milet",
    /// "IU(아이유)", "周杰倫 Jay Chou", "邓紫棋 (Deng Zi Qi / G.E.M)".
    /// </summary>
    internal static List<string> Names(string credit)
    {
        var names = new List<string>();
        foreach (var part in ArtistSeparator().Split(credit))
        {
            var bare = Regex.Replace(part, @"[\(（][^\)）]*[\)）]", " ").Trim();
            if (bare.Length > 0) names.AddRange(TwoScripts(bare, needSpace: false));
            foreach (Match m in Regex.Matches(part, @"[\(（]([^\)）]*)[\)）]"))
                names.AddRange(m.Groups[1].Value.Split('/', '／').Select(s => s.Trim()));
        }
        return [.. names.Where(n => TrackMatcher.Normalize(n).Length > 0).Distinct()];
    }

    /// <summary>
    /// A name given in two scripts, "晴天 Sunny Day", "米津玄師 Kenshi Yonezu", as its two names. A title needs
    /// the space between them ("恋はDOKI DOKI" is one title); "Official髭男dism" changes script twice and is one
    /// name; digits belong to either ("乃木坂46").
    /// </summary>
    static List<string> TwoScripts(string s, bool needSpace)
    {
        int change = -1, last = -1;
        bool? wide = null;
        for (int i = 0; i < s.Length; i++)
        {
            if (!char.IsLetter(s[i])) continue;
            bool w = s[i] >= '⺀';
            if (wide != null && w != wide)
            {
                if (change >= 0) return [s];
                change = i;
                // Only spaces (and a full stop like "。", or an accent) between them: "櫻花樹下 - HINS LIVE" is a title and its version.
                var gap = s[(last + 1)..i];
                if (!gap.All(c => char.IsWhiteSpace(c) || c >= '⺀' || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.Format)
                    || needSpace && !gap.Any(char.IsWhiteSpace)) return [s];
            }
            wide = w;
            last = i;
        }
        return change < 0 ? [s] : [s[..change].Trim(), s[change..].Trim()];
    }

    /// <summary>Whether a name is the channel's: its whole name, or one half of a name in two scripts, not a piece of it ("Sony Music (Japan)").</summary>
    static bool IsChannel(string name, string hint)
    {
        var n = TrackMatcher.Normalize(name);
        return n.Length > 0 && TwoScripts(hint, needSpace: false).Prepend(hint).Any(h => TrackMatcher.Normalize(h) == n);
    }

    /// <summary>Whether a credit names the channel.</summary>
    static bool SameArtist(string credit, string hint) => Names(credit).Any(n => IsChannel(n, hint));
}
