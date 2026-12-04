using System.Text.Json;

namespace Lyricod.Core.Tests;

public class MatchingAndCacheTests
{
    static Track T(string title, string artist, double duration) => new() { TrackId = "x", Title = title, Artist = artist, Duration = duration };

    [Theory]
    [InlineData("North (Live)", "South (Live)", false)]
    [InlineData("North (Summer in the City)", "South (Summer in the City)", false)]
    [InlineData("42 (Summer in the City)", "North (Summer in the City)", false)]
    [InlineData("(Intro)", "(Intro)", true)]
    [InlineData("North (Long Live)", "Long Live", true)]
    [InlineData("North (Live at the Hall)", "South (Live at the Hall)", false)]
    [InlineData("North (Singer's Version)", "South (Singer's Version)", false)]
    [InlineData("北岸 (粤)", "南岸 (粤)", false)]
    [InlineData("北岸 (重生版)", "南岸 (重生版)", false)]
    [InlineData("北岸 (feat. Guest)", "南岸 (feat. Guest)", false)]
    [InlineData("North (feat. Guest)", "South (feat. Guest)", false)]
    [InlineData("North (From a Film)", "South (From a Film)", false)]
    [InlineData("De mí para ti (From Me to You)", "From Me to You", true)]
    [InlineData("Луна (Moon)", "Luna (Moon)", true)]
    [InlineData("North (From a Film)", "Film", false)]
    [InlineData("大海 (From Eden)", "From Eden", true)]
    [InlineData("月 (Moon)", "달 (Moon)", true)]
    [InlineData("長生 (Live Forever)", "Live Forever", true)]
    public void BracketedTitlesDistinguishNamesFromRecordingLabels(string playing, string offered, bool matches)
    {
        var track = T(playing, "Singer", 200);
        Assert.Equal(matches, TrackMatcher.TitleMatches([offered], track));
    }

    [Theory]
    [InlineData("月 (Moon)", "太陰", "달 (Moon)")]
    [InlineData("Evening Light (Movie Ver.)", "夕映え", "夕映え (Movie Ver.)")]
    public void AProviderAliasCarriesItsOwnTitleAndEdition(string playing, string name, string alias)
    {
        var track = T(playing, "Singer", 200);
        var first = TrackMatcher.Rate([name, alias], ["Singer"], 200, track, null);
        Assert.True(first.TitleMatched);
        Assert.Equal(first, TrackMatcher.Rate([alias, name], ["Singer"], 200, track, null));
    }

    [Theory]
    [InlineData("西岸 (Movie Ver.)", "Singer", 200, true)]
    [InlineData("西岸 ( Movie Ver. )", "Singer", 200, true)]
    [InlineData("西岸 (Movie Ver.)", "Singer", 202, false)]
    [InlineData("西岸 (Movie Ver.)", "Singer", 0, false)]
    [InlineData("西岸 (Movie Ver.)", "Other", 200, false)]
    [InlineData("West (Movie Ver.)", "Singer", 200, false)]
    [InlineData("西岸 (Radio Ver.)", "Singer", 200, false)]
    public void SharedEditionNeedsIndependentArtistAndLength(string offered, string artist, double duration, bool matches)
    {
        var track = T("Bay (Movie Version)", "Singer", 200);
        Assert.Equal(matches, TrackMatcher.Rate([offered], [artist], duration, track, null).TitleMatched);
    }

    [Theory]
    [InlineData("Zhou Shen", "en（王翊恩）", false)]
    [InlineData("Rae", "A", false)]
    [InlineData("IU", "IU", true)]
    [InlineData("IU (아이유)，SUGA (슈가)", "IU", true)]
    [InlineData("Guest / IU", "IU", true)]
    [InlineData("Guest feat. IU", "IU", true)]
    [InlineData("아이유 IU", "IU", true)]
    public void ShortArtistNameMatchesAWholeCredit(string playing, string offered, bool expected)
    {
        Assert.Equal(expected, TrackMatcher.ArtistMatches([offered], T("Song", playing, 240)));
        Assert.Equal(expected, TrackMatcher.ArtistMatches([playing], T("Song", offered, 240)));
    }

    [Fact]
    public void MatcherPrefersSameDuration()
    {
        var track = T("晴天", "周杰倫", 269);
        var exact = TrackMatcher.Score(["晴天"], ["周杰伦"], 269.5, track);
        var live = TrackMatcher.Score(["晴天 (Live)"], ["周杰伦"], 320, track);
        Assert.True(exact > live);
        Assert.True(exact >= 3);
    }

