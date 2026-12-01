using System.Numerics;
using Lyricod.Core;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.UI.Composition;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Windows.Graphics;
using Windows.Graphics.Capture;

namespace Lyricod;

/// <summary>
/// Lyricod Glass's liquid effect: what's behind the island, captured from the screen and drawn as
/// its background, lightly blurred and bent at the edges like the rim of a lens, with the light its
/// edge catches and the shade of its far side drawn along the same curve. On supported builds the island is excluded from its own
/// capture session, so other recorders still see it; older builds need global capture exclusion to
/// avoid feedback. Windows 11 only: Windows 10 outlines the whole screen in yellow while anything
/// captures it.
/// <para>
/// Windows sends a new frame whenever anything on the screen changes, and drawing the glass is such
/// a change, so a frame is drawn only when what's behind the island differs from the last one drawn
/// (see <see cref="Unchanged"/>); otherwise the glass would redraw itself for ever. Frames come no
/// more often than the animation rate from Settings, and less often while nothing behind the
/// island changes (see <see cref="StillFramesPerSecond"/>).
/// </para>
/// </summary>
sealed partial class LiquidGlass : IDisposable
{
    public static bool IsSupported => Environment.OSVersion.Version.Build >= 22000 && GraphicsCaptureSession.IsSupported();

    /// <summary>What to draw: the island's pixels on its screen, its corners and the look (<c>Shine</c>: width of the edge light in pixels, 0 for none;
    /// <c>Band</c>: how far in from the edge Lifelike's lens bends, in pixels; <c>Scale</c>: pixels per view pixel;
    /// <c>Light</c>: album light's colour, or null for none; <c>Lamp</c>: the cover's centre, in pixels).</summary>
    sealed record Look(RectInt32 Source, float Radius, bool SquareTop, float Blur, float Refraction, Windows.UI.Color Tint, float Shine, ShineStyle Style,
        float Band, float Scale, Windows.UI.Color? Light, Vector2 Lamp)
    {
        public bool Lifelike => Shine > 0 && Style == ShineStyle.Lifelike;
    }

    readonly DispatcherQueue _ui;
    readonly Action _changed;
    readonly nint _window;
    CanvasDevice _device = null!; // shared; not owned here
    CompositionGraphicsDevice _graphics = null!;
    CompositionDrawingSurface _surface = null!;
    CompositionRoundedRectangleGeometry _shape = null!;
    CompositionSurfaceBrush _brush = null!;
    CompositionGeometricClip _clip = null!;
    SpriteVisual _visual = null!;
    Transform2DEffect _behind = null!;
    DisplacementMapEffect _bend = null!;
    GaussianBlurEffect _blur = null!;
    SaturationEffect _vivid = null!;
    /// <summary>Lifelike's: the tinted glass, its dark line and light read from the light bitmap, and the lit glass (see <see cref="DrawLifelike"/>).</summary>
    ColorMatrixEffect _clamped = null!;
    ColorMatrixEffect _face = null!;
    ColorMatrixEffect _shade = null!;
    ColorMatrixEffect _gain = null!;
    ArithmeticCompositeEffect _dimmed = null!;
    ArithmeticCompositeEffect _lifted = null!;
    ArithmeticCompositeEffect _whitened = null!;
    BlendEffect _lit = null!;
    /// <summary>Album light: the other looks' edge light in its colour, and the glow from the cover (made again only for another colour).</summary>
    ColorMatrixEffect _coloured = null!;
    CanvasRadialGradientBrush? _glow;
    Windows.UI.Color _glowFor;

    DispatcherQueueTimer? _liveTimer;
    bool _live;
    /// <summary>How alive the light is, 0 (at rest on the cover) to 1, and the seconds it's been moving.</summary>
    float _life;
    double _clock;
    long _lastTick, _drawnAt;

