using Lyricod.Core;
using Lyricod.Core.Fonts;
using Lyricod.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Lyricod;

public sealed partial class SettingsWindow
{
    void General()
    {
        var startup = Switch(Startup.IsEnabled);
        startup.Toggled += (_, _) =>
        {
            if (startup.IsOn != Startup.IsEnabled && !Startup.Set(startup.IsOn)) startup.IsOn = Startup.IsEnabled;
        };
        Card(L.Get("OpenAtStartup"), L.Get("OpenAtStartupDetail"), startup);
        Card(L.Get("AnimationLabel"), L.Get("AnimationDetail"), Choice(nameof(Settings.FrameRate), () => _settings.FrameRate, v => _settings.FrameRate = v,
            (FrameRate.BatterySaver, L.Get("FrameRateLow")), (FrameRate.Balanced, L.Get("FrameRateBalanced")), (FrameRate.Smooth, L.Get("FrameRateSmooth"))));
        // Each language in its own name, so it can be found whatever is showing.
        Card(L.Get("LanguageLabel"), null, Choice(nameof(Settings.Language), () => _settings.Language, v => _settings.Language = v,
            ("", L.Get("LanguageSystem")), ("en-US", "English"), ("zh-Hans", "简体中文")));
        // A new language, and a new font on Lyricod's own text, show after a restart.
        var restart = new Button { Content = L.Get("RestartNow"), Style = Style("AccentButtonStyle") };
        restart.Click += (_, _) => Restart?.Invoke();
        var restartCard = new Border { Style = Style("Card"), Child = RestartRow(restart) };
        void SyncRestart() => restartCard.Visibility = _settings.Language != L.Language || Fonts.AppNeedsRestart ? Visibility.Visible : Visibility.Collapsed;
        Watch(nameof(Settings.Language), SyncRestart);
        FontPicker(SyncRestart);
        SyncRestart();
        Page.Children.Add(restartCard);

        Heading(L.Get("PlayerHeading"));
        // Whichever is playing, or one player always: those Windows knows about now, and the saved one.
        var players = new List<(string, string)> { ("auto", L.Get("FollowAuto")) };
        foreach (var id in _model.PlayerIds.Append(_settings.PlayerChoice).Where(id => id != "auto").Distinct())
            players.Add((id, _model.PlayerNameOf(id)));
        Card(L.Get("FollowLabel"), L.Get("FollowDetail"), Choice(nameof(Settings.PlayerChoice), () => _settings.PlayerChoice, v => _settings.PlayerChoice = v, [.. players]));
        Card(L.Get("OpenPlayerAtStart"), L.Get("OpenPlayerAtStartDetail"), Toggle(nameof(Settings.OpenPlayerAtStart), () => _settings.OpenPlayerAtStart, v => _settings.OpenPlayerAtStart = v));
        var song = Value();
        var player = Value();
        _songWatchers.Add(() =>
        {
            song.Text = _model.Track is { } t ? $"{t.Title} — {t.Artist}" : L.Get("NothingPlaying");
            player.Text = _model.PlayerName ?? "—";
        });
        Card(L.Get("NowPlayingLabel"), null, song);
        Card(L.Get("PlayerLabel"), null, player);
        Note(L.Get("PlayerNote"));
        NeteaseSyncSection();
        Refresh();
    }

    void Desktop()
    {
        Card(L.Get("ShowDesktopLyrics"), null, Toggle(nameof(Settings.ShowDesktopLyrics), () => _settings.ShowDesktopLyrics, v => _settings.ShowDesktopLyrics = v));
        var reset = new Button { Content = L.Get("ResetPosition") };
        reset.Click += (_, _) => { _settings.DesktopX = null; _settings.DesktopY = null; };
        Card(L.Get("PositionLabel"), L.Get("MoveDesktopDetail"), reset);
        Card(L.Get("ForceOnTop"), L.Get("DesktopForceOnTopDetail"), Toggle(nameof(Settings.DesktopForceOnTop),
            () => _settings.DesktopForceOnTop, v => _settings.DesktopForceOnTop = v));

        Heading(L.Get("AppearanceHeading"));
        Card(L.Get("TextSize"), null, TextSize());
        Card(L.Get("SungColour"), null, Colours());
        Card(L.Get("LayoutLabel"), L.Get("LayoutDetail"), Layout(nameof(Settings.SecondLine), () => _settings.SecondLine, v => _settings.SecondLine = v, rows: 2));
    }

