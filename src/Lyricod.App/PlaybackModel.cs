using System.Diagnostics;
using Lyricod.Core;
using Lyricod.Core.Romanization;
using Lyricod.Platform;
using Microsoft.UI.Dispatching;

namespace Lyricod;

/// <summary>
/// The one source of truth: follows the player through SMTC, keeps the playhead between reports,
/// loads lyrics when the song changes, and moves to each next line on a single timer. Lives on the
/// UI thread; <see cref="Changed"/> fires there.
/// </summary>
public sealed partial class PlaybackModel
{
    [Flags]
    public enum Change { None = 0, Track = 1, Lyrics = 2, Line = 4, Clock = 8, Artwork = 16, Diagnostics = 32, ArtworkWait = 64 }

    public event Action<Change>? Changed;

    public NowPlaying? NowPlaying { get; private set; }
    public Track? Track { get; private set; }
    /// <summary>Lyrics as shown: credits and pronunciation filtered by the settings.</summary>
    public Lyrics? Lyrics { get; private set; }
    public bool IsSearching { get; private set; }
    public bool IsMusicPlayer => MusicPlayers.IsMusicPlayer(NowPlaying?.AppId);
    public bool AutomaticLookupAllowed => new LyricsSearch(IsMusicPlayer, _settings.LookUpOtherPlayers).AutomaticLookupAllowed;
    SongState Recognition => SongRecognition.Classify(IsMusicPlayer, LyricsPinned, IsSearching, _allLyrics != null);
    public bool IsSong => Track != null && Recognition == SongState.Song;
    public bool IsNotSong => Track != null && Recognition == SongState.NotSong;
    public double? BestMatchScore { get; private set; }
    public int? CurrentIndex { get; private set; }
    public LyricLine? CurrentLine => CurrentIndex is int i && Lyrics is { } l ? l.Lines[i] : null;
    public bool IsPlaying => _playhead.IsPlaying;
    /// <summary>Changes whenever the playhead re-anchors; animations re-plan on it.</summary>
    public int ClockVersion => _playhead.Version;
    /// <summary>The last thing that went wrong, for diagnostics and the debug state file.</summary>
    public string? LastError
    {
        get => _lastError?.Message;
        private set
        {
            // Set off the UI thread too: the message and its time are read together.
            _lastError = value == null ? null : new(value, DateTime.UtcNow);
            if (value != null) Log.Write(value);
        }
    }
    volatile Fault? _lastError;
    sealed record Fault(string Message, DateTime At);
    /// <summary>This song's own offset, on top of the global one.</summary>
    public double SongOffset { get; private set; }
    /// <summary>The cover art (encoded image bytes), once the player hands it over.</summary>
    public byte[]? Artwork { get; private set; }
    /// <summary>The cover's dominant colour, tuned for black backgrounds.</summary>
    public Windows.UI.Color? ArtworkColor { get; private set; }
    /// <summary>The song's cover hasn't come yet, or not enough of it to tell, but still may: no <see cref="ArtworkColor"/> doesn't yet say the cover has none.</summary>
    public bool ArtworkPending => _artworkPendingSince != null;
    public (int Width, int Height)? ArtworkSize { get; private set; }
    /// <summary>Song length in seconds; 0 when the player doesn't say.</summary>
    public double Duration => NowPlaying?.Duration ?? 0;
    /// <summary>The player lets Lyricod move it to another point.</summary>
    public bool CanSeek => NowPlaying?.CanSeek == true;
    /// <summary>The player's own position (no offset), for progress bars.</summary>
    public double PlayerPosition => Math.Clamp(_playhead.RawPosition(Now), 0, Duration > 0 ? Duration : double.MaxValue);
    /// <summary>"Microsoft Edge", "Spotify"… for Settings.</summary>
    public string? PlayerName => NowPlaying is { } n ? PlayerNameOf(n.AppId) : null;
    /// <summary>The name of any player, by its app id: the followed one, the last one listened with, or another.</summary>
    public string PlayerNameOf(string appId) => PlayerApp.Name(appId,
        appId == NowPlaying?.AppId ? _playerPath : appId == _settings.LastPlayerId ? _settings.LastPlayerPath : "");
    public bool LyricsPinned => Track is { } track && _overrides[track].Lyrics != null;
    public int CachedSongs => _provider.CachedCount();
    public IReadOnlyList<string> PlayerIds => _media.AppIds;

