using System.Text.Json;

namespace Lyricod.Core.Tests;

public class SettingsTests
{
    [Fact]
    public void AValueThisVersionCantReadKeepsItsDefaultAndTheRestIsRead()
    {
        // A test build's or a newer version's choice mustn't make the whole file unreadable.
        var settings = Lyricod.Settings.Read("""
            {"LyricsBackground":"Glass","IslandHover":"Peek","FrameRate":"Turbo","IslandSecondLine":"Lyrics","IslandSize":7.5,
             "PronunciationLanguages":["Korean","Klingon"],"DesktopFontSize":40,"LyricsEffect":"Glow","GlassShineStyle":"Soft"}
            """)!;
        Assert.Equal(Lyricod.LyricsBackground.Artwork, settings.LyricsBackground);
        Assert.Equal(Lyricod.IslandHover.ByDirection, settings.IslandHover);
        Assert.Equal(Lyricod.FrameRate.Balanced, settings.FrameRate);
        Assert.Equal(SecondLine.None, settings.IslandSecondLine);
        Assert.Equal(Lyricod.IslandSize.Medium, settings.IslandSize);
        Assert.Equal([LyricLanguage.Japanese, LyricLanguage.Korean], settings.PronunciationLanguages);
        Assert.Equal(40, settings.DesktopFontSize);
        Assert.Equal(Lyricod.SungEffect.Glow, settings.LyricsEffect);
        Assert.Equal(ShineStyle.Soft, settings.GlassShineStyle);

        // A file that isn't JSON at all is still refused, and Load starts afresh.
        Assert.ThrowsAny<JsonException>(() => Lyricod.Settings.Read("""{"DesktopFontSize":"""));
        Assert.Null(Lyricod.Settings.Read("[]"));
    }

    [Fact]
    public void AFileFromWhenTheViewsHadLocksStillLoads()
    {
        // Their unlock switches are gone; what was saved beside them is read as before.
        var settings = Lyricod.Settings.Read("""
            {"ShowDesktopLyrics":true,"DesktopLocked":false,"DesktopX":120,"DesktopY":900,
             "IslandStyle":"Floating","IslandLocked":false,"IslandX":640,"IslandY":48,"IslandHover":"Nothing"}
            """)!;
        Assert.Equal(120, settings.DesktopX);
        Assert.Equal(900, settings.DesktopY);
        Assert.Equal(Lyricod.IslandStyle.Floating, settings.IslandStyle);
        Assert.Equal(640, settings.IslandX);
        Assert.Equal(48, settings.IslandY);
        Assert.Equal(Lyricod.IslandHover.Nothing, settings.IslandHover);
        Assert.DoesNotContain("Locked", JsonSerializer.Serialize(settings));
    }

    [Fact]
    public void AFirstRunShowsOnlyTheIslandAndAnOpenLyricsWindowIsRemembered()
    {
        var settings = new Lyricod.Settings();
        Assert.True(settings.ShowIsland);
        Assert.False(settings.ShowDesktopLyrics);
        Assert.False(settings.ShowLyricsWindow);
        settings.ShowLyricsWindow = true;
        Assert.True(Lyricod.Settings.Read(JsonSerializer.Serialize(settings))!.ShowLyricsWindow);
        // Saved while the desktop lyrics started on: every value is in the file, so they stay on.
        Assert.True(Lyricod.Settings.Read("""{"ShowDesktopLyrics":true}""")!.ShowDesktopLyrics);
    }

    [Fact]
    public void TheLyricsWindowsSpotRoundTripsAndABrokenOneIsLeftOut()
    {
        var settings = new Lyricod.Settings();
        Assert.Null(settings.LyricsWindowSpot);
        settings.LyricsWindowSpot = new Lyricod.WindowSpot(-1200, 80, 1040, 1380, 192);
        var read = Lyricod.Settings.Read(JsonSerializer.Serialize(settings))!;
        Assert.Equal(new Lyricod.WindowSpot(-1200, 80, 1040, 1380, 192), read.LyricsWindowSpot);

        var broken = Lyricod.Settings.Read("""{"LyricsWindowSpot":{"X":"left","Y":0,"Width":500,"Height":700,"Dpi":96},"LyricsOnTop":true}""")!;
        Assert.Null(broken.LyricsWindowSpot);
        Assert.True(broken.LyricsOnTop);
    }