    void Island()
    {
        Card(L.Get("ShowIsland"), L.Get("ShowIslandDetail"), Toggle(nameof(Settings.ShowIsland), () => _settings.ShowIsland, v => _settings.ShowIsland = v));

        // How it looks first, then where it sits and how it reacts, then what it shows.
        Heading(L.Get("StyleHeading"));
        Card(L.Get("IslandTheme"), L.Get("IslandThemeDetail"), Choice(nameof(Settings.IslandTheme), () => _settings.IslandTheme, v => _settings.IslandTheme = v,
            (IslandTheme.Classic, L.Get("IslandThemeClassic")), (IslandTheme.Glass, L.Get("IslandThemeGlass"))));
        // Lyricod Glass's own settings, there while it's the theme.
        var glass = Fold(L.Get("FoldGlass"), null, GlassSettings);
        void SyncGlass() => glass.Visibility = _settings.IslandTheme == IslandTheme.Glass ? Visibility.Visible : Visibility.Collapsed;
        Watch(nameof(Settings.IslandTheme), SyncGlass);
        SyncGlass();
        Card(L.Get("IslandSize"), null, Choice(nameof(Settings.IslandSize), () => _settings.IslandSize, v => _settings.IslandSize = v,
            (IslandSize.Small, L.Get("SizeSmall")), (IslandSize.Medium, L.Get("SizeMedium")),
            (IslandSize.Large, L.Get("SizeLarge")), (IslandSize.ExtraLarge, L.Get("SizeExtraLarge"))));
        Card(L.Get("AlbumColour"), L.Get("AlbumColourDetail"), Toggle(nameof(Settings.IslandAlbumColour), () => _settings.IslandAlbumColour, v => _settings.IslandAlbumColour = v));
        var colours = new ContentControl
        {
            Content = Colours(nameof(Settings.IslandColor), () => _settings.IslandColor, v => _settings.IslandColor = v),
        };
        void SyncColours() => colours.IsEnabled = !_settings.IslandAlbumColour;
        Watch(nameof(Settings.IslandAlbumColour), SyncColours);
        SyncColours();
        Card(L.Get("IslandColour"), null, colours);
        Card(L.Get("AccentAll"), L.Get("AccentAllDetail"), Toggle(nameof(Settings.IslandAccentAll), () => _settings.IslandAccentAll, v => _settings.IslandAccentAll = v));
        Card(L.Get("AudioBars"), L.Get("AudioBarsDetail"), Toggle(nameof(Settings.IslandAudioBars), () => _settings.IslandAudioBars, v => _settings.IslandAudioBars = v));

        Heading(L.Get("IslandBehaviourHeading"));
        Card(L.Get("IslandStyle"), L.Get("IslandStyleDetail"), Choice(nameof(Settings.IslandStyle), () => _settings.IslandStyle, v => _settings.IslandStyle = v,
            (IslandStyle.Default, L.Get("IslandStyleTop")), (IslandStyle.Floating, L.Get("IslandStyleFloating"))));
        // Only a floating island can be moved, so only it has these.
        var floating = Fold(L.Get("FoldFloating"), null, () =>
        {
            var resetIsland = new Button { Content = L.Get("ResetIslandPosition") };
            resetIsland.Click += (_, _) => { _settings.IslandX = null; _settings.IslandY = null; CancelMoveIsland?.Invoke(); };
            // An island that hides under the pointer has nothing to drag it by until this is pressed.
            var move = new Button { Content = L.Get("MoveIsland") };
            move.Click += (_, _) => MoveIsland?.Invoke();
            var how = Card(L.Get("PositionLabel"), "", Row(move, resetIsland))!;
            // What moves it goes by what the pointer does to it.
            void SyncMove()
            {
                move.Visibility = _settings.IslandHover == IslandHover.Hide ? Visibility.Visible : Visibility.Collapsed;
                how.Text = L.Get(_settings.IslandHover switch
                {
                    IslandHover.Hide => "MoveIslandByButtonDetail",
                    IslandHover.Nothing => "MoveIslandByHandleDetail",
                    _ => "MoveIslandByPlayerDetail",
                });
            }
            Watch(nameof(Settings.IslandHover), SyncMove);
            SyncMove();
        });
        void SyncFloating() => floating.Visibility = _settings.IslandStyle == IslandStyle.Floating ? Visibility.Visible : Visibility.Collapsed;
        Watch(nameof(Settings.IslandStyle), SyncFloating);
        SyncFloating();
        var hoverDetail = Card(L.Get("OnHover"), L.Get("HoverByDirectionDetail"), Choice(nameof(Settings.IslandHover), () => _settings.IslandHover, v => _settings.IslandHover = v,
            (IslandHover.Expand, L.Get("HoverExpand")), (IslandHover.Hide, L.Get("HoverHide")), (IslandHover.Nothing, L.Get("HoverNothing")),
            (IslandHover.ByDirection, L.Get("HoverByDirection"))))!;
        // The line under it explains the gesture, only while "by direction" is chosen. The docked
        // island only pulls down; a floating one pulls the way its mini player opens.
        void SyncHoverDetail()
        {
            hoverDetail.Visibility = _settings.IslandHover == IslandHover.ByDirection ? Visibility.Visible : Visibility.Collapsed;
            hoverDetail.Text = L.Get(_settings.IslandStyle == IslandStyle.Floating ? "HoverByDirectionFloatingDetail" : "HoverByDirectionDetail");
        }
        Watch(nameof(Settings.IslandHover), SyncHoverDetail);
        Watch(nameof(Settings.IslandStyle), SyncHoverDetail);
        SyncHoverDetail();
        Card(L.Get("HideWhenPaused"), L.Get("HideWhenPausedDetail"), Toggle(nameof(Settings.IslandHideWhenPaused),
            () => _settings.IslandHideWhenPaused, v => _settings.IslandHideWhenPaused = v));
        Card(L.Get("ForceOnTop"), L.Get("IslandForceOnTopDetail"), Toggle(nameof(Settings.IslandForceOnTop),
            () => _settings.IslandForceOnTop, v => _settings.IslandForceOnTop = v));

        Heading(L.Get("TextHeading"));
        Card(L.Get("LayoutLabel"), null, Layout(nameof(Settings.IslandSecondLine), () => _settings.IslandSecondLine, v => _settings.IslandSecondLine = v, rows: 1));
        Fold(L.Get("FoldText"), null, () =>
        {
            Card(L.Get("IslandMaxWidth"), L.Get("IslandMaxWidthDetail"), Choice(nameof(Settings.IslandMaxTextWidth),
                () => _settings.IslandMaxTextWidth, v => _settings.IslandMaxTextWidth = v,
                (320, L.Get("IslandWidthNarrow")), (460, L.Get("IslandWidthStandard")), (600, L.Get("IslandWidthWide"))));
            Card(L.Get("FontWeight"), null, Choice(nameof(Settings.IslandWeight), () => _settings.IslandWeight, v => _settings.IslandWeight = v,
                (IslandWeight.Regular, L.Get("WeightRegular")), (IslandWeight.Medium, L.Get("WeightMedium")), (IslandWeight.Semibold, L.Get("WeightSemibold")),
                (IslandWeight.Bold, L.Get("WeightBold")), (IslandWeight.Heavy, L.Get("WeightHeavy"))));
            Card(L.Get("SungLyrics"), null, Effect(nameof(Settings.IslandEffect), () => _settings.IslandEffect, v => _settings.IslandEffect = v));
            Card(L.Get("NextLine"), null, Choice(nameof(Settings.IslandTransition), () => _settings.IslandTransition, v => _settings.IslandTransition = v,
                (LineTransition.Instant, L.Get("TransitionInstant")), (LineTransition.Slide, L.Get("TransitionSlide")), (LineTransition.Fade, L.Get("TransitionFade"))));
        });
    }

