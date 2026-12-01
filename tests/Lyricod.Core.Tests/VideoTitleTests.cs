namespace Lyricod.Core.Tests;

public class VideoTitleTests
{
    /// <summary>
    /// Real YouTube videos, as their oEmbed reports them (title, author_name), with the song first read
    /// out of each and how many readings there are (two or three when "A - B" could be either way round and the channel names neither side).
    /// </summary>
    [Theory]
    // Japanese
    [InlineData("MAN WITH A MISSION×milet - 絆ノ奇跡 / THE FIRST TAKE", "THE FIRST TAKE", "絆ノ奇跡", "MAN WITH A MISSION", 3)]
    [InlineData("milet「My Voice, My Life」Music Video (テレビ朝日系・木曜ドラマ「アナログナース〜デジタルってなんなんだよ!?〜」主題歌)", "milet Official YouTube Channel", "My Voice, My Life", "milet", 1)]
    [InlineData("【Ado】うっせぇわ", "Ado", "うっせぇわ", "Ado", 1)]
    [InlineData("米津玄師  Kenshi Yonezu  - Lemon", "Kenshi Yonezu  米津玄師", "Lemon", "米津玄師", 1)]
    [InlineData("Official髭男dism - Pretender［Official Video］", "Official髭男dism", "Pretender", "Official髭男dism", 1)]
    [InlineData("怪獣の花唄 / Vaundy ： MUSIC VIDEO", "Vaundy", "怪獣の花唄", "Vaundy", 1)]
    [InlineData("ずっと真夜中でいいのに。『秒針を噛む』MV (ZUTOMAYO – Byoushinwo Kamu)", "ずっと真夜中でいいのに。 ZUTOMAYO", "秒針を噛む", "ずっと真夜中でいいのに。", 1)]
    [InlineData("夜に駆ける＠歌ってみた【まふまふ】", "まふまふちゃんねる", "夜に駆ける＠歌ってみた", "まふまふ", 1)]
    // Mandarin and Cantonese
    [InlineData("G.E.M.【光年之外 LIGHT YEARS AWAY 】MV (電影《太空潛航者 Passengers》中文主題曲) [HD] 鄧紫棋", "GEMblog", "光年之外", "G.E.M.", 2)]
    [InlineData("邓紫棋 (Deng Zi Qi / G.E.M) - 泡沫 (Pao Mo / Bubble) (Simplified Chinese / Pinyin Lyrics HD)", "LFYBzone", "泡沫 (Pao Mo / Bubble)", "邓紫棋", 3)]
    [InlineData("《孤勇者》（《英雄聯盟：雙城之戰》動畫劇集中文主題曲）陳奕迅 Eason Chan [Official MV]", "Eason Chan", "孤勇者", "陳奕迅", 1)]
    [InlineData("『MV』毛不易Mao Buyi - 消愁 官方高畫質 Official HD MV", "Dreamer Music", "消愁", "毛不易", 3)]
    // "Title / Artist" is read first: this upload has it the other way round, which the second reading finds.
    [InlineData("薛之謙 / 演員【歌詞】", "HISMUSICS", "薛之謙", "演員", 3)]
    // Korean
    [InlineData("BTS (방탄소년단) 'Dynamite' Official MV", "HYBE LABELS", "Dynamite", "BTS", 2)]
    [InlineData("[MV] IU(아이유) _ Through the Night(밤편지)", "1theK (원더케이)", "Through the Night(밤편지)", "IU", 3)]
    [InlineData("TWICE \"What is Love?\" M/V", "JYP Entertainment", "What is Love?", "TWICE", 2)]
    // English
    [InlineData("Neck Deep - Gold Steps (Official Music Video)", "Hopeless Records", "Gold Steps", "Neck Deep", 3)]
    [InlineData("Neck Deep - December (ft. Chris Carrabba) - Official Music Video", "Hopeless Records", "December", "Neck Deep", 3)]
    [InlineData("Billie Eilish - lovely (Lyrics) ft. Khalid", "7clouds", "lovely", "Billie Eilish", 3)]
    [InlineData("Imagine Dragons - Believer (Official Music Video)", "ImagineDragonsVEVO", "Believer", "Imagine Dragons", 1)]
    [InlineData("Numb (Official Music Video) [4K UPGRADE] – Linkin Park", "Linkin Park", "Numb", "Linkin Park", 1)]
    [InlineData("Paramore: Misery Business [OFFICIAL VIDEO]", "Paramore", "Misery Business", "Paramore", 1)]
    // YouTube's own art tracks: the title is the song's, the channel "Artist - Topic".
    [InlineData("December", "Neck Deep - Topic", "December", "Neck Deep", 1)]
    public void ReadsTheSongOutOfTheVideo(string title, string channel, string song, string artist, int readings)
    {
        var read = VideoTitle.Read(title, channel);
        Assert.Equal((song, artist), (read[0].Title, read[0].Artists[0]));
        Assert.Equal(readings, read.Count);
    }

