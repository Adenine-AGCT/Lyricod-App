namespace Lyricod.Core.Tests;

// Song names are real; decorated video titles, competing results and durations below are
// synthetic fixtures unless explicitly noted. Keep this suite offline and deterministic.
public class miletTests
{
    static Track T(string title) => new() { TrackId = "milet-test", Title = title, Artist = "milet", Duration = 240 };

    [Theory]
    [InlineData("us", "US")]
    [InlineData("inside you", "Inside You")]
    [InlineData("hanare banare", "HANARE BANARE")]
    [InlineData("anytime anywhere", "Anytime Anywhere")]
    [InlineData("Happily", "HAPPILY")]
    [InlineData("Hurricane", "HURRICANE")]
    [InlineData("Masterpiece", "masterpiece")]
    [InlineData("My Voice, My Life", "My Voice My Life")]
    public void OriginalBeatsOtherArtistsAndRecordings(string title, string offered)
    {
        var track = T(title);
        var original = TrackMatcher.Score([offered], ["MILET"], 240, track);
        var sameName = TrackMatcher.Score([offered], ["Another Artist"], 240, track);
        var instrumental = TrackMatcher.Score([$"{offered} (Instrumental)"], ["milet"], 240, track);
        var live = TrackMatcher.Score([$"{offered} (Live)"], ["milet"], 240, track);
        Assert.True(original >= LyricsSearch.ConfidentScore);
        Assert.True(sameName < LyricsSearch.ConfidentScore);
        Assert.True(instrumental < LyricsSearch.ConfidentScore);
        Assert.True(original > live);
    }

    [Theory]
    // Deliberately synthetic substring decoys; actual same-artist collision tested below.
    [InlineData("us", "Trust")]
    [InlineData("inside you", "Inside")]
    [InlineData("anytime anywhere", "Anywhere")]
    public void ExactTitleBeatsSubstringCollision(string title, string similar)
    {
        var track = T(title);
        Assert.True(TrackMatcher.Score([title], ["milet"], 240, track)
            > TrackMatcher.Score([similar], ["milet"], 240, track));
        Assert.True(TrackMatcher.Score([similar], ["Another Artist"], 240, track)
            < LyricsSearch.ConfidentScore);
    }

    [Fact]
    public void LatinAndKanaTitleCanIdentifyTheSameSong()
    {
        var track = T("hanare banare");
        // Kana transcription, not a claim about a particular provider's metadata.
        Assert.True(TrackMatcher.SoundsAlike("hanare banare", "はなればなれ"));
        Assert.True(TrackMatcher.TitleMatches(["はなればなれ"], track));
        Assert.True(TrackMatcher.Score(["はなればなれ"], ["milet"], 240, track)
            > TrackMatcher.Score(["はなればなれ"], ["Another Artist"], 240, track));
    }

    [Theory]
    [InlineData("milet - us [Official Music Video]", "us")]
    [InlineData("milet「inside you」Music Video (ドラマ主題歌)", "inside you")]
    [InlineData("hanare banare / milet : MUSIC VIDEO", "hanare banare")]
    [InlineData("milet - anytime anywhere (Official Music Video) [4K]", "anytime anywhere")]
    [InlineData("milet『Happily』MV", "Happily")]
    [InlineData("milet: My Voice, My Life [Official Video]", "My Voice, My Life")]
    public void VideoReadingFindsOriginalAndRejectsMisleadingCandidates(string raw, string title)
    {
        var read = VideoTitle.Read(raw, "milet Official YouTube Channel")[0];
        Assert.Equal(title, read.Title);
        Assert.Contains("milet", read.Artists);
        Assert.True(read.ArtistFromTitle);
        var track = T(read.Title) with
        {
            Artist = read.Artists[0], ArtistAliases = [.. read.Artists.Skip(1)],
            TitleAliases = [.. read.TitleAliases], ArtistFromTitle = read.ArtistFromTitle, RawTitle = raw,
        };
        // A longer video intro should not keep the studio recording from matching.
        Assert.True(VideoTitle.Score([title], ["milet"], 224, track) >= LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score([title], ["Another Artist", "milet"], 240, track) < LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score([$"{title} (Karaoke)"], ["milet"], 240, track) < LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score([title], ["milet"], 90, track) < LyricsSearch.ConfidentScore);
    }

