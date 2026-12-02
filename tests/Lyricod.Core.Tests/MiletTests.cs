namespace Lyricod.Core.Tests;

// Song names are real; decorated video titles, competing results and durations below are
// synthetic fixtures unless explicitly noted. Keep this suite offline and deterministic.
public class MiletTests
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

    // Publicly reported video titles, checked 2026-12-01, with the source video IDs.
    // Title language may vary by viewer or change over time. These are offline snapshots
    // from indexed video listings and published references, not live oEmbed responses.
    const string OfficialChannel = "milet Official YouTube Channel";

    [Theory]
    [InlineData("AIMjbleH394", "milet「us」MUSIC VIDEO（日本テレビ系水曜ドラマ『偽装不倫』主題歌）", "us")]
    [InlineData("pHLC_uhnrxk", "milet「inside you」MUSIC VIDEO", "inside you")]
    [InlineData("27NCxSQLm3s", "milet 'hanare banare' Music Video", "hanare banare")]
    [InlineData("LHoAF3vL8cI", "milet「Hurricane」Lyric Video", "Hurricane")]
    [InlineData("r105CzDvoo0", "milet「Anytime Anywhere」MUSIC VIDEO (TVアニメ『葬送のフリーレン』エンディングテーマ)", "Anytime Anywhere")]
    [InlineData("_Sj2hunOGow", "milet「hanataba」MUSIC VIDEO(TV Drama Series「ANTI HERO」theme song)", "hanataba")]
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
        // Sony names the video 海原 Music Video -Live Recording ver.-.
        // The romanized video title below is synthetic; its exact localized spelling is unverified.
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
    }

    [Theory]
    [InlineData("Hurricane", 205)]
    [InlineData("hanataba", 247)]
    public void AlbumDigestDoesNotIdentifyAnIndividualTrack(string title, double duration)
    {
        // https://www.youtube.com/watch?v=1mdiFo7KbM4
        // https://www.sonymusic.co.jp/artist/milet_music/info/585391 (album track list)
        // Synthetic title rendering and lengths based on the published album preview;
        // do not treat these as exact video or recording metadata.
        const string raw = "milet 4th ALBUM「Made of Glass」All Songs Digest";
        Assert.All(VideoTitle.Read(raw, OfficialChannel), read =>
        {
            var track = T(read.Title) with
            {
                Artist = read.Artists[0], ArtistAliases = [.. read.Artists.Skip(1)],
                TitleAliases = [.. read.TitleAliases], ArtistFromTitle = read.ArtistFromTitle,
                Duration = 317, RawTitle = raw,
            };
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

}