    [Theory]
    [InlineData("Love Mi Ladies (French Version)", "lang:fr")]
    [InlineData("Despacito (Spanish Version)", "lang:es")]
    [InlineData("歌 (西班牙语版)", "lang:es")]
    [InlineData("歌 (法语版)", "lang:fr")]
    [InlineData("歌 (德语版)", "lang:de")]
    [InlineData("歌 (意大利语版)", "lang:it")]
    [InlineData("歌 (葡语版)", "lang:pt")]
    // As QQ Music and Latin releases mark them.
    [InlineData("STAY (日语)", "lang:ja")]
    [InlineData("歌 (国语)", "lang:zh")]
    // As Hong Kong releases mark them.
    [InlineData("天空没有极限 (粤)", "lang:yue")]
    [InlineData("歌（粵）", "lang:yue")]
    [InlineData("STAY (JP Ver.)", "lang:ja")]
    [InlineData("Song - KR ver", "lang:ko")]
    [InlineData("Song (Eng Version)", "lang:en")]
    [InlineData("Bailando (Versión en Inglés)", "lang:en")]
    [InlineData("Despacito (Versão em Português)", "lang:pt")]
    [InlineData("Song (Versión Española)", "lang:es")]
    [InlineData("Song (Versión Castellana)", "lang:es")]
    [InlineData("Song (Versão em Espanhol)", "lang:es")]
    [InlineData("Song (Versión Francesa)", "lang:fr")]
    [InlineData("Song (Versão em Alemão)", "lang:de")]
    [InlineData("Song (Versión Japonesa)", "lang:ja")]
    [InlineData("Song (Versión Coreana)", "lang:ko")]
    [InlineData("Song (Versión Italiana)", "lang:it")]
    [InlineData("Chandelier (Violin Cover)", "novocals")]
    [InlineData("Perfect - Ed Sheeran (Fingerstyle Guitar Cover)", "novocals")]
    [InlineData("晴天 指彈吉他", "novocals")]
    [InlineData("Song (钢琴演奏)", "novocals")]
    [InlineData("The Greatest (KDA Clean Mix)", "variant")]
    public void VersionMarks(string title, string kind) => Assert.Contains(kind, TrackMatcher.Versions(title));

    [Theory]
    [InlineData("日语")]
    [InlineData("Shakr Version")]
    [InlineData("Español")]
    [InlineData("粤")]
    [InlineData("帝女花 (粤剧)")]
    public void WordsThatAreNotALanguageMark(string title) => Assert.DoesNotContain(TrackMatcher.Versions(title), v => v.StartsWith("lang:"));

    [Fact]
    public void AGuitarCoverIsStillSung() => Assert.DoesNotContain("novocals", TrackMatcher.Versions("Song (Guitar Cover)"));

    [Fact]
    public void TourRecordingIsAnotherTake()
    {
        // A player playing the tour recording still finds it, as before.
        var live = T("Hello (Live at Budokan Tour 2024)", "Singer", 250);
        Assert.Equal(8.5, TrackMatcher.Score(["Hello (Live at Budokan Tour 2024)"], ["Singer"], 250, live));
        // A video of the studio song: a tour recording a little closer in length is not confirmed by the title, the studio one is.
        var video = T("Hello", "Singer", 233) with { ArtistFromTitle = true };
        Assert.Contains("variant", TrackMatcher.Versions("怪獣の花唄 (DOME TOUR 2026 ”SILENCE”)"));
        Assert.True(VideoTitle.Score(["Hello"], ["Singer"], 225, video) > VideoTitle.Score(["Hello (DOME TOUR 2026)"], ["Singer"], 235, video));
        Assert.Empty(TrackMatcher.Versions("Tourist"));
    }