    [Fact]
    public void CollaborationKeepsBothCreditsAndRejectsInstrumental()
    {
        // This title and channel are also covered by the real oEmbed examples in VideoTitleTests.
        const string raw = "MAN WITH A MISSION×milet - 絆ノ奇跡 / THE FIRST TAKE";
        var read = VideoTitle.Read(raw, "THE FIRST TAKE")[0];
        Assert.Equal("絆ノ奇跡", read.Title);
        Assert.Equal(["MAN WITH A MISSION", "milet"], read.Artists);
        var track = T(read.Title) with
        {
            Artist = read.Artists[0], ArtistAliases = [.. read.Artists.Skip(1)],
            ArtistFromTitle = true, RawTitle = raw,
        };
        Assert.True(VideoTitle.Score(["絆ノ奇跡"], ["MAN WITH A MISSION", "milet"], 224, track)
            >= LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score(["絆ノ奇跡 (Instrumental)"], ["MAN WITH A MISSION", "milet"], 240, track)
            < LyricsSearch.ConfidentScore);
    }

    // Real videos, with their IDs. A title can differ by region and change over time: where two
    // rows share an ID, the second is what YouTube's oEmbed gave on 2026-12-01 and the first is
    // the title as listed elsewhere. The others are the same in both.
    const string OfficialChannel = "milet Official YouTube Channel";

    [Theory]
    [InlineData("AIMjbleH394", "milet「us」MUSIC VIDEO（日本テレビ系水曜ドラマ『偽装不倫』主題歌）", "us")]
    [InlineData("pHLC_uhnrxk", "milet「inside you」MUSIC VIDEO", "inside you")]
    [InlineData("pHLC_uhnrxk", "milet「inside you」MUSIC VIDEO（先行配信中！竹内結子主演・フジテレビ系ドラマ『スキャンダル専門弁護士 QUEEN』OPテーマ）", "inside you")]
    [InlineData("27NCxSQLm3s", "milet 'hanare banare' Music Video", "hanare banare")]
    [InlineData("27NCxSQLm3s", "milet「hanare banare」Music Video", "hanare banare")]
    [InlineData("LHoAF3vL8cI", "milet「Hurricane」Lyric Video", "Hurricane")]
    [InlineData("r105CzDvoo0", "milet「Anytime Anywhere」MUSIC VIDEO (TVアニメ『葬送のフリーレン』エンディングテーマ)", "Anytime Anywhere")]
    [InlineData("_Sj2hunOGow", "milet「hanataba」MUSIC VIDEO(TV Drama Series「ANTI HERO」theme song)", "hanataba")]
    [InlineData("_Sj2hunOGow", "milet「hanataba」MUSIC VIDEO(TBS系 日曜劇場「アンチヒーロー」主題歌)", "hanataba")]
    public void OfficialVideoTitlesIdentifyTheSong(string videoId, string raw, string title)
    {
        var read = VideoTitle.Read(raw, OfficialChannel)[0];
        Assert.True(read.Title == title, $"https://www.youtube.com/watch?v={videoId}: {read.Title}");
        Assert.Equal(["milet"], read.Artists);
        Assert.True(read.ArtistFromTitle);
    }

    [Fact]
    public void UnabaraVideoAndKanjiCatalogTitle()
    {
        // https://www.youtube.com/watch?v=byrwH1QWx6Q
        // https://www.sonymusic.co.jp/artist/milet_music/info/584616
        // The video's own title, as YouTube's oEmbed gave it on 2026-12-01 (Sony names it the same).
        var real = VideoTitle.Read("milet「海原」Music Video -Live Recording ver.-", OfficialChannel)[0];
        Assert.Equal("海原", real.Title);
        Assert.Equal(["milet"], real.Artists);
        Assert.True(real.ArtistFromTitle);

        // A romanized title, made up here to try a learned alias.
        const string raw = "milet \"unabara\" Live Music Video";
        var read = VideoTitle.Read(raw, OfficialChannel)[0];
        Assert.Equal("unabara", read.Title);
        Assert.Equal(["milet"], read.Artists);
        Assert.True(read.ArtistFromTitle);

        // The catalog calls it 海原. Supply the learned alias explicitly; the
        // matcher does not derive arbitrary kanji readings from romanized titles.
        var track = T(read.Title) with { TitleAliases = ["海原"] };
        Assert.True(TrackMatcher.TitleMatches(["海原"], track));
        Assert.True(TrackMatcher.Score(["海原"], ["milet"], 240, track)
            > TrackMatcher.Score(["海原"], ["Another Artist"], 240, track));
    }