    // Not read right: no separator between title and artist.
    [Fact]
    public void SomeTitlesAreMisread()
    {
        var read = VideoTitle.Read("晴天 周杰伦 (歌词版)", "GM Lyric")[0];
        Assert.Equal(("晴天 周杰伦", "GM Lyric"), (read.Title, read.Artists[0]));
    }

    [Fact]
    public void ChannelIsTheSourceOnlyWithoutASeparator()
    {
        Assert.False(VideoTitle.Read("December", "Neck Deep - Topic")[0].ArtistFromTitle);
        Assert.True(VideoTitle.Read("Neck Deep - December", "Hopeless Records")[0].ArtistFromTitle);
    }

    [Theory]
    [InlineData("Neck Deep - Topic", "Neck Deep")]
    [InlineData("TheWeekndVEVO", "TheWeeknd")]
    [InlineData("milet Official YouTube Channel", "milet")]
    [InlineData("まふまふちゃんねる", "まふまふ")]
    [InlineData("Official髭男dism", "Official髭男dism")]
    [InlineData("Hopeless Records", "Hopeless Records")]
    public void ChannelBecomesAnArtistHint(string channel, string artist) => Assert.Equal(artist, VideoTitle.Artist(channel));

    [Fact]
    public void EveryoneCreditedIsAnArtist()
    {
        var read = VideoTitle.Read("MAN WITH A MISSION×milet - 絆ノ奇跡 / THE FIRST TAKE", "THE FIRST TAKE")[0];
        Assert.Equal(["MAN WITH A MISSION", "milet"], read.Artists);
        Assert.Equal(["Billie Eilish", "Khalid"], VideoTitle.Read("Billie Eilish - lovely (Lyrics) ft. Khalid", "7clouds")[0].Artists);
        Assert.Equal(["Bruno Mars", "Anderson .Paak", "Silk Sonic"],
            VideoTitle.Read("Bruno Mars, Anderson .Paak, Silk Sonic - Leave the Door Open [Official Video]", "Bruno Mars")[0].Artists);
        Assert.Equal(["IU", "아이유"], VideoTitle.Read("[MV] IU(아이유) _ Through the Night(밤편지)", "1theK (원더케이)")[0].Artists);
    }

    [Fact]
    public void TitleInTwoScriptsHasBothNames()
    {
        var read = VideoTitle.Read("周杰倫 Jay Chou【晴天 Sunny Day】-Official Music Video", "周杰倫 Jay Chou")[0];
        Assert.Equal(["Sunny Day"], read.TitleAliases);
        Assert.Equal(["周杰倫", "Jay Chou"], read.Artists);
    }

    [Theory]
    [InlineData("Singer - Hello (Acoustic Version) [Official Video]", "Hello (Acoustic Version)")]
    [InlineData("Singer「Hello」(English Ver.) Official MV", "Hello (English Ver.)")]
    public void VersionsStayWithTheTitle(string title, string song)
    {
        var read = VideoTitle.Read(title, "Singer")[0];
        Assert.Equal(song, read.Title);
        Assert.Equal(TrackMatcher.Versions(title), TrackMatcher.Versions(read.Title));
    }

    [Theory]
    // Music services in a browser report the song itself: the whole title, by its artist, is read too.
    [InlineData("911 / Mr. Lonely", "Tyler, The Creator")]
    [InlineData("Sunflower - Spider-Man: Into the Spider-Verse", "Post Malone, Swae Lee")]
    public void TheWholeTitleByTheChannelIsReadSecond(string title, string channel)
    {
        var read = VideoTitle.Read(title, channel);
        Assert.Equal((title, channel, false), (read[1].Title, read[1].Artists[0], read[1].ArtistFromTitle));
    }

