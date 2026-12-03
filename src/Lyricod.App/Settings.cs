using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Lyricod.Core;

namespace Lyricod;

/// <summary>Floating is fully rounded and can be moved anywhere. Default is the docked one, hanging from the top centre of the
/// main display: it was the default once, and saved files know it by that name.</summary>
public enum IslandStyle { Default, Floating }

/// <summary>How the island looks: Classic black, or Lyricod Glass (see-through, with a shine along its edge).</summary>
public enum IslandTheme { Classic, Glass }

/// <summary>The colour of Lyricod Glass: a neutral dark, the album cover's colour, or a light wash.</summary>
public enum GlassTint { Neutral, Album, Light }

/// <summary>What Lyricod Glass does with what's behind it: shows it clearly, frosts it (acrylic), or redraws it blurred and bent at the edges.</summary>
public enum GlassEffect { Clear, Frosted, Liquid }

/// <summary>Lyricod Glass's tint and amounts. Lifelike keeps a set of its own; the other 3D effects, none, and glass that isn't liquid share one.</summary>
public sealed record GlassLook(GlassTint Tint, int Transparency, int Blur, int Refraction)
{
    /// <summary>What each set starts as: the values its looks were tuned with.</summary>
    public static readonly GlassLook Lifelike = new(GlassTint.Neutral, 90, 7, 50), Others = new(GlassTint.Neutral, 90, 10, 50);
}

/// <summary>Where a window was when it wasn't maximised or full screen: its place and size in screen pixels, and
/// the scaling (dots per inch) those were at.</summary>
public sealed record WindowSpot(int X, int Y, int Width, int Height, int Dpi);

public enum IslandHover { Expand, Hide, Nothing, ByDirection }

public enum IslandWeight { Regular, Medium, Semibold, Bold, Heavy }

/// <summary>Layout size of the Windows island, including its mini player.</summary>
public enum IslandSize { Small, Medium, Large, ExtraLarge }

/// <summary>How the sung part of a line shows (the island and the lyrics window).</summary>
public enum SungEffect { Sweep, Glow, Line, Lift }

public enum LineTransition { Instant, Slide, Fade }

/// <summary>How often the island's bars redraw: smoother costs more battery.</summary>
public enum FrameRate { BatterySaver = 15, Balanced = 30, Smooth = 60 }

public enum LyricsBackground { Artwork, StillArtwork, Colour, Dark }

/// <summary>Automatic grows with the window.</summary>
public enum LyricsTextSize { Automatic, Small, Medium, Large }