    [Theory]
    // A note no list knows still names a recording, whichever side has it.
    [InlineData("D.A.N.C.E (Radio Edit)", "D.A.N.C.E.")]
    [InlineData("Takedown (Acapella)", "Takedown")]
    [InlineData("Love Story (Taylor’s Version)", "Love Story")]
    [InlineData("Lil Bebe", "Lil Bebe (Remix)")]
    [InlineData("NOT CUTE ANYMORE (Holiday Night ver.)", "NOT CUTE ANYMORE (Holiday Party ver.)")]
    [InlineData("Anytime Anywhere", "Anytime Anywhere - A.Gt Session")]
    [InlineData("Anytime Anywhere TVサイズ 1stクール", "Anytime Anywhere")]
    // Where the titles aren't Latin, one with a word for a version.
    [InlineData("我的秘密 (G.E.M.重生版)", "我的秘密")]
    [InlineData("萤火虫 (\"再见萤火虫\" 广东版)", "萤火虫")]
    [InlineData("想见就能相见 (Live版)", "想见就能相见")]
    [InlineData("越洋电话", "越洋电话 (Live)")]
    [InlineData("慌啥子嘛", "慌啥子嘛 (赵本山DJ阿卓版/网剧《走马上任》推广曲)")]
    public void AnotherRecordingIsNotTheSong(string playing, string offered)
    {
        var track = T(playing, "Singer", 200);
        Assert.True(TrackMatcher.Score([offered], ["Singer"], 200, track) < 3);
        Assert.Equal(8.5, TrackMatcher.Score([playing], ["Singer"], 200, track));
    }

    [Theory]
    // The same recording said another way.
    [InlineData("我的秘密 (G.E.M.重生版)", "我的秘密 (重生版)")]
    [InlineData("Framework (Acoustic)", "Framework - Acoustic Version")]
    [InlineData("Attention (250 Remix) [Instrumental]", "Attention – 250 Remix (Instrumental)")]
    [InlineData("I'll Be There (feat. Trey Lorenz) [Live at Proctor's Theater, NY - 1993]", "I'll Be There (Live)")]
    [InlineData("絆ノ奇跡 (TV Size)", "絆ノ奇跡 (TV ver.)")]
    [InlineData("想见就能相见 (Live版)", "想见就能相见 (Live)")]
    // A guest, a tie-in and a release's label name no recording, whatever the names hold.
    [InlineData("White Christmas (Duet With Shania Twain)", "White Christmas (with Shania Twain)")]
    [InlineData("Lean On (feat. MØ & DJ Snake)", "Lean On")]
    [InlineData("The Other Side (From \"Trolls World Tour\")", "The Other Side")]
    [InlineData("The Spirit of Christmas (Music from the Netflix Film \"The Christmas Chronicles 2\")", "The Spirit of Christmas")]
    [InlineData("Bohemian Rhapsody (2011 Remaster)", "Bohemian Rhapsody")]
    [InlineData("The Last Thing On My Mind (Digitally Remastered)", "The Last Thing On My Mind")]
    [InlineData("Purple Rain - 2015 Paisley Park Remaster", "Purple Rain")]
    [InlineData("Come Together (2019 Mix)", "Come Together")]
    [InlineData("Animals - Original Mix", "Animals")]
    // Part of the song's name, wherever each puts it: a bracket that opens it, a line of it, its name in another script.
    [InlineData("(I Can't Get No) Satisfaction", "Satisfaction")]
    [InlineData("(Now and Then, There's) A Fool Such As I", "A Fool Such As I (Now And Then There's)")]
    [InlineData("What Doesn't Kill You (Stronger)", "Stronger (What Doesn't Kill You)")]
    [InlineData("Cum on Feel the Noize ((Alive! At Reading) [Live])", "Cum on Feel the Noize (Alive! At Reading / Live)")]
    [InlineData("(Where Do I Begin) Love Story", "Where Do I Begin (Love Theme from \"Love Story\")")]
    [InlineData("下一秒(我们就要死掉)", "下一秒")]
    [InlineData("降温", "降温 (该说是我想你 还是天冷了)")]
    [InlineData("봄날", "봄날 (Spring Day)")]
    [InlineData("청춘이 버겁다 (베일드뮤지션) [Instrumental]", "청춘이 버겁다 (Prod. 정동환) (베일드뮤지션 X 이무진 with 화곡동) (Inst.)")]
    public void TheSameRecordingIsFoundUnderAnotherSpelling(string playing, string offered) =>
        Assert.Equal(8.5, TrackMatcher.Score([offered], ["Singer"], 200, T(playing, "Singer", 200)));

    /// A result's translated name words its notes its own way: read against the playing title, only its takes count.
    [Fact]
    public void ATranslatedNameIsNotAnotherRecording()
    {
        string[] version = ["我好想你 (苏打绿版)", "I Miss You So (sodagreen Version)"], live = ["后来 (Live)", "Later (Live)"];
        Assert.Equal(8.5, TrackMatcher.Score(version, ["Singer"], 200, T("我好想你 (苏打绿版)", "Singer", 200)));
        Assert.Equal(8.5, TrackMatcher.Score(version, ["Singer"], 200, T("I Miss You So (sodagreen Version)", "Singer", 200)));
        Assert.True(TrackMatcher.Score(version, ["Singer"], 200, T("我好想你", "Singer", 200)) < 3);
        Assert.Equal(8.5, TrackMatcher.Score(live, ["Singer"], 200, T("后来 (Live)", "Singer", 200)));
        Assert.True(TrackMatcher.Score(live, ["Singer"], 200, T("后来", "Singer", 200)) < 3);
    }