    /// <summary>The 3D effect's choices, in the list's order.</summary>
    enum Shine { Off, Bright, Soft, Lifelike }

    void GlassSettings()
    {
        // Clear, frosted or liquid (each says what it costs, and where it can't run).
        var effectDetail = Card(L.Get("GlassEffect"), "", Choice(nameof(Settings.GlassEffect), () => _settings.GlassEffect, v => _settings.ChooseGlassEffect(v),
            (GlassEffect.Clear, L.Get("GlassEffectClear")), (GlassEffect.Frosted, L.Get("GlassEffectFrosted")), (GlassEffect.Liquid, L.Get("GlassEffectLiquid"))))!;
        // The 3D effect is the liquid glass's: it lights the edge its lens bends. Off, or on in one of its looks.
        Shine ShineNow() => !_settings.GlassShine ? Shine.Off : _settings.GlassShineStyle switch
        {
            ShineStyle.Soft => Shine.Soft,
            ShineStyle.Lifelike => Shine.Lifelike,
            _ => Shine.Bright,
        };
        ComboBox? shineBox = null;
        TextBlock? shineDetail = null;
        // Turning it on sets two settings; the list waits for both, or it would show Off for a moment.
        bool setting = false;
        void SyncShine()
        {
            if (setting || shineBox == null || shineDetail == null) return;
            shineBox.SelectedIndex = (int)ShineNow();
            shineDetail.Text = L.Get("GlassShine" + ShineNow() + "Detail");
        }
        void SetShine(Shine v)
        {
            setting = true;
            _settings.ChooseGlassShine(v switch
            {
                Shine.Off => null,
                Shine.Soft => ShineStyle.Soft,
                Shine.Lifelike => ShineStyle.Lifelike,
                _ => ShineStyle.Bright,
            });
            setting = false;
            SyncShine();
        }
        shineBox = Choice(nameof(Settings.GlassShine), ShineNow, SetShine,
            (Shine.Off, L.Get("GlassShineOff")), (Shine.Bright, L.Get("GlassShineBright")), (Shine.Soft, L.Get("GlassShineSoft")),
            (Shine.Lifelike, L.Get("GlassShineLifelike")));
        var shine = new ContentControl { Content = shineBox };
        shineDetail = Card(L.Get("GlassShine"), "", shine);
        Watch(nameof(Settings.GlassShine), SyncShine);
        Watch(nameof(Settings.GlassShineStyle), SyncShine);
        SyncShine();
        Card(L.Get("GlassTint"), null, Choice(nameof(Settings.GlassTint), () => _settings.GlassTint, v => _settings.GlassTint = v,
            (GlassTint.Neutral, L.Get("GlassTintNeutral")), (GlassTint.Album, L.Get("GlassTintAlbum")), (GlassTint.Light, L.Get("GlassTintLight"))));
        var albumLight = new ContentControl
        {
            Content = Toggle(nameof(Settings.GlassAlbumLight), () => _settings.GlassAlbumLight, v => _settings.GlassAlbumLight = v),
        };
        Card(L.Get("GlassAlbumLight"), L.Get("GlassAlbumLightDetail"), albumLight);
        Card(L.Get("GlassTransparency"), null,
            Percent(L.Get("GlassTransparency"), nameof(Settings.GlassTransparency), () => _settings.GlassTransparency, v => _settings.GlassTransparency = v, 10, 90));
        var liquidBlur = new ContentControl { Content = Percent(L.Get("LiquidBlur"), nameof(Settings.LiquidBlur), () => _settings.LiquidBlur, v => _settings.LiquidBlur = v, 0, 100) };
        var refraction = new ContentControl
        {
            Content = Percent(L.Get("LiquidRefraction"), nameof(Settings.LiquidRefraction), () => _settings.LiquidRefraction, v => _settings.LiquidRefraction = v, 0, 100),
        };
        Card(L.Get("LiquidBlur"), null, liquidBlur);
        Card(L.Get("LiquidRefraction"), null, refraction);
        // Not offered where Windows can't pace the capture: every frame comes there whatever is chosen.
        ContentControl? rate = null;
        if (LiquidGlass.CanLimitRate)
        {
            rate = new ContentControl
            {
                Content = Choice(nameof(Settings.GlassRate), () => _settings.GlassRate, v => _settings.GlassRate = v,
                    (15, L.Get("GlassRate15")), (30, L.Get("GlassRate30")), (60, L.Get("GlassRate60")), (120, L.Get("GlassRate120")), (0, L.Get("GlassRateEvery"))),
            };
            Card(L.Get("GlassRate"), L.Get("GlassRateDetail"), rate);
        }
        var screenshot = new ContentControl { Content = ScreenshotButton() };
        void SyncEffect()
        {
            var effect = _settings.GlassEffect;
            bool supported = effect switch
            {
                GlassEffect.Frosted => FrostedBackdrop.IsSupported,
                GlassEffect.Liquid => LiquidGlass.IsSupported,
                _ => true,
            };
            effectDetail.Text = effect switch
            {
                GlassEffect.Frosted => L.Get("GlassEffectFrostedDetail"),
                GlassEffect.Liquid => L.Get("GlassEffectLiquidDetail"),
                _ => L.Get("GlassEffectClearDetail"),
            } + (supported ? "" : " " + L.Get("GlassEffectUnsupported"));
            liquidBlur.IsEnabled = refraction.IsEnabled = shine.IsEnabled = albumLight.IsEnabled = screenshot.IsEnabled =
                effect == GlassEffect.Liquid && LiquidGlass.IsSupported;
            if (rate != null) rate.IsEnabled = screenshot.IsEnabled;
        }
        Watch(nameof(Settings.GlassEffect), SyncEffect);
        SyncEffect();
        Card(L.Get("LiquidScreenshot"), L.Get("LiquidScreenshotDetail"), screenshot);
        var restore = new Button { Content = L.Get("GlassRestoreButton") };
        restore.Click += (_, _) => _settings.RestoreGlassDefaults();
        Card(L.Get("GlassRestore"), L.Get("GlassRestoreDetail"), restore);
    }