    [Fact]
    public void OmokageCreditsSingersNotProducer()
    {
        // https://www.youtube.com/watch?v=Z2Z9V-4DMGw
        // https://www.sonymusic.co.jp/artist/aimer/discography/VVXX01132B01A
        const string raw = "milet, Aimer, Lilas Ikuta - Omokage (produced by Vaundy) / THE FIRST TAKE";
        var read = VideoTitle.Read(raw, "THE FIRST TAKE")[0];
        Assert.Equal("Omokage (produced by Vaundy)", read.Title);
        Assert.Equal(["milet", "Aimer", "Lilas Ikuta"], read.Artists);
        Assert.True(read.ArtistFromTitle);

        // The Japanese catalog name is supplied as a learned title, with synthetic length.
        var track = T(read.Title) with
        {
            ArtistAliases = [.. read.Artists.Skip(1)],
            TitleAliases = ["おもかげ (produced by Vaundy)"],
            ArtistFromTitle = true, RawTitle = raw,
        };
        Assert.True(TrackMatcher.TitleMatches(["おもかげ (produced by Vaundy)"], track));
        Assert.True(VideoTitle.Score(["おもかげ (produced by Vaundy)"], ["milet", "Aimer", "幾田りら"], 240, track)
            >= LyricsSearch.ConfidentScore);

        // The title YouTube's oEmbed gave on 2026-12-01: the catalog's own names, and no alias to learn.
        const string japanese = "milet×Aimer×幾田りら - おもかげ (produced by Vaundy) / THE FIRST TAKE";
        var same = VideoTitle.Read(japanese, "THE FIRST TAKE")[0];
        Assert.Equal("おもかげ (produced by Vaundy)", same.Title);
        Assert.Equal(["milet", "Aimer", "幾田りら"], same.Artists);
        Assert.True(same.ArtistFromTitle);
        var found = T(same.Title) with { ArtistAliases = [.. same.Artists.Skip(1)], ArtistFromTitle = true, RawTitle = japanese };
        Assert.True(VideoTitle.Score(["おもかげ (produced by Vaundy)"], ["milet", "Aimer", "幾田りら"], 240, found)
            >= LyricsSearch.ConfidentScore);
    }

    [Theory]
    [InlineData("Hurricane", 205)]
    [InlineData("hanataba", 247)]
    public void AlbumDigestDoesNotIdentifyAnIndividualTrack(string title, double duration)
    {
        // https://www.youtube.com/watch?v=1mdiFo7KbM4 (its title from YouTube's oEmbed, 2026-12-01)
        // https://www.sonymusic.co.jp/artist/milet_music/info/585391 (album track list)
        // The lengths are the album tracks', far from the digest's own.
        const string raw = "milet 4th Album「Made of Glass」All Songs Digest";
        Assert.All(VideoTitle.Read(raw, OfficialChannel), read =>
        {
            var track = T(read.Title) with
            {
                Artist = read.Artists[0], ArtistAliases = [.. read.Artists.Skip(1)],
                TitleAliases = [.. read.TitleAliases], ArtistFromTitle = read.ArtistFromTitle,
                Duration = 317, RawTitle = raw,
            };
            // The digest names none of its songs, and a lookup for a video needs the title to match.
            Assert.False(TrackMatcher.TitleMatches([title], track));
            Assert.True(VideoTitle.Score([title], ["milet"], duration, track) < LyricsSearch.ConfidentScore);
        });
    }

    [Fact]
    public void UsAndTheStoryOfUsAreDifferentSongs()
    {
        // https://www.youtube.com/watch?v=AIMjbleH394 (us)
        // https://www.sonymusic.co.jp/artist/milet_music/info/585391 (The Story of Us)
        // Equal synthetic lengths isolate title ranking from the duration bonus.
        // This only guarantees ordering when both candidates exist. A substring match
        // alone may still score above the confidence threshold; do not claim rejection.
        var track = T("us");
        Assert.True(TrackMatcher.Score(["us"], ["milet"], 240, track)
            > TrackMatcher.Score(["The Story of Us"], ["milet"], 240, track));
        var other = T("The Story of Us");
        Assert.True(TrackMatcher.Score(["The Story of Us"], ["milet"], 240, other)
            > TrackMatcher.Score(["us"], ["milet"], 240, other));
    }