    readonly DispatcherQueue _ui;
    readonly MediaSession _media;
    readonly LyricsProvider _provider;
    readonly Romanizer _romanizer;
    readonly TrackOverrides _overrides;
    readonly Settings _settings;
    readonly Playhead _playhead = new();
    readonly MediaClock _clock;
    readonly DispatcherQueueTimer _lineTimer;
    readonly DispatcherQueueTimer _safetyPoll;
    readonly DispatcherQueueTimer _artworkRetry;
    /// <summary>Reads a cover that came cut short again, 1.5 s on (see <see cref="LoadArtwork"/>).</summary>
    readonly DispatcherQueueTimer _artworkWait;
    bool _artworkWhole;
    /// <summary>When the song changed (<see cref="Now"/>), while its cover is waited for: covers come within a moment, so only this long.</summary>
    double? _artworkPendingSince;
    const double ArtworkPendingSeconds = 4;
    /// <summary>When the cover came cut short, waiting for it whole (<see cref="Environment.TickCount64"/>; 0 when not waiting).</summary>
    long _artworkCutSince;
    /// <summary>Everything the source returned, with pronunciation worked out.</summary>
    Lyrics? _allLyrics;
    CancellationTokenSource? _loading;
    int _artworkTries;
    /// <summary>The song's length was corrected after it started (and searched again with it).</summary>
    bool _lengthCorrected;
    bool _refreshing, _refreshAgain;
    bool _stopped;
    /// <summary>The file the followed player runs from, looked up when it appears; "" when its id doesn't lead to one.</summary>
    string _playerPath = "";

    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public PlaybackModel(DispatcherQueue ui, MediaSession media, LyricsProvider provider, Romanizer romanizer,
                         TrackOverrides overrides, Settings settings)
    {
        _ui = ui;
        _media = media;
        _provider = provider;
        _romanizer = romanizer;
        _romanizer.GroupJapaneseByWord = settings.RomajiByWord;
        SweepPainter.Smooth = settings.SmoothSweep;
        _overrides = overrides;
        _settings = settings;
        _clock = new MediaClock(_playhead);
        _lineTimer = ui.CreateTimer();
        _lineTimer.IsRepeating = false;
        _lineTimer.Tick += (_, _) => { try { Tick(); } catch (Exception e) { LastError = "line: " + e.Message; } };
        // Players report changes as they happen; this only catches a missed report.
        _safetyPoll = ui.CreateTimer();
        _safetyPoll.Interval = TimeSpan.FromSeconds(2);
        _safetyPoll.Tick += async (_, _) =>
        {
            try { await Refresh(); }
            catch (Exception e) { LastError = "refresh: " + e.Message; }
        };
        // Some players hand over the cover long after the song starts, when the first tries are spent:
        // ask once more a while in, if there's still none.
        _artworkRetry = ui.CreateTimer();
        _artworkRetry.Interval = TimeSpan.FromSeconds(20);
        _artworkRetry.IsRepeating = false;
        _artworkRetry.Tick += (_, _) => { if ((Artwork == null || !_artworkWhole) && NowPlaying is { } n) LoadArtwork(n.TrackId); };
        _artworkWait = ui.CreateTimer();
        _artworkWait.Interval = TimeSpan.FromSeconds(1.5);
        _artworkWait.IsRepeating = false;
        _artworkWait.Tick += (_, _) => { if (NowPlaying is { } n) LoadArtwork(n.TrackId); };
        _media.Changed += OnMediaChanged;
        _media.DetailsChanged += OnMediaDetailsChanged;
        _settings.PropertyChanged += OnSettingChanged;
        Changed += RememberPlayer;
        _media.Choice = _settings.PlayerChoice;
        ApplyOffset();
    }

    public async Task StartAsync()
    {
        await _media.StartAsync();
        await Refresh();
    }

    /// <summary>For quitting: stops following the player, stops the timers and raises <see cref="Changed"/> no more, so nothing runs against closed windows.</summary>
    public void Stop()
    {
        _stopped = true;
        Changed = null;
        _lineTimer.Stop();
        _safetyPoll.Stop();
        _artworkRetry.Stop();
        _artworkWait.Stop();
        _loading?.Cancel();
        _settings.PropertyChanged -= OnSettingChanged;
        _media.Changed -= OnMediaChanged;
        _media.DetailsChanged -= OnMediaDetailsChanged;
        _media.Dispose();
    }

    void Post(Action action) => _ui.TryEnqueue(() =>
    {
        try { if (!_stopped) action(); }
        catch (Exception e) { LastError = "display: " + e.Message; }
    });

    void OnMediaChanged() => Post(() => _ = Refresh());

    // A cover can arrive (or be corrected) well after the song starts: read it again each time.
    void OnMediaDetailsChanged() => Post(() => { if (NowPlaying is { } n) LoadArtwork(n.TrackId); });

    /// <summary>The lyric position (offset applied) now, or at a given steady-clock instant.</summary>
    public double Position(double? at = null) => _playhead.Position(at ?? Now);

    // ---- Following the player ----

