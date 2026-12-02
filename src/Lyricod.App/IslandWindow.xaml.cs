using System.ComponentModel;
using System.Numerics;
using Lyricod.Core;
using Lyricod.Platform;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;

namespace Lyricod;

/// <summary>
/// Lyricod Island: a pill with the cover, the line being sung
/// (sweeping in the album's colour) and six bars that move to the player's sound while music plays.
/// The pill fits the current piece and its second row. While the pointer is over it, it takes
/// clicks and (by default) grows into a mini player; otherwise it's click-through. The floating
/// style (IslandWindow.Floating.cs) is rounded all round and sits wherever it was dragged; the
/// docked one hangs from the top centre of the screen.
/// </summary>
public sealed partial class IslandWindow : Window
{
    double LayoutScale => _settings.IslandSize switch
    {
        IslandSize.Small => 0.85,
        IslandSize.Large => 1.2,
        IslandSize.ExtraLarge => 1.4,
        _ => 1,
    };
    // The cover sits as far from the side as from the bottom, and its corner is the island's corner
    // minus that gap, so the two corners share a centre (12 and 6).
    const double CoverInset = 6, CoverSize = 22, CoverRadius = 6, PillRadius = CoverInset + CoverRadius;
    /// <summary>
    /// How strong the island's text is below its title: the row under the lyric, the artist and the times;
    /// then the lyric not yet sung and the next line. A step stronger in the accent, which is less light
    /// than white.
    /// </summary>
    double Secondary => _settings.IslandAccentAll ? 0.7 : 0.6;
    double Unsung => _settings.IslandAccentAll ? 0.5 : 0.4;
    double RowHeight => (CoverSize + 2 * CoverInset) * LayoutScale;
    double SecondHeight => 18 * LayoutScale;
    double ExpandedHeight => 84 * LayoutScale;
    double SideWidth => (CoverInset + CoverSize + 10) * LayoutScale; // inset, cover (or bars) and gap on each side
    double MinText => 80 * LayoutScale; // a short line still gets a pill, not a stub
    double MaxText => Math.Min(_settings.IslandMaxTextWidth * LayoutScale,
        Math.Max(MinText, _screenWidth - 2 * SideWidth - 20 * LayoutScale));
    double ExpandedMinWidth => 460 * LayoutScale;
    double BarHeight => 14 * LayoutScale;
    double WindowWidth => Math.Max(2 * SideWidth + MaxText, ExpandedMinWidth) + 20 * LayoutScale;
    double WindowHeight => RowHeight + SecondHeight + ExpandedHeight + 12 * LayoutScale;
    double _screenWidth = double.PositiveInfinity;

    readonly PlaybackModel _model;
    readonly Settings _settings;
    readonly Overlay _overlay;
    readonly SweepPainter _sweep;
    /// <summary>The same over the row under the lyric, when that's a timed pronunciation.</summary>
    readonly SweepPainter _secondSweep;
    /// <summary>That pronunciation as a line to light (null for any other row).</summary>
    LyricLine? _secondLine;
    readonly TransportButtons _transport;
    readonly ProgressLine _progress;
    readonly DispatcherQueueTimer _pieceTimer, _pointerTimer, _progressTimer, _barTimer, _revealTimer, _pauseTimer;
    readonly Grip _grip;
    bool _liquidDue;
    /// <summary>Hidden because the music stopped (Settings › Lyricod Island › Hide when paused).</summary>
    bool _pausedAway;
    /// <summary>The accent showing (see <see cref="Accent"/>).</summary>
    Windows.UI.Color? _accent;
    readonly List<Rectangle> _bars = [];
    readonly List<Visual> _barVisuals = [];
    readonly AudioMeter _meter = new();
    readonly Dictionary<(string Text, string Font, double Size, ushort Weight), double> _widths = [];

    List<LyricLine> _pieces = [];
    LyricLine? _piece;
    double _pieceWidth;
    double _textWidth = 80, _secondWidth;
    double _widthTarget = double.NaN, _heightTarget = double.NaN;
    Storyboard? _widthAnimation, _heightAnimation, _lineAnimation;
    bool _waitingForWidth, _widthAnimating, _transitionPending;
    bool _shown, _hovered, _expanded, _barsRunning, _closed;
    /// <summary>The mini player is opening or closing: the pill's height is on its way.</summary>
    bool _playerMoving;
    IslandHover _hoverAction;
    /// <summary>Where the pointer has been outside the island lately (screen pixels, steady-clock seconds).</summary>
    readonly List<(double X, double Y, double T)> _trail = [];
    int _barRate;
    /// <summary>The player the meter listens to, or null when it's off.</summary>
    string? _meteredApp;
    /// <summary>A lyric line has shown for this song (the next ones get the transition).</summary>
    bool _lineShown;
    double _lastInside;