    /// Regression: Apple Music's English title + romanised artist picked an unrelated song.
    [Fact]
    public void MatcherUsesAliasesAndBracketedTitles()
    {
        var track = T("You Complete Me (Theme Song from \"Back to the Good Times\")", "Crowd Lu", 228.614);
        var right = TrackMatcher.Score(["几分之几 (You Complete Me)", "电影《花甲大人转男孩》主题曲"], ["卢广仲", "Crowd Lu"], 228.6, track);
        var wrong = TrackMatcher.Score(["You Complete Me"], ["Keyshia Cole"], 230.9, track);
        Assert.True(right > wrong);
    }

    /// Regression: searching by the artist alone accepted another of their songs.
    [Fact]
    public void ArtistAloneNeedsTheSameLength()
    {
        var track = T("晴天", "Jay Chou", 269) with { ArtistAliases = ["周杰伦", "周董"] };
        Assert.True(TrackMatcher.Score(["骑士精神"], ["蔡依林", "周杰伦"], 257.6, track) < 3);
        // An English title for a song listed only in Chinese, same artist and length: still found.
        var english = T("Your Name Engraved Herein", "Crowd Lu", 268) with { ArtistAliases = ["卢广仲"] };
        Assert.True(TrackMatcher.Score(["刻在我心底的名字"], ["卢广仲"], 268.4, english) >= 3);
    }

    /// Regression: NetEase lists RADWIMPS' English version under 夢灯籠 too, with the same length.
    [Fact]
    public void AnotherLanguagesVersionLoses()
    {
        var track = T("夢灯籠", "RADWIMPS", 129.4);
        var english = TrackMatcher.Score(["Dream lantern (English ver.)", "夢灯籠"], ["RADWIMPS"], 129.3, track);
        var original = TrackMatcher.Score(["夢灯籠"], ["RADWIMPS"], 128.1, track);
        Assert.True(original > english);
        Assert.True(original >= 7);
        // Playing the English version: it wins.
        var playingEnglish = T("Dream lantern (English ver.)", "RADWIMPS", 129.3);
        Assert.True(TrackMatcher.Score(["Dream lantern (English ver.)"], ["RADWIMPS"], 129.3, playingEnglish)
                    > TrackMatcher.Score(["夢灯籠", "Dream lantern"], ["RADWIMPS"], 128.1, playingEnglish));
    }

    [Fact]
    public void ABracketedYueIsTheCantoneseVersion()
    {
        // Regression: playing "天空没有极限 (粤)" took the Mandarin song, which NetEase lists first: the two tied.
        var cantonese = T("天空没有极限 (粤)", "G.E.M.邓紫棋", 279);
        double same = TrackMatcher.Score(["天空没有极限 (粤)"], ["G.E.M.邓紫棋"], 279, cantonese, "I AM GLORIA");
        Assert.True(same > TrackMatcher.Score(["天空没有极限"], ["G.E.M.邓紫棋"], 279, cantonese, "启示录"));
        Assert.True(same >= 7);
        // Playing the Mandarin one: the Cantonese copy loses.
        var mandarin = T("天空没有极限", "G.E.M.邓紫棋", 279);
        Assert.True(TrackMatcher.Score(["天空没有极限"], ["G.E.M.邓紫棋"], 279, mandarin, "启示录")
                    > TrackMatcher.Score(["天空没有极限 (粤)"], ["G.E.M.邓紫棋"], 279, mandarin, "I AM GLORIA"));
    }