    async Task Refresh()
    {
        // One read at a time; a change during a read triggers one more.
        if (_refreshing) { _refreshAgain = true; return; }
        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                Apply(await _media.ReadAsync());
            } while (_refreshAgain);
        }
        catch (Exception e) { LastError = "refresh: " + e.Message; }
        finally { _refreshing = false; }
    }

    void Apply(NowPlaying? now)
    {
        if (_stopped) return; // a read that finished after quitting
        var change = Change.None;
        if (now == null)
        {
            if (NowPlaying != null)
            {
                NowPlaying = null; Track = null; Lyrics = null; _allLyrics = null; CurrentIndex = null;
                Artwork = null; ArtworkColor = null; ArtworkSize = null; _artworkWhole = false; _artworkCutSince = 0;
                _artworkPendingSince = null;
                _loading?.Cancel();
                BestMatchScore = null;
                IsSearching = false; // the cancelled search won't say it's done
                SongOffset = 0; _playhead.Offset = _settings.Offset;
                _playhead.Anchor(0, Now, false);
                change = Change.Track | Change.Lyrics | Change.Line | Change.Clock | Change.Artwork;
            }
            _safetyPoll.Stop();
            _artworkRetry.Stop();
            _artworkWait.Stop();
            Finish(change);
            return;
        }

        bool trackChanged = now.TrackId != NowPlaying?.TrackId;
        // Each time the player appears, not only when another takes its place: it may have been updated into another folder.
        if (now.AppId != NowPlaying?.AppId) _playerPath = PlayerApp.RunningPath(now.AppId) ?? "";
        NowPlaying = now;
        var report = new MediaClockReport(now.Position, now.PositionAt, now.IsPlaying, now.HasTimeline);
        if (_clock.Apply(report, trackChanged, DateTimeOffset.Now, Now)) change |= Change.Clock;

        if (trackChanged)
        {
            Track = new Track { TrackId = now.TrackId, Title = now.Title, Artist = now.Artist, Album = now.Album, Duration = now.Duration };
            change |= Change.Track;
            // The last song's lyrics go first: the offset tells of a clock change, and with them still here a
            // video taking over from a song would be remembered as the player.
            LoadLyrics(Track, ignoreCache: false);
            ApplyOffset();
            Artwork = null; ArtworkColor = null; ArtworkSize = null; _artworkTries = 0;
            _artworkWhole = false; _artworkCutSince = 0;
            _artworkPendingSince = Now;
            _artworkWait.Stop();
            _artworkRetry.Stop();
            _artworkRetry.Start();
            _lengthCorrected = false;
            change |= Change.Artwork;
        }
        else if (Track is { } current && !_lengthCorrected && now.Duration > 0 && Math.Abs(now.Duration - current.Duration) > 2)
        {
            // Some players (QQ Music) report a new song with the last one's length for a moment.
            // The length helps pick the right lyrics, so search again with the real one, once.
            _lengthCorrected = true;
            _loading?.Cancel();
            Track = _provider.CorrectDuration(current, now.Duration, _overrides);
            change |= Change.Track;
            ApplyOffset();
            LoadLyrics(Track, ignoreCache: false);
        }
        // Browsers hand over the cover a moment after the song: ask again on the next few reports.
        if (Artwork == null && _artworkTries < 4) LoadArtwork(now.TrackId);
        // A song whose cover, or enough of it to tell its colour, hasn't come by now is taken to have none
        // (one that comes later still shows).
        // Checked here, not on a timer: a loaded song is read at least every two seconds.
        if (_artworkPendingSince is { } since && Now - since > ArtworkPendingSeconds)
        {
            _artworkPendingSince = null;
            // Its own change: the cover itself is as it was, and the windows showing it needn't draw it again.
            change |= Change.ArtworkWait;
        }
        // Polled whenever a song is loaded: a missed report (a player starting after loading)
        // mustn't leave the clock stopped.
        _safetyPoll.Start();
        Finish(change);
    }

    void Finish(Change change)
    {
        if (change != Change.None) Changed?.Invoke(change);
        Tick();
    }

    /// <summary>
    /// Keeps the player a song was last heard from, for opening it again: one that is playing, not one left
    /// paused, and never a web browser.
    /// </summary>
    void RememberPlayer(Change change)
    {
        if ((change & (Change.Track | Change.Lyrics | Change.Clock)) == 0 || !IsSong || !IsPlaying || NowPlaying is not { AppId: { Length: > 0 } id } || PlayerApp.IsBrowser(id)) return;
        // The path first: the tray panel looks at both when the id changes.
        _settings.LastPlayerPath = _playerPath;
        _settings.LastPlayerId = id;
    }

    // ---- Controls ----

    public void Seek(LyricLine line) => SeekPlayer(line.Start - _playhead.Offset);

    /// <summary>Moves the player to <paramref name="seconds"/> of its own time. Lyricod's clock
    /// moves there at once: some players report the new position only a second later.</summary>
    public async void SeekPlayer(double seconds)
    {
        try
        {
            double target = Math.Clamp(seconds, 0, Duration > 0 ? Duration : double.MaxValue);
            if (!await _media.Seek(target) || _stopped) return;
            _playhead.Anchor(target, Now, _playhead.IsPlaying);
            Finish(Change.Clock);
            await Refresh();
        }
        catch (Exception) { /* the player went away */ }
    }

    public Task PlayPause() => _media.PlayPause();
    public Task Next() => _media.Next();
    public Task Previous() => _media.Previous();
}
