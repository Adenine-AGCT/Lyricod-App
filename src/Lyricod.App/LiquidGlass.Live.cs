using System.Diagnostics;
using Lyricod.Core;

namespace Lyricod;

/// <summary>Album light alive: the timer that redraws the glass while its glow breathes and wanders.</summary>
sealed partial class LiquidGlass
{
    // While music plays (see Live) the glow breathes: its strength and size swell and fade by these shares, once in so many seconds.
    const float BreatheSeconds = 6.2f, BreatheStrength = 0.2f, BreatheSize = 0.06f;
    // And it wanders: out from the cover toward the far end (a share of the way) and back, and up and down (a share of the
    // height), at two periods that don't line up, so the path doesn't repeat.
    const float DriftAcrossSeconds = 23f, DriftAcross = 0.6f, DriftDownSeconds = 14.3f, DriftDown = 0.3f;
    // How long it takes to come alive from the cover, or to settle back there on pause; and how often it's redrawn
    // meanwhile. The glow is wide and slow: at ten a second it moves under 3 px a step, and at thirty the glass cost
    // twice the GPU time.
    const float LiveEaseSeconds = 2.5f;
    const int LiveFramesPerSecond = 10;

    /// <summary>
    /// Album light breathes and wanders (the island shows, music plays, Windows' animations are on); otherwise it
    /// settles back on the cover and nothing ticks. The redraws come from a timer that exists only meanwhile, since
    /// capture frames come only when the screen behind changes.
    /// </summary>
    public bool Live
    {
        get => _live;
        set
        {
            if (_live == value || _disposed) return;
            _live = value;
            if (value && _life == 0) _clock = 0; // from the cover, still
            if (_liveTimer != null || Failed) return;
            var timer = _ui.CreateTimer();
            timer.Interval = LiveInterval;
            timer.IsRepeating = true;
            timer.Tick += (_, _) =>
            {
                try { if (ReferenceEquals(_liveTimer, timer)) Breathe(); }
                catch (Exception e) { Fail(e); }
            };
            _liveTimer = timer;
            _lastTick = Stopwatch.GetTimestamp();
            timer.Start();
        }
    }

    TimeSpan LiveInterval => TimeSpan.FromSeconds(1.0 / Math.Clamp(FramesPerSecond, 1, LiveFramesPerSecond));

    void Breathe()
    {
        if (_disposed || Failed) { StopLiving(); return; }
        long now = Stopwatch.GetTimestamp();
        // A stalled dispatcher doesn't make it jump; a tick that is merely late (the interval is 0.1 s) counts in full.
        float step = (float)Math.Min(Stopwatch.GetElapsedTime(_lastTick, now).TotalSeconds, 0.25);
        _lastTick = now;
        _clock += step;
        _life = Math.Clamp(_life + (_live ? step : -step) / LiveEaseSeconds, 0, 1);
        if (_look?.Light == null)
        {
            _life = 0;
            _live = false; // a colour coming back sets it again
        }
        bool rested = !_live && _life == 0;
        // A capture frame drawn just now already shows it.
        if (_screen != null && _look != null && (rested || Stopwatch.GetElapsedTime(_drawnAt, now) >= LiveInterval / 2)) Draw(_screen, _look);
        if (rested) StopLiving();
    }

    void StopLiving()
    {
        var timer = _liveTimer;
        _liveTimer = null;
        try { timer?.Stop(); } catch (Exception) { }
    }
}
