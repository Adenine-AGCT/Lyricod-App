using Lyricod.Platform;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;

namespace Lyricod;

public sealed partial class LyricsWindow
{
    void OnTranslation(object sender, RoutedEventArgs e) => _settings.ShowTranslations = !_settings.ShowTranslations;
    void OnPronunciation(object sender, RoutedEventArgs e) => _settings.ShowPronunciation = !_settings.ShowPronunciation;
    void OnChooseLyrics(object sender, RoutedEventArgs e) => _chooseLyrics();
    void OnPin(object sender, RoutedEventArgs e) => _settings.LyricsOnTop = !_settings.LyricsOnTop;

    void OnFullScreen(object sender, RoutedEventArgs e) => ToggleFullScreen();

    void ToggleFullScreen()
    {
        bool full = AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        if (!full) _spotBeforeFull = Spot();
        AppWindow.SetPresenter(full ? AppWindowPresenterKind.Overlapped : AppWindowPresenterKind.FullScreen);
    }

    void UpdateFullScreenIcon()
    {
        bool full = AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        FullScreenIcon.Glyph = full ? "\uE73F" : "\uE740"; // Back to window / Full screen
        TitleBar.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
    }

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.F11:
                ToggleFullScreen();
                e.Handled = true;
                break;
            case VirtualKey.Escape when AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen:
                AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// Space plays and pauses, and Left and Right go back and on 5 seconds, before a button sees them: one the
    /// mouse clicked, or the first one when the window opens, has the focus, and Space would press it. Only a
    /// button showing keyboard focus (reached with Tab) keeps Space, as anywhere else in Windows.
    /// </summary>
    void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        Wake();
        switch (e.Key)
        {
            // Alt+Space is the window's menu, Ctrl+Space and Shift+Space an input method's: not play or pause, and not
            // a press of any button either (after Alt+Space it never sees the key come up, and the next Space clicks it).
            case VirtualKey.Space when Modified():
                e.Handled = true;
                break;
            case VirtualKey.Space when !KeyboardFocusOnButton():
                if (!e.KeyStatus.WasKeyDown) _ = _model.PlayPause();
                e.Handled = true;
                break;
            case VirtualKey.Left or VirtualKey.Right when !Modified():
                if (_model.CanSeek && _model.Duration > 0) SeekBy(e.Key == VirtualKey.Left ? -5 : 5);
                e.Handled = true;
                break;
        }
    }

    bool KeyboardFocusOnButton() =>
        FocusManager.GetFocusedElement(Content.XamlRoot) is ButtonBase { FocusState: FocusState.Keyboard };

    static bool Modified() => Down(VirtualKey.Menu) || Down(VirtualKey.Control) || Down(VirtualKey.Shift);

    static bool Down(VirtualKey key) => (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    /// <summary>Where the arrows last asked to go, and when; whether the player has yet to be sent there.</summary>
    double? _seekTarget;
    double _seekAt;
    bool _seekWaits;

    /// <summary>
    /// From where the song is or, held down or pressed again within a second, from where the last press went, so
    /// the steps add up. The player is asked at most every 0.15 s (the timer's interval).
    /// </summary>
    void SeekBy(double seconds)
    {
        double now = PlaybackModel.Now;
        double from = _seekTarget is double last && now - _seekAt < 1 ? last : _model.PlayerPosition;
        // Not into the last second: the song would end under a held key.
        _seekTarget = Math.Clamp(from + seconds, 0, Math.Max(_model.Duration - 1, 0));
        _seekAt = now;
        if (_seekTimer.IsRunning) _seekWaits = true; else SendSeek();
    }

    void SendSeek()
    {
        _seekWaits = false;
        if (_seekTarget is not double target) return;
        _model.SeekPlayer(target);
        _seekTimer.Start();
    }

    /// <summary>Another song, or a line picked: the next arrow starts from where the song is.</summary>
    void ForgetSeek()
    {
        _seekTarget = null;
        _seekWaits = false;
        _seekTimer.Stop();
    }

    /// <summary>The pointer moved or a key was pressed: the controls show, and fade again once it rests (see UpdateControls).</summary>
    void Wake()
    {
        _idle.Stop();
        _idle.Start();
        if (_pointerIdle) { _pointerIdle = false; UpdateControls(); }
    }

    /// <summary>Keeps the toggle buttons showing the settings.</summary>
    void SyncButtons()
    {
        TranslationButton.Opacity = _settings.ShowTranslations ? 1 : 0.5;
        PronunciationButton.Opacity = _settings.ShowPronunciation ? 1 : 0.5;
        PinButton.Opacity = _settings.LyricsOnTop ? 1 : 0.5;
    }

    // ---- Where the window opens ----

    /// <summary>Where the window was before it went full screen. To Windows a full screen window is just one as
    /// big as the screen, so that's the place it keeps for it.</summary>
    WindowSpot? _spotBeforeFull;

    /// <summary>Where the window is, or would be if it weren't maximised or minimised.</summary>
    WindowSpot? Spot() =>
        Win32.NormalPlace(_hwnd) is var (x, y, width, height, dpi) ? new WindowSpot(x, y, width, height, dpi) : null;

    void SaveSpot()
    {
        if ((_spotBeforeFull ?? Spot()) is { } spot) _settings.LyricsWindowSpot = spot;
    }

    /// <summary>Puts the window where it was last closed, at the size it had; false with no such place saved.</summary>
    bool OpenAtSavedSpot()
    {
        if (_settings.LyricsWindowSpot is not { Width: > 0, Height: > 0, Dpi: > 0 } spot
            || !Win32.SetNormalPlace(_hwnd, spot.X, spot.Y, spot.Width, spot.Height)) return false;
        // Saved in pixels: on a screen with another scaling the window is as many view pixels again, not as many pixels.
        double k = (double)Win32.Dpi(_hwnd) / spot.Dpi;
        int width = (int)Math.Round(spot.Width * k), height = (int)Math.Round(spot.Height * k);
        var at = AppWindow.Position;
        if (k != 1)
        {
            // Windows put the saved size on a screen; this one may reach past it.
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            width = Math.Min(width, area.Width);
            height = Math.Min(height, area.Height);
            at = new PointInt32(Math.Clamp(at.X, area.X, area.X + area.Width - width), Math.Clamp(at.Y, area.Y, area.Y + area.Height - height));
        }
        AppWindow.MoveAndResize(new RectInt32(at.X, at.Y, width, height));
        return true;
    }

    /// <summary>Above other windows or not, as the pin says. Leaving full screen brings the presenter this is set on back.</summary>
    void ApplyOnTop()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = _settings.LyricsOnTop;
    }
}
