using System.Globalization;

namespace Lyricod.Core.Tests;

public class DiagnosticsTests
{
    static readonly Track Song = new() { Title = "Song", Artist = "Artist" };

    [Fact]
    public void SaysWhatKindOfAppIsPlaying()
    {
        string Player(bool music, bool browser, bool lookup = true) => Diagnostics.Text("dev", "Windows", "x64", "App", "app.exe", true, null, null, false, false, 0, 0,
            musicPlayer: music, browser: browser, automaticLookupAllowed: lookup).Split("\n\n")[1];
        Assert.Equal("Player: App (app.exe), music player, playing", Player(true, false));
        Assert.Equal("Player: App (app.exe), browser, playing", Player(false, true));
        Assert.Equal("Player: App (app.exe), other app, playing", Player(false, false));
        // Looking lyrics up for other apps is a setting: off, nothing is searched for them.
        Assert.Equal("Player: App (app.exe), browser, playing, lyric lookup off", Player(false, true, lookup: false));
        // Nothing playing: nothing about a player.
        Assert.Equal("Lyricod dev on Windows, x64\n\nTiming: all songs +0.00 s", Diagnostics.Text("dev", "Windows", "x64", null, null, false, null, null, false, false, 0, 0,
            musicPlayer: false, browser: false, automaticLookupAllowed: false));
    }

    [Fact]
    public void SaysWhyThereAreNoLyrics()
    {
        string None(bool pinned = false, bool searching = false, bool music = false, bool lookup = true, double? best = null, bool noVocals = false, LyricsRef? picked = null) =>
            Diagnostics.Text("dev", "Windows", "x64", "App", "app.exe", true, Song, null, searching, pinned, 0, 0,
                musicPlayer: music, automaticLookupAllowed: lookup, bestMatchScore: best, noVocals: noVocals, picked: picked).Split("\n").First(l => l.StartsWith("Lyrics:"));
        Assert.Equal("Lyrics: searching", None(searching: true));
        Assert.Equal("Lyrics: none (nothing found)", None());
        Assert.Equal("Lyrics: none (no result good enough: best 4.5, needs 5.5 and a matching title)", None(best: 4.5));
        // A result that scored enough and still wasn't used (its title didn't match, or it had no lyrics): not a matter of the score.
        Assert.Equal("Lyrics: none (no result could be used: best match 9)", None(best: 9));
        // A music player's results pass each source's own bar, not this one.
        Assert.Equal("Lyrics: none (no result could be used: best match 3)", None(music: true, best: 3));
        Assert.Equal("Lyrics: none (lookup is off for this app)", None(lookup: false, best: 8));
        Assert.Equal("Lyrics: none (the video says it has no vocals, so none were looked up)", None(noVocals: true, lookup: false));
        Assert.Equal("Lyrics: none (the one picked by hand didn't load: netease:7)", None(pinned: true, noVocals: true, picked: LyricsRef.Netease(7)));
        Assert.Equal("Lyrics: none (the one picked by hand didn't load)", None(pinned: true));
    }

