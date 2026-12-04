using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Lyricod.Core.Romanization;
using ToolGood.Words;

namespace Lyricod.Core;

/// <summary>Scores how well a search result matches the playing track.</summary>
public static partial class TrackMatcher
{
    [GeneratedRegex(@"[\(（\[【].*?[\)）\]】]")]
    private static partial Regex BracketedPart();

    [GeneratedRegex(@"[\(（\[【](.+?)[\)）\]】]")]
    private static partial Regex BracketContent();

    /// <summary>Traditional → Simplified Chinese (幹 = 干), lower case, no bracketed suffixes, letters and digits only.</summary>
    public static string Normalize(string s)
    {
        // Drop bracketed suffixes: "(Live)", "（伴奏）", "[Remastered]", "- 2011 Remaster".
        s = WithoutBrackets(s);
        int dash = s.IndexOf(" - ", StringComparison.Ordinal);
        if (dash >= 0) s = s[..dash];
        return Alphanumeric(s);
    }

    static string WithoutBrackets(string s) => BracketedPart().Replace(SimplifiedLower(s), "");

    static string SimplifiedLower(string s) => (Ascii.IsValid(s) ? s : WordsHelper.ToSimplifiedChinese(s)).ToLowerInvariant();

    static string Alphanumeric(string s)
    {
        if (s.All(char.IsAsciiLetterOrDigit)) return s;
        var sb = new StringBuilder(s.Length);
        int offset = 0;
        foreach (var r in s.EnumerateRunes())
        {
            if (IsAlphanumeric(r)) sb.Append(s, offset, r.Utf16SequenceLength);
            offset += r.Utf16SequenceLength;
        }
        return sb.ToString();
    }

    /// <summary>Letters, marks and numbers.</summary>
    internal static bool IsAlphanumeric(Rune r) => Rune.GetUnicodeCategory(r) switch
    {
        UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
            or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
            or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber => true,
        _ => false,
    };

    /// <summary>"几分之几 (You Complete Me)" → ["You Complete Me"].</summary>
    public static IEnumerable<string> Bracketed(string s) => BracketContent().Matches(s).Select(m => m.Groups[1].Value);

    // A note naming a specific edition or concert in a title, e.g. "(Anniversary Mix)" or "(Live at Wembley)".
    [GeneratedRegex(@"(?:\b(?:ver(?:sion)?\.?|(?:re)?mix|edit|remaster(?:ed)?(?:\s+\d{4})?)|版)$|^live\s+(?:at|in|from|on)\s")]
    private static partial Regex NamedRecording();

    static bool IsEdition(string lower) => NamedRecording().IsMatch(lower) || LanguageVersion().IsMatch($"({lower})") || OnlyVersion(lower);

    // "Movie Ver." and "Movie Version" are the same label across scripts.
    static IEnumerable<string> EditionKeys(string title) => Bracketed(title).Select(note => SimplifiedLower(note.Trim())).Where(IsEdition)
        .Select(note => Alphanumeric(note.Replace("version", "ver")));

    /// <summary>Parenthetical names a source may use as the song title. Recording labels belong to the version comparison.</summary>
    static IEnumerable<string> BracketedTitles(string title)
    {
        title = title.Trim();
        foreach (Match m in BracketContent().Matches(title))
        {
            var name = m.Groups[1].Value.Trim();
            var lower = SimplifiedLower(name);
            if (m.Length == title.Length || !IsEdition(lower))
                yield return name;
        }
    }

    // Another language's version: "English ver.", "(Japanese Version)", "English edition", "英文版", "粤语版", QQ Music's
    // "(日语)", "JP Ver.", "Versión en Inglés", "Versão em Português", Hong Kong releases' "(粤)".
    const string Chinese = "英文|日文|中文|韩文|英语|日语|日本语|韩语|粤语|国语|普通话|华语|闽南语|台语|泰语|西班牙语|西语|法语|德语|意大利语|葡萄牙语|葡语";
    const string Romance = @"ingl[eéê]sa?|espa[nñ]ola?|espanhola?|castellan[oa]|portugu[eéê]sa?|franc[eéê]sa?|italian[oa]|alem[aá]na?|alem[aã]o?|japon[eéê]sa?|corean[oa]";
    [GeneratedRegex(@"(english|japanese|chinese|mandarin|cantonese|korean|thai|spanish|french|german|italian|portuguese)\s*(ver(sion)?|edition)\b|[\(（\[【]\s*(english|japanese|chinese|mandarin|cantonese|korean|thai|spanish|french|german|italian|portuguese)\s*[\)）\]】]|(" + Chinese + @"|英|日|韩|粤)\s*(版|ver)|[\(（\[【]\s*(" + Chinese + @"|粤)\s*[\)）\]】]|\b(jpn?|kr|kor|eng)\s*ver(sion)?\b|\bvers(i[oó]n|[aã]o)\s*(en\s+|em\s+)?(" + Romance + @")(?![\p{L}])|(?<![\p{L}])(" + Romance + @")\s*vers(i[oó]n|[aã]o)\b")]
    private static partial Regex LanguageVersion();