    // Released audio tracks as of 2026-12-03; repeated album/single tracks are listed once.
    // Includes titled mixes, edits and collaborations below, not repeated concert sets or MV extras.
    // Durations where available: Apple Music Japan (milliseconds); 0 means not independently recorded.
    // Keep source metadata in this test only. The test never fetches a catalog or supplies title aliases.
    public static TheoryData<string, int, string> ReleasedRecordings => new()
    {
        // inside you EP: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2400
        { "inside you", 221147, "" },
        { "Again and Again", 209293, "" },
        { "Waterfall", 219373, "" },
        { "I Gotta Go", 209840, "" },
        // Wonderland EP: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2433
        { "Wonderland", 242307, "" },
        { "Runway", 205107, "" },
        { "航海前夜", 229587, "" },
        { "Undone", 210667, "" },
        { "THE SHOW", 235933, "" },
        // us: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2478
        { "us", 254813, "" },
        { "Diving Board", 180987, "" },
        { "Rewrite", 245933, "" },
        { "Fire Arrow", 212800, "" },
        // Drown / You & I: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2502
        { "Drown", 213800, "" },
        { "You & I", 230747, "" },
        { "Fine Line", 201507, "" },
        { "Imaginary Love", 231133, "" },
        // Prover / Tell me: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2537
        { "Prover", 241720, "" },
        { "Tell me", 223187, "" },
        { "Your Light", 201760, "" },
        { "レッドネオン", 257440, "" },
        // eyes: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2574
        { "Again and Again (eyes mix)", 234413, "" },
        { "Parachute", 254147, "" },
        { "Somebody", 231773, "" },
        { "Grab the air", 274920, "" },
        { "STAY", 204280, "" },
        { "Dome", 223333, "" },
        { "Until I Die", 262267, "" },
        { "Without Your Love", 193240, "" },
        { "The Love We've Made", 204627, "" },
        // Who I Am: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2645
        { "Who I Am", 203467, "" },
        { "The Hardest", 227213, "" },
        { "One Touch", 238493, "" },
        { "Ashes", 264187, "" },
        { "Grab the air -Reprise- Remixed by Masayuki Nakano (BOOM BOOM SATELLITES)", 312000, "" },
        // Ordinary days: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2589
        { "Ordinary days", 271453, "" },
        { "Time Is On Our Side", 195800, "" },
        { "Castle", 236240, "" },
        { "Hit the Lights", 175360, "" },
        // visions: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2694
        { "SEVENTH HEAVEN", 237747, "" },
        { "Fly High", 248853, "" },
        { "Outsider", 211093, "" },
        { "checkmate", 202307, "" },
        { "Loved By You", 216333, "" },
        { "On the Edge", 234040, "" },
        { "Shed a light", 269800, "" },
        { "邂逅", 255013, "" },
        { "jam with iri", 205333, "iri" },
        { "Come Here (Session1)", 199373, "" },
        { "Wake Me Up", 206187, "" },
        { "One Reason", 253253, "" },
        // Flare: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2752
        { "Flare", 235213, "" },
        { "Before the Dawn", 233520, "" },
        { "Somebody -Acoustic Session-", 255933, "" },
        { "Fly High -Orchestra Ver.-(milet with NHK交響楽団)", 234240, "NHK交響楽団" },
        // Always You: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2782
        { "Always You", 244173, "" },
        { "Clan", 216293, "" },
        { "Into the Mirror", 195080, "" },
        // 5am: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2910
        { "Clan (5am mix)", 237347, "" },
        { "コイコガレ", 215800, "MAN WITH A MISSION" },
        { "Living My Life", 225147, "" },
        { "Noёl In July", 286840, "" },
        { "b r o k e n", 243360, "" },
        { "Walkin' In My Lane", 241382, "" },
        { "Hey Song", 211227, "" },
        { "You made it", 207853, "" },
        { "Always You (5am mix)", 243173, "" },
        { "HELL CLUB", 230213, "" },
        { "Final Call", 215773, "" },
        { "December", 255147, "" },
        // Anytime Anywhere: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2939
        { "Anytime Anywhere", 230307, "" },
        { "bliss", 259093, "" },
        { "Higher", 223840, "" },
        { "Wings", 220707, "" },
        // Anytime Anywhere: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2940
        { "Anytime Anywhere TVサイズ 1stクール", 0, "" },
        { "Anytime Anywhere TVサイズ2ndクール", 0, "" },
        { "bliss TVサイズ", 0, "" },
        // hanataba: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-2979
        { "hanataba", 247840, "" },
        { "Bluer", 284733, "" },
        { "GREEN LIGHTS", 219080, "" },
        // I still/Nobody Knows: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-3192
        { "I still", 267437, "" },
        { "Nobody Knows", 216430, "" },
        // Goddess / Waterproof / Swamp: https://www.sonymusic.co.jp/artist/milet_music/discography/SEXX03100B00Z
        { "Goddess", 214825, "" },
        { "Waterproof", 182974, "" },
        { "Swamp", 224150, "" },
        // The Story of Us: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-3297
        { "The Story of Us", 267093, "" },
        { "Trace", 240333, "" },
        { "Anytime Anywhere - Piano Session", 247213, "" },
        // The Story of Us: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-3298
        { "The Story of Us - Anime size", 0, "" },
        { "Trace - Short size", 0, "" },
        { "Anytime Anywhere - A.Gt Session", 234067, "" },
        // Made of Glass: https://www.sonymusic.co.jp/artist/milet_music/discography/SECL-3339
        { "Hurricane", 205187, "" },
        { "Golden Ember", 255573, "" },
        { "Sunny", 214987, "" },
        { "海原", 237453, "" },
        { "hanare banare", 231947, "" },
        { "Happily", 232253, "" },
        { "Masterpiece", 271973, "" },
        { "Christmas Eve", 252680, "" },
        { "Perfect blue", 265840, "" },
        // CD track list and whole-second durations: https://books.rakuten.co.jp/rb/18649790/
        { SunnyAcoustic, 225000, "" },
        { SunnyAnime, 93000, "" },
        { SunnyInstrumental, 215000, "" },
        // We All Lie: https://www.sonymusic.co.jp/artist/milet_music/discography/SEXX02673B01A
        { "We All Lie", 197700, "" },
        // My Voice, My Life: https://www.sonymusic.co.jp/artist/milet_music/discography/SEXX03330B01A
        { "My Voice, My Life", 238229, "" },
        // us -acoustic ver.-: https://www.sonymusic.co.jp/artist/milet_music/discography/SEXX01865B01A
        { "us -acoustic ver.-", 170503, "" },
        // Walkin’ In My Lane: https://music.apple.com/jp/album/1618750243
        { "Love When I Cry", 208625, "" },
        { "My Dreams Are Made of Hell", 229046, "" },
        // おもかげ (produced by Vaundy): https://music.apple.com/jp/album/1598330550
        { "おもかげ (produced by Vaundy)", 188060, "Aimer|幾田りら" },
        // 絆ノ奇跡 / コイコガレ: https://music.apple.com/jp/album/1678949877
        { "絆ノ奇跡", 223320, "MAN WITH A MISSION" },
        { "絆ノ奇跡 -Instrumental-", 223333, "MAN WITH A MISSION" },
        { "コイコガレ -Instrumental-", 215813, "MAN WITH A MISSION" },
        { "絆ノ奇跡 -TV ver.-", 93880, "MAN WITH A MISSION" },
        { "コイコガレ -TV ver.-", 90467, "MAN WITH A MISSION" },
        // inside you - From THE FIRST TAKE: https://music.apple.com/jp/album/1543143499
        { "inside you - From THE FIRST TAKE", 177413, "" },
        // us - From THE FIRST TAKE: https://music.apple.com/jp/album/1592088451
        { "us - From THE FIRST TAKE", 168946, "" },
        // Flare (remix): https://music.apple.com/jp/album/1612445160
        { "Flare (FAULHABER & Crazy Donkey Remix) - SACRA BEATS Singles", 196981, "FAULHABER|Crazy Donkey" },
        // 勝利の鳴動: https://music.apple.com/jp/album/1728470830
        { "勝利の鳴動 ～絆ノ奇跡 & 竈門禰豆子のうたREMIX～", 322336, "MAN WITH A MISSION|椎名 豪" },
        // Cheat Day: https://music.apple.com/jp/album/1772509280
        { "Cheat Day (feat. milet)", 193117, "陳柏宇" },
        // Out of the Loop: https://music.apple.com/jp/album/1774715158
        { "Out of the Loop", 192995, "陳柏宇" },
        // HALFWAY: https://music.apple.com/jp/album/1785129189
        { "HALFWAY", 285280, "" },
        // Flame: https://music.apple.com/jp/album/6805701887
        { "Flame (feat. milet)", 187000, "PLAVE" },
        // Future Tone Bender: https://music.apple.com/us/song/1588285785
        { "Future Tone Bender (with milet)", 0, "TK from Ling tosite sigure" },
    };