    [Fact]
    public void GivesTheShownLyricsOwnScoreInvariantly()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var lyrics = new Lyrics([new LyricLine { Text = "a" }], "NetEase") { Ref = LyricsRef.Netease(7), MatchScore = 7.25, Saved = true };
            // The lookup's best is another result's: it isn't what's showing.
            string text = Diagnostics.Text("dev", "Windows", "x64", null, null, false, Song, lyrics, false, false, 0, 0, bestMatchScore: 9);
            Assert.Contains("Lyrics: NetEase, line by line, 1 line (netease:7), match 7.25, saved copy\n", text);
            Assert.DoesNotContain("9", text);
            Assert.Contains("(no result good enough: best 4.5,", Diagnostics.Text("dev", "Windows", "x64", null, null, false, Song, null, false, false, 0, 0, musicPlayer: false, bestMatchScore: 4.5));
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Theory]
    [InlineData(20, "Last error (just now): x")]
    [InlineData(60 * 59, "Last error (59 min ago): x")]
    [InlineData(3600 * 2 + 5, "Last error (2 h ago): x")]
    [InlineData(3600 * 47, "Last error (47 h ago): x")]
    [InlineData(86400 * 3, "Last error (3 d ago): x")]
    public void SaysHowOldTheLastErrorIs(int seconds, string line) =>
        Assert.EndsWith(line, Diagnostics.Text("dev", "Windows", "x64", null, null, false, null, null, false, false, 0, 0, "x", lastErrorAge: TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void SongAndLyricsDetailsStayEnglish()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var track = new Track { Title = "晴天", Artist = "周杰伦", Duration = 269, QqSongMid = "0039MnYb0qxYhV" };
            var lyrics = new Lyrics([new LyricLine { Text = "晴天", Words = [new LyricWord(0, 1, "晴天")] }], "QQ音乐")
            { Ref = new LyricsRef(LyricsSource.Qq, track.QqSongMid) };
            string text = Diagnostics.Text("0.4.5 (312)", "Windows 10.0.26100", "arm64", "QQ Music", "QQMusic.exe",
                true, track, lyrics, false, false, 0.3, -0.2);
            Assert.Equal("""
                Lyricod 0.4.5 (312) on Windows 10.0.26100, arm64

                Player: QQ Music (QQMusic.exe), playing

                Song: 晴天 — 周杰伦 (4:29, QQ 0039MnYb0qxYhV)

                Lyrics: QQ Music, word by word, 1 line (qq:0039MnYb0qxYhV)
                Picked by hand: no
                Timing: this song +0.30 s, all songs −0.20 s
                """.Replace("\r\n", "\n"), text);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void GroupsLyricodThePlayerTheSongAndItsLyrics()
    {
        var track = new Track { Title = "啄木鳥", Artist = "ヨルシカ", Duration = 216 };
        var lyrics = new Lyrics([new LyricLine { Text = "a", Words = [new LyricWord(0, 1, "a")] }], "QQ音乐")
        { Ref = new LyricsRef(LyricsSource.Qq, "000E1FVU0aq6GB"), MatchScore = 8.5 };
        string text = Diagnostics.Text("0.5.7", "Windows 10.0.26300.0", "x64", "NetEase Cloud Music", "cloudmusic.exe", true,
            track, lyrics, false, false, 0, 0, "Player unavailable", playerTimeline: true, cover: (800, 800),
            font: "MiSans (downloaded, hash ok)", installKind: InstallKind.Portable, musicPlayer: true,
            bestMatchScore: 8.5, automaticLookupAllowed: true, coverBytes: 38_912, coverWhole: true, glass: "global exclusion fallback",
            browser: false, lastErrorAge: TimeSpan.FromHours(2.5));
        Assert.Equal("""
            Lyricod 0.5.7 on Windows 10.0.26300.0, x64
            Install: portable
            Font: MiSans (downloaded, hash ok)
            Glass capture: global exclusion fallback

            Player: NetEase Cloud Music (cloudmusic.exe), music player, playing, position from the player

            Song: 啄木鳥 — ヨルシカ (3:36)
            Cover: 800×800 px, 38 KB, whole

            Lyrics: QQ Music, word by word, 1 line (qq:000E1FVU0aq6GB), match 8.5
            Picked by hand: no
            Timing: this song +0.00 s, all songs +0.00 s

            Last error (2 h ago): Player unavailable
            """.Replace("\r\n", "\n"), text);
    }

    [Fact]
    public void CountsTranslationsAndWherePronunciationsCameFrom()
    {
        var lyrics = new Lyrics([
            new LyricLine { Text = "a", Translation = "甲", Pronunciation = new("a", LyricLanguage.Japanese) },
            new LyricLine { Text = "b", Translation = "乙", Pronunciation = new("b", LyricLanguage.Japanese, PronunciationOrigin.SourceByWord) },
            new LyricLine { Text = "c", Pronunciation = new("c", LyricLanguage.Japanese, PronunciationOrigin.SourceByWord) },
            new LyricLine { Text = "d", Pronunciation = new("d", LyricLanguage.Japanese, PronunciationOrigin.Lyricod) },
            new LyricLine { Text = "e" },
        ], "QQ Music");
        string text = Diagnostics.Text("dev", "Windows", "x64", null, null, false, new Track { Title = "t", Artist = "a" }, lyrics, false, false, 0, 0);
        Assert.Contains("\nTranslation: 2 of 5 lines\nPronunciation: 4 of 5 lines (source's as given 1, source's by word 2, Lyricod's 1)\n", text);
        // The player's platform's translation over another platform's words says where it's from.
        lyrics.Ref = new LyricsRef(LyricsSource.Qq, "mid");
        lyrics.TranslationRef = LyricsRef.Netease(7);
        text = Diagnostics.Text("dev", "Windows", "x64", null, null, false, new Track { Title = "t", Artist = "a" }, lyrics, false, false, 0, 0);
        Assert.Contains("\nTranslation: 2 of 5 lines, from NetEase (netease:7)\n", text);
    }

    [Fact]
    public void OmitsUnavailableDetails()
    {
        string text = Diagnostics.Text("dev", "Windows", "x64", null, null, false, null, null, false, false, 0, 0);
        Assert.Equal("Lyricod dev on Windows, x64\n\nTiming: all songs +0.00 s", text);
    }

    [Fact]
    public void PlainLyricsAndErrors()
    {
        string text = Diagnostics.Text("dev", "Windows", "x64", "Player", "player.exe", false,
            new Track { Title = "Song", Artist = "Artist" }, new Lyrics([], "LRCLIB", false), false, true, -1.25, 0.5, "Player unavailable");
        Assert.Contains("Song: Song — Artist\n", text);
        Assert.Contains("Lyrics: LRCLIB, unsynced, 0 lines\nPicked by hand: yes\n", text);
        Assert.EndsWith("Last error: Player unavailable", text);
    }

    [Fact]
    public void NamesTheAmllFile()
    {
        var lyrics = new Lyrics([new LyricLine { Text = "a", Words = [new(0, 1, "a")] }], "AMLL TTML DB") { Ref = new LyricsRef(LyricsSource.Amll, "1-2-abc.ttml") };
        string text = Diagnostics.Text("dev", "Windows", "x64", null, null, false, new Track { Title = "t", Artist = "a" }, lyrics, false, false, 0, 0);
        Assert.Contains("Lyrics: AMLL TTML DB, word by word, 1 line (amll:1-2-abc.ttml)\n", text);
    }

    [Fact]
    public void SaysWhetherThePlayerGivesItsPosition()
    {
        string with = Diagnostics.Text("dev", "Windows", "x64", "NetEase", "cloudmusic.exe", true, null, null, false, false, 0, 0, playerTimeline: true);
        string without = Diagnostics.Text("dev", "Windows", "x64", "NetEase", "cloudmusic.exe", true, null, null, false, false, 0, 0, playerTimeline: false);
        Assert.Contains("Player: NetEase (cloudmusic.exe), playing, position from the player\n", with);
        Assert.Contains("Player: NetEase (cloudmusic.exe), playing, no position from the player\n", without);
    }

    [Fact]
    public void GivesTheCoverSize()
    {
        string text = Diagnostics.Text("dev", "Windows", "x64", "NetEase", "cloudmusic.exe", true,
            new Track { Title = "Song", Artist = "Artist" }, null, false, false, 0, 0, cover: (1200, 1200));
        Assert.Contains("Song: Song — Artist\nCover: 1200×1200 px\n", text);
    }

    [Fact]
    public void SaysHowBigTheCoverIsAndWhetherItCameWhole()
    {
        string Cover(long bytes, bool whole) => Diagnostics.Text("dev", "Windows", "x64", "NetEase", "cloudmusic.exe", true,
            new Track { Title = "Song", Artist = "Artist" }, null, false, false, 0, 0, cover: (3000, 3000), coverBytes: bytes, coverWhole: whole);
        Assert.Contains("Cover: 3000×3000 px, 2.5 MB, whole\n", Cover(2_621_440, true));
        Assert.Contains("Cover: 3000×3000 px, 60 KB, cut short\n", Cover(61_440, false));
        Assert.Contains("Cover: 3000×3000 px, 1 KB, whole\n", Cover(10, true));
    }

    [Fact]
    public void LeavesTheUserNameOutOfPaths()
    {
        string text = Diagnostics.Text("dev", "Windows", "x64", "Player", @"C:\Users\Ann\Apps\player.exe", true, null, null, false, false, 0, 0,
            @"lyrics: Could not find file 'c:\users\ann\AppData\Local\Lyricod\lyrics\x.json'.", @"C:\Users\Ann\");
        Assert.DoesNotContain("Ann", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"(%USERPROFILE%\Apps\player.exe)", text);
        Assert.Contains(@"'%USERPROFILE%\AppData\Local\Lyricod\lyrics\x.json'", text);
    }

    [Fact]
    public void SaysWhichExperimentalFeaturesAreOn()
    {
        string Text(params string[] on) => Diagnostics.Text("dev", "Windows", "x64", null, null, false, null, null, false, false, 0, 0, experimental: on);
        Assert.Contains("Experimental: romaji by word, smooth sweep\n", Text("romaji by word", "smooth sweep") + "\n");
        // None on: nothing about them.
        Assert.DoesNotContain("Experimental", Text());
        Assert.DoesNotContain("Experimental", Diagnostics.Text("dev", "Windows", "x64", null, null, false, null, null, false, false, 0, 0));
    }
}