    [Theory]
    // A release note after " - " is part of the song's own title.
    [InlineData("Bohemian Rhapsody - Remastered 2011", "Queen")]
    [InlineData("Yesterday - 2009 Remaster", "The Beatles")]
    [InlineData("Let It Go - From \"Frozen\"", "Idina Menzel")]
    [InlineData("Shape of You - Acoustic", "Ed Sheeran - Topic")]
    // A parody is its own song, and a making film, a medley or an album sampler is no one song.
    [InlineData("Nicki Minaj - \"Anaconda\" PARODY", "Bart Baker")]
    [InlineData("BLACKPINK - 'How You Like That' M/V MAKING FILM", "BLACKPINK")]
    [InlineData("ITZY \"TUNNEL VISION\" Album Sampler", "JYP Entertainment")]
    [InlineData("米津玄師 メドレー", "Some Channel")]
    public void OnlyTheWholeTitleByTheChannel(string title, string channel)
    {
        var read = Assert.Single(VideoTitle.Read(title, channel));
        Assert.False(read.ArtistFromTitle);
        Assert.Equal(VideoTitle.Artist(channel), read.Artists[0]);
    }

    [Theory]
    // Talk about a song keeps only what the channel says.
    [InlineData("Coldplay - Fix You (Funeral Speech)", "BBC")]
    [InlineData("NOVIA 'Butterfly' M/V Behind", "Some Label")]
    [InlineData("Mariah Carey - Breakdown", "Mariah Carey")]
    public void TalkKeepsTheChannelsReadings(string title, string channel) =>
        Assert.Contains(VideoTitle.Artist(channel), Assert.Single(VideoTitle.Read(title, channel)).Artists);

    [Theory]
    [InlineData("The Who - Behind Blue Eyes", "The Who")]
    [InlineData("Air Supply - Making Love Out of Nothing at All", "Air Supply")]
    public void SongsWithTalkLikeWordsAreSongs(string title, string channel) => Assert.True(VideoTitle.Read(title, channel)[0].ArtistFromTitle);

    [Theory]
    [InlineData("Vocal Coach Reacts to Adele - Hello", "The Charismatic Voice")]
    [InlineData("Tate McRae \"Greedy\" Official Lyrics & Meaning | Genius Verified", "Genius")]
    [InlineData("Perfect - Ed Sheeran | EASY Piano Tutorial", "PHianonize")]
    [InlineData("LUNARIS 'Fire' M/V Teaser", "LUNARIS")]
    public void TalkAboutASongNeedsItsLengthToo(string title, string channel) =>
        Assert.All(VideoTitle.Read(title, channel), r => Assert.False(r.ArtistFromTitle));

    [Fact]
    public void WordsAfterAQuotedTitleAreNoArtistWhenOneCameBefore()
    {
        Assert.Equal(["LUNARIS"], VideoTitle.Read("LUNARIS 'Fire' M/V Teaser", "LUNARIS")[0].Artists);
        Assert.Equal(["LE SSERAFIM", "르세라핌"], VideoTitle.Read("LE SSERAFIM (르세라핌) 'ANTIFRAGILE' OFFICIAL M/V (Performance)", "HYBE LABELS")[0].Artists);
    }

    [Theory]
    [InlineData("乃木坂46『君の名は希望』", "乃木坂46 OFFICIAL YouTube CHANNEL", "君の名は希望", "乃木坂46")]
    [InlineData("Video Games", "Lana Del Rey - Topic", "Video Games", "Lana Del Rey")]
    [InlineData("Artist 'Don't Let Me Down' MV", "Label", "Don't Let Me Down", "Artist")]
    // "(Japan)" in the channel's name is not the channel.
    [InlineData("Artist - Japan", "Sony Music (Japan)", "Japan", "Artist")]
    [InlineData("【伴奏】周杰倫 - 晴天", "Someone", "晴天 【伴奏】", "周杰倫")]
    public void ReaderSlips(string title, string channel, string song, string artist)
    {
        var read = VideoTitle.Read(title, channel)[0];
        Assert.Equal((song, artist), (read.Title, read.Artists[0]));
    }

    [Fact]
    public void AHostileTitleIsReadQuickly()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        VideoTitle.Read(string.Concat(Enumerable.Repeat("lyric video ", 24)) + "x", "ch");
        VideoTitle.Read(string.Concat(Enumerable.Repeat("★ ", 5000)) + "x", string.Concat(Enumerable.Repeat(" ", 5000)) + "x");
        VideoTitle.Read(string.Concat(Enumerable.Repeat("- ", 5000)) + "x", "ch");
        Assert.True(clock.ElapsedMilliseconds < 500, $"{clock.ElapsedMilliseconds} ms");
    }
}
