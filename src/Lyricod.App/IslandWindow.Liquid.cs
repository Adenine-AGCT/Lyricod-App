using System.Numerics;
using Lyricod.Platform;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Hosting;
using Windows.Graphics;

namespace Lyricod;

/// <summary>
/// Lyricod Glass's liquid effect (see <see cref="LiquidGlass"/>): runs only while it's the chosen
/// effect and the island shows, not while the pointer hides it or it waits to be dragged.
/// </summary>
public sealed partial class IslandWindow
{
    /// <summary>How long the island shows in screenshots when asked (see <see cref="ShowInScreenshots"/>).</summary>
    public const int ScreenshotSeconds = 10;

    LiquidGlass? _liquid;
    DispatcherQueueTimer? _screenshotTimer;
    /// <summary>Tries the liquid glass again after Windows ended its capture (see <see cref="RetryLiquidLater"/>).</summary>
    DispatcherQueueTimer? _liquidRetry;
    /// <summary>Tries since the capture ended; back to 0 once the glass runs again.</summary>
    int _liquidRetries;
    /// <summary>The glass failed and hasn't run since: it's stopped then, which would otherwise read as never started.</summary>
    bool _liquidFailed;

    /// <summary>For diagnostics; null when liquid glass isn't the island's look.</summary>
    internal string? LiquidCaptureStatus => _liquid is { Failed: false }
        ? (_liquid.SessionExclusion ? $"session-only exclusion, island stays in recordings ({_liquid.ExclusionDetail})"
            : _liquid.Frozen ? "global exclusion fallback, frozen for a screenshot" : "global exclusion fallback")
        + "; " + _liquid.FrameDetail
        : !Glass || _settings.GlassEffect != GlassEffect.Liquid ? null
        : !LiquidGlass.IsSupported ? "not supported on this Windows"
        : _liquid == null && !_liquidFailed ? "off"
        : _liquidRetries > 0 ? $"failed, trying again (try {_liquidRetries})" : "failed";

    bool WantsLiquid => Glass && _settings.GlassEffect == GlassEffect.Liquid && LiquidGlass.IsSupported && !Movable;

    /// <summary>Starts, follows or stops the liquid glass; returns whether it's showing.</summary>
    bool ApplyLiquid()
    {
        try
        {
            bool on = WantsLiquid && _shown && !(_hovered && _hoverAction == IslandHover.Hide) && _liquid?.Failed != true;
            if (on)
            {
                if (_liquid == null)
                {
                    // Not built with the display off (a new song, the island coming up): tried as it comes on.
                    if (DisplayPower.Off)
                    {
                        _liquidRetries = Math.Max(_liquidRetries, 1);
                        return false;
                    }
                    // If it fails later (the graphics card reset, the screen went away), fall back to clear glass;
                    // once it has faded in, the pill's own fill underneath goes (see ApplyTheme).
                    LiquidGlass? created = null;
                    created = new LiquidGlass(ElementCompositionPreview.GetElementVisual(LiquidHost).Compositor, DispatcherQueue, _overlay.Handle,
                        () =>
                        {
                            try
                            {
                                DispatcherQueue.TryEnqueue(() =>
                                {
                                    try
                                    {
                                        if (_closed || !ReferenceEquals(_liquid, created)) return;
                                        if (created.Settled) { _liquidRetries = 0; _liquidFailed = false; }
                                        ApplyTheme();
                                    }
                                    catch (Exception) { StopLiquid(); }
                                });
                            }
                            catch (Exception) { StopLiquid(); }
                        });
                    created.FramesPerSecond = (int)_settings.FrameRate;
                    _liquid = created;
                    ElementCompositionPreview.SetElementChildVisual(LiquidHost, _liquid.Visual);
                }
                UpdateLiquid();
                if (!_liquid.Failed) return true;
            }
            if (_liquid is { Failed: true } failed)
            {
                _liquidFailed = true;
                if ((failed.Ended || _liquidRetries > 0) && WantsLiquid) RetryLiquidLater();
            }
            // Not wanted just now (the island hidden): off, whatever ended it before. Windows ends the capture whenever the display sleeps.
            else if (!on) _liquidFailed = false;
            StopLiquid();
            return false;
        }
        catch (Exception)
        {
            _liquidFailed = true;
            StopLiquid();
            return false;
        }
    }