    [Theory]
    [MemberData(nameof(ReleasedRecordings))]
    public void ReleasedRecordingBeatsSameTitleCoverAndOtherSong(string title, int milliseconds, string otherCredits)
    {
        // A shared synthetic duration when no published length is saved, not an inference about the release.
        double seconds = milliseconds > 0 ? milliseconds / 1000.0 : 240;
        string[] collaborators = otherCredits.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var track = T(title) with { Duration = seconds, ArtistAliases = collaborators };
        string[] credits = ["MILET", .. collaborators];
        var exact = TrackMatcher.Score([title.ToUpperInvariant()], credits, seconds, track);
        var cover = TrackMatcher.Score([title], ["Unrelated Artist"], seconds, track);
        // This wrong result has the same artist and length, so duration cannot break the tie.
        var otherSong = title.StartsWith("inside you", StringComparison.OrdinalIgnoreCase)
            ? "The Story of Us" : "inside you";
        var other = TrackMatcher.Score([otherSong], credits, seconds, track);
        Assert.True(exact >= LyricsSearch.ConfidentScore, $"{title}: exact score {exact}");
        Assert.True(cover < LyricsSearch.ConfidentScore, $"{title}: cover score {cover}");
        Assert.True(exact > other, $"{title}: exact score {exact}, other song score {other}");
    }