/// <summary>The user's settings, saved as JSON next to the lyrics cache. PropertyChanged fires on the thread that made the change.</summary>
public sealed class Settings : INotifyPropertyChanged
{
    public static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lyricod");
    static readonly string FilePath = Path.Combine(DataDir, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public event PropertyChangedEventHandler? PropertyChanged;

    // Desktop strip
    bool _showDesktopLyrics;
    double _desktopFontSize = 30;
    string _sungColor = "#8CD9FF";
    SecondLine _secondLine = SecondLine.TranslationOrNext;
    int? _desktopX, _desktopY;

    // Lyricod Island
    bool _showIsland = true;
    IslandStyle _islandStyle = IslandStyle.Floating;
    int? _islandX, _islandY, _islandDisplayX, _islandDisplayY;
    IslandTheme _islandTheme = IslandTheme.Classic;
    int _glassTransparency = GlassLook.Lifelike.Transparency;
    GlassTint _glassTint = GlassLook.Lifelike.Tint;
    bool _glassShine = true;
    ShineStyle _glassShineStyle = ShineStyle.Lifelike;
    GlassEffect _glassEffect = GlassEffect.Liquid;
    int _liquidBlur = GlassLook.Lifelike.Blur, _liquidRefraction = GlassLook.Lifelike.Refraction;
    GlassLook? _glassLookAside;
    bool _glassAlbumLight;
    // Hide when the pointer comes in, open the mini player on a sweep then a pull down.
    IslandHover _islandHover = IslandHover.ByDirection;
    bool _islandHideWhenPaused = true;
    bool _islandAlbumColour = true;
    string? _islandColor;
    bool _islandAccentAll;
    SecondLine _islandSecondLine = SecondLine.None;
    IslandWeight _islandWeight = IslandWeight.Semibold;
    SungEffect _islandEffect = SungEffect.Glow;
    LineTransition _islandTransition = LineTransition.Instant;
    bool _islandAudioBars = true;
    IslandSize _islandSize = IslandSize.Medium;
    int _islandMaxTextWidth = 460;

    // Lyrics window
    LyricsBackground _lyricsBackground = LyricsBackground.Artwork;
    LyricsTextSize _lyricsTextSize = LyricsTextSize.Automatic;
    bool _showTranslations = true;
    bool _showPronunciation = true;
    bool _lyricsCentered;
    bool _lyricsBlurDistant = true;
    SungEffect _lyricsEffect = SungEffect.Lift;
    bool _lyricsAutoHide = true;
    bool _showLyricsWindow;
    bool _lyricsOnTop;
    WindowSpot? _lyricsWindowSpot;

    bool _checkForUpdatesAutomatically = true;
    DateTimeOffset? _lastUpdateCheck;
    public bool CheckForUpdatesAutomatically { get => _checkForUpdatesAutomatically; set => Set(ref _checkForUpdatesAutomatically, value); }
    public DateTimeOffset? LastUpdateCheck { get => _lastUpdateCheck; set => Set(ref _lastUpdateCheck, value); }

    // General
    FrameRate _frameRate = FrameRate.Balanced;
    int _glassRate = (int)FrameRate.Balanced;
    bool _islandForceOnTop, _desktopForceOnTop;
    string _playerChoice = "auto";
    string _lastPlayerId = "", _lastPlayerPath = "";
    bool _openPlayerAtStart;
    string _language = "";

    Dictionary<string, string> _shortcuts = [];
    public Dictionary<string, string> Shortcuts { get => _shortcuts; set => Set(ref _shortcuts, value ?? []); }

    // Lyrics
    string _lyricsFont = "";
    public string LyricsFont { get => _lyricsFont; set => Set(ref _lyricsFont, value ?? ""); }

    double _offset;
    bool _showCredits;
    bool _romajiByWord;
    bool _smoothSweep;
    bool _lookUpOtherPlayers = true;
    List<LyricLanguage> _pronunciationLanguages = [LyricLanguage.Japanese, LyricLanguage.Korean];

    public bool ShowDesktopLyrics { get => _showDesktopLyrics; set => Set(ref _showDesktopLyrics, value); }
    public double DesktopFontSize { get => _desktopFontSize; set => Set(ref _desktopFontSize, Math.Clamp(value, 18, 48)); }
    /// <summary>"#RRGGBB".</summary>
    public string SungColor { get => _sungColor; set => Set(ref _sungColor, value); }
    public SecondLine SecondLine { get => _secondLine; set => Set(ref _secondLine, value); }
    /// <summary>Where the strip was dragged to (screen pixels), or null for bottom centre.</summary>
    public int? DesktopX { get => _desktopX; set => Set(ref _desktopX, value); }
    public int? DesktopY { get => _desktopY; set => Set(ref _desktopY, value); }

    /// <summary>The pill, floating or docked at the top centre of the screen.</summary>
    public bool ShowIsland { get => _showIsland; set => Set(ref _showIsland, value); }
    public IslandStyle IslandStyle { get => _islandStyle; set => Set(ref _islandStyle, Enum.IsDefined(value) ? value : IslandStyle.Floating); }
    /// <summary>Where the floating island was dragged to (screen pixels, see <see cref="Core.IslandPlacement"/>),
    /// or null for the top centre.</summary>
    public int? IslandX { get => _islandX; set => Set(ref _islandX, value); }
    public int? IslandY { get => _islandY; set => Set(ref _islandY, value); }
    /// <summary>A point inside the display it was dropped on; the saved edge may be outside it.</summary>
    public int? IslandDisplayX { get => _islandDisplayX; set => Set(ref _islandDisplayX, value); }
    public int? IslandDisplayY { get => _islandDisplayY; set => Set(ref _islandDisplayY, value); }
    public IslandTheme IslandTheme { get => _islandTheme; set => Set(ref _islandTheme, Enum.IsDefined(value) ? value : IslandTheme.Classic); }
    /// <summary>Lyricod Glass: how see-through it is, in percent (10 to 90).</summary>
    public int GlassTransparency { get => _glassTransparency; set => Set(ref _glassTransparency, Math.Clamp(value, 10, 90)); }
    public GlassTint GlassTint { get => _glassTint; set => Set(ref _glassTint, Enum.IsDefined(value) ? value : GlassTint.Neutral); }
    /// <summary>Light along the glass's edge, and a shadow under a floating island.</summary>
    public bool GlassShine { get => _glassShine; set => Set(ref _glassShine, value); }
    /// <summary>How the 3D effect looks when it's on. Saved apart from the switch, so an older version still reads that.</summary>
    public ShineStyle GlassShineStyle { get => _glassShineStyle; set => Set(ref _glassShineStyle, value); }
    /// <summary>Liquid by default; it stays clear where Windows can't run it.</summary>
    public GlassEffect GlassEffect { get => _glassEffect; set => Set(ref _glassEffect, Enum.IsDefined(value) ? value : GlassEffect.Liquid); }
    /// <summary>Liquid glass: how much what's behind is blurred, in percent.</summary>
    public int LiquidBlur { get => _liquidBlur; set => Set(ref _liquidBlur, Math.Clamp(value, 0, 100)); }
    /// <summary>Liquid glass: how strongly its edges bend what's behind, in percent.</summary>
    public int LiquidRefraction { get => _liquidRefraction; set => Set(ref _liquidRefraction, Math.Clamp(value, 0, 100)); }
    /// <summary>The set that isn't showing: the others' while Lifelike shows, Lifelike's otherwise.
    /// Null until the first swap, which starts that set from its tuned values.</summary>
    public GlassLook? GlassLookAside { get => _glassLookAside; set => Set(ref _glassLookAside, value); }
    /// <summary>Liquid glass: the cover's colour lights it, along the edge and in a glow from the cover. The same for every 3D effect.</summary>
    public bool GlassAlbumLight { get => _glassAlbumLight; set => Set(ref _glassAlbumLight, value); }
    /// <summary>Whether this PC can run the liquid effect; <see cref="Load"/> is told.</summary>
    bool _liquidSupported = true;
    /// <summary>Which set is showing: Lifelike's only where Lifelike itself shows, on liquid glass with the 3D effect on.</summary>
    [JsonIgnore] public bool GlassIsLifelike => _glassShine && _glassShineStyle == ShineStyle.Lifelike && _glassEffect == GlassEffect.Liquid && _liquidSupported;

    /// <summary>Chooses the 3D effect: a style, or null for off, which keeps the style. Moving to or from where Lifelike shows trades the sets.</summary>
    public void ChooseGlassShine(ShineStyle? style) => Choose(() =>
    {
        if (style is { } chosen) GlassShineStyle = chosen;
        GlassShine = style != null;
    });

    /// <summary>Chooses the glass effect. Lifelike shows only on liquid glass, so leaving or coming back to it trades the sets too.</summary>
    public void ChooseGlassEffect(GlassEffect effect) => Choose(() => GlassEffect = effect);

    void Choose(Action change) => Together(() =>
    {
        bool lifelike = GlassIsLifelike;
        change();
        if (GlassIsLifelike != lifelike) SwapGlassLook();
    });

    void SwapGlassLook()
    {
        var shown = _glassLookAside ?? (GlassIsLifelike ? GlassLook.Lifelike : GlassLook.Others);
        GlassLookAside = new(_glassTint, _glassTransparency, _liquidBlur, _liquidRefraction);
        GlassTint = shown.Tint;
        GlassTransparency = shown.Transparency;
        LiquidBlur = shown.Blur;
        LiquidRefraction = shown.Refraction;
    }

    /// <summary>Puts Lyricod Glass's settings back to a new install's, both sets.</summary>
    public void RestoreGlassDefaults()
    {
        var fresh = new Settings();
        Together(() =>
        {
            GlassEffect = fresh.GlassEffect;
            GlassShineStyle = fresh.GlassShineStyle;
            GlassShine = fresh.GlassShine;
            GlassAlbumLight = fresh.GlassAlbumLight;
            GlassRate = fresh.GlassRate;
            StartGlassLook();
        });
    }

    /// <summary>Both sets from their tuned values: the one showing now, and nothing aside.</summary>
    void StartGlassLook()
    {
        var look = GlassIsLifelike ? GlassLook.Lifelike : GlassLook.Others;
        GlassTint = look.Tint;
        GlassTransparency = look.Transparency;
        LiquidBlur = look.Blur;
        LiquidRefraction = look.Refraction;
        GlassLookAside = null;
    }

    /// <summary>Settings that change as one are saved once, when all are set: a write that fails part-way would leave half of them in the file.</summary>
    void Together(Action change)
    {
        bool ready = _ready;
        _ready = false;
        try { change(); }
        finally { _ready = ready; }
        Save();
    }

    public IslandHover IslandHover { get => _islandHover; set => Set(ref _islandHover, value); }
    /// <summary>The island goes away a moment after the music stops, and comes back when it plays.</summary>
    public bool IslandHideWhenPaused { get => _islandHideWhenPaused; set => Set(ref _islandHideWhenPaused, value); }
    /// <summary>The island's accent (what's sung, the bars and the progress bar) is the cover's colour.</summary>
    public bool IslandAlbumColour { get => _islandAlbumColour; set => Set(ref _islandAlbumColour, value); }
    /// <summary>"#RRGGBB": the accent when album colour is off, or the cover has no clear colour.</summary>
    public string IslandColor { get => _islandColor ?? "#8CD9FF"; set => Set(ref _islandColor, value); }
    /// <summary>The rest of the island's text takes the accent too, lightened to read; off, it's white.</summary>
    public bool IslandAccentAll { get => _islandAccentAll; set => Set(ref _islandAccentAll, value); }
    public SecondLine IslandSecondLine { get => _islandSecondLine; set => Set(ref _islandSecondLine, value); }
    public IslandWeight IslandWeight { get => _islandWeight; set => Set(ref _islandWeight, value); }
    public SungEffect IslandEffect { get => _islandEffect; set => Set(ref _islandEffect, value); }
    public LineTransition IslandTransition { get => _islandTransition; set => Set(ref _islandTransition, value); }
    /// <summary>The bars follow the player's actual sound (falls back to a steady bob when there's none).</summary>
    public bool IslandAudioBars { get => _islandAudioBars; set => Set(ref _islandAudioBars, value); }
    public IslandSize IslandSize { get => _islandSize; set => Set(ref _islandSize, Enum.IsDefined(value) ? value : IslandSize.Medium); }
    /// <summary>Text width at Medium size, before a long line is split into pieces.</summary>
    public int IslandMaxTextWidth { get => _islandMaxTextWidth; set => Set(ref _islandMaxTextWidth, Math.Clamp(value, 320, 600)); }

    /// <summary>The lyrics window is open, and opens again when Lyricod next starts.</summary>
    public bool ShowLyricsWindow { get => _showLyricsWindow; set => Set(ref _showLyricsWindow, value); }
    public LyricsBackground LyricsBackground { get => _lyricsBackground; set => Set(ref _lyricsBackground, value); }
    public LyricsTextSize LyricsTextSize { get => _lyricsTextSize; set => Set(ref _lyricsTextSize, value); }
    /// <summary>The lyrics window shows translations / pronunciation under each line.</summary>
    public bool ShowTranslations { get => _showTranslations; set => Set(ref _showTranslations, value); }
    public bool ShowPronunciation { get => _showPronunciation; set => Set(ref _showPronunciation, value); }
    public bool LyricsCentered { get => _lyricsCentered; set => Set(ref _lyricsCentered, value); }
    public bool LyricsBlurDistant { get => _lyricsBlurDistant; set => Set(ref _lyricsBlurDistant, value); }
    public SungEffect LyricsEffect { get => _lyricsEffect; set => Set(ref _lyricsEffect, value); }
    /// <summary>In wide windows and full screen, controls fade while the pointer rests.</summary>
    public bool LyricsAutoHide { get => _lyricsAutoHide; set => Set(ref _lyricsAutoHide, value); }
    /// <summary>The lyrics window stays above other windows.</summary>
    public bool LyricsOnTop { get => _lyricsOnTop; set => Set(ref _lyricsOnTop, value); }
    /// <summary>Where the lyrics window was when it was last closed, or null before that: it opens there again.</summary>
    public WindowSpot? LyricsWindowSpot { get => _lyricsWindowSpot; set => Set(ref _lyricsWindowSpot, value); }

    public FrameRate FrameRate { get => _frameRate; set => Set(ref _frameRate, value); }
    /// <summary>How often the liquid glass follows the screen, a second; 0 for every frame the display shows.</summary>
    public int GlassRate { get => _glassRate; set => Set(ref _glassRate, value is 0 or 15 or 30 or 60 or 120 ? value : (int)FrameRate.Balanced); }
    /// <summary>The rate to ask for to get every frame: one no display reaches.</summary>
    public const int EveryFrame = 1000;
    [JsonIgnore] public int GlassFramesPerSecond => _glassRate > 0 ? _glassRate : EveryFrame;
    /// <summary>The island goes above the app in use's always-on-top windows too: a game that keeps its borderless window on top.</summary>
    public bool IslandForceOnTop { get => _islandForceOnTop; set => Set(ref _islandForceOnTop, value); }
    /// <summary>As <see cref="IslandForceOnTop"/>, for the desktop lyrics.</summary>
    public bool DesktopForceOnTop { get => _desktopForceOnTop; set => Set(ref _desktopForceOnTop, value); }
    /// <summary>"auto" follows whichever player is playing; otherwise a player's app id to always follow.</summary>
    public string PlayerChoice { get => _playerChoice; set => Set(ref _playerChoice, value); }
    /// <summary>The app id of the player a song was last heard from, or "" before the first one.</summary>
    public string LastPlayerId { get => _lastPlayerId; set => Set(ref _lastPlayerId, value); }
    /// <summary>The file that player ran from, or "" when its id doesn't lead to one.</summary>
    public string LastPlayerPath { get => _lastPlayerPath; set => Set(ref _lastPlayerPath, value); }
    /// <summary>Opens that player when the user starts Lyricod (not when Windows does).</summary>
    public bool OpenPlayerAtStart { get => _openPlayerAtStart; set => Set(ref _openPlayerAtStart, value); }
    /// <summary>"" follows Windows; otherwise a language Lyricod ships ("en-US", "zh-Hans"). Applies after a restart.</summary>
    public string Language { get => _language; set => Set(ref _language, value); }

    /// <summary>Seconds for every song; positive shows lyrics earlier.</summary>
    public double Offset { get => _offset; set => Set(ref _offset, Math.Round(value, 2)); }
    public bool ShowCredits { get => _showCredits; set => Set(ref _showCredits, value); }
    /// <summary>Japanese romaji spaced by word rather than by syllable (experimental; needs Windows' Japanese reader).</summary>
    public bool RomajiByWord { get => _romajiByWord; set => Set(ref _romajiByWord, value); }

    /// <summary>The sweep eases between singing speeds and starts quick syllables a little early (experimental; see <c>SweepCurve</c>).</summary>
    public bool SmoothSweep { get => _smoothSweep; set => Set(ref _smoothSweep, value); }
    public bool LookUpOtherPlayers { get => _lookUpOtherPlayers; set => Set(ref _lookUpOtherPlayers, value); }
    /// <summary>Languages that get a pronunciation line. Chinese is off by default.</summary>
    public List<LyricLanguage> PronunciationLanguages { get => _pronunciationLanguages; set => Set(ref _pronunciationLanguages, value); }

    void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Save();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public static Settings Load(bool liquidSupported)
    {
        Settings? s = null;
        try
        {
            if (File.Exists(FilePath)) s = Read(File.ReadAllText(FilePath), liquidSupported);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        s ??= Fresh(liquidSupported);
        s._ready = true; // reading the file set every property; saving starts now
        return s;
    }

    /// <summary>A first run's settings. Where the liquid effect can't run, Lifelike never shows, so the glass starts with the others' set.</summary>
    internal static Settings Fresh(bool liquidSupported)
    {
        var s = new Settings { IsNew = true, _liquidSupported = liquidSupported };
        s.StartGlassLook();
        return s;
    }

    /// <summary>A value this version can't read (a newer or test build's choice, a hand edit) is left out, so that
    /// setting keeps its default instead of the whole file being dropped.</summary>
    internal static Settings? Read(string json, bool liquidSupported = true)
    {
        var file = JsonNode.Parse(json) as JsonObject;
        // Saved before the liquid glass had its own rate: it followed Animation's, and starts from there.
        if (file?[nameof(FrameRate)] is JsonValue animation && Enum.TryParse<FrameRate>(animation.ToString(), out var rate) && Enum.IsDefined(rate))
            file.TryAdd(nameof(GlassRate), (int)rate);
        while (true)
        {
            // Saved before the 3D effect had styles, or with one this version can't read: its glass is the bright one's.
            if (file?.ContainsKey(nameof(GlassTransparency)) == true) file.TryAdd(nameof(GlassShineStyle), nameof(ShineStyle.Bright));
            try
            {
                var s = file.Deserialize<Settings>(Json);
                if (s != null) s._liquidSupported = liquidSupported;
                return s;
            }
            catch (JsonException e) when (e.Path?.Split('.', '[') is [_, var name, ..] && file!.Remove(name)) { }
        }
    }

    bool _ready;

    /// <summary>Made fresh, with no saved settings to read (a first run): defaults that depend on the PC can still be chosen.</summary>
    [JsonIgnore] public bool IsNew { get; private set; }

    void Save()
    {
        if (!_ready) return;
        try
        {
            Directory.CreateDirectory(DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [JsonConstructor]
    public Settings() { }
}