    /// <summary>Shows the island in screenshots for a few seconds, counting them down.</summary>
    Button ScreenshotButton()
    {
        var button = new Button { Content = L.Get("LiquidScreenshotButton") };
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        int left = 0;
        void Show() => button.Content = left > 0 ? L.Format("LiquidScreenshotCountdown", left) : L.Get("LiquidScreenshotButton");
        timer.Tick += (_, _) =>
        {
            try
            {
                left--;
                if (left <= 0) timer.Stop();
                Show();
            }
            catch (Exception) { /* the page closed meanwhile */ }
        };
        button.Click += (_, _) =>
        {
            try
            {
                ShowIslandInScreenshots?.Invoke();
                left = IslandWindow.ScreenshotSeconds;
                timer.Stop();
                timer.Start();
                Show();
            }
            catch (Exception) { /* the page closed meanwhile */ }
        };
        button.Unloaded += (_, _) => { try { timer.Stop(); } catch (Exception) { } };
        return button;
    }

    /// <param name="lift">Whether words that rise as they're sung are among the choices: that's the lyrics window's, where the text is large enough to show it.</param>
    ComboBox Effect(string property, Func<SungEffect> get, Action<SungEffect> set, bool lift = false)
    {
        List<(SungEffect, string)> options = [(SungEffect.Sweep, L.Get("EffectSweep")), (SungEffect.Glow, L.Get("EffectGlow"))];
        if (lift) options.Add((SungEffect.Lift, L.Get("EffectLift")));
        options.Add((SungEffect.Line, L.Get("EffectLine")));
        return Choice(property, get, set, [.. options]);
    }