    // Every ordered pair in each family competes, including e.g. Piano Session vs TV size.
    // Titles and durations come from ReleasedRecordings; CD-only edits use the
    // published whole-second lengths: https://books.rakuten.co.jp/rb/17714212/
    // and https://books.rakuten.co.jp/rb/18485033/.
    public static TheoryData<string, string, bool, string> RecordingCompetitions()
    {
        string[][] families =
        [
            ["Always You", "Always You (5am mix)"],
            ["Clan", "Clan (5am mix)"],
            ["Again and Again", "Again and Again (eyes mix)"],
            ["Anytime Anywhere", "Anytime Anywhere - Piano Session", "Anytime Anywhere - A.Gt Session",
                "Anytime Anywhere TVサイズ 1stクール", "Anytime Anywhere TVサイズ2ndクール"],
            ["us", "us -acoustic ver.-", "us - From THE FIRST TAKE"],
            ["inside you", "inside you - From THE FIRST TAKE"],
            ["Fly High", "Fly High -Orchestra Ver.-(milet with NHK交響楽団)"],
            ["Flare", "Flare (FAULHABER & Crazy Donkey Remix) - SACRA BEATS Singles"],
            ["Trace", "Trace - Short size"],
            ["The Story of Us", "The Story of Us - Anime size"],
            ["絆ノ奇跡", "絆ノ奇跡 -Instrumental-", "絆ノ奇跡 -TV ver.-"],
            SunnyRecordings,
        ];
        TheoryData<string, string, bool, string> rows = new();
        foreach (var family in families)
        foreach (var wanted in family)
        foreach (var other in family.Where(v => v != wanted))
        foreach (var equal in new[] { false, true })
        foreach (var scenario in new[] { "right-first", "wrong-first", "wrong-only", "next-query", "later-source" })
        {
            // An instrumental should never display lyrics. Don't require more searches to find lyrics for it.
            if (IsInstrumental(wanted) && (scenario is "next-query" or "later-source")) continue;
            rows.Add(wanted, other, equal, scenario);
        }
        return rows;
    }

    const string SunnyAcoustic = "Sunny - A.Gt Session";
    const string SunnyAnime = "Sunny - Anime size";
    const string SunnyInstrumental = "Sunny - Instrumental";
    static readonly string[] SunnyRecordings = ["Sunny", SunnyAcoustic, SunnyAnime, SunnyInstrumental];

    static bool IsInstrumental(string title) =>
        title.TrimEnd(' ', '-').EndsWith("-Instrumental", StringComparison.OrdinalIgnoreCase)
        || title.EndsWith("- Instrumental", StringComparison.OrdinalIgnoreCase);