    [Fact]
    public void LatinTitlesForKanaOnes()
    {
        Assert.True(TrackMatcher.SoundsAlike("BETELGEUSE", "ベテルギウス"));
        Assert.True(TrackMatcher.SoundsAlike("さよーならまたいつか！", "Sayonara, Mata Itsuka!"));
        Assert.True(TrackMatcher.SoundsAlike("Lemon", "レモン"));
        Assert.True(TrackMatcher.SoundsAlike("Pretender", "プリテンダー"));
        Assert.False(TrackMatcher.SoundsAlike("Lemon", "メロン"));
        Assert.False(TrackMatcher.SoundsAlike("BETELGEUSE", "なないろメモリー"));
        Assert.False(TrackMatcher.SoundsAlike("晴天", "ベテルギウス"));
        // Regression: YouTube Music's "BETELGEUSE" by "Yuuri" took another singer's song of the same length.
        var track = T("BETELGEUSE", "Yuuri", 230.5) with { ArtistAliases = ["優里", "優莉", "优莉"] };
        Assert.True(TrackMatcher.Score(["ベテルギウス"], ["優里"], 230, track) > TrackMatcher.Score(["なないろメモリー"], ["優莉"], 230.4, track));
    }

    /// Regression: YouTube Music calls the Japanese 夢灯籠 "Dream lantern", the English version's title.
    [Fact]
    public void LearnedTitlesFindTheOriginal()
    {
        var track = T("Dream lantern", "RADWIMPS", 132) with { TitleAliases = ["梦灯笼"] };
        var english = TrackMatcher.Score(["Dream lantern (English ver.)", "梦灯笼"], ["RADWIMPS"], 129.4, track, "君の名は。 English edition");
        var original = TrackMatcher.Score(["夢灯籠", "梦灯笼"], ["RADWIMPS"], 128.6, track, "君の名は。");
        Assert.True(original > english);
        Assert.True(english < 3);
        Assert.Contains("lang:en", TrackMatcher.Versions("君の名は。 English edition"));
    }

    [Fact]
    public void VersionMarkers()
    {
        Assert.Equal(["lang:en"], TrackMatcher.Versions("Dream lantern (English ver.)"));
        Assert.Equal(["lang:yue"], TrackMatcher.Versions("富士山下 (粵語版)"));
        Assert.Equal(["novocals"], TrackMatcher.Versions("晴天 (伴奏)"));
        Assert.Equal(["variant"], TrackMatcher.Versions("晴天 (Live)"));
        Assert.Empty(TrackMatcher.Versions("Live Forever"));
        Assert.Empty(TrackMatcher.Versions("English Man in New York"));
        Assert.Empty(TrackMatcher.Versions("スパークル (movie ver.)"));
        // An instrumental loses to the song even at the same length.
        var track = T("晴天", "周杰伦", 269);
        Assert.True(TrackMatcher.Score(["晴天"], ["周杰伦"], 269, track) - TrackMatcher.Score(["晴天 (伴奏)"], ["周杰伦"], 269, track) >= 4);
    }

    [Fact]
    public void NormaliseFoldsTraditionalCaseAndSuffixes()
    {
        Assert.Equal(TrackMatcher.Normalize("周杰伦"), TrackMatcher.Normalize("周杰倫"));
        Assert.Equal("晴天", TrackMatcher.Normalize("晴天 (Live)"));
        Assert.Equal("yesterday", TrackMatcher.Normalize("Yesterday - 2009 Remaster"));
    }

    /// The same FNV-1a key as the macOS app, so cache files and per-song choices line up.
    [Fact]
    public void CacheKeyMatchesTheMacApp()
    {
        Assert.Equal("e8991c441bd7db86", LyricsProvider.CacheKey(T("晴天", "周杰伦", 269.9)));
    }