    [GeneratedRegex("^(" + Chinese + "|粤)$")]
    private static partial Regex LanguageWord();

    // An instrument playing the tune is no vocals too; a guitar cover is often sung, so only fingerstyle is.
    [GeneratedRegex(@"finger\s*style|指弹|ソロギター|(?<![a-z])(?:violin|viola|cello|piano|harp|flute|sax(?:ophone)?|erhu|guzheng|music\s*box|小提琴|钢琴|二胡|古筝|八音盒|ピアノ|オルゴール)\s*(?:cover|sheet|翻奏|演奏)|instrumental|\binst\b|伴奏|纯音乐|off\s*vocal|karaoke|カラオケ|オフボーカル|backing\s*track|消音|no\s*vocals?")]
    private static partial Regex NoVocals();

    // Another take of the same song. These words are common in titles ("Live Forever"), so
    // they only count in a bracketed part or after " - ".
    [GeneratedRegex(@"\blive\b|现场|演唱会|\btour\b|ツアー|巡演|巡回|remix|\bmix\b|acoustic|piano|钢琴|\bcover\b|翻自|翻唱|sped\s*up|slowed|加速|\bdj\b")]
    private static partial Regex Variant();

    // Recordings a title names in words that read like something else: "inside you - From THE FIRST TAKE" like a
    // tie-in, a broadcast cut with nothing around it ("Anytime Anywhere TVサイズ 1stクール") or as a version ("TV ver.").
    [GeneratedRegex(@"first\s*take")]
    private static partial Regex FirstTake();

    [GeneratedRegex(@"(?<![a-z])tv[\s-]*(?:size|サイズ|ver(?:sion)?|edit)")]
    private static partial Regex TvSize();

    // "us -acoustic ver.-", "Fly High -Orchestra Ver.-(milet with NHK交響楽団)": a note between hyphens.
    [GeneratedRegex(@"(?<=\s)-(?!\s)([^-]+)-(?=\s|$|[\(（\[【])")]
    private static partial Regex HyphenNote();

    // "Live版", "赵本山DJ阿卓版": a Latin word ends where Chinese begins, which \b doesn't see.
    [GeneratedRegex(@"(?<=[a-z])(?=[⺀-\uffff])|(?<=[⺀-\uffff])(?=[a-z])")]
    private static partial Regex ScriptEdge();

    /// <summary>All of a text's letters and digits, Traditional as Simplified: unlike <see cref="Normalize"/>, brackets and suffixes too.</summary>
    internal static string Letters(string s) => Alphanumeric(SimplifiedLower(s));

    /// <summary>One name for a take however it is written: "现场" and "Tour" are "live".</summary>
    static string TakeKind(string word) => word switch
    {
        "现场" or "演唱会" or "tour" or "ツアー" or "巡演" or "巡回" => "live",
        "钢琴" => "piano",
        "翻自" or "翻唱" => "cover",
        "加速" => "spedup",
        _ => word.StartsWith("sped", StringComparison.Ordinal) ? "spedup" : word,
    };

    /// <summary>What some titles say of the recording (see <see cref="Recording"/>), and all their letters.</summary>
    internal sealed record RecordingNotes(HashSet<string> Kinds, HashSet<string> More, HashSet<string> Said, string Text);