    sealed record Recording(string Title, int Milliseconds, string[] Artists)
    {
        // Instrumental results are real catalog entries but have no sung lyrics to return.
        public bool HasVocals => !IsInstrumental(Title);
    }

    static Recording Released(string title)
    {
        var row = ReleasedRecordings.Single(row => row.Data.Item1 == title);
        var (name, milliseconds, credits) = row.Data;
        return new(name, milliseconds > 0 ? milliseconds : name switch
        {
            "Anytime Anywhere TVサイズ 1stクール" or "Anytime Anywhere TVサイズ2ndクール" => 92000,
            "The Story of Us - Anime size" => 91000,
            "Trace - Short size" => 94000,
            _ => throw new InvalidOperationException($"No independently sourced duration for {name}"),
        }, ["milet", .. credits.Split('|', StringSplitOptions.RemoveEmptyEntries)]);
    }

    [Theory]
    [MemberData(nameof(RecordingCompetitions))]
    public Task ProviderKeepsRecordingIdentity(string playing, string distractor, bool equalLength, string scenario)
    {
        var want = Released(playing);
        var wrong = Released(distractor);
        if (equalLength) wrong = wrong with { Milliseconds = want.Milliseconds };
        var track = T(want.Title) with { Duration = want.Milliseconds / 1000.0,
            Artist = want.Artists[0], ArtistAliases = [.. want.Artists.Skip(1)] };
        return CheckProviderRecording(track, new LyricsSearch(isMusicPlayer: true), want, [wrong], scenario);
    }

    public static TheoryData<string, string, string, int, string, string, string, bool> OfficialSunnyVideoCases()
    {
        // YouTube watch-page durations. The Bilibili official upload uses the same
        // MV duration as an assumption, not a verified measurement of that upload.
        (string Id, string Raw, string Channel, int Seconds, string Expected, bool Shown)[] videos =
        [
            ("TDWk1aGTvDY", "milet「Sunny」MUSIC VIDEO (TVアニメ『ふつつかな悪女ではございますが ～雛宮蝶鼠とりかえ伝～』オープニングテーマ)",
                OfficialChannel, 221, "Sunny", true),
            // The studio names the show first and never says which cut it is: nothing is shown rather than a guess.
            ("LshSTzPWdLk", "TVアニメ『ふつつかな悪女ではございますが ～雛宮蝶鼠とりかえ伝～』ノンクレジットオープニングムービー／オープニングテーマ：milet「Sunny」",
                "TOHO animation チャンネル", 91, SunnyAnime, false),
            ("sxqDXLXquWE", "Sunny", "milet - Topic", 214, "Sunny", true),
            ("BV1zDNJ6BE7c", "milet「Sunny」官方MV (TV动画『虽然我是不完美恶女 雏宫蝶鼠替换传』OP)",
                "milet_music", 221, "Sunny", true),
        ];
        TheoryData<string, string, string, int, string, string, string, bool> rows = new();
        foreach (var (id, raw, channel, seconds, expected, shown) in videos)
        {
            rows.Add(id, raw, channel, seconds, expected, "right-first", "", shown);
            rows.Add(id, raw, channel, seconds, expected, "wrong-first", "", shown);
            foreach (var other in SunnyRecordings.Where(title => title != expected))
                rows.Add(id, raw, channel, seconds, expected, "wrong-only", other, shown);
        }
        return rows;
    }

    [Theory]
    [MemberData(nameof(OfficialSunnyVideoCases))]
    public Task OfficialSunnyVideosSelectTheRightRecording(string id, string raw, string channel,
        int seconds, string playing, string scenario, string distractor, bool shown)
    {
        // The real browser pipeline must parse the site's unedited title and channel before
        // contacting a provider; don't pass a pre-resolved song title or version as the query.
        var track = T(raw) with { TrackId = id, Artist = channel, Duration = seconds };
        var wrong = scenario == "wrong-only"
            ? [Released(distractor)]
            : SunnyRecordings.Where(title => title != playing).Select(Released).ToArray();
        return CheckProviderRecording(track, new LyricsSearch(isMusicPlayer: false, isBrowser: true),
            Released(playing), wrong, scenario, shown);
    }