    /// <summary>"Lyricod needs to restart to change language", and the button.</summary>
    Grid RestartRow(Button restart)
    {
        var grid = new Grid { ColumnSpacing = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = L.Get("RestartToApply"), Style = Style("Detail"), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(restart, 1);
        restart.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(restart);
        return grid;
    }

    void LyricsWindowPane()
    {
        var open = new Button { Content = L.Get("Open") };
        open.Click += (_, _) => _openLyricsWindow();
        Card(L.Get("LyricsWindowLabel"), L.Get("LyricsWindowDetail"), open);
        Card(L.Get("BackgroundLabel"), null, Choice(nameof(Settings.LyricsBackground), () => _settings.LyricsBackground, v => _settings.LyricsBackground = v,
            (LyricsBackground.Artwork, L.Get("BackgroundArtwork")), (LyricsBackground.StillArtwork, L.Get("BackgroundStillArtwork")),
            (LyricsBackground.Colour, L.Get("BackgroundColour")),
            (LyricsBackground.Dark, L.Get("BackgroundDark"))));

        Heading(L.Get("TextHeading"));
        Card(L.Get("TextSize"), null, Choice(nameof(Settings.LyricsTextSize), () => _settings.LyricsTextSize, v => _settings.LyricsTextSize = v,
            (LyricsTextSize.Automatic, L.Get("SizeAutomatic")), (LyricsTextSize.Small, L.Get("SizeSmall")),
            (LyricsTextSize.Medium, L.Get("SizeMedium")), (LyricsTextSize.Large, L.Get("SizeLarge"))));
        Card(L.Get("ShowTranslations"), null, Toggle(nameof(Settings.ShowTranslations), () => _settings.ShowTranslations, v => _settings.ShowTranslations = v));
        Card(L.Get("ShowPronunciation"), null, Toggle(nameof(Settings.ShowPronunciation), () => _settings.ShowPronunciation, v => _settings.ShowPronunciation = v));
        Card(L.Get("CentreLines"), null, Toggle(nameof(Settings.LyricsCentered), () => _settings.LyricsCentered, v => _settings.LyricsCentered = v));
        Card(L.Get("BlurDistant"), null, Toggle(nameof(Settings.LyricsBlurDistant), () => _settings.LyricsBlurDistant, v => _settings.LyricsBlurDistant = v));
        Card(L.Get("SungLyrics"), null, Effect(nameof(Settings.LyricsEffect), () => _settings.LyricsEffect, v => _settings.LyricsEffect = v, lift: true));
        Card(L.Get("AutoHideControls"), L.Get("AutoHideControlsDetail"), Toggle(nameof(Settings.LyricsAutoHide), () => _settings.LyricsAutoHide, v => _settings.LyricsAutoHide = v));
    }

    void Lyrics()
    {
        Heading(L.Get("TimingHeading"));
        Card(L.Get("AllSongs"), null, Offset(() => _settings.Offset, v => _settings.Offset = v, () => true, nameof(Settings.Offset)));
        Card(L.Get("ThisSong"), null, Offset(() => _model.SongOffset, _model.SetSongOffset, () => _model.Track != null, null));
        Note(L.Get("TimingNote"));

        Heading(L.Get("DisplayHeading"));
        var languages = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        foreach (var (language, key) in new[] { (LyricLanguage.Japanese, "Japanese"), (LyricLanguage.Korean, "Korean"), (LyricLanguage.Chinese, "Chinese") })
        {
            var box = new CheckBox { Content = L.Get(key), MinWidth = 0 };
            void Sync() => box.IsChecked = _settings.PronunciationLanguages.Contains(language);
            Sync();
            box.Click += (_, _) =>
            {
                var set = _settings.PronunciationLanguages.ToHashSet();
                if (box.IsChecked == true) set.Add(language); else set.Remove(language);
                _settings.PronunciationLanguages = [.. set.OrderBy(l => l)];
            };
            Watch(nameof(Settings.PronunciationLanguages), Sync);
            languages.Children.Add(box);
        }
        Card(L.Get("PronunciationFor"), L.Get("PronunciationForDetail"), languages);
        Card(L.Get("ShowCredits"), null, Toggle(nameof(Settings.ShowCredits), () => _settings.ShowCredits, v => _settings.ShowCredits = v));
        Note(L.Get(Lyricod.Platform.JapaneseReader.IsAvailable ? "PronunciationNote" : "PronunciationNoteNoReader"));

        Heading(L.Get("SourcesHeading"));
        Card(L.Get("LookUpOtherPlayers"), L.Get("LookUpOtherPlayersDetail"),
            Toggle(nameof(Settings.LookUpOtherPlayers), () => _settings.LookUpOtherPlayers, v => _settings.LookUpOtherPlayers = v));
        var status = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var title = new TextBlock { TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 };
        var kind = new TextBlock { Style = Style("Detail"), TextAlignment = TextAlignment.Right };
        status.Children.Add(title);
        status.Children.Add(kind);
        var again = new Button { Content = L.Get("SearchAgain") };
        again.Click += (_, _) => _model.SearchAgain();
        var choose = new Button { Content = L.Get("ChooseLyricsButton") };
        choose.Click += (_, _) => _openChooseLyrics();
        _songWatchers.Add(() =>
        {
            title.Text = _model.Track?.Title ?? L.Get("NothingPlaying");
            kind.Text = LyricsStatus();
            again.IsEnabled = _model.Track != null && !_model.IsSearching && _model.AutomaticLookupAllowed;
            choose.IsEnabled = _model.Track != null;
        });
        Card(L.Get("CurrentSong"), null, Row(status, again, choose));

        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Style = Style("Detail") };
        var clear = new Button { Content = L.Get("Clear") };
        void Count()
        {
            int n = _model.CachedSongs;
            count.Text = n == 1 ? L.Get("OneSong") : L.Format("NSongs", n);
            clear.IsEnabled = n > 0;
        }
        clear.Click += (_, _) => { _model.ClearSavedLyrics(); Count(); };
        Count();
        Card(L.Get("SavedLyrics"), L.Get("SavedLyricsDetail"), Row(count, clear));
        Refresh();
    }

