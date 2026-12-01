using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Lyricod.Core;

public static partial class LyricParser
{
    /// <summary>
    /// AMLL TTML: each <c>&lt;p&gt;</c> a line, its timed spans the words. The translation and
    /// romanisation come inline or, Apple style, in the head. Background vocals and duet sides
    /// are left out. Null when the file doesn't parse.
    /// </summary>
    public static Lyrics? ParseTtml(string ttml, string source)
    {
        XDocument doc;
        // The files come from the internet: no DTD and its entities.
        try
        {
            using var reader = XmlReader.Create(new StringReader(ttml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException) { return null; }
        // Files differ in namespaces (some reset them to none), so elements go by local name.
        var all = doc.Descendants().ToList();
        var translations = HeadTexts(all.Where(e => Local(e) == "translation").ToList(), pickLanguage: true);
        var transliterations = HeadTexts(all.Where(e => Local(e) == "transliteration").ToList(), pickLanguage: false);
        var body = all.FirstOrDefault(e => Local(e) == "body");
        var lines = new List<LyricLine>();
        foreach (var p in body?.Descendants().Where(e => Local(e) == "p") ?? [])
        {
            if (TtmlTime(p.Attribute("begin")?.Value) is not { } start || TtmlTime(p.Attribute("end")?.Value) is not { } end || end < start) continue;
            var (words, text) = TtmlWords(p);
            if (text.Length == 0) continue;
            // A few files give a line no time of its own (0) while its words are sung minutes in: the words say when.
            if (words is [var first, ..] && first.Start - start > 5)
            {
                start = first.Start;
                end = Math.Max(end, words[^1].Start + words[^1].Duration);
            }
            var key = Attr(p, "key");
            var spans = p.Elements().Where(e => Local(e) == "span").ToList();
            var translation = Preferred(spans.Where(s => Role(s) == "x-translation").Select(s => (Lang(s), Collapse(s.Value).Trim())))
                ?? (key != null && translations.TryGetValue(key, out var translated) ? translated.Text : null);
            var roman = spans.Where(s => Role(s) == "x-roman").Select(s => Collapse(s.Value).Trim()).FirstOrDefault(s => s.Length > 0);
            var pronunciation = roman != null ? Romanised(roman, null)
                : key != null && transliterations.TryGetValue(key, out var head) ? Romanised(head.Text, head.Words) : null;
            lines.Add(new LyricLine
            {
                Start = start, End = end, Text = text, Words = words, Translation = translation,
                Pronunciation = pronunciation, IsCredit = IsCreditLine(text),
            });
        }
        return Finish(lines, null, source);
    }

    static string Local(XElement e) => e.Name.LocalName;
    static string? Attr(XElement e, string localName) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == localName)?.Value;
    static string? Role(XElement e) => Attr(e, "role");
    static string? Lang(XElement e) => e.Attribute(XNamespace.Xml + "lang")?.Value;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    static string Collapse(string s) => Whitespace().Replace(s, " ");

    static bool Simplified(string? lang) => lang != null && new[] { "zh-CN", "zh-Hans", "zh" }.Contains(lang, StringComparer.OrdinalIgnoreCase);

    /// <summary>Simplified Chinese when there is one (a line can carry ten languages), else the first.</summary>
    static string? Preferred(IEnumerable<(string? Lang, string Text)> options) =>
        options.Where(o => o.Text.Length > 0).OrderBy(o => Simplified(o.Lang) ? 0 : 1).Select(o => o.Text).FirstOrDefault();

    /// <summary>The head's translation or transliteration of each line, by its <c>itunes:key</c>.</summary>
    static Dictionary<string, (string Text, List<LyricWord>? Words)> HeadTexts(List<XElement> blocks, bool pickLanguage)
    {
        var texts = new Dictionary<string, (string, List<LyricWord>?)>();
        var chosen = pickLanguage ? blocks.OrderBy(b => Simplified(Lang(b)) ? 0 : 1).FirstOrDefault() : blocks.FirstOrDefault();
        foreach (var t in chosen?.Elements().Where(e => Local(e) == "text") ?? [])
        {
            if (Attr(t, "for") is not { } key) continue;
            var (words, text) = TtmlWords(t);
            if (text.Length > 0) texts.TryAdd(key, (text, words));
        }
        return texts;
    }

    /// <summary>
    /// The words of a line's own voice, spaces carried by the word before them as in YRC; its
    /// translation, romanisation and background vocals are left out. Words are null without timing.
    /// </summary>
    static (List<LyricWord>? Words, string Text) TtmlWords(XElement line)
    {
        var words = new List<LyricWord>();
        var text = new StringBuilder();
        bool timed = true;
        string before = ""; // text ahead of the first word
        foreach (var node in line.Nodes())
        {
            string piece;
            if (node is XText t)
            {
                // A line break between spans is the file's layout, not a space.
                if (string.IsNullOrWhiteSpace(t.Value) && t.Value.Contains('\n')) continue;
                piece = Collapse(t.Value);
                if (words.Count > 0) words[^1] = words[^1] with { Text = Join(words[^1].Text, piece) };
                else before += piece;
            }
            else if (node is XElement span && Local(span) == "span" && Role(span) == null)
            {
                piece = Collapse(SpanText(span));
                if (SpanTime(span) is { } time) words.Add(new LyricWord(time.Start, time.End - time.Start, words.Count == 0 ? before + piece : piece));
                else timed = false;
            }
            else continue;
            text.Append(piece);
        }
        // A space at the start of a word belongs to the word before it.
        for (int i = 1; i < words.Count; i++)
        {
            var w = words[i].Text;
            if (w.Length == 0 || w[0] != ' ') continue;
            words[i - 1] = words[i - 1] with { Text = Join(words[i - 1].Text, " ") };
            words[i] = words[i] with { Text = w.TrimStart() };
        }
        words.RemoveAll(w => w.Text.Length == 0);
        if (words.Count > 0)
        {
            words[0] = words[0] with { Text = words[0].Text.TrimStart() };
            words[^1] = words[^1] with { Text = words[^1].Text.TrimEnd() };
        }
        bool valid = timed && words.Count > 0 && ValidWords(words);
        return valid ? (words, string.Concat(words.Select(w => w.Text))) : (null, Collapse(text.ToString()).Trim());
    }

    static string Join(string word, string piece) => word.EndsWith(' ') && piece.StartsWith(' ') ? word + piece[1..] : word + piece;

    /// <summary>A ruby span shows its base text; the reading spans inside it carry the timing.</summary>
    static string SpanText(XElement span) =>
        span.Elements().FirstOrDefault(e => Attr(e, "ruby") == "base") is { } rubyBase ? rubyBase.Value : span.Value;

    static (double Start, double End)? SpanTime(XElement span)
    {
        if (TtmlTime(span.Attribute("begin")?.Value) is { } start && TtmlTime(span.Attribute("end")?.Value) is { } end)
            return end >= start ? (start, end) : null;
        var times = span.Descendants()
            .Select(e => (Start: TtmlTime(e.Attribute("begin")?.Value), End: TtmlTime(e.Attribute("end")?.Value)))
            .Where(x => x.Start != null && x.End != null).ToList();
        if (times.Count == 0) return null;
        double first = times.Min(x => x.Start!.Value), last = times.Max(x => x.End!.Value);
        return last >= first ? (first, last) : null;
    }

    /// <summary>
    /// The source's romanisation, by the rule <see cref="AttachPronunciation"/> uses: Latin letters
    /// only, timed syllables kept when they spell the text (joined by spaces when the file has none).
    /// </summary>
    static Pronunciation? Romanised(string text, List<LyricWord>? syllables)
    {
        if (syllables is { Count: > 1 } && !text.Contains(' '))
        {
            syllables = [.. syllables.Select((w, i) => i == 0 ? w : w with { Text = " " + w.Text })];
            text = string.Concat(syllables.Select(w => w.Text));
        }
        if (text.Length == 0 || text.Any(c => c >= '⺀' && c != '　')) return null;
        return new Pronunciation(text) { Words = syllables };
    }

    [GeneratedRegex(@"^(?:(?:(\d+):)?(\d+):)?(\d+(?:\.\d+)?)(s?)$")]
    private static partial Regex TtmlClock();

    /// <summary>TTML times: "1:02:03.5", "02:03.456", "123.4" and "12.3s", in seconds.</summary>
    public static double? TtmlTime(string? value)
    {
        if (value == null || TtmlClock().Match(value.Trim()) is not { Success: true } m) return null;
        // A unit only goes with plain seconds.
        if (m.Groups[4].Length > 0 && m.Groups[2].Success) return null;
        double Part(Group g) => g.Success ? double.Parse(g.Value, NumberStyles.Float, CultureInfo.InvariantCulture) : 0;
        double time = Part(m.Groups[1]) * 3600 + Part(m.Groups[2]) * 60 + Part(m.Groups[3]);
        return ValidTime(time) ? time : null;
    }
}
