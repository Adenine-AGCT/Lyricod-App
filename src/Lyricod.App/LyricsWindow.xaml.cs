using System.ComponentModel;
using Lyricod.Core;
using Lyricod.Platform;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using WinUIEx;
using WinUIEx.Messaging;

namespace Lyricod;

/// <summary>
/// The whole song: the line being sung sweeps word by word (in rows that fit the width) and stays a
/// third of the way down; the others shrink a little and fade and blur with distance, and scrolling
/// eases like a spring. The softened cover drifts behind. Click a line to jump there. Wide windows
/// and full screen put a large cover beside the lyrics.
/// </summary>
public sealed partial class LyricsWindow : Window
{
    readonly PlaybackModel _model;
    readonly Settings _settings;
    readonly Action _chooseLyrics;
    readonly nint _hwnd;
    readonly WindowMessageMonitor _messages;
    readonly TransportButtons _transport;
    readonly ProgressLine _progress;
    readonly DispatcherQueueTimer _progressTimer;
    readonly DispatcherQueueTimer _relayout;
    readonly ArtworkDrift _drift;
    /// <summary>Fires when the pointer has rested a few seconds (controls then fade, when wide).</summary>
    readonly DispatcherQueueTimer _idle;
    bool _pointerIdle, _closed, _minimised;
    readonly List<LineView> _views = [];
    int? _current;
    bool _wide;
    double _fontSize = 30;
    /// <summary>Text widths in the current line's font, cleared when the font or size changes.</summary>
    readonly Dictionary<string, double> _widths = [];
    /// <summary>The width the lines were broken into rows for.</summary>
    double _linesWidth;
    /// <summary>Set while the next scroll is the move to the next line, which the lines below follow.</summary>
    bool _stagger;
    /// <summary>
    /// Set while the user is scrolling through the lyrics, and for a few seconds after: all lines
    /// are sharp and the window doesn't pull back to the line being sung.
    /// </summary>
    bool _browsing;
    readonly DispatcherQueueTimer _browse;
    /// <summary>The line sung before this one, while its words come back down (the lift); it's drawn plain when they have.</summary>
    LineView? _settling;
    readonly DispatcherQueueTimer _settle;
    /// <summary>Spaces out the seeks the arrow keys ask for (see SeekBy).</summary>
    readonly DispatcherQueueTimer _seekTimer;

    /// <summary>One lyric line on screen; while it's being sung, its rows and their sweeps.</summary>
    sealed class LineView(LyricLine line, StackPanel panel)
    {
        public LyricLine Line { get; } = line;
        public StackPanel Panel { get; } = panel;
        public List<(LyricLine Piece, double Width, SweepPainter Sweep)> Rows { get; } = [];
        /// <summary>While it's being sung: the rows of a timed pronunciation, and their sweeps.</summary>
        public List<(LyricLine Piece, double Width, SweepPainter Sweep, FontFamily Font)> ExtraRows { get; } = [];
        /// <summary>The line's texts that soften with distance (none while it's being sung).</summary>
        public List<SoftText> Soft { get; } = [];
    }

    static readonly TimeSpan Transition = TimeSpan.FromSeconds(0.35);