    string LyricsStatus()
    {
        if (_model.Track == null) return "—";
        if (_model.IsSearching) return L.Get("Searching");
        if (_model.Lyrics is not { } l) return L.Get("NoLyrics");
        var kind = !l.IsSynced ? L.Get("KindPlain") : l.IsWordSynced ? L.Get("KindWords") : L.Get("KindLines");
        return $"{L.Source(l.Source)} · {kind}";
    }

    void About()
    {
        var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 24, 0, 4) };
        top.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("ms-appx:///Assets/Lyricod-256.png")) { DecodePixelWidth = 160 },
            Width = 80, Height = 80, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8),
        });
        top.Children.Add(Centred(new TextBlock { Text = "Lyricod", Style = Style("TitleTextBlockStyle") }));
        top.Children.Add(Centred(new TextBlock { Text = L.Format("Version", UpdateChecker.DisplayVersion), Style = Style("Detail") }));
        top.Children.Add(Centred(new TextBlock { Text = L.Get("Tagline"), Margin = new Thickness(0, 6, 0, 0) }));
        top.Children.Add(Centred(new HyperlinkButton { Content = "GitHub", NavigateUri = new Uri("https://github.com/Indarkdust/Lyricod-App") }));
        Page.Children.Add(top);

        Heading(L.Get("Updates"));
        Card(L.Get("AutomaticUpdates"), null, Toggle(nameof(Settings.CheckForUpdatesAutomatically),
            () => _settings.CheckForUpdatesAutomatically, v => _settings.CheckForUpdatesAutomatically = v));
        UpdateControls();

        Heading(L.Get("Diagnostics"));
        var diagnostics = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"), FontSize = 12,
            TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
            Visibility = Visibility.Collapsed,
        };
        void RefreshDiagnostics() => diagnostics.Text = _model.DiagnosticsText;
        _songWatchers.Add(RefreshDiagnostics);
        Watch(nameof(Settings.Offset), RefreshDiagnostics);
        RefreshDiagnostics();
        var copy = new Button { Content = L.Get("CopyDiagnostics") };
        copy.Click += (_, _) =>
        {
            RefreshDiagnostics();
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(diagnostics.Text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
        };
        var show = new Button { Content = L.Get("ShowDiagnostics") };
        show.Click += (_, _) =>
        {
            bool shown = diagnostics.Visibility == Visibility.Visible;
            diagnostics.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
            show.Content = L.Get(shown ? "ShowDiagnostics" : "HideDiagnostics");
        };
        Group(new TextBlock { Text = L.Get("DiagnosticsDetail"), Style = Style("Detail"), TextWrapping = TextWrapping.Wrap },
              Row(show, copy), diagnostics);
        // What's still being tried out, in one place; open when any of it is on. The details above say which are.
        Fold(L.Get("FoldExperimental"), L.Get("FoldExperimentalDetail"), () =>
        {
            Card(L.Get("RomajiByWord"), L.Get("RomajiByWordDetail"), Toggle(nameof(Settings.RomajiByWord), () => _settings.RomajiByWord, v => _settings.RomajiByWord = v));
            Card(L.Get("SmoothSweep"), L.Get("SmoothSweepDetail"), Toggle(nameof(Settings.SmoothSweep), () => _settings.SmoothSweep, v => _settings.SmoothSweep = v));
        }).IsExpanded = _settings.RomajiByWord || _settings.SmoothSweep;
        Watch(nameof(Settings.RomajiByWord), RefreshDiagnostics);
        Watch(nameof(Settings.SmoothSweep), RefreshDiagnostics);

        Heading(L.Get("LyricsHeader"));
        Group(Entry(L.Get("NetEase"), L.Get("SourceDetail"), "https://music.163.com"),
              Entry(L.Get("QQMusic"), L.Get("SourceDetail"), "https://y.qq.com"),
              Entry("Lyricify Lyrics Helper by WXRIW", L.Get("LyricsHelperDetail"), "https://github.com/WXRIW/Lyricify-Lyrics-Helper"),
              Entry("LRCLIB", L.Get("LrclibDetail"), "https://lrclib.net"),
              Entry("AMLL TTML DB", L.Get("AmllDetail"), "https://github.com/amll-dev/amll-ttml-db"),
              new TextBlock { Text = L.Get("LyricsRights"), Style = Style("Detail") });

        Heading(L.Get("FontHeader"));
        var licence = new HyperlinkButton { Content = L.Get("ViewLicence"), Padding = new Thickness(0, 4, 0, 0) };
        licence.Click += (_, _) => Open(MiSansDownload.LicencePath);
        void ShowFontLicence() => licence.Visibility = MiSansDownload.IsDownloaded ? Visibility.Visible : Visibility.Collapsed;
        _songWatchers.Add(ShowFontLicence);
        ShowFontLicence();
        Group(Entry(L.Get("MiSansName"), L.Get("MiSansDetail"), "https://hyperos.mi.com/font/"), licence);
        // WenKai's licence ships with Lyricod, so it's there to read whether or not the font is.
        var wenKaiLicence = new HyperlinkButton { Content = L.Get("FontViewLicence"), Padding = new Thickness(0, 4, 0, 0) };
        wenKaiLicence.Click += (_, _) => Open(Path.Combine(AppContext.BaseDirectory, "licenses", WenKaiFont.LicenceFileName));
        Group(Entry(L.Get("WenKaiName"), L.Get("WenKaiDetail"), "https://github.com/lxgw/LxgwWenKai-Lite"), wenKaiLicence);

        Heading(L.Get("BuiltWith"));
        Group(Entry("WinUIEx by Morten Nielsen", L.Get("WinUIExDetail"), "https://github.com/dotMorten/WinUIEx"),
              Entry("ToolGood.Words", L.Get("ToolGoodDetail"), "https://github.com/toolgood/ToolGood.Words"),
              Entry("Win2D by Microsoft", L.Get("Win2DDetail"), "https://github.com/microsoft/Win2D"),
              new TextBlock { Text = L.Get("PlatformNote"), Style = Style("Detail") });

        Heading(L.Get("Trademarks"));
        Group(new TextBlock { Text = L.Get("TrademarksText"), Style = Style("Detail") });
        Page.Children.Add(Centred(new TextBlock { Text = L.Get("MadeWith"), Style = Style("Detail"), Margin = new Thickness(0, 24, 0, 8) }));
    }
}