    [Fact]
    public void OverridesRoundTripAndForgetEmptyOnes()
    {
        using var dir = new TempDirectory();
        var file = Path.Combine(dir.Path, "overrides.json");
        var track = T("晴天", "周杰伦", 269);
        var overrides = new TrackOverrides(file);
        overrides[track] = new TrackOverride { Lyrics = new LyricsRef(LyricsSource.Qq, "0039MnYb0qxYhV", 97773), Offset = 0.5 };
        var reloaded = new TrackOverrides(file);
        Assert.Equal(new LyricsRef(LyricsSource.Qq, "0039MnYb0qxYhV", 97773), reloaded[track].Lyrics);
        Assert.Equal(0.5, reloaded[track].Offset);
        reloaded[track] = new TrackOverride();
        Assert.DoesNotContain("0039MnYb0qxYhV", File.ReadAllText(file));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void MovingOverridesFillsEachMissingFieldAndRemovesOldKey(bool hasPin, bool hasOffset)
    {
        using var dir = new TempDirectory();
        var file = Path.Combine(dir.Path, "overrides.json");
        var stale = T("Hello", "Singer", 0);
        var to = stale with { Duration = 120 };
        var overrides = new TrackOverrides(file);
        overrides[stale] = new TrackOverride { NeteaseId = 123, Offset = 1.5 };
        overrides[to] = new TrackOverride { Lyrics = hasPin ? LyricsRef.Netease(456) : null, Offset = hasOffset ? 0.25 : null };
        overrides.Move(stale, to);
        var saved = new TrackOverrides(file);
        Assert.Equal(LyricsRef.Netease(hasPin ? 456 : 123), saved[to].Lyrics);
        Assert.Equal(hasOffset ? 0.25 : 1.5, saved[to].Offset);
        Assert.True(saved[stale].IsEmpty);
        Assert.DoesNotContain(LyricsProvider.CacheKey(stale), File.ReadAllText(file));
        saved.Move(stale, to); // missing source is harmless
        saved.Move(to, to with { Duration = 120.5 }); // same whole-second key
        Assert.Equal(saved[to].Lyrics, new TrackOverrides(file)[to].Lyrics);
    }

    /// 0.6.0 to 0.8.2 read overrides.json as a whole: one value they don't know would lose every song's choices.
    [Fact]
    public void AnAmllPinLeavesOlderVersionsTheirOtherChoices()
    {
        using var dir = new TempDirectory();
        var file = Path.Combine(dir.Path, "overrides.json");
        var amllSong = T("Hello", "Singer", 120);
        var qqSong = T("晴天", "周杰伦", 269);
        var offsetSong = T("Other", "Someone", 200);
        var overrides = new TrackOverrides(file);
        overrides[qqSong] = new TrackOverride { Lyrics = new LyricsRef(LyricsSource.Qq, "0039MnYb0qxYhV", 97773), Offset = 0.5 };
        overrides[amllSong] = new TrackOverride { Lyrics = new LyricsRef(LyricsSource.Amll, "1738316512675-42143735-bd929d58.ttml"), Offset = -0.25 };
        overrides[offsetSong] = new TrackOverride { Offset = 1 };

        var old = JsonSerializer.Deserialize<Dictionary<string, OldTrackOverride>>(File.ReadAllText(file))!;
        Assert.Equal(new OldLyricsRef(OldLyricsSource.Qq, "0039MnYb0qxYhV", 97773), old[LyricsProvider.CacheKey(qqSong)].Pinned);
        Assert.Equal(0.5, old[LyricsProvider.CacheKey(qqSong)].Offset);
        Assert.Null(old[LyricsProvider.CacheKey(amllSong)].Pinned);
        Assert.Equal(-0.25, old[LyricsProvider.CacheKey(amllSong)].Offset);
        Assert.Equal(1, old[LyricsProvider.CacheKey(offsetSong)].Offset);
        // And this version reads its own pin back.
        Assert.Equal(new LyricsRef(LyricsSource.Amll, "1738316512675-42143735-bd929d58.ttml"), new TrackOverrides(file)[amllSong].Lyrics);
        var choice = overrides[amllSong];
        choice.Lyrics = LyricsRef.Netease(7);
        overrides[amllSong] = choice;
        Assert.DoesNotContain("pinnedAmll", File.ReadAllText(file));
    }

    // The shapes 0.8.2 reads overrides.json with.
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<OldLyricsSource>))]
    enum OldLyricsSource
    {
        [System.Text.Json.Serialization.JsonStringEnumMemberName("netease")] Netease,
        [System.Text.Json.Serialization.JsonStringEnumMemberName("qq")] Qq,
        [System.Text.Json.Serialization.JsonStringEnumMemberName("lrclib")] Lrclib,
    }

    sealed record OldLyricsRef(
        [property: System.Text.Json.Serialization.JsonPropertyName("source")] OldLyricsSource Source,
        [property: System.Text.Json.Serialization.JsonPropertyName("id")] string Id,
        [property: System.Text.Json.Serialization.JsonPropertyName("qqID")] int? QqId = null);

    sealed class OldTrackOverride
    {
        [System.Text.Json.Serialization.JsonPropertyName("pinned")] public OldLyricsRef? Pinned { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("neteaseID")] public long? NeteaseId { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("offset")] public double? Offset { get; set; }
    }

    /// Cache files written by the macOS app read the same here.
    [Fact]
    public void ReadsMacCacheFormat()
    {
        const string json = """{"source":"QQ Music","lrc":"[00:01.00]晴天","ref":{"source":"qq","id":"abc","qqID":5}}""";
        var raw = JsonSerializer.Deserialize<RawLyrics>(json)!;
        Assert.Equal(new LyricsRef(LyricsSource.Qq, "abc", 5), raw.SongRef);
        Assert.Equal("晴天", raw.Parse()!.Lines[0].Text);
        var legacy = JsonSerializer.Deserialize<RawLyrics>("""{"source":"NetEase","lrc":"[00:01.00]x","neteaseID":186001}""")!;
        Assert.Equal(LyricsRef.Netease(186001), legacy.SongRef);
    }
}

