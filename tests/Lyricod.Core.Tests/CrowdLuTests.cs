namespace Lyricod.Core.Tests;

// Real song names with synthetic provider/video metadata and durations. These are offline
// matching cases; no provider IDs, live requests or copyrighted lyric text are required.
public class CrowdLuTests
{
    static Track T(string title, string artist = "Crowd Lu") => new()
    {
        TrackId = "crowd-lu-test", Title = title, Artist = artist, Duration = 240,
        ArtistAliases = ["盧廣仲", "卢广仲", "Crowd Lu"],
    };

    [Theory]
    [InlineData("魚仔", "鱼仔")]
    [InlineData("幾分之幾", "几分之几")]
    [InlineData("100種生活", "100种生活")]
    [InlineData("刻在我心底的名字", "刻在我心底的名字")]
    [InlineData("我愛你", "我爱你")]
    [InlineData("英雄", "英雄")]
    [InlineData("早安，晨之美！", "早安晨之美")]
    // https://team-ear.com/release_detail.php?id=3810
    [InlineData("lost you twice", "LOST YOU TWICE")]
    public void SimplifiedTraditionalAndArtistAliasesAgree(string title, string offered)
    {
        var track = T(title);
        Assert.Equal(TrackMatcher.Normalize(title), TrackMatcher.Normalize(offered));
        Assert.True(TrackMatcher.TitleMatches([offered], track));
        var english = TrackMatcher.Score([offered], ["Crowd Lu"], 240, track);
        var simplified = TrackMatcher.Score([offered], ["卢广仲"], 240, track);
        var traditional = TrackMatcher.Score([offered], ["盧廣仲"], 240, track);
        Assert.True(english >= LyricsSearch.ConfidentScore);
        Assert.Equal(english, simplified);
        Assert.Equal(english, traditional);
        Assert.True(TrackMatcher.Score([offered], ["Another Artist"], 240, track)
            < LyricsSearch.ConfidentScore);
    }

    [Theory]
    [InlineData("You Complete Me", "幾分之幾", "几分之几")]
    [InlineData("Your Name Engraved Herein", "刻在我心底的名字", "刻在我心底的名字")]
    public void LearnedBilingualTitlesWorkInBothDirections(string english, string traditional, string simplified)
    {
        var fromEnglish = T(english) with { TitleAliases = [traditional] };
        var fromChinese = T(traditional, "盧廣仲") with { TitleAliases = [english] };
        Assert.True(TrackMatcher.TitleMatches([simplified], fromEnglish));
        Assert.True(TrackMatcher.TitleMatches([english], fromChinese));
        Assert.True(TrackMatcher.Score([simplified], ["卢广仲"], 240, fromEnglish)
            >= LyricsSearch.ConfidentScore);
        Assert.True(TrackMatcher.Score([english], ["Crowd Lu"], 240, fromChinese)
            >= LyricsSearch.ConfidentScore);
        Assert.True(TrackMatcher.Score([english], ["Another Artist"], 240, fromChinese)
            < LyricsSearch.ConfidentScore);
    }

    [Theory]
    [InlineData("盧廣仲 Crowd Lu【幾分之幾 You Complete Me】Official Music Video", "幾分之幾", "You Complete Me", "几分之几")]
    [InlineData("盧廣仲 Crowd Lu【刻在我心底的名字 Your Name Engraved Herein】[Official MV]", "刻在我心底的名字", "Your Name Engraved Herein", "刻在我心底的名字")]
    public void BilingualVideoTitlesFindEitherCatalogName(string raw, string title, string alias, string simplified)
    {
        var read = VideoTitle.Read(raw, "盧廣仲 Crowd Lu")[0];
        Assert.Equal(title, read.Title);
        Assert.Contains(alias, read.TitleAliases);
        Assert.Equal(["盧廣仲", "Crowd Lu"], read.Artists);
        Assert.True(read.ArtistFromTitle);
        var track = T(read.Title, read.Artists[0]) with
        {
            ArtistAliases = [.. read.Artists.Skip(1)], TitleAliases = [.. read.TitleAliases],
            ArtistFromTitle = read.ArtistFromTitle, RawTitle = raw,
        };
        Assert.True(VideoTitle.Score([simplified], ["卢广仲"], 224, track) >= LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score([alias], ["Crowd Lu"], 224, track) >= LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score([alias], ["Another Artist", "Crowd Lu"], 240, track) < LyricsSearch.ConfidentScore);
    }

