using System.Diagnostics;
using System.Numerics;
using Lyricod.Core;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.UI.Composition;
using Microsoft.UI.Composition;

namespace Lyricod;

/// <summary>The drawing: what the capture saw, blurred, bent and lit into the island's background.</summary>
sealed partial class LiquidGlass
{
    // Album light's tuning: how far the light goes from white toward the cover's colour; the glow's strength at the cover
    // and half way out; its reach across (a share of the pill's width, at least so many view pixels) and down (a share of its height).
    const float LightMix = 0.8f, GlowCentre = 0.40f, GlowMiddle = 0.11f, GlowAcross = 0.46f, GlowLeast = 140, GlowDown = 1.25f;

    /// <summary>Fades the glass in with its first frame (see <see cref="Begin"/>) rather than all at once under lyrics that are already there.</summary>
    void Appear()
    {
        if (_appeared) return;
        _appeared = true;
        var compositor = _visual.Compositor;
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, 1, compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0), new Vector2(0.2f, 1)));
        fade.Duration = TimeSpan.FromSeconds(0.22);
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _visual.StartAnimation("Opacity", fade);
        batch.End();
        batch.Completed += (_, _) =>
        {
            try
            {
                if (_disposed) return;
                _visual.Opacity = 1;
                Settled = true;
                if (_sinceEnded)
                {
                    _sinceEnded = _erredSinceEnded = false;
                    Log.Write("liquid glass: following the screen again");
                }
                _changed();
            }
            catch (Exception) { }
        };
    }

    /// <summary>The part of the screen behind the island: bent at the edges, blurred, a little more vivid, tinted, lit.</summary>
    void Draw(CanvasBitmap screen, Look look)
    {
        _draws++;
        _drawnAt = Stopwatch.GetTimestamp();
        int width = look.Source.Width, height = look.Source.Height;
        if (width <= 0 || height <= 0) return;
        if (_surface.Size.Width != width || _surface.Size.Height != height)
            CanvasComposition.Resize(_surface, new Windows.Foundation.Size(width, height));
        _behind.Source = screen;
        _behind.TransformMatrix = Matrix3x2.CreateTranslation(-look.Source.X, -look.Source.Y);
        if (look.Lifelike)
        {
            DrawLifelike(width, height, look);
            return;
        }
        ICanvasImage image = _behind;
        if (look.Refraction > 0)
        {
            _bend.Source = image;
            _bend.Displacement = Lens(width, height, look.Radius, look.SquareTop);
            _bend.Amount = look.Refraction * 2; // the map's full swing is half the amount each way
            image = _bend;
        }
        if (look.Blur > 0)
        {
            _blur.Source = image;
            _blur.BlurAmount = look.Blur;
            image = _blur;
        }
        _vivid.Source = image;
        using var session = CanvasComposition.CreateDrawingSession(_surface);
        session.Clear(Microsoft.UI.Colors.Transparent);
        session.DrawImage(_vivid);
        session.FillRectangle(0, 0, width, height, look.Tint);
        Glow(session, width, height, look);
        if (look.Shine <= 0) return;
        var light = Light(width, height, look.Radius, look.SquareTop, look.Shine, look.Style);
        if (look.Light == null)
        {
            session.DrawImage(light);
            return;
        }
        // White light, and Soft's black shade, premultiplied: multiplying its colour keeps the shade black.
        var (r, g, b) = Levels(look);
        _coloured.Source = light;
        _coloured.ColorMatrix = new Matrix5x4 { M11 = r, M22 = g, M33 = b, M44 = 1 };
        session.DrawImage(_coloured);
    }

    /// <summary>
    /// Lifelike's glass, drawn as one image: blurred before it's bent, so what the edge squeezes stays sharp, and
    /// tinted inside the image, since its dark line and light change what shows through instead of covering it.
    /// </summary>
    void DrawLifelike(int width, int height, Look look)
    {
        ICanvasImage image = _behind;
        if (look.Blur > 0)
        {
            _blur.Source = image;
            _blur.BlurAmount = look.Blur;
            image = _blur;
        }
        if (look.Refraction > 0)
        {
            _bend.Source = image;
            _bend.Displacement = Lens(width, height, look.Radius, look.SquareTop, look.Band);
            _bend.Amount = look.Refraction * 2;
            image = _bend;
        }
        _vivid.Source = image;
        float tint = look.Tint.A / 255f;
        _face.ColorMatrix = new Matrix5x4
        {
            M11 = 1 - tint, M22 = 1 - tint, M33 = 1 - tint, M44 = 1,
            M51 = tint * look.Tint.R / 255f, M52 = tint * look.Tint.G / 255f, M53 = tint * look.Tint.B / 255f,
        };
        var light = Light(width, height, look.Radius, look.SquareTop, look.Scale, look.Style);
        _shade.Source = light;
        _gain.Source = light;
        // The light bitmap's red, in album light's colour: what shows through is lifted toward it.
        var (r, g, b) = Levels(look);
        _gain.ColorMatrix = new Matrix5x4 { M11 = r, M12 = g, M13 = b, M44 = 1 };
        using var session = CanvasComposition.CreateDrawingSession(_surface);
        session.Clear(Microsoft.UI.Colors.Transparent);
        session.DrawImage(_lit);
        Glow(session, width, height, look);
    }

    static byte Mix(byte level) => (byte)Math.Round(255 + LightMix * (level - 255));

    /// <summary>The edge light's colour, 0 to 1: album light's, or white.</summary>
    static (float R, float G, float B) Levels(Look look) =>
        look.Light is { } c ? (c.R / 255f, c.G / 255f, c.B / 255f) : (1, 1, 1);

    /// <summary>Album light's glow, spreading from the cover over the glass, added to what's drawn.</summary>
    void Glow(CanvasDrawingSession session, int width, int height, Look look)
    {
        if (look.Light is not { } colour) return;
        if (_glow == null || !_glowFor.Equals(colour))
        {
            DisposeOwned(ref _glow);
            // Made at its strongest breath; at rest its opacity brings it to the glow's own strength.
            _glow = new CanvasRadialGradientBrush(_device, new CanvasGradientStop[]
            {
                new() { Position = 0, Color = Faded(colour, GlowCentre * (1 + BreatheStrength)) },
                new() { Position = 0.5f, Color = Faded(colour, GlowMiddle * (1 + BreatheStrength)) },
                new() { Position = 1, Color = Faded(colour, 0) },
            });
            _glowFor = colour;
        }
        float life = _life * _life * (3 - 2 * _life);
        float breath = life * MathF.Sin(MathF.Tau * (float)(_clock / BreatheSeconds));
        _glow.Opacity = (1 + BreatheStrength * breath) / (1 + BreatheStrength);
        _glow.Center = Wander(look.Lamp, width, height, life);
        _glow.RadiusX = Math.Max(GlowAcross * width, GlowLeast * look.Scale) * (1 + BreatheSize * breath);
        _glow.RadiusY = GlowDown * height * (1 + BreatheSize * breath);
        session.Blend = CanvasBlend.Add;
        session.FillRectangle(0, 0, width, height, _glow);
        session.Blend = CanvasBlend.SourceOver;
    }

    /// <summary>Where the glow is: from the cover out toward the far end and back, rising and falling as it goes.</summary>
    Vector2 Wander(Vector2 lamp, int width, int height, float life)
    {
        if (life <= 0) return lamp;
        float far = lamp.X < width / 2f ? width - lamp.X : -lamp.X;
        float across = (1 - MathF.Cos(MathF.Tau * (float)(_clock / DriftAcrossSeconds))) / 2;
        float down = MathF.Sin(MathF.Tau * (float)(_clock / DriftDownSeconds));
        var at = lamp + life * new Vector2(DriftAcross * far * across, DriftDown * height * down);
        return new Vector2(at.X, Math.Clamp(at.Y, 0, height));
    }

    static Windows.UI.Color Faded(Windows.UI.Color c, float alpha) => Windows.UI.Color.FromArgb((byte)Math.Round(255 * alpha), c.R, c.G, c.B);

    /// <summary>The lens map (see <see cref="LiquidLens"/>), made again only when the island's shape changes. With a <paramref name="band"/> (pixels) it's Lifelike's.</summary>
    CanvasBitmap Lens(int width, int height, float radius, bool squareTop, float band = 0)
    {
        if (_lens != null && _lensFor == (width, height, radius, squareTop, band)) return _lens;
        DisposeOwned(ref _lens);
        _lens = band > 0
            ? CanvasBitmap.CreateFromBytes(_device, LiquidLens.LifelikeMap(width, height, radius, squareTop, band), width, height,
                Windows.Graphics.DirectX.DirectXPixelFormat.R16G16B16A16UIntNormalized)
            : CanvasBitmap.CreateFromBytes(_device, LiquidLens.Map(width, height, radius, squareTop), width, height,
                Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized);
        _lensFor = (width, height, radius, squareTop, band);
        return _lens;
    }

    /// <summary>
    /// The light along the edge (see <see cref="LiquidLens.Light"/>), made again only when the island's shape or the 3D look changes.
    /// Lifelike's also holds its dark line, and its <paramref name="size"/> is the scale where the others' is the line's width.
    /// </summary>
    CanvasBitmap Light(int width, int height, float radius, bool squareTop, float size, ShineStyle style)
    {
        if (_light != null && _lightFor == (width, height, radius, squareTop, size, style)) return _light;
        DisposeOwned(ref _light);
        _light = CanvasBitmap.CreateFromBytes(_device,
            style == ShineStyle.Lifelike ? LiquidLens.LifelikeLight(width, height, radius, squareTop, size) : LiquidLens.Light(width, height, radius, squareTop, size, style),
            width, height, Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized);
        _lightFor = (width, height, radius, squareTop, size, style);
        return _light;
    }

    void DisposeDrawingResources()
    {
        DisposeOwned(ref _visual);
        DisposeOwned(ref _clip);
        DisposeOwned(ref _brush);
        DisposeOwned(ref _shape);
        DisposeOwned(ref _glow);
        DisposeOwned(ref _coloured);
        DisposeOwned(ref _lit);
        DisposeOwned(ref _whitened);
        DisposeOwned(ref _lifted);
        DisposeOwned(ref _dimmed);
        DisposeOwned(ref _gain);
        DisposeOwned(ref _shade);
        DisposeOwned(ref _face);
        DisposeOwned(ref _clamped);
        DisposeOwned(ref _vivid);
        DisposeOwned(ref _blur);
        DisposeOwned(ref _bend);
        DisposeOwned(ref _behind);
        DisposeOwned(ref _lens);
        DisposeOwned(ref _light);
        DisposeOwned(ref _surface);
        DisposeOwned(ref _graphics);
    }
}