    public LyricsWindow(PlaybackModel model, Settings settings, Action chooseLyrics)
    {
        InitializeComponent();
        _model = model;
        _settings = settings;
        _chooseLyrics = chooseLyrics;
        Title = L.Get("LyricsWindowTitle");
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Lyricod.ico"));
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        // Caption buttons readable over the dark artwork.
        var bar = AppWindow.TitleBar;
        bar.ButtonForegroundColor = Colors.White;
        bar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(160, 255, 255, 255);
        bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(40, 255, 255, 255);
        bar.ButtonHoverForegroundColor = Colors.White;
        _hwnd = this.GetWindowHandle();
        if (!OpenAtSavedSpot()) this.CenterOnScreen(520, 760);
        // Windows shutting down ends the app without closing its windows.
        _messages = new WindowMessageMonitor(this);
        _messages.WindowMessageReceived += (_, e) =>
        {
            if (e.Message.MessageId != Win32.WM_ENDSESSION || e.Message.WParam == 0) return;
            try { SaveSpot(); } catch (Exception ex) { Log.Write(ex); }
        };
        AppWindow.Changed += (_, e) =>
        {
            if (!e.DidPresenterChange) return;
            if (AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen) _spotBeforeFull = null;
            UpdateFullScreenIcon();
            ApplyOnTop();
        };
        ApplyOnTop();

        _drift = new ArtworkDrift(ArtHost);
        _extraRuler = new TextRuler(ExtraMeasurer);
        _transport = new TransportButtons(model);
        _progress = new ProgressLine(model, hoverPreview: true);
        L.Tip(TranslationButton, "TranslationsTip");
        L.Tip(PronunciationButton, "PronunciationTip");
        L.Tip(FullScreenButton, "FullScreenTip");
        L.Tip(ChooseButton, "ChooseLyricsTip");
        L.Tip(PinButton, "PinTip");

        _progressTimer = DispatcherQueue.CreateTimer();
        _progressTimer.Interval = TimeSpan.FromSeconds(0.5);
        _progressTimer.Tick += (_, _) => { try { _progress.Update(); } catch (Exception e) { Log.Write(e); } };
        // Rows depend on the width: rebuild the sung line once resizing settles.
        _relayout = DispatcherQueue.CreateTimer();
        _relayout.IsRepeating = false;
        _relayout.Interval = TimeSpan.FromMilliseconds(120);
        _relayout.Tick += (_, _) => { try { Relayout(); } catch (Exception e) { Log.Write(e); } };

        Root.SizeChanged += (_, _) =>
        {
            _relayout.Start();
            // The bar moves with the window, out from under a pointer resting on it, and no pointer event says so.
            try { _progress.Hover(null); } catch (Exception e) { Log.Write(e); }
        };
        _browse = DispatcherQueue.CreateTimer();
        _browse.IsRepeating = false;
        _browse.Interval = TimeSpan.FromSeconds(3);
        _browse.Tick += (_, _) =>
        {
            try
            {
                // A finger still on the lyrics, or the lyrics still coasting: not done yet.
                if (UserScrolling(Scroller)) _browse.Start(); else Browse(false);
            }
            catch (Exception e) { Log.Write(e); }
        };
        // The scroller takes the wheel, a touchpad and a finger itself, below XAML's pointer events:
        // what tells them from Lyricod's own scrolling is its state (that's "Animation").
        Scroller.StateChanged += (scroller, _) =>
        {
            try { if (UserScrolling(scroller)) Browse(true); } catch (Exception e) { Log.Write(e); }
        };
        _settle = DispatcherQueue.CreateTimer();
        _settle.IsRepeating = false;
        _settle.Interval = TimeSpan.FromSeconds(WordLift.Settle + 0.05);
        _settle.Tick += (_, _) => { try { Settled(); } catch (Exception e) { Log.Write(e); } };
        _idle = DispatcherQueue.CreateTimer();
        _idle.IsRepeating = false;
        _idle.Interval = TimeSpan.FromSeconds(3);
        _idle.Tick += (_, _) => { try { _pointerIdle = true; UpdateControls(); } catch (Exception e) { Log.Write(e); } };
        Root.PointerMoved += (_, _) => Wake();
        foreach (var element in new UIElement[] { TopButtons, BigProgressHost, BigTransportHost })
            element.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromSeconds(0.4) };
        Root.KeyDown += OnKeyDown;
        Root.PreviewKeyDown += (s, e) => { try { OnPreviewKeyDown(s, e); } catch (Exception ex) { Log.Write(ex); } };
        // The window opening puts the focus on its first button, and as Tab would when a key opened it: under a
        // focus ring, with Space pressing it. It gets the focus a click gives instead.
        Root.GettingFocus += (_, e) =>
        {
            if (e.OldFocusedElement == null && e.FocusState == FocusState.Programmatic && e.NewFocusedElement is Control first)
                DispatcherQueue.TryEnqueue(() =>
                {
                    try { if (!_closed && first.FocusState == FocusState.Keyboard) first.Focus(FocusState.Pointer); }
                    catch (Exception ex) { Log.Write(ex); }
                });
        };
        _seekTimer = DispatcherQueue.CreateTimer();
        _seekTimer.IsRepeating = false;
        _seekTimer.Interval = TimeSpan.FromSeconds(0.15);
        _seekTimer.Tick += (_, _) => { try { if (_seekWaits) SendSeek(); } catch (Exception e) { Log.Write(e); } };
        _model.Changed += OnModelChanged;
        Fonts.Changed += OnFontChanged;
        _settings.PropertyChanged += OnSettingChanged;
        Activated += (_, e) => UpdateTimer();
        VisibilityChanged += (_, e) =>
        {
            if (_minimised == !e.Visible) return;
            _minimised = !e.Visible;
            OnSeenChanged();
        };
        DisplayPower.Changed += OnSeenChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            SaveSpot();
            _messages.Dispose();
            _model.Changed -= OnModelChanged;
            Fonts.Changed -= OnFontChanged;
            DisplayPower.Changed -= OnSeenChanged;
            _settings.PropertyChanged -= OnSettingChanged;
            _drift.Moving = false;
            _progressTimer.Stop();
            _relayout.Stop();
            _idle.Stop();
            _browse.Stop();
            _settle.Stop();
            _seekTimer.Stop();
        };

        SyncButtons();
        ApplyLayout(force: true);
        _ = ApplyArtwork();
        UpdateSong();
        BuildLines();
    }

    // ---- Model and settings ----

    void OnFontChanged()
    {
        try
        {
            BuildLines();
        }
        catch (Exception e) { Log.Write("font refresh: " + e); }
    }

    void OnModelChanged(PlaybackModel.Change change)
    {
        if (change.HasFlag(PlaybackModel.Change.Track) || change.HasFlag(PlaybackModel.Change.Lyrics)) UpdateSong();
        if (change.HasFlag(PlaybackModel.Change.Artwork))
        {
            ApplyBar();
            _ = ApplyArtwork();
        }
        if (change.HasFlag(PlaybackModel.Change.Track)) ForgetSeek();
        if (change.HasFlag(PlaybackModel.Change.Lyrics) || change.HasFlag(PlaybackModel.Change.Track)) BuildLines();
        else if (change.HasFlag(PlaybackModel.Change.Line)) MoveToCurrent(animate: Seen);
        if (change.HasFlag(PlaybackModel.Change.Clock))
        {
            AnimateCurrent();
            UpdateDrift();
            _transport.Update();
            _progress.Update();
            UpdateTimer();
            UpdateControls();
        }
    }

    void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Settings.LyricsEffect):
                if (_current is int i && i < _views.Count) RenderLine(_views[i], current: true);
                AnimateCurrent();
                break;
            case nameof(Settings.LyricsAutoHide):
                UpdateControls();
                break;
            case nameof(Settings.LyricsBlurDistant):
                foreach (var view in _views) ApplyDistance(view);
                break;
            case nameof(Settings.ShowTranslations) or nameof(Settings.ShowPronunciation) or nameof(Settings.LyricsCentered):
                SyncButtons();
                BuildLines();
                break;
            case nameof(Settings.LyricsOnTop):
                SyncButtons();
                ApplyOnTop();
                break;
            case nameof(Settings.LyricsTextSize):
                ApplyLayout(force: true);
                break;
            case nameof(Settings.LyricsBackground):
                _ = ApplyArtwork();
                break;
        }
    }

    /// <summary>Whether the lyrics are moving under the user's hand: a finger on them, or coasting after a flick or the wheel.</summary>
    static bool UserScrolling(ScrollView scroller) =>
        scroller.State is ScrollingInteractionState.Interaction or ScrollingInteractionState.Inertia;

    void UpdateTimer()
    {
        // Closing deactivates the window, which comes here too.
        if (Seen && _model.IsPlaying && _model.Duration > 0) _progressTimer.Start(); else _progressTimer.Stop();
    }

    /// <summary>Minimised, or with the display off, the window isn't seen: the backdrop, the sung line and the progress line rest.</summary>
    bool Seen => !_closed && !_minimised && !DisplayPower.Off;

    void UpdateDrift() => _drift.Moving = Seen && _model.IsPlaying && _settings.LyricsBackground == LyricsBackground.Artwork;

    void OnSeenChanged()
    {
        try
        {
            if (_closed) return;
            UpdateDrift();
            AnimateCurrent();
            _progress.Update();
            UpdateTimer();
        }
        catch (Exception e) { Log.Write(e); }
    }

    void UpdateSong()
    {
        var t = _model.Track;
        SmallTitle.Text = BigTitle.Text = t?.Title ?? "";
        // Just the artist (the source is in Choose Lyrics), with a pin when the lyrics were chosen by hand.
        string artist = t?.Artist ?? "";
        SmallArtist.Text = BigArtist.Text = _model.LyricsPinned ? artist + " \U0001F4CC" : artist;
        ChooseButton.IsEnabled = t != null;
        ControlBar.Visibility = t != null && !_wide ? Visibility.Visible : Visibility.Collapsed;
        _transport.Update();
        _progress.Update();
        UpdateTimer();
    }

    async Task ApplyArtwork()
    {
        var bytes = _model.Artwork;
        var size = _model.ArtworkSize;
        var cover = await Images.FromBytes(bytes, 480, size);
        var small = await Images.FromBytes(bytes, 96, size);
        if (!ReferenceEquals(bytes, _model.Artwork)) return; // the song moved on
        BigCover.Source = cover;
        SmallCover.Source = small;
        var style = _settings.LyricsBackground;
        UpdateDrift();
        await _drift.SetCover(style is LyricsBackground.Artwork or LyricsBackground.StillArtwork ? bytes : null);
        if (style == LyricsBackground.Colour && _model.ArtworkColor is { } c)
        {
            BackdropColour.Fill = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Color = Shade(c, 0.45), Offset = 0 },
                    new GradientStop { Color = Shade(c, 0.22), Offset = 1 },
                },
            };
            BackdropColour.Visibility = Visibility.Visible;
        }
        else BackdropColour.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// The progress bar in the cover's colour, as the island's is: full under the big cover, and halfway to
    /// white in the narrow layout's dark card, beside its small white text. White for a cover with no clear colour.
    /// </summary>
    void ApplyBar()
    {
        var c = _model.ArtworkColor ?? Colors.White;
        if (!_wide) c = Windows.UI.Color.FromArgb(255, (byte)((c.R + 255) / 2), (byte)((c.G + 255) / 2), (byte)((c.B + 255) / 2));
        _progress.BarBrush = new SolidColorBrush(c);
    }

    static Windows.UI.Color Shade(Windows.UI.Color c, double k) =>
        Windows.UI.Color.FromArgb(255, (byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
}