    [Theory]
    [InlineData("盧廣仲 - 魚仔【官方完整版 MV】", "魚仔", "鱼仔")]
    [InlineData("卢广仲 - 我爱你 (Official Music Video)", "我爱你", "我愛你")]
    [InlineData("Crowd Lu - lost you twice [Official Video]", "lost you twice", "lost you twice")]
    public void DecoratedVideoTitleFindsTheSongAndRejectsOtherVersions(string raw, string title, string offered)
    {
        var read = VideoTitle.Read(raw, "盧廣仲 Crowd Lu")[0];
        Assert.Equal(title, read.Title);
        Assert.True(read.ArtistFromTitle);
        var track = T(read.Title) with { ArtistFromTitle = true, RawTitle = raw };
        Assert.True(VideoTitle.Score([offered], ["卢广仲"], 224, track) >= LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score([$"{offered} (伴奏)"], ["盧廣仲"], 240, track) < LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score([$"{offered} (Live)"], ["Crowd Lu"], 240, track) < LyricsSearch.ConfidentScore);
        Assert.True(VideoTitle.Score([offered], ["Crowd Lu"], 90, track) < LyricsSearch.ConfidentScore);
    }

    // The official videos, on the label's channel, with their IDs: titles as YouTube's oEmbed gave them on 2026-12-01.
    [Theory]
    [InlineData("ybfWYpYhTQQ", "盧廣仲 Crowd Lu【魚仔 He-R】Official Music Video （花甲男孩轉大人主題曲）", "魚仔", "He-R", "鱼仔")]
    [InlineData("bJ61ijAVT4w", "盧廣仲 Crowd Lu【我愛你 Muse】Official Music Video", "我愛你", "Muse", "我爱你")]
    [InlineData("HQ_mU73VhEQ", "盧廣仲 Crowd Lu 【幾分之幾 You Complete Me】 Official Music Video （花甲大人轉男孩電影主題曲）", "幾分之幾", "You Complete Me", "几分之几")]
    [InlineData("m78lJuzftcc", "盧廣仲 Crowd Lu 【刻在我心底的名字 Your Name Engraved Herein】 Official Music Video  （刻在你心底的名字電影主題曲）", "刻在我心底的名字", "Your Name Engraved Herein", "刻在我心底的名字")]
    [InlineData("LGHVpnyqsO4", "盧廣仲 Crowd Lu【lost you twice】Official Video", "lost you twice", null, "LOST YOU TWICE")]
    public void OfficialVideoTitlesIdentifyTheSong(string videoId, string raw, string title, string? alias, string offered)
    {
        var read = VideoTitle.Read(raw, "添翼音樂 TEAM EAR MUSIC")[0];
        Assert.True(read.Title == title, $"https://www.youtube.com/watch?v={videoId}: {read.Title}");
        if (alias != null) Assert.Contains(alias, read.TitleAliases);
        Assert.Equal(["盧廣仲", "Crowd Lu"], read.Artists);
        Assert.True(read.ArtistFromTitle);
        var track = T(read.Title, read.Artists[0]) with
        {
            ArtistAliases = [.. read.Artists.Skip(1)], TitleAliases = [.. read.TitleAliases],
            ArtistFromTitle = read.ArtistFromTitle, RawTitle = raw,
        };
        Assert.True(TrackMatcher.TitleMatches([offered], track));
        Assert.True(VideoTitle.Score([offered], ["卢广仲"], 236, track) >= LyricsSearch.ConfidentScore);
    }

    [Fact]
    public void EnglishTitleCollisionWithKeyshiaColeIsNotCrowdLu()
    {
        var track = T("You Complete Me") with { TitleAliases = ["幾分之幾"] };
        // A length a few seconds off, so the score needs the title to match: the artist and an equal length reach the bar alone.
        var right = TrackMatcher.Score(["几分之几 (You Complete Me)"], ["卢广仲"], 236, track);
        var wrong = TrackMatcher.Score(["You Complete Me"], ["Keyshia Cole"], 240, track);
        Assert.True(right >= LyricsSearch.ConfidentScore);
        Assert.True(wrong < LyricsSearch.ConfidentScore);
    }
}