    GraphicsCaptureItem? _item;
    Direct3D11CaptureFramePool? _pool;
    GraphicsCaptureSession? _session;
    SizeInt32 _poolSize;
    nint _monitor;
    /// <summary>The newest frame, kept to draw again when the island moves or resizes.</summary>
    Direct3D11CaptureFrame? _frame;
    CanvasBitmap? _screen;
    CanvasBitmap? _lens;
    (int Width, int Height, float Radius, bool SquareTop, float Band) _lensFor;
    CanvasBitmap? _light;
    (int Width, int Height, float Radius, bool SquareTop, float Size, ShineStyle Style) _lightFor;
    Look? _look;
    int _pending, _generation;
    readonly DispatcherQueueTimer _startDelay;
    /// <summary>Starting a session: 0, waiting for the island to show; 1, it showed a moment ago; 2 (older Windows),
    /// waiting for it to leave every capture.</summary>
    int _startStep;
    /// <summary>With session exclusion: the capture configuration that leaves the island out. Earlier frames aren't used.</summary>
    ulong _excludedFrom;
    /// <summary>When session exclusion was set (<see cref="Environment.TickCount64"/>), for frames that don't say their configuration.</summary>
    long _excludedAt;
    /// <summary>Diagnostics: frames left unused while the exclusion took effect, and the newest frame's configuration.</summary>
    int _earlyFrames;
    ulong? _newestIteration;
    volatile bool _disposed;
    bool _ownsAffinity;
    bool _appeared;
    /// <summary>The screen behind the island as last drawn from, and as now (see <see cref="Unchanged"/>); they only grow.</summary>
    byte[] _seen = [], _seeing = [];
    RectInt32 _seenFrom;
    bool _hasSeen;
    /// <summary>A frame's pixels can't be read back: every frame is drawn.</summary>
    bool _unreadable;
    /// <summary>Diagnostics: frames taken from Windows, drawn, and left as they were.</summary>
    int _frames, _draws, _same;
    /// <summary>
    /// The island's own bars and sweep are screen changes too, so while music plays frames keep coming,
    /// each a copy of the whole screen. After a third of a second of frames with nothing new behind the
    /// island, only this many a second are asked for; the first that does differ brings the full rate back,
    /// and so does another window coming forward (see <see cref="Wake"/>).
    /// </summary>
    const int StillFramesPerSecond = 8;
    int _still;
    bool _resting;
    Windows.Foundation.TypedEventHandler<GraphicsCaptureItem, object>? _itemClosed;
    Windows.Foundation.TypedEventHandler<Direct3D11CaptureFramePool, object>? _frameArrived;
    /// <summary>Until when (<see cref="Environment.TickCount64"/>) new frames are left unused after a freeze.</summary>
    long _skipUntil;

    /// <summary>Capturing or drawing failed (the graphics card reset, the screen went away): the island falls back.</summary>
    public bool Failed { get; private set; }
    /// <summary>It failed because Windows ended the capture (the screen went away, or to sleep), not on an error.</summary>
    public bool Ended { get; private set; }
    /// <summary>Windows ended a capture and no glass has run since: the island retries (see <c>IslandWindow.RetryLiquidLater</c>); only the first error is logged meanwhile.</summary>
    static bool _sinceEnded, _erredSinceEnded;

    /// <summary>Only our monitor session excludes the island; other recorders can see it live.</summary>
    public bool SessionExclusion { get; private set; }

    /// <summary>Windows limits how often frames come (Windows 11 24H2 and later).</summary>
    public bool RateLimited { get; private set; }

    /// <summary>The glass has faded in over the island: until then the island keeps its own fill underneath.</summary>
    public bool Settled { get; private set; }

    public SpriteVisual Visual => _visual;

    /// <summary>
    /// Keeps showing what was behind the island instead of capturing afresh (it would capture
    /// itself while the island shows in screenshots); the glass still follows the island's size.
    /// </summary>
    public bool Frozen
    {
        get;
        set
        {
            // Frames from the next moment may still show the island, until Windows hides it from capture again.
            if (field && !value) _skipUntil = Environment.TickCount64 + 250;
            field = value;
        }
    }

    /// <param name="changed">Called (on the UI thread) when capturing or drawing fails, and once the glass has faded in.</param>
    public LiquidGlass(Compositor compositor, DispatcherQueue ui, nint window, Action changed)
    {
        _ui = ui;
        _changed = changed;
        _window = window;
        _startDelay = ui.CreateTimer();
        _startDelay.IsRepeating = false;
        _startDelay.Tick += (_, _) =>
        {
            try { Begin(); }
            catch (Exception e) { Fail(e); }
        };
        try
        {
            _device = CanvasDevice.GetSharedDevice();
            _behind = new Transform2DEffect();
            _bend = new DisplacementMapEffect { XChannelSelect = EffectChannelSelect.Red, YChannelSelect = EffectChannelSelect.Green };
            _blur = new GaussianBlurEffect { BorderMode = EffectBorderMode.Hard, Optimization = EffectOptimization.Speed };
            _vivid = new SaturationEffect { Saturation = 1.2f };
            // The more vivid picture can leave 0 to 1. The other looks' is clamped as it's drawn, before the tint goes over it.
            _clamped = new ColorMatrixEffect { Source = _vivid, ClampOutput = true };
            _face = new ColorMatrixEffect { Source = _clamped };
            // The light bitmap's blue is how dark the line is, its red how much light there is.
            _shade = new ColorMatrixEffect { ColorMatrix = new Matrix5x4 { M31 = -1, M32 = -1, M33 = -1, M44 = 1, M51 = 1, M52 = 1, M53 = 1 } };
            _gain = new ColorMatrixEffect { ColorMatrix = new Matrix5x4 { M11 = 1, M12 = 1, M13 = 1, M44 = 1 } };
            _dimmed = new ArithmeticCompositeEffect { Source1 = _face, Source2 = _shade, MultiplyAmount = 1, Source1Amount = 0, Source2Amount = 0 };
            // With g the light at a pixel (0 to 1): face + 0.413 g (face + 0.73) lifts what shows through, more the brighter it is.
            _lifted = new ArithmeticCompositeEffect
            {
                Source1 = _dimmed, Source2 = _gain, Source1Amount = 1, MultiplyAmount = 0.413f, Source2Amount = 0.413f * 0.73f, ClampOutput = true,
            };
            // face + 1.4 g (1 - face) stops at white, so the light fades out over a bright background. The darker of the two is drawn.
            _whitened = new ArithmeticCompositeEffect
            {
                Source1 = _dimmed, Source2 = _gain, Source1Amount = 1, MultiplyAmount = -1.4f, Source2Amount = 1.4f, ClampOutput = true,
            };
            _lit = new BlendEffect { Background = _lifted, Foreground = _whitened, Mode = BlendEffectMode.Darken };
            _coloured = new ColorMatrixEffect();
            _graphics = CanvasComposition.CreateCompositionGraphicsDevice(compositor, _device);
            _surface = _graphics.CreateDrawingSurface(new Windows.Foundation.Size(1, 1),
                Microsoft.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized, Microsoft.Graphics.DirectX.DirectXAlphaMode.Premultiplied);
            _brush = compositor.CreateSurfaceBrush(_surface);
            _brush.Stretch = CompositionStretch.Fill;
            _shape = compositor.CreateRoundedRectangleGeometry();
            _visual = compositor.CreateSpriteVisual();
            _visual.Brush = _brush;
            _visual.Opacity = 0; // until the first frame is drawn (see Appear)
            // Smooth rounded corners, unlike a clipped window's.
            _clip = compositor.CreateGeometricClip(_shape);
            _visual.Clip = _clip;
        }
        catch
        {
            DisposeDrawingResources();
            throw;
        }
    }