    [Fact]
    public void TheGlassStartsAtTheRateAnimationGaveIt()
    {
        static int Rate(string json) => Lyricod.Settings.Read(json)!.GlassRate;
        // Saved before the glass had a rate of its own: it followed Animation.
        Assert.Equal(60, Rate("""{"FrameRate":"Smooth"}"""));
        Assert.Equal(15, Rate("""{"FrameRate":"BatterySaver"}"""));
        Assert.Equal(30, Rate("""{"FrameRate":"Balanced"}"""));
        Assert.Equal(60, Rate("""{"FrameRate":60}"""));
        // Nothing to go by: Animation's own default.
        Assert.Equal(30, Rate("{}"));
        Assert.Equal(30, Rate("""{"FrameRate":"Turbo"}"""));
        Assert.Equal(30, new Lyricod.Settings().GlassRate);
        // Its own once saved, whatever Animation is; every frame is 0.
        Assert.Equal(120, Rate("""{"FrameRate":"BatterySaver","GlassRate":120}"""));
        Assert.Equal(0, Rate("""{"FrameRate":"Smooth","GlassRate":0}"""));
        // A rate that isn't offered, or can't be read, is the default: not Animation's a second time.
        Assert.Equal(30, Rate("""{"FrameRate":"Smooth","GlassRate":240}"""));
        Assert.Equal(30, Rate("""{"FrameRate":"Smooth","GlassRate":"Every"}"""));
        // Animation still reads as it did.
        Assert.Equal(Lyricod.FrameRate.Smooth, Lyricod.Settings.Read("""{"FrameRate":"Smooth"}""")!.FrameRate);
    }

    [Fact]
    public void TheGlassRateAndForceOnTopRoundTrip()
    {
        var settings = new Lyricod.Settings();
        Assert.False(settings.IslandForceOnTop);
        Assert.False(settings.DesktopForceOnTop);
        Assert.Equal(30, settings.GlassFramesPerSecond);
        settings.GlassRate = 0;
        settings.DesktopForceOnTop = true;
        Assert.Equal(Lyricod.Settings.EveryFrame, settings.GlassFramesPerSecond);
        var read = Lyricod.Settings.Read(JsonSerializer.Serialize(settings))!;
        Assert.Equal(0, read.GlassRate);
        // One overlay's switch isn't the other's.
        Assert.True(read.DesktopForceOnTop);
        Assert.False(read.IslandForceOnTop);
        // Restoring the glass's defaults takes the rate back too.
        settings.RestoreGlassDefaults();
        Assert.Equal(30, settings.GlassRate);
    }

    [Fact]
    public void OtherPlayersAreLookedUpByDefault()
    {
        Assert.True(new Lyricod.Settings().LookUpOtherPlayers);
    }

    [Fact]
    public void LookupChoiceRoundTripsAndNotifies()
    {
        var settings = new Lyricod.Settings();
        var properties = new List<string?>();
        settings.PropertyChanged += (_, e) => properties.Add(e.PropertyName);
        settings.LookUpOtherPlayers = false;
        Assert.False(JsonSerializer.Deserialize<Lyricod.Settings>(JsonSerializer.Serialize(settings))!.LookUpOtherPlayers);
        Assert.Equal([nameof(Lyricod.Settings.LookUpOtherPlayers)], properties);
    }

    [Fact]
    public void TheLastPlayerRoundTripsAndOpeningItAtStartIsOffUntilChosen()
    {
        var settings = new Lyricod.Settings();
        Assert.Equal("", settings.LastPlayerId);
        Assert.Equal("", settings.LastPlayerPath);
        Assert.False(settings.OpenPlayerAtStart);
        // A file without them reads as the same.
        Assert.False(JsonSerializer.Deserialize<Lyricod.Settings>("""{"PlayerChoice":"cloudmusic.exe"}""")!.OpenPlayerAtStart);
        Assert.Equal("", JsonSerializer.Deserialize<Lyricod.Settings>("{}")!.LastPlayerId);

        var properties = new List<string?>();
        settings.PropertyChanged += (_, e) => properties.Add(e.PropertyName);
        settings.LastPlayerPath = @"C:\Program Files\NetEase\CloudMusic\cloudmusic.exe";
        settings.LastPlayerId = "cloudmusic.exe";
        settings.LastPlayerId = "cloudmusic.exe";
        settings.OpenPlayerAtStart = true;
        Assert.Equal([nameof(Lyricod.Settings.LastPlayerPath), nameof(Lyricod.Settings.LastPlayerId), nameof(Lyricod.Settings.OpenPlayerAtStart)], properties);

        var saved = JsonSerializer.Deserialize<Lyricod.Settings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal("cloudmusic.exe", saved.LastPlayerId);
        Assert.Equal(@"C:\Program Files\NetEase\CloudMusic\cloudmusic.exe", saved.LastPlayerPath);
        Assert.True(saved.OpenPlayerAtStart);
    }
}