public class LinePiecesTests
{
    /// Every character is 10 points wide.
    static double Measure(string s) => s.Length * 10;

    [Fact]
    public void ShortLineStaysWhole()
    {
        var line = new LyricLine { Start = 1, End = 3, Text = "用一生" };
        Assert.Equal(["用一生"], LinePieces.Split(line, 100, Measure).Select(p => p.Text));
    }

    [Fact]
    public void UntimedCjkLineSplitsEvenlyWithEstimatedStarts()
    {
        var line = new LyricLine { Id = 3, Start = 10, End = 22, Text = "用一生去等待一个人的出现在这里" };
        var pieces = LinePieces.Split(line, 100, Measure);
        Assert.Equal(2, pieces.Count);
        Assert.Equal(line.Text, string.Concat(pieces.Select(p => p.Text)));
        Assert.All(pieces, p => Assert.True(Measure(p.Text) <= 100));
        Assert.Equal(10, pieces[0].Start);
        Assert.InRange(pieces[1].Start, 10.0001, 21.9999);
        Assert.Equal(pieces[1].Start, pieces[0].End);
        Assert.All(pieces, p => { Assert.Null(p.Words); Assert.Equal(3, p.Id); });
        Assert.Equal(pieces[0].Text, LinePieces.Current(pieces, 9)?.Text);
        Assert.Equal(pieces[1].Text, LinePieces.Current(pieces, 21)?.Text);
    }

    [Fact]
    public void TimedLineBreaksBetweenWordsAndKeepsTiming()
    {
        string[] texts = ["I ", "will ", "always ", "love ", "you, ", "wherever ", "you ", "go"];
        var words = texts.Select((t, i) => new LyricWord(i, 1, t)).ToList();
        var line = new LyricLine { Start = 0, End = 8, Text = string.Concat(texts), Words = words };
        var pieces = LinePieces.Split(line, 250, Measure);
        Assert.Equal(2, pieces.Count);
        Assert.Equal("I will always love", pieces[0].Text);
        Assert.Equal("you, wherever you go", pieces[1].Text);
        Assert.Equal(4, pieces[1].Start);
        Assert.Equal("you, ", pieces[1].Words![0].Text);
    }

    static string[] Rows(string text, double width) =>
        [.. LinePieces.Split(new LyricLine { Start = 0, End = 10, Text = text }, width, Measure).Select(p => p.Text)];

    [Fact]
    public void JapaneseBreaksAfterTheClosingQuoteNotInsideIt() =>
        Assert.Equal(["ただ「見て、綺麗」", "だと手を引い た"], Rows("ただ「見て、綺麗」だと手を引い た", 120));

    [Fact]
    public void NoRowIsALoneCharacter()
    {
        // Ten characters fit a row, so eleven are two rows of five and six, not ten and one.
        var rows = Rows("あいうえおかきくけこさ", 100);
        Assert.Equal(2, rows.Length);
        Assert.All(rows, r => Assert.InRange(r.Length, 5, 6));
    }

    [Fact]
    public void RowsNeverStartWithACommaOrStop() =>
        Assert.Equal(["あいうえお、", "かきくけこ。", "さしすせそ"], Rows("あいうえお、かきくけこ。さしすせそ", 60));

    [Fact]
    public void ChineseBreaksAfterTheQuotedWords() =>
        Assert.Equal(["不过是“瞧啊，真美”", "如此便牵系起彼此的手"], Rows("不过是“瞧啊，真美”如此便牵系起彼此的手", 120));

    [Fact]
    public void AWordTooWideForARowIsSplitEvenly() =>
        Assert.Equal(["abcd", "efgh", "ijkl"], Rows("abcdefghijkl", 50));

    [Fact]
    public void ATimedWordSplitBetweenRowsSharesItsTime()
    {
        var line = new LyricLine { Start = 0, End = 9, Text = "aaaa bbbb", Words = [new LyricWord(0, 9, "aaaa bbbb")] };
        var pieces = LinePieces.Split(line, 50, Measure);
        Assert.Equal(["aaaa", "bbbb"], pieces.Select(p => p.Text));
        Assert.Equal(5, pieces[1].Start, 3);
        Assert.Equal(new LyricWord(5, 4, "bbbb"), pieces[1].Words![0]);
        Assert.Equal(5, pieces[0].End, 3);
    }