    /// <summary>
    /// Lets screenshots, recordings and screen sharing see the liquid glass island for a few
    /// seconds. Meanwhile the glass keeps showing what was behind it instead of capturing, so it
    /// can't capture itself.
    /// </summary>
    public void ShowInScreenshots()
    {
        try
        {
            var liquid = _liquid;
            if (liquid?.ShowInScreenshots() != true) return;
            var oldTimer = _screenshotTimer;
            _screenshotTimer = null;
            try { oldTimer?.Stop(); } catch (Exception) { }
            var timer = DispatcherQueue.CreateTimer();
            int generation = liquid.Generation;
            timer.Interval = TimeSpan.FromSeconds(ScreenshotSeconds);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                try
                {
                    if (ReferenceEquals(_screenshotTimer, timer) && ReferenceEquals(_liquid, liquid) && liquid.IsCurrent(generation))
                        EndScreenshot();
                }
                catch (Exception) { StopLiquid(); }
            };
            _screenshotTimer = timer;
            timer.Start();
        }
        catch (Exception e) { _liquid?.Fail(e); }
    }

    /// <summary>Hides the island from capture again, then lets the glass follow what's behind it.</summary>
    void EndScreenshot()
    {
        try
        {
            _screenshotTimer?.Stop();
            if (_liquid == null) return;
            _liquid.EndScreenshot();
        }
        catch (Exception e) { _liquid?.Fail(e); }
    }

    /// <summary>
    /// After Windows ends the capture (screen asleep or gone), the glass is built again at 3 s,
    /// backing off to 30 s, until it runs or isn't wanted; not while the display is off. A failure
    /// with no ended capture before it isn't retried.
    /// </summary>
    void RetryLiquidLater()
    {
        if (_liquidRetry == null)
        {
            _liquidRetry = DispatcherQueue.CreateTimer();
            _liquidRetry.IsRepeating = false;
            _liquidRetry.Tick += (_, _) =>
            {
                try
                {
                    if (_closed) return;
                    if (!WantsLiquid) { _liquidRetries = 0; return; }
                    if (_liquid == null) ApplyTheme();
                }
                catch (Exception e) { Log.Write(e); }
            };
        }
        _liquidRetry.Interval = TimeSpan.FromSeconds(Math.Min(3 << Math.Min(_liquidRetries, 4), 30));
        _liquidRetries++;
        _liquidRetry.Stop();
        _liquidRetry.Start();
    }

    void StopLiquid()
    {
        var timer = _screenshotTimer;
        _screenshotTimer = null;
        try { timer?.Stop(); } catch (Exception) { }
        var liquid = _liquid;
        _liquid = null;
        if (liquid == null) return;
        try { ElementCompositionPreview.SetElementChildVisual(LiquidHost, null); } catch (Exception) { }
        try { liquid.Dispose(); } catch (Exception) { }
    }

    /// <summary>
    /// Where album light comes from, in view pixels on the pill: the small cover's centre, gliding to the big one's as the
    /// mini player opens; the pill's left end, half way down, with no cover laid out.
    /// </summary>
    Vector2 Lamp()
    {
        var small = Centre(ArtFrame);
        // The player's content goes before its height has shrunk: where its cover was is kept for the glide back.
        if (Expanded.Visibility == Microsoft.UI.Xaml.Visibility.Visible && Centre(BigArtFrame) is { } seen) _bigCover = seen;
        var big = _bigCover;
        if (small is not { } from) return big ?? new Vector2(0, (float)Pill.ActualHeight / 2);
        return big is { } to ? Vector2.Lerp(from, to, (float)PlayerOpen()) : from;
    }

    Vector2? _bigCover;

    Vector2? Centre(Microsoft.UI.Xaml.FrameworkElement cover)
    {
        if (cover.ActualWidth <= 0 || cover.ActualHeight <= 0) return null;
        var centre = cover.TransformToVisual(Pill).TransformPoint(new Windows.Foundation.Point(cover.ActualWidth / 2, cover.ActualHeight / 2));
        return new Vector2((float)centre.X, (float)centre.Y);
    }

    /// <summary>Keeps the liquid glass on what's behind the island as it moves, grows and changes look.</summary>
    void UpdateLiquid()
    {
        try
        {
            if (_liquid == null) return;
            var (left, top, width, height) = PillBounds();
            if (width <= 0 || height <= 0) return;
            var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            var screen = display.OuterBounds;
            _liquid.Update(Microsoft.UI.Win32Interop.GetMonitorFromDisplayId(display.DisplayId), new PointInt32(screen.X, screen.Y),
                new RectInt32((int)Math.Round(left), (int)Math.Round(top), (int)Math.Round(width), (int)Math.Round(height)),
                new Vector2((float)Pill.ActualWidth, (float)Pill.ActualHeight), (float)Pill.CornerRadius.BottomLeft, !Floating,
                blur: _settings.LiquidBlur / 100f * 16, refraction: _settings.LiquidRefraction / 100f, GlassTintColour(), shine: GlassLit, _settings.GlassShineStyle,
                album: _settings.GlassAlbumLight ? _albumLight : null, lamp: _settings.GlassAlbumLight && _albumLight != null ? Lamp() : default);
            UpdateLiquidLife();
        }
        catch (Exception e) { _liquid?.Fail(e); }
    }

    readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();

    /// <summary>Album light moves only while it's seen, music plays and Windows' animation effects are on (see <see cref="LiquidGlass.Live"/>).</summary>
    void UpdateLiquidLife()
    {
        if (_liquid == null) return;
        try
        {
            _liquid.Live = _settings.GlassAlbumLight && _albumLight != null && _shown && _model.IsPlaying && !DisplayPower.Off
                && _uiSettings.AnimationsEnabled;
        }
        catch (Exception e) { _liquid?.Fail(e); }
    }
}