    /// <summary>
    /// The recording some titles name besides the song, from their notes (in brackets, after " - ", between hyphens,
    /// from a bare "TVサイズ" on): its kinds of take ("live", "mix", "novocals"), what else those notes say ("5am",
    /// "at Budokan"), and what any other note says ("Radio Edit", "Taylor's Version", "重生版"). A guest, a tie-in
    /// and a release's label ("2011 Remaster", "Original Mix") say nothing about the recording.
    /// </summary>
    /// <param name="playing">The playing title: what a note says in words is only read in its script.</param>
    internal static RecordingNotes Recording(IEnumerable<string> titles, string playing)
    {
        int script = VideoTitle.Script(BareTitle(playing));
        bool latin = LatinOnly(playing);
        HashSet<string> kinds = [], more = [], said = [];
        var all = new StringBuilder();
        foreach (var title in titles)
        {
            var lower = SimplifiedLower(title);
            all.Append(Alphanumeric(lower)).Append(' ');
            var s = ScriptEdge().Replace(lower.Replace(" – ", " - ").Replace(" — ", " - "), " ");
            if (NoVocals().IsMatch(s)) kinds.Add("novocals");
            // All remaining notes start at a bracket, a hyphen or a TV cut marker.
            if (s.AsSpan().IndexOfAny("([（【-") < 0 && !TvSize().IsMatch(s)) continue;
            // Outside brackets: "[Live at Proctor's Theater, NY - 1993]" is one note.
            int dash = BracketedPart().Replace(s, m => new string(' ', m.Length)).IndexOf(" - ", StringComparison.Ordinal);
            var main = BareTitle(dash >= 0 ? s[..dash] : s);
            // A translated name ("我好想你 (苏打绿版)" as "I Miss You So (sodagreen Version)") words its notes its own way.
            bool same = VideoTitle.Script(BareTitle(title)) == script;
            // A bracket that opens the title is part of its name: "(I Can't Get No) Satisfaction".
            var notes = BracketContent().Matches(s).Where(m => Letters(s[..m.Index]).Length > 0).Select(m => m.Groups[1].Value)
                .Concat(HyphenNote().Matches(s).Select(m => m.Groups[1].Value)).Append(dash >= 0 ? BareTitle(s[(dash + 3)..]) : "")
                .Append(TvSize().Match(main) is { Success: true } cut ? main[cut.Index..] : "");
            foreach (var note in notes)
            {
                // Names to the note's end, whatever they hold: "(feat. MØ & DJ Snake)", "(From "Trolls World Tour")".
                if (note.Length == 0 || VideoTitle.Names().IsMatch(note) && !FirstTake().IsMatch(note)) continue;
                var found = Variant().Matches(note).Select(m => TakeKind(m.Value)).ToList();
                if (NoVocals().IsMatch(note)) found.Add("novocals");
                if (FirstTake().IsMatch(note)) found.Add("firsttake");
                if (TvSize().IsMatch(note)) found.Add("tvsize");
                // What is left once the takes, a language and the words any release carries are out.
                var rest = LanguageVersion().Replace($"({note})", " ");
                foreach (var known in new[] { NoVocals(), Variant(), FirstTake(), TvSize(), VideoTitle.PlainWord() }) rest = known.Replace(rest, " ");
                var text = Letters(rest);
                // A reissue's label, and a catalogue's name for the recording itself: "2015 Paisley Park Remaster", "Original Mix", "2019 Mix".
                if (found.Count == 0 && (note.Contains("remaster") || note.Contains("re-master")) || found is ["mix"] && text.Length is 0 or 4 && text.All(char.IsDigit)) continue;
                kinds.UnionWith(found);
                if (text.Length == 0 || !same) continue;
                if (found.Count > 0) more.Add(text);
                // Not a tie-in. Outside Latin titles a note with no word for a version is the song's other name or a
                // line of it: "봄날 (Spring Day)", "降温 (该说是我想你 还是天冷了)".
                else if (!VideoTitle.Credit().IsMatch(note) && (VideoTitle.OtherTake().IsMatch(note) || latin && LatinOnly(title))) said.Add(text);
            }
        }
        return new(kinds, more, said, all.ToString());
    }