    static async Task CheckProviderRecording(Track track, LyricsSearch search, Recording want,
        Recording[] wrong, string scenario, bool shown = true)
    {
        const int rightId = 11;
        (int Id, Recording Song) correct = (rightId, want);
        var distractors = wrong.Select((song, i) => (Id: 22 + i, Song: song)).ToArray();
        var songs = distractors.Append(correct).ToDictionary(entry => entry.Id, entry => entry.Song);
        int searches = 0;
        bool askedLaterSource = false;
        var fetched = new List<int>();
        var dir = Path.Combine(Path.GetTempPath(), "lyricod-milet-editions", Guid.NewGuid().ToString("N"));
        try
        {
            // Only transport is stubbed. IDs, query-dependent listings, and timed text are synthetic;
            // real recording metadata is replayed through the NetEase and LRCLIB adapters.
            using var handler = new StubHandler(request =>
            {
                var uri = request.RequestUri!;
                if (uri.Host == "music.163.com" && uri.AbsolutePath.Contains("cloudsearch", StringComparison.Ordinal)
                    && uri.Query.Contains("type=1&", StringComparison.Ordinal))
                {
                    searches++;
                    (int Id, Recording Song)[] available = scenario switch
                    {
                        "right-first" => [correct, .. distractors],
                        "wrong-first" => [.. distractors, correct],
                        "next-query" when searches > 1 => [correct],
                        _ => distractors,
                    };
                    return Json(new { result = new { songs = available.Select(row => new
                    {
                        id = row.Id, name = row.Song.Title, dt = row.Song.Milliseconds,
                        ar = row.Song.Artists.Select(name => new { name }),
                    }) } });
                }
                if (uri.Host == "interface3.music.163.com" && uri.AbsolutePath.EndsWith("/lyric/v1", StringComparison.Ordinal))
                {
                    int id = songs.Keys.FirstOrDefault(id => uri.Query.Contains($"id={id}&", StringComparison.Ordinal));
                    if (!songs.TryGetValue(id, out var song)) return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
                    fetched.Add(id);
                    if (!song.HasVocals) return Json(new { });
                    // Word timing keeps an already selected result from starting a separate timing-upgrade lookup.
                    return Json(new { yrc = new { lyric = $"[1000,1000](1000,500,0)Token(1500,500,0){id}" } });
                }
                if (uri.Host == "lrclib.net" && uri.AbsolutePath == "/api/get")
                {
                    askedLaterSource = true;
                    if (scenario == "later-source" && want.HasVocals)
                        return Json(new { id = rightId, trackName = want.Title, artistName = want.Artists[0],
                            duration = want.Milliseconds / 1000.0, syncedLyrics = "[00:01.00]Right recording" });
                }
                return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
            });
            var provider = new LyricsProvider(dir, "test", handler);
            var ct = TestContext.Current.CancellationToken;
            var result = await provider.GetLyrics(track, search: search, ct: ct);
            LyricsRef? expected = !shown || scenario == "wrong-only" || !want.HasVocals ? null
                : scenario == "later-source" ? new LyricsRef(LyricsSource.Lrclib, rightId.ToString())
                : LyricsRef.Netease(rightId);
            // Include the route so a false early stop is distinguishable from a wrong final ranking.
            Assert.True(result?.Ref == expected,
                $"Expected {expected?.ToString() ?? "no lyrics"}, got {result?.Ref?.ToString() ?? "no lyrics"}; " +
                $"NetEase queries={searches}, fetched=[{string.Join(", ", fetched)}], LRCLIB={askedLaterSource}" +
                (search.IsBrowser ? $"; read={string.Join(" | ", search.Readings(track).Select(r => $"{r.Title} / {r.Artist}"))}" : ""));
            if (want.HasVocals) Assert.True(searches >= 1, "The automatic search must actually reach the provider fixture.");
            if (scenario == "next-query")
                Assert.True(searches >= 2, "The first query contained only the wrong recording.");
            if (scenario == "later-source")
                Assert.True(askedLaterSource, "A wrong recording at NetEase must not short-circuit the later source.");
            if (!want.HasVocals && (scenario is "right-first" or "wrong-first"))
            {
                var candidates = await provider.NeteaseCandidates("instrumental ranking", track, ct);
                Assert.Equal(LyricsRef.Netease(rightId), candidates.First().Id);
            }
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        static HttpResponseMessage Json(object body) => new(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(body),
                System.Text.Encoding.UTF8, "application/json"),
        };
    }
}