    [Fact]
    public void LatinWordsStayTogetherWithoutTiming()
    {
        var words = LinePieces.EstimatedWords(new LyricLine { Start = 0, End = 6, Text = "hello there my old friend" });
        Assert.Equal(["hello ", "there ", "my ", "old ", "friend"], words.Select(w => w.Text));
        Assert.Equal(0, words[0].Start);
    }
}

public class VideoLengthTests
{
    [Fact]
    public void ACoverCreditsItsSingerFirst()
    {
        var video = new Track { Title = "FAKE LOVE", Artist = "BTS", Duration = 319, ArtistFromTitle = true, RawTitle = "BTS (방탄소년단) 'FAKE LOVE' Official MV" };
        Assert.True(VideoTitle.Score(["FAKE LOVE"], ["Ysabelle Cuevas", "BTS"], 249, video) < LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score(["FAKE LOVE"], ["Ysabelle Cuevas, BTS"], 249, video) < LyricsSearch.ConfidentScore);
        // NetEase lists every name of every artist: only the first artist's count.
        Assert.True(VideoTitle.Score(["FAKE LOVE"], ["Ysabelle Cuevas", "BTS", "防弹少年团"], 249, video, lead: ["Ysabelle Cuevas"]) < LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score(["FAKE LOVE"], ["防弹少年团", "BTS"], 242, video, lead: ["防弹少年团", "BTS"]) >= 7);
        Assert.True(VideoTitle.Score(["FAKE LOVE"], ["BTS"], 242, video) >= 7);
        // One credit string for both, as LRCLIB gives it.
        var solo = new Track { Title = "絆ノ奇跡", Artist = "MAN WITH A MISSION", Duration = 287, ArtistFromTitle = true, RawTitle = "MAN WITH A MISSION - 絆ノ奇跡" };
        Assert.True(VideoTitle.Score(["絆ノ奇跡"], ["MAN WITH A MISSION, milet"], 223, solo) >= 7);
        // A name that holds a separator of its own, before a guest.
        var guest = new Track { Title = "Old Town Road", Artist = "Lil Nas X", ArtistAliases = ["Billy Ray Cyrus"], Duration = 157, ArtistFromTitle = true, RawTitle = "Lil Nas X - Old Town Road (Official Video) ft. Billy Ray Cyrus" };
        Assert.True(VideoTitle.Score(["Old Town Road"], ["Lil Nas X feat. Billy Ray Cyrus"], 157, guest) >= 7);
        Assert.True(VideoTitle.Score(["Old Town Road"], ["Billy Ray Cyrus featuring Lil Nas X"], 157, guest) >= 7);
        var band = new Track { Title = "Thunderstruck", Artist = "AC/DC", Duration = 292, ArtistFromTitle = true, RawTitle = "AC/DC - Thunderstruck (Official Video)" };
        Assert.True(VideoTitle.Score(["Thunderstruck"], ["AC/DC, Guest"], 292, band) >= 7);
        // A duet names either singer first.
        var duet = new Track { Title = "絆ノ奇跡", Artist = "MAN WITH A MISSION", ArtistAliases = ["milet"], Duration = 287, ArtistFromTitle = true, RawTitle = "MAN WITH A MISSION×milet - 絆ノ奇跡 / THE FIRST TAKE" };
        Assert.True(VideoTitle.Score(["絆ノ奇跡"], ["milet", "MAN WITH A MISSION"], 223, duet) >= 7);
    }

    [Theory]
    [InlineData(22, 0)]
    [InlineData(22, 208)]
    // No length from the browser: by the channel alone there is nothing to go by.
    [InlineData(0, 208)]
    public void AVideoIsNotTheSongByNamesAloneWhenTheLengthCantBeIt(double video, double result)
    {
        var teaser = new Track { Title = "What is Love?", Artist = "TWICE", Duration = video, RawTitle = "TWICE \"What is Love?\" M/V TEASER" };
        Assert.True(VideoTitle.Score(["What is Love?"], ["TWICE"], result, teaser) < LyricsSearch.ConfidentScore);
        // A music player's song is scored as before.
        Assert.Equal(6, TrackMatcher.Score(["What is Love?"], ["TWICE"], 0, teaser with { RawTitle = null }));
    }
}