    /// <summary>
    /// Whether two titles name the same recording: the same kinds of take, nothing that differs where both say more
    /// of one ("Live" and "Live at Budokan" may be one; "5am mix" and "eyes mix" are not), and every other note said
    /// by the other too, in a note or not ("G.E.M.重生版" is "重生版", "What Doesn't Kill You (Stronger)" is
    /// "Stronger (What Doesn't Kill You)"; "Radio Edit" is not the song with no note).
    /// </summary>
    internal static bool SameRecording(RecordingNotes a, RecordingNotes b)
    {
        static bool Covered(HashSet<string> notes, HashSet<string> by) => notes.All(n => by.Any(o => o.Contains(n) || n.Contains(o)));
        static bool Says(RecordingNotes x, string note) => x.Text.Contains(note) || x.Said.Any(o => note.Contains(o));
        return a.Kinds.SetEquals(b.Kinds) && (a.More.Count == 0 || b.More.Count == 0 || Covered(a.More, b.More) && Covered(b.More, a.More))
            && a.Said.All(n => Says(b, n)) && b.Said.All(n => Says(a, n));
    }

    /// <summary>What a title says it is besides the song: "lang:en" (an English version), "novocals" (an instrumental), "variant" (live, remix, cover…).</summary>
    public static HashSet<string> Versions(string title)
    {
        var s = SimplifiedLower(title);
        var kinds = new HashSet<string>();
        foreach (Match m in LanguageVersion().Matches(s)) kinds.Add("lang:" + LanguageOf(m.Value));
        if (NoVocals().IsMatch(s)) kinds.Add("novocals");
        int dash = s.IndexOf(" - ", StringComparison.Ordinal);
        var suffixes = string.Join(' ', Bracketed(s)) + (dash >= 0 ? " " + s[dash..] : "");
        if (Variant().IsMatch(suffixes)) kinds.Add("variant");
        return kinds;
    }

    /// <summary>The takes a note names: "live", "remix", "slowed".</summary>
    internal static HashSet<string> Takes(string note) =>
        [.. Variant().Matches(SimplifiedLower(note)).Select(m => Regex.Replace(m.Value, @"\s+", ""))];

    /// <summary>Whether a text names only a version ("Live", "伴奏", "English Ver."), not a song.</summary>
    internal static bool OnlyVersion(string s)
    {
        var t = SimplifiedLower(s);
        // What a bracket held: "粤" from "【粤】". English names stay titles: there are songs called "German".
        if (LanguageWord().IsMatch(t.Trim())) return true;
        t = Variant().Replace(NoVocals().Replace(LanguageVersion().Replace(t, ""), ""), "");
        return Normalize(t).Length == 0 && Versions($"({s})").Count > 0;
    }

    static string LanguageOf(string marker)
    {
        bool Has(params string[] parts) => parts.Any(marker.Contains);
        return Has("english", "英", "eng", "ingl") ? "en"
            : Has("japanese", "日", "jp", "japon") ? "ja"
            : Has("korean", "韩", "kr", "kor", "corean") ? "ko"
            : Has("cantonese", "粤") ? "yue"
            : Has("thai", "泰") ? "th"
            : Has("spanish", "西", "espa", "castellan") ? "es"
            : Has("french", "法", "franc") ? "fr"
            : Has("german", "德", "alem") ? "de"
            : Has("italian", "意") ? "it"
            : Has("portuguese", "葡", "portugu") ? "pt"
            : Has("闽南", "台语") ? "nan"
            : "zh";
    }

    /// <summary>
    /// A Latin title for one written in kana, either way round ("BETELGEUSE" for ベテルギウス), as
    /// YouTube Music and Spotify often show them. Compared by consonants, the way katakana spells
    /// English: r for l, b for v, vowels in between.
    /// </summary>
    public static bool SoundsAlike(string a, string b)
    {
        if (KanaOnly(a) && LatinOnly(b)) (a, b) = (b, a);
        else if (!(LatinOnly(a) && KanaOnly(b))) return false;
        string latin = Consonants(a), kana = Consonants(KanaRomaji.Convert(b));
        int shorter = Math.Min(latin.Length, kana.Length);
        // Katakana drops some English sounds ("-er" becomes a long vowel): one slip in a long title.
        return shorter >= 3 && (latin == kana || shorter >= 5 && Distance(latin, kana) <= 1);
    }

    static bool LatinOnly(string s) => s.Any(char.IsLetter) && s.All(c => !char.IsLetter(c) || c < 'ɐ');

    static bool KanaOnly(string s) => s.Count(KanaRomaji.IsKana) >= 2 && s.All(c => !char.IsLetter(c) || KanaRomaji.IsKana(c));