    public IslandWindow(PlaybackModel model, Settings settings, Action openLyrics, Action openSettings)
    {
        InitializeComponent();
        _model = model;
        _settings = settings;
        _overlay = new Overlay(this) { Force = settings.IslandForceOnTop };
        _overlay.SetClickThrough(true);
        _sweep = new SweepPainter(Lyric, LyricSweep) { Effect = settings.IslandEffect };
        _secondSweep = new SweepPainter(SecondText, SecondSweep) { Effect = SecondEffect };
        _transport = new TransportButtons(model, 13);
        TransportHost.Children.Add(_transport);
        _progress = new ProgressLine(model, hoverPreview: true);
        ProgressHost.Children.Add(_progress);
        LyricsButton.Click += (_, _) => openLyrics();
        SettingsButton.Click += (_, _) => openSettings();
        L.Tip(LyricsButton, "LyricsWindowTitle");
        L.Tip(SettingsButton, "SettingsTitle");
        // One bar per band of the meter, 2 wide, 1.5 apart, 3 to 14 tall.
        for (int i = 0; i < AudioMeter.BandCount; i++)
        {
            var bar = new Rectangle { Width = 2, Height = BarHeight, RadiusX = 1, RadiusY = 1 };
            _bars.Add(bar);
            Bars.Children.Add(bar);
            var visual = ElementCompositionPreview.GetElementVisual(bar);
            visual.CenterPoint = new Vector3(1, (float)BarHeight / 2, 0);
            visual.Scale = new Vector3(1, 3 / 14f, 1);
            _barVisuals.Add(visual);
        }

        _pieceTimer = DispatcherQueue.CreateTimer();
        _pieceTimer.IsRepeating = false;
        _pieceTimer.Tick += (_, _) => { try { ShowPiece(); } catch (Exception e) { Log.Write(e); } };
        // The pointer is checked often only near the island; a few times a second otherwise.
        _pointerTimer = DispatcherQueue.CreateTimer();
        _pointerTimer.Interval = TimeSpan.FromMilliseconds(250);
        _pointerTimer.Tick += (_, _) => { try { CheckPointer(); } catch (Exception e) { Log.Write(e); } };
        _progressTimer = DispatcherQueue.CreateTimer();
        _progressTimer.Interval = TimeSpan.FromSeconds(0.5);
        _progressTimer.Tick += (_, _) => { try { _progress.Update(); } catch (Exception e) { Log.Write(e); } };
        _barTimer = DispatcherQueue.CreateTimer();
        _barTimer.Tick += (_, _) => { try { DrawBars(); } catch (Exception e) { Log.Write(e); } };
        // Text hidden while the pill widens shows again by this at the latest.
        _revealTimer = DispatcherQueue.CreateTimer();
        _revealTimer.IsRepeating = false;
        _revealTimer.Interval = TimeSpan.FromSeconds(0.35);
        _revealTimer.Tick += (_, _) =>
        {
            try { if (_waitingForWidth && !_closed) { _waitingForWidth = false; RevealText(); } }
            catch (Exception e) { Log.Write(e); }
        };

        // Hide when paused: only once the music has stayed stopped a moment, so the gap players
        // report between songs doesn't make the island blink.
        _pauseTimer = DispatcherQueue.CreateTimer();
        _pauseTimer.IsRepeating = false;
        _pauseTimer.Interval = TimeSpan.FromSeconds(2.5);
        _pauseTimer.Tick += (_, _) =>
        {
            try
            {
                if (_closed || !PausedLongEnough) return;
                if (UnderPointer) { _pauseTimer.Start(); return; } // not from under the pointer
                _pausedAway = true;
                UpdateVisibility();
            }
            catch (Exception e) { Log.Write(e); }
        };

        _model.Changed += OnModelChanged;
        Fonts.Changed += OnFontChanged;
        DisplayPower.Changed += OnDisplayChanged;
        _settings.PropertyChanged += OnSettingChanged;
        // The island is placed by the screen's size and scale: when those change, it's placed again
        // (and its line fitted to the new width) at once, not when the next line happens to come.
        _overlay.DisplayChanged += () =>
        {
            if (_closed) return;
            Place();
            Render();
        };
        // Queued, not run inside the window event: a capture rate changed there can leave this thread
        // asleep until its next message, lyrics and glass standing still meanwhile.
        _overlay.ForegroundChanged += () => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            try { _liquid?.Wake(); }
            catch (Exception e) { Log.Write(e); }
        });
        // Moved while floating: by its open mini player, by its handle, or whole after Move in Settings.
        var content = Pill.Child;
        Pill.Child = null;
        _grip = new Grip { Background = new SolidColorBrush(Colors.Transparent) };
        _grip.Children.Add(content);
        Pill.Child = _grip;
        _handle = new MoveHandle();
        Root.Children.Add(_handle);
        _drag = new OverlayDrag(this, _overlay);
        _drag.Watch(_grip);
        _drag.Watch(_handle);
        _drag.Started += OnDragStarted;
        _drag.Moved += OnDragMoved;
        _drag.Ended += OnDragEnded;
        Pill.PointerPressed += OnPillPressed;
        _handle.PointerPressed += OnHandlePressed;
        // While it's dragged the window moves without being placed: the liquid glass looks behind where it is now.
        // One redraw for however many moves came meanwhile, so the window never waits on its glass.
        AppWindow.Changed += (_, e) =>
        {
            try
            {
                if (!_drag.Carrying || !e.DidPositionChange || _liquidDue) return;
                _liquidDue = DispatcherQueue.TryEnqueue(() =>
                {
                    try
                    {
                        _liquidDue = false;
                        UpdateLiquid();
                    }
                    catch (Exception x) { Log.Write(x); }
                });
            }
            catch (Exception x) { Log.Write(x); }
        };
        // The pill's corner, and Lyricod Glass's shadow and frosted shape, keep up with its size as it grows and
        // shrinks; text hidden while it widens shows as soon as it fits.
        Pill.SizeChanged += (_, _) =>
        {
            try
            {
                ApplyCorners();
                RevealWhenItFits();
            }
            catch (Exception e) { Log.Write(e); }
        };
        // Nothing may touch the window once it's gone (the pointer check reads its position).
        Closed += (_, _) =>
        {
            _closed = true;
            _model.Changed -= OnModelChanged;
            Fonts.Changed -= OnFontChanged;
            DisplayPower.Changed -= OnDisplayChanged;
            _settings.PropertyChanged -= OnSettingChanged;
            _pieceTimer.Stop();
            _pointerTimer.Stop();
            _progressTimer.Stop();
            _barTimer.Stop();
            _revealTimer.Stop();
            _pauseTimer.Stop();
            _widthAnimation?.Stop();
            _heightAnimation?.Stop();
            _lineAnimation?.Stop();
            _meter.Dispose();
            StopLiquid();
        };
        ApplyMoveMode();
        ApplyColour();
        ApplyLayout();
        Place();
        UpdatePaused();
        UpdateVisibility();
    }

    // ---- Model ----

    void OnFontChanged()
    {
        try
        {
            _widths.Clear();
            Render();
        }
        catch (Exception e) { Log.Write("font refresh: " + e); }
    }

    void OnModelChanged(PlaybackModel.Change change)
    {
        UpdatePaused();
        if (change.HasFlag(PlaybackModel.Change.Track)) UpdateSong();
        if (change.HasFlag(PlaybackModel.Change.Artwork)) _ = ApplyArtwork();
        else if (change.HasFlag(PlaybackModel.Change.ArtworkWait))
        {
            ApplyColour();
            // Album light held for this cover lets go when none came.
            HoldAlbumLight();
            if (_settings.GlassAlbumLight) UpdateLiquid();
        }
        // Hidden, the lyric needn't keep up: coming up renders it.
        if (UpdateVisibility() || !_shown) return;
        if (change.HasFlag(PlaybackModel.Change.Track) || change.HasFlag(PlaybackModel.Change.Lyrics) || change.HasFlag(PlaybackModel.Change.Line))
            Render();
        else if (change.HasFlag(PlaybackModel.Change.Clock))
        {
            ShowPiece();
            _transport.Update();
            _progress.Update();
            if (_expanded && _model.IsPlaying) _progressTimer.Start(); else _progressTimer.Stop();
            UpdateBars();
        }
    }

    void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        try
        {
            switch (e.PropertyName)
            {
                case nameof(Settings.ShowIsland):
                    UpdateVisibility();
                    break;
                case nameof(Settings.IslandAlbumColour) or nameof(Settings.IslandColor):
                    ApplyColour();
                    break;
                case nameof(Settings.IslandAccentAll):
                    ApplyColour();
                    Render(); // the lyric's strength goes with its colour
                    break;
                case nameof(Settings.IslandSecondLine):
                    Render();
                    break;
                case nameof(Settings.IslandHideWhenPaused):
                    UpdatePaused();
                    UpdateVisibility();
                    break;
                case nameof(Settings.IslandHover):
                    ApplyMoveMode();
                    Pill.Opacity = ShadowHost.Opacity = 1;
                    break;
                case nameof(Settings.IslandStyle):
                    ApplyMoveMode();
                    ApplyCorners();
                    Place();
                    break;
                case nameof(Settings.IslandTheme) or nameof(Settings.GlassTransparency) or nameof(Settings.GlassTint) or nameof(Settings.GlassShine) or nameof(Settings.GlassShineStyle)
                    or nameof(Settings.GlassEffect) or nameof(Settings.LiquidBlur) or nameof(Settings.LiquidRefraction) or nameof(Settings.GlassAlbumLight):
                    ApplyTheme();
                    break;
                case nameof(Settings.IslandY) when _settings.IslandX == null && _settings.IslandY == null:
                    // "Reset to top centre" in Settings.
                    Place();
                    break;
                case nameof(Settings.IslandSize) or nameof(Settings.IslandMaxTextWidth):
                    ApplyLayout();
                    Place();
                    Render();
                    _ = ApplyArtwork();
                    break;
                case nameof(Settings.IslandWeight):
                    _widths.Clear();
                    Render();
                    break;
                case nameof(Settings.IslandEffect):
                    _sweep.Effect = _settings.IslandEffect;
                    _secondSweep.Effect = SecondEffect;
                    ShowPiece();
                    break;
                case nameof(Settings.IslandAudioBars) or nameof(Settings.FrameRate):
                    UpdateBars();
                    break;
                case nameof(Settings.GlassRate):
                    if (_liquid != null) _liquid.FramesPerSecond = _settings.GlassFramesPerSecond;
                    break;
                case nameof(Settings.IslandForceOnTop):
                    _overlay.Force = _settings.IslandForceOnTop;
                    break;
            }
        }
        catch (Exception) { StopLiquid(); }
    }

    void UpdateSong()
    {
        _lineShown = false;
        SongTitle.Text = _model.Track?.Title ?? "";
        SongArtist.Text = _model.Track?.Artist ?? "";
        _transport.Update();
        _progress.Update();
        UpdateBars(); // another player may be playing now
    }

    async Task ApplyArtwork()
    {
        var bytes = _model.Artwork;
        double scale = LayoutScale;
        var size = _model.ArtworkSize;
        var small = await Images.FromBytes(bytes, (int)Math.Ceiling(44 * scale), size);
        var big = await Images.FromBytes(bytes, (int)Math.Ceiling(68 * scale), size);
        if (_closed || !ReferenceEquals(bytes, _model.Artwork) || scale != LayoutScale) return;
        Art.Source = small;
        BigArt.Source = big;
        ApplyColour();
        ApplyTheme(); // glass tinted with the album's colour follows the cover
    }

    /// <summary>The row under the lyric is lit as the lyric is, without the glow: that's too much on small text.</summary>
    SungEffect SecondEffect => _settings.IslandEffect == SungEffect.Line ? SungEffect.Line : SungEffect.Sweep;

    /// <summary>
    /// The island's accent: the album's colour, or the chosen one when that's off or the cover has no clear
    /// colour. With all of the island's text in it, the one showing stays while the next cover hasn't come and
    /// when the music goes away: the whole island would otherwise pass through the chosen colour between two
    /// albums' and as it fades out.
    /// </summary>
    Windows.UI.Color Accent()
    {
        var chosen = DesktopLyricsWindow.ParseColor(_settings.IslandColor);
        if (!_settings.IslandAlbumColour) return chosen;
        bool held = _settings.IslandAccentAll && (_model.ArtworkPending || _model.Track == null);
        return _model.ArtworkColor ?? (held ? _accent : null) ?? chosen;
    }

    /// <summary>
    /// Colours the island from its accent: what's sung, the bars and the progress bar. The rest of its text is
    /// white, or (Settings › Lyricod Island › Apply to the entire island) the accent too, lightened until it
    /// reads on the island (a deep blue wouldn't). The text's brush stays opaque, its strength in opacity
    /// around it: the sweep takes the text's shape, and would fade with a see-through one.
    /// </summary>
    void ApplyColour()
    {
        var accent = Accent();
        _accent = accent;
        _sweep.Color = _secondSweep.Color = accent;
        var brush = new SolidColorBrush(accent);
        foreach (var bar in _bars) bar.Fill = brush;
        _progress.BarBrush = brush;
        if (_settings.IslandAccentAll)
        {
            var text = new SolidColorBrush(TextColour(accent));
            Lyric.Foreground = SecondText.Foreground = SongTitle.Foreground = SongArtist.Foreground = text;
            _progress.TimeBrush = text;
        }
        else
        {
            Lyric.Foreground = SecondText.Foreground = new SolidColorBrush(Colors.White);
            // The mini player's text as the theme has it.
            SongTitle.ClearValue(TextBlock.ForegroundProperty);
            SongArtist.ClearValue(TextBlock.ForegroundProperty);
            _progress.TimeBrush = null;
        }
        SongArtist.Opacity = _progress.TimeOpacity = Secondary;
    }

    static Windows.UI.Color TextColour(Windows.UI.Color accent)
    {
        var (r, g, b) = AccentColor.Lifted((accent.R, accent.G, accent.B));
        return Windows.UI.Color.FromArgb(255, r, g, b);
    }
}
