using System.Runtime.InteropServices;
using Lyricod.Core;
using Lyricod.Platform;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Dispatching;
using Windows.Graphics;
using Windows.Graphics.Capture;
using WinRT;

namespace Lyricod;

/// <summary>
/// The screen capture behind the glass: starting it on the island's display, the frames it sends, and
/// which of them is worth drawing.
/// </summary>
sealed partial class LiquidGlass
{
    /// <summary>The rate to ask for to get every frame: one no display reaches.</summary>
    public const int EveryFrame = 1000;

    /// <summary>How often the glass follows the screen at most, in frames a second (Lyricod Glass's refresh rate).</summary>
    public int FramesPerSecond
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (_session != null && !_disposed) RateLimited = LimitRate(_session, value);
            _still = 0;
            _resting = false;
            if (_liveTimer != null) _liveTimer.Interval = LiveInterval;
        }
    } = 30;

    void Start(nint monitor)
    {
        Stop();
        if (_disposed) return;
        int generation = Volatile.Read(ref _generation);
        _monitor = monitor;
        _item = ForMonitor(monitor);
        _itemClosed = (_, _) =>
        {
            try
            {
                if (!IsCurrent(generation)) return;
                _ui.TryEnqueue(() =>
                {
                    try { if (IsCurrent(generation)) Fail(null); }
                    catch (Exception) { }
                });
            }
            catch (Exception) { }
        };
        _item.Closed += _itemClosed;
        _poolSize = _item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, _poolSize);
        DispatcherQueueHandler drawNewest = () =>
        {
            try
            {
                if (!IsCurrent(generation)) return;
                Interlocked.CompareExchange(ref _pending, 0, generation);
                DrawNewest();
            }
            catch (Exception e) { if (IsCurrent(generation)) Fail(e); }
        };
        _frameArrived = (_, _) => OnFrameArrived(generation, drawNewest);
        _pool.FrameArrived += _frameArrived;
        _session = _pool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = false;
        Borderless(_session);
        RateLimited = LimitRate(_session, FramesPerSecond);
        _startStep = 0;
        Begin();
    }

    /// <summary>
    /// Starts the session capturing, step by step. Windows leaves a window out of capture only once
    /// it's on screen, and an exclusion set before that is ignored (the glass would capture itself
    /// into solid colour). So nothing starts until the island has been showing a moment.
    /// </summary>
    void Begin()
    {
        if (_session == null) return;
        if (_startStep == 2)
        {
            _session.StartCapture();
            return;
        }
        if (!Win32.IsWindowVisible(_window) || _startStep == 0)
        {
            _startStep = Win32.IsWindowVisible(_window) ? 1 : 0;
            Next(100);
            return;
        }
        nint native = ((IWinRTObject)_session).NativeObject.ThisPtr;
        if (DisplayCaptureExclusion.IsAvailable(native))
        {
            // Each frame says which capture configuration it made with; frames from before the one
            // that leaves the island out are left unused.
            _session.StartCapture();
            if (DisplayCaptureExclusion.TryExcludeWindow(native, _window, out ulong iteration))
            {
                _excludedFrom = iteration;
                _excludedAt = Environment.TickCount64;
                SessionExclusion = true;
                return;
            }
            // Capturing already: leave the island out of every capture, and skip frames until it's out.
            SetCaptureAffinity(Frozen ? Win32.WDA_NONE : Win32.WDA_EXCLUDEFROMCAPTURE);
            _skipUntil = Environment.TickCount64 + 400;
            return;
        }
        // Older Windows: the island goes out of every capture, which takes a moment. Capturing at
        // once could put the island inside its own glass, and on a still screen that frame stays
        // (no new ones until something changes), so capturing starts later.
        SetCaptureAffinity(Frozen ? Win32.WDA_NONE : Win32.WDA_EXCLUDEFROMCAPTURE);
        _startStep = 2;
        Next(400);
    }

    void Next(int milliseconds)
    {
        _startDelay.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _startDelay.Start();
    }

    /// <summary>Lets screenshots see the island by lifting its capture exclusion; not needed with session exclusion.</summary>
    public bool ShowInScreenshots()
    {
        if (_disposed || _session == null || SessionExclusion || Failed) return false;
        try
        {
            Frozen = true; // stop consuming frames before letting capture see this window
            SetCaptureAffinity(Win32.WDA_NONE);
            return true;
        }
        catch (Exception e) { Fail(e); return false; }
    }

    public void EndScreenshot()
    {
        if (_disposed || Failed) return;
        try
        {
            if (!SessionExclusion) SetCaptureAffinity(Win32.WDA_EXCLUDEFROMCAPTURE);
            Frozen = false;
        }
        catch (Exception e) { Fail(e); }
    }

    void SetCaptureAffinity(uint affinity)
    {
        // Never run live capture without an exclusion mechanism: the island would feed back into
        // itself. Failure takes the clear-glass fallback instead.
        if (_disposed) return;
        if (!Win32.SetWindowDisplayAffinity(_window, affinity))
            throw new InvalidOperationException("Could not set the island's capture affinity.");
        _ownsAffinity = affinity != Win32.WDA_NONE;
    }

    internal int Generation => Volatile.Read(ref _generation);

    internal bool IsCurrent(int generation) => !_disposed && !Failed && generation == Volatile.Read(ref _generation);

    /// <summary>Frames arrive on a capture thread; the newest is drawn on the UI thread.</summary>
    void OnFrameArrived(int generation, DispatcherQueueHandler drawNewest)
    {
        try
        {
            if (!IsCurrent(generation) || Interlocked.Exchange(ref _pending, generation) == generation) return;
            if (!_ui.TryEnqueue(drawNewest)) Interlocked.CompareExchange(ref _pending, 0, generation);
        }
        catch (Exception) { Interlocked.CompareExchange(ref _pending, 0, generation); }
    }

    /// <summary>
    /// Back to the full rate at once: another window came forward, and at the resting rate the glass
    /// would show what was there before for a moment longer than the screen does.
    /// </summary>
    public void Wake()
    {
        if (_disposed || Failed || _session == null) return;
        // Counted from here even when not resting: a rest about to begin would hold the new window's first frame back.
        _still = 0;
        if (!_resting) return;
        _resting = false;
        LimitRate(_session, FramesPerSecond);
    }

    void DrawNewest()
    {
        var pool = _pool!;
        Direct3D11CaptureFrame? newest = null;
        try
        {
            while (pool.TryGetNextFrame() is { } frame)
            {
                var previous = newest;
                newest = frame;
                previous?.Dispose();
            }
            if (newest == null) return;
            if (newest.ContentSize.Width != _poolSize.Width || newest.ContentSize.Height != _poolSize.Height)
            {
                // Return every checked-out surface before resizing the pool.
                _poolSize = newest.ContentSize;
                RetireFrame();
                DisposeOwned(ref newest);
                pool.Recreate(_device, Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, _poolSize);
                return;
            }
            if (Frozen || Environment.TickCount64 < _skipUntil) return;
            if (SessionExclusion && !LeavesIslandOut(newest)) return;
            RetireFrame();
            _screen = CanvasBitmap.CreateFromDirect3D11Surface(_device, newest.Surface);
            _frame = newest;
            newest = null; // owned by _frame now
            _frames++;
            if (_look == null) return;
            if (Unchanged(_screen, _look, out bool moved))
            {
                _same++;
                // A third of a second of frames; at a rate above the display's they come no faster than it shows them.
                if (RateLimited && !_resting && ++_still >= Math.Min(FramesPerSecond, 60) / 3)
                    _resting = LimitRate(_session!, StillFramesPerSecond);
                return;
            }
            // The island moving says nothing about the screen behind it, so the rest is taken up again
            // as soon as it stops; while it moves it comes over more of that screen, at the full rate.
            if (!moved) _still = 0;
            if (_resting)
            {
                _resting = false;
                LimitRate(_session!, FramesPerSecond);
            }
            Draw(_screen, _look);
            Appear();
        }
        catch (Exception e) { Fail(e); }
        finally { DisposeOwned(ref newest); }
    }

    /// <summary>
    /// Whether a frame was made once the session's exclusion took effect, by its capture
    /// configuration; where frames don't say, the first moment after setting it is left unused
    /// instead.
    /// </summary>
    bool LeavesIslandOut(Direct3D11CaptureFrame frame)
    {
        _newestIteration = DisplayCaptureExclusion.FrameIteration(((IWinRTObject)frame).NativeObject.ThisPtr);
        bool after = _newestIteration is { } iteration ? iteration >= _excludedFrom : Environment.TickCount64 - _excludedAt >= 300;
        if (!after) _earlyFrames++;
        return after;
    }

    internal string ExclusionDetail => SessionExclusion
        ? $"excluded from configuration {_excludedFrom}, newest frame from configuration {(_newestIteration is { } i ? i.ToString() : "unknown")}"
            + $", {_earlyFrames} earlier frame{(_earlyFrames == 1 ? "" : "s")} skipped"
        : "";

    internal string FrameDetail =>
        $"{_frames} frames, {_draws} drawn, {_same} unchanged ({(_unreadable ? "can't be read" : "read directly")})"
        + $", {(!RateLimited ? "no rate limit" : !_resting && FramesPerSecond >= EveryFrame ? "every frame" : $"at most {(_resting ? StillFramesPerSecond : FramesPerSecond)} a second")}";

    /// <summary>
    /// Whether the screen behind the island is as it was when the glass last drew from it: the
    /// island's part of the frame plus as far around it as the blur and bend reach, compared byte
    /// for byte. Reading that back costs far less than drawing, and it stops the glass redrawing
    /// itself (each redraw brings a new frame).
    /// </summary>
    bool Unchanged(CanvasBitmap screen, Look look, out bool moved)
    {
        moved = false;
        // Lifelike blurs before it bends, and bends inward: its edge reads outside the island only past the far side.
        float bend = look.Lifelike ? Math.Max(look.Refraction - Math.Min(look.Source.Width, look.Source.Height), 0) : look.Refraction;
        int margin = (int)Math.Ceiling(bend + 3 * look.Blur) + 2;
        var size = screen.SizeInPixels;
        int left = Math.Max(look.Source.X - margin, 0), top = Math.Max(look.Source.Y - margin, 0);
        int right = Math.Min(look.Source.X + look.Source.Width + margin, (int)size.Width);
        int bottom = Math.Min(look.Source.Y + look.Source.Height + margin, (int)size.Height);
        int width = right - left, height = bottom - top;
        if (width <= 0 || height <= 0) return false;
        int length = width * height * 4;
        if (_seeing.Length < length) _seeing = new byte[length + length / 4];
        if (!Read(screen, _seeing, length, left, top, width, height)) return false;
        moved = _hasSeen && (left != _seenFrom.X || top != _seenFrom.Y || width != _seenFrom.Width || height != _seenFrom.Height);
        bool same = _hasSeen && !moved && _seeing.AsSpan(0, length).SequenceEqual(_seen.AsSpan(0, length));
        (_seen, _seeing) = (_seeing, _seen);
        _seenFrom = new RectInt32(left, top, width, height);
        _hasSeen = true;
        return same;
    }

    /// <summary>
    /// Reads part of a frame into <paramref name="into"/>. If that fails the check is given up (and
    /// logged) and every frame is drawn.
    /// </summary>
    bool Read(CanvasBitmap screen, byte[] into, int length, int left, int top, int width, int height)
    {
        if (_unreadable) return false;
        try
        {
            screen.GetPixelBytes(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(into, 0, length),
                left, top, width, height);
            return true;
        }
        catch (Exception e)
        {
            _unreadable = true;
            Log.Write("liquid glass: a frame can't be read; every frame is drawn: " + e.Message);
            return false;
        }
    }

    void Stop()
    {
        try { _startDelay.Stop(); } catch (Exception) { }
        Interlocked.Increment(ref _generation);
        Interlocked.Exchange(ref _pending, 0);
        _monitor = 0;
        SessionExclusion = false;
        _excludedFrom = 0;
        _earlyFrames = 0;
        _newestIteration = null;
        _hasSeen = false;
        RateLimited = false;
        _still = 0;
        _resting = false;
        Frozen = false; // the old session's screenshot timer is retired too
        var item = _item;
        var closed = _itemClosed;
        _item = null;
        _itemClosed = null;
        if (item != null && closed != null)
            try { item.Closed -= closed; } catch (Exception) { }
        DisposeOwned(ref _session);
        var pool = _pool;
        _pool = null;
        var arrived = _frameArrived;
        _frameArrived = null;
        if (pool != null)
        {
            try { if (arrived != null) pool.FrameArrived -= arrived; } catch (Exception) { }
            DisposeOwned(ref pool);
        }
        RetireFrame();
        bool resetAffinity = _ownsAffinity;
        _ownsAffinity = false;
        if (resetAffinity)
            try { Win32.SetWindowDisplayAffinity(_window, Win32.WDA_NONE); } catch (Exception) { }
    }

    void RetireFrame()
    {
        try { _behind.Source = null; } catch (Exception) { }
        DisposeOwned(ref _screen);
        DisposeOwned(ref _frame);
    }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow([In] nint window, [In] ref Guid iid);
        nint CreateForMonitor([In] nint monitor, [In] ref Guid iid);
    }

    /// <summary>A capture item for a whole screen, which WinRT only offers through this COM interface.</summary>
    static GraphicsCaptureItem ForMonitor(nint monitor)
    {
        var interop = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem").AsInterface<IGraphicsCaptureItemInterop>();
        var iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"); // IGraphicsCaptureItem
        nint pointer = interop.CreateForMonitor(monitor, ref iid);
        try { return GraphicsCaptureItem.FromAbi(pointer); }
        finally { Marshal.Release(pointer); }
    }

    /// <summary>
    /// Asks Windows 11 not to outline the screen while capturing. The property is newer than the
    /// SDK Lyricod builds against, so it's set through its COM interface where Windows has it.
    /// </summary>
    static unsafe void Borderless(GraphicsCaptureSession session)
    {
        var iid = new Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE"); // IGraphicsCaptureSession3
        nint unknown = ((IWinRTObject)session).NativeObject.ThisPtr;
        if (Marshal.QueryInterface(unknown, in iid, out nint session3) != 0) return;
        try
        {
            // IUnknown (3) and IInspectable (3), then get_IsBorderRequired, put_IsBorderRequired.
            var put = (delegate* unmanaged[Stdcall]<nint, byte, int>)(*(void***)session3)[7];
            put(session3, 0);
        }
        finally { Marshal.Release(session3); }
    }

    /// <summary>Windows can pace the capture (see <see cref="LimitRate"/>): before 24H2 every frame comes whatever is asked.</summary>
    public static bool CanLimitRate => Environment.OSVersion.Version.Build >= 26100;

    /// <summary>
    /// Asks Windows for frames no more often than <paramref name="perSecond"/> times a second, so a
    /// screen that changes all the time (a video, a game) costs only that much. Newer than the SDK,
    /// like the border (24H2).
    /// </summary>
    static unsafe bool LimitRate(GraphicsCaptureSession session, int perSecond)
    {
        if (perSecond <= 0) return false;
        var iid = new Guid("67C0EA62-1F85-5061-925A-239BE0AC09CB"); // IGraphicsCaptureSession5
        nint unknown = ((IWinRTObject)session).NativeObject.ThisPtr;
        if (Marshal.QueryInterface(unknown, in iid, out nint session5) != 0) return false;
        try
        {
            // IUnknown (3) and IInspectable (3), then get_MinUpdateInterval, put_MinUpdateInterval (a TimeSpan: 100 ns units).
            var put = (delegate* unmanaged[Stdcall]<nint, long, int>)(*(void***)session5)[7];
            return put(session5, TimeSpan.FromSeconds(1.0 / perSecond).Ticks) >= 0;
        }
        finally { Marshal.Release(session5); }
    }
}