    /// <summary>"betelgeuse" → "btrgs": no vowels, y or h, l as r, v as b, c and q as k, no doubles.</summary>
    static string Consonants(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            var sounds = c switch { 'l' => "r", 'v' => "b", 'c' or 'q' => "k", 'x' => "ks", _ => c.ToString() };
            foreach (char k in sounds)
            {
                if (k is < 'a' or > 'z' || "aeiouyh".Contains(k) || sb.Length > 0 && sb[^1] == k) continue;
                sb.Append(k);
            }
        }
        return sb.ToString();
    }

    static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int above = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[b.Length];
    }

    public static string BareTitle(string title) => Regex.Replace(title, @"\s*[\(（\[【].*?[\)）\]】]", "");

    /// <summary>Whether any of <paramref name="artists"/> is the playing artist, under any of their names.</summary>
    public static bool ArtistMatches(IEnumerable<string> artists, Track track)
    {
        var playing = new[] { track.Artist }.Concat(track.ArtistAliases)
            .Select(name => (Name: name, Key: Normalize(name))).Where(p => p.Key.Length > 0).ToList();
        return artists.Any(name => Normalize(name) is { Length: > 0 } key && playing.Any(p =>
            p.Key.Length >= key.Length ? ContainsArtist(p.Name, p.Key, key) : ContainsArtist(name, key, p.Key)));
    }

    static bool ContainsArtist(string credit, string creditKey, string nameKey)
    {
        if (creditKey == nameKey) return true;
        if (!creditKey.Contains(nameKey)) return false;
        // One or two Latin letters often occur inside an unrelated artist's name.
        if (nameKey.Length > 2 || !nameKey.All(char.IsAsciiLetter)) return true;
        return VideoTitle.CreditSeparator().Split(credit).SelectMany(VideoTitle.Names).Any(name => Normalize(name) == nameKey);
    }

    // A dash can introduce a recording note or a movement's name.
    internal static string TitleKey(string title)
    {
        var bare = WithoutBrackets(title).Replace(" – ", " - ").Replace(" — ", " - ");
        int dash = bare.LastIndexOf(" - ", StringComparison.Ordinal);
        if (dash >= 0 && IsEdition(bare[(dash + 3)..].Trim())) bare = bare[..dash];
        return Alphanumeric(bare);
    }

    // A translated name needs two distinguishable writing systems. Digits alone give neither.
    static bool DifferentTitleScripts(string a, string b) =>
        a.Any(char.IsLetter) && b.Any(char.IsLetter) && (VideoTitle.Script(a) != VideoTitle.Script(b) || LatinOnly(a) != LatinOnly(b));

    readonly record struct TitleName(string Text, string Key, string? Parent = null, bool Credit = false);

    static IEnumerable<TitleName> TitleNames(IEnumerable<string> titles)
    {
        foreach (var title in titles)
        {
            var key = TitleKey(title);
            if (key.Length > 0) yield return new(title, key);
            foreach (var note in BracketedTitles(title))
            {
                var noteKey = TitleKey(note);
                if (noteKey.Length == 0) continue;
                string? parent = key.Length > 0 ? key : null;
                bool credit = parent != null && VideoTitle.Names().IsMatch(SimplifiedLower(note)) && !DifferentTitleScripts(parent, noteKey);
                yield return new(note, noteKey, parent, credit);
            }
        }
    }

    // A video can name a track directly or through a translation supplied beside it.
    internal static IEnumerable<string> VideoTitleKeys(IEnumerable<string> titles) =>
        TitleNames(titles).Where(n => n.Parent == null || DifferentTitleScripts(n.Parent, n.Key)).Select(n => n.Key);

    static IEnumerable<TitleName> PlayingTitles(Track track) => TitleNames(track.TitleAliases.Prepend(track.Title));

    public static HashSet<string> WantedTitles(Track track) =>
        PlayingTitles(track).Where(n => !n.Credit).Select(n => n.Key).ToHashSet();

    /// <summary>Whether a source gives the playing title or an alternate name, including a phonetic kana match.</summary>
    public static bool TitleMatches(IEnumerable<string> titles, Track track) => TitleScore(titles, track) > 0;

    internal static double TitleScore(IEnumerable<string> titles, Track track)
    {
        var list = titles as IReadOnlyList<string> ?? titles.ToList();
        if (list.Count == 0) return 0;
        string main = TitleKey(track.Title), other = TitleKey(list[0]);
        if (main.Length > 0 && main == other) return 3;
        var offered = TitleNames(list).ToList();
        double best = 0;
        foreach (var w in PlayingTitles(track))
            foreach (var o in offered)
            {
                bool exact = w.Key == o.Key;
                // A literal title can confirm a phrase that also reads as a credit.
                if (exact && (w.Parent == null || o.Parent == null)) return 3;
                if (w.Credit || o.Credit || w.Parent != null && o.Parent != null && !DifferentTitleScripts(w.Parent, o.Parent)) continue;
                if (exact) return 3;
                if (best == 0 && (w.Key.Contains(o.Key) || o.Key.Contains(w.Key) || SoundsAlike(w.Text, o.Text))) best = 1.5;
            }
        return best;
    }

    static bool SharesEditionAcrossScripts(string playing, IEnumerable<string> offered)
    {
        var editions = EditionKeys(playing).ToHashSet();
        if (editions.Count == 0) return false;
        var main = TitleKey(playing);
        return offered.Any(t => DifferentTitleScripts(main, TitleKey(t)) && editions.Overlaps(EditionKeys(t)));
    }

    /// <param name="album">The result's album: "English edition" marks a version too.</param>
    public static double Score(IEnumerable<string> titles, IEnumerable<string> artists, double duration, Track track, string? album = null) =>
        Rate(titles as IReadOnlyList<string> ?? titles.ToList(), artists as IReadOnlyList<string> ?? artists.ToList(), duration, track, album).Score;

    internal static (double Score, bool TitleMatched) Rate(IReadOnlyList<string> titleList, IReadOnlyList<string> artistList, double duration, Track track, string? album)
    {
        bool artistMatched = ArtistMatches(artistList, track);
        double? difference = duration <= 0 || track.Duration <= 0 ? null : Math.Abs(duration - track.Duration);
        double score = TitleScore(titleList, track);
        // A shared edition can corroborate a translated title when the artist and the length independently agree.
        if (score == 0 && track.RawTitle == null && artistMatched && difference < 1
            && SharesEditionAcrossScripts(track.Title, titleList))
            score = 1.5;
        bool titleMatched = score > 0;
        // No title in common: only the same artist with the same length identifies the song (an
        // English title for a song listed only in Chinese). Anything looser is another song by that
        // artist.
        if (!titleMatched && difference is null or >= 3) score -= 3;

        // Versions: the English version of a Japanese song can share its title, artist and length, but not its words.
        var playingVersions = Versions(track.Title);
        playingVersions.UnionWith(Versions(track.Album).Where(v => v.StartsWith("lang:", StringComparison.Ordinal)));
        var offeredVersions = titleList.SelectMany(Versions).ToHashSet();
        if (album != null) offeredVersions.UnionWith(Versions(album).Where(v => v.StartsWith("lang:", StringComparison.Ordinal)));
        // Another language or no vocals: wrong lyrics however well the rest matches.
        foreach (var v in offeredVersions.Except(playingVersions)) if (v != "variant") score -= 6;
        // The player names a version the result doesn't: likely the other one.
        foreach (var v in playingVersions.Except(offeredVersions)) if (v != "variant") score -= 2;
        // A video's notes are read by VideoTitle.Score; here another take only counts against the result.
        if (track.RawTitle != null) { if (offeredVersions.Contains("variant") && !playingVersions.Contains("variant")) score -= 1.5; }
        // Another recording of the song (a mix, a session, a TV cut), whichever of the two is playing: its lines
        // are timed to it, and no length tells "Always You" from its "5am mix", a second apart.
        else if (!SameRecording(Recording([track.Title], track.Title), Recording(titleList, track.Title))) score -= 6;

        // The artist under any of their names. A known artist who doesn't match counts
        // against: that's how covers (same title and length) lose to the original.
        if (artistMatched) score += 3;
        else if (artistList.Count > 0 && new[] { track.Artist }.Concat(track.ArtistAliases).Any(a => Normalize(a).Length > 0)) score -= 3;

        if (difference < 1) score += 2.5;
        else if (difference < 3) score += 1.5;
        else if (difference < 6) score += 0.5;
        else if (difference > 15) score -= 4;
        return (score, titleMatched);
    }
}