    /// <summary>
    /// Follows the island: its screen (<paramref name="monitor"/>, whose top-left is <paramref
    /// name="origin"/>), its bounds there (<paramref name="pill"/>, pixels), its size and corner
    /// radius in view pixels, and the look (blur in view pixels; refraction as the setting, 0 to 1;
    /// whether the edge catches the light), and album light's colour (the cover's, or null for none) with
    /// the cover's centre in view pixels.
    /// </summary>
    public void Update(nint monitor, PointInt32 origin, RectInt32 pill, Vector2 size, float radius, bool squareTop,
        float blur, float refraction, Windows.UI.Color tint, bool shine, ShineStyle style, Windows.UI.Color? album, Vector2 lamp)
    {
        if (_disposed || Failed) return;
        try
        {
            Visual.Size = size;
            // The docked island's top is the screen's edge: round only the bottom corners.
            _shape.Offset = new Vector2(0, squareTop ? -radius : 0);
            _shape.Size = new Vector2(size.X, size.Y + (squareTop ? radius : 0));
            _shape.CornerRadius = new Vector2(radius, radius);
            float scale = size.X > 0 ? pill.Width / size.X : 1;
            bool lifelike = shine && style == ShineStyle.Lifelike;
            // How far the edge looks inward, in view pixels. Lifelike's lens is sized by the island, and half the setting is its natural reach.
            float reach = lifelike ? (float)LiquidLens.LifelikeReach(size.X, size.Y) * refraction * 2 : refraction * 14;
            float band = lifelike ? (float)LiquidLens.LifelikeBand(size.X, size.Y) : 0;
            _look = new Look(new RectInt32(pill.X - origin.X, pill.Y - origin.Y, pill.Width, pill.Height), radius * scale, squareTop,
                blur * scale, reach * scale, tint, shine ? 1.5f * scale : 0, style, band * scale, scale,
                album is { } c ? Windows.UI.Color.FromArgb(255, Mix(c.R), Mix(c.G), Mix(c.B)) : null, lamp * scale);
            if (monitor != _monitor) Start(monitor);
            else if (_screen != null)
            {
                Draw(_screen, _look);
                Appear();
            }
        }
        catch (Exception e) { Fail(e); }
    }

    internal void Fail(Exception? e)
    {
        if (_disposed || Failed) return;
        Failed = true;
        // With no exception, Windows ended the capture: the screen went away, or went to sleep.
        Ended = e == null;
        if (!_sinceEnded || e != null && !_erredSinceEnded)
            Log.Write(e != null ? "liquid glass: " + e : "liquid glass: the screen's capture ended");
        if (e != null && _sinceEnded) _erredSinceEnded = true;
        if (Ended) _sinceEnded = true;
        StopLiving();
        Stop();
        _changed();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopLiving();
        Stop();
        DisposeDrawingResources();
    }

    static void DisposeOwned<T>(ref T resource) where T : class, IDisposable
    {
        var owned = resource;
        resource = null!;
        try { owned?.Dispose(); }
        catch (Exception) { /* keep releasing the other resources */ }
    }
}
