using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Lyricod.Core;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lyricod;

public sealed partial class SettingsWindow
{
    Style Style(string key) => Root.Resources.TryGetValue(key, out var local) ? (Style)local : (Style)Application.Current.Resources[key];

    void Refresh()
    {
        foreach (var refresh in _songWatchers) refresh();
    }

    void Heading(string text) => Page.Children.Add(new TextBlock { Text = text, Style = Style("Heading") });

    void Note(string text) => Page.Children.Add(new TextBlock { Text = text, Style = Style("Note") });

    TextBlock Value() => new() { Style = Style("Detail"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420, TextWrapping = TextWrapping.NoWrap };

    static T Centred<T>(T element) where T : FrameworkElement
    {
        element.HorizontalAlignment = HorizontalAlignment.Center;
        return element;
    }

    static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    /// <summary>A setting: its name (and a line about it) on the left, its control on the right.</summary>
    /// <returns>The line about it, for a page that changes it later; null without one.</returns>
    TextBlock? Card(string title, string? detail, FrameworkElement? control)
    {
        var grid = new Grid { ColumnSpacing = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        text.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        var line = detail == null ? null : new TextBlock { Text = detail, Style = Style("Detail") };
        if (line != null) text.Children.Add(line);
        grid.Children.Add(text);
        if (control != null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
        }
        var card = new Border { Style = Style("Card"), Child = grid };
        if (_folding != null)
        {
            // In a fold, plain rows: the fold is the card.
            card.Background = new SolidColorBrush(Colors.Transparent);
            card.BorderThickness = new Thickness(0);
        }
        (_folding ?? Page).Children.Add(card);
        return line;
    }

    /// <summary>The fold being filled, while <see cref="Fold"/> runs.</summary>
    Panel? _folding;

    /// <summary>Settings folded under one line; the cards <paramref name="fill"/> adds go inside. Returns the fold, for a page to hide when it doesn't apply.</summary>
    Expander Fold(string title, string? detail, Action fill)
    {
        var header = new StackPanel { Spacing = 1, Padding = new Thickness(0, 10, 0, 10) };
        header.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        if (detail != null) header.Children.Add(new TextBlock { Text = detail, Style = Style("Detail") });
        var inside = new StackPanel();
        var fold = new Expander
        {
            Header = header, Content = inside, Margin = new Thickness(0, 0, 0, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(fold, title);
        Page.Children.Add(fold);
        var outer = _folding;
        _folding = inside;
        try { fill(); }
        finally { _folding = outer; }
        return fold;
    }

    /// <summary>Several rows in one card (About).</summary>
    void Group(params UIElement[] rows)
    {
        var inside = new StackPanel { Spacing = 12 };
        foreach (var row in rows) inside.Children.Add(row);
        Page.Children.Add(new Border { Style = Style("Card"), Child = inside, Padding = new Thickness(16, 14, 16, 14) });
    }

    /// <summary>A name, a line about it, and a link out.</summary>
    Grid Entry(string name, string detail, string url)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, Style = Style("BodyStrongTextBlockStyle") });
        text.Children.Add(new TextBlock { Text = detail, Style = Style("Detail") });
        grid.Children.Add(text);
        var link = new HyperlinkButton { Content = new FontIcon { Glyph = "\uE8A7", FontSize = 14 }, NavigateUri = new Uri(url), VerticalAlignment = VerticalAlignment.Top };
        ToolTipService.SetToolTip(link, url);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(link, name);
        Grid.SetColumn(link, 1);
        grid.Children.Add(link);
        return grid;
    }

    static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException) { }
    }

    /// <summary>A switch that lines up at a card's right edge (WinUI's minimum width leaves a gap) and says On/Off in Lyricod's language, not Windows'.</summary>
    static ToggleSwitch Switch(bool on) =>
        new() { IsOn = on, MinWidth = 0, OnContent = L.Get("ToggleOn"), OffContent = L.Get("ToggleOff") };

    ToggleSwitch Toggle(string property, Func<bool> get, Action<bool> set)
    {
        var toggle = Switch(get());
        toggle.Toggled += (_, _) => { if (toggle.IsOn != get()) set(toggle.IsOn); };
        Watch(property, () => { if (toggle.IsOn != get()) toggle.IsOn = get(); });
        return toggle;
    }

    ComboBox Choice<T>(string property, Func<T> get, Action<T> set, params (T Value, string Label)[] options)
    {
        var box = new ComboBox { MinWidth = 260 };
        foreach (var option in options) box.Items.Add(option.Label);
        int Index() => Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.Value, get()));
        box.SelectedIndex = Index();
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0 && box.SelectedIndex != Index()) set(options[box.SelectedIndex].Value);
        };
        Watch(property, () => box.SelectedIndex = Index());
        return box;
    }

    /// <summary>What goes under the line, from the layouts that fit in <paramref name="rows"/> rows.</summary>
    ComboBox Layout(string property, Func<SecondLine> get, Action<SecondLine> set, int rows) =>
        Choice(property, get, set, [.. Enum.GetValues<SecondLine>().Where(mode => mode.MaxRows() <= rows).Select(mode => (mode, L.Get("Layout" + mode)))]);

    FrameworkElement Percent(string name, string property, Func<int> get, Action<int> set, int min, int max) =>
        Level(name, property, () => get(), v => set((int)v), min, max, 1, v => $"{v:0}%");

    FrameworkElement TextSize() =>
        Level(L.Get("TextSize"), nameof(Settings.DesktopFontSize), () => _settings.DesktopFontSize, v => _settings.DesktopFontSize = v,
            18, 48, 1, v => L.Format("Points", v));

    /// <summary>
    /// A slider, and its value as text that can be typed over: plain until the pointer is on it, a box once clicked
    /// or reached with Tab. Enter or leaving it takes what's typed, kept to the slider's range and steps; Esc, or
    /// text that isn't a number, leaves the value as it was.
    /// </summary>
    FrameworkElement Level(string name, string property, Func<double> get, Action<double> set, double min, double max, double step, Func<double, string> show)
    {
        var slider = new Slider { Minimum = min, Maximum = max, StepFrequency = step, Width = 220, Value = get(), VerticalAlignment = VerticalAlignment.Center };
        var box = (TextBox)((DataTemplate)Root.Resources["InlineValue"]).LoadContent();
        box.Tag = slider; // where a press elsewhere on the page puts the focus
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, name);
        bool editing = false, clicked = false;
        // While a value is being typed only a change from elsewhere gets here (Restore defaults, pressed by a
        // screen reader without leaving the box): it stands.
        void Sync()
        {
            editing = false;
            if (Math.Abs(slider.Value - get()) > step / 2) slider.Value = get();
            box.Text = show(get());
        }
        void End(bool take)
        {
            if (editing && take && NumberEntry.Parse(box.Text, min, max, step) is double typed) set(typed);
            Sync();
        }
        slider.ValueChanged += (_, e) => set(NumberEntry.Fit(e.NewValue, min, max, step));
        box.GotFocus += (_, _) =>
        {
            if (editing) return; // back from its own menu
            editing = true;
            box.Text = get().ToString("0.##", CultureInfo.CurrentCulture);
            box.SelectAll();
            // A click puts the caret where it landed after this: its release selects again.
            clicked = box.FocusState == FocusState.Pointer;
        };
        box.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) =>
        {
            if (clicked && box.SelectionLength == 0) box.SelectAll();
            clicked = false;
        }), handledEventsToo: true);
        box.LostFocus += (_, _) =>
        {
            // Its own menu (paste) has the focus while it's open.
            if (box.ContextFlyout?.IsOpen != true && box.SelectionFlyout?.IsOpen != true) End(take: true);
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (!editing || e.Key is not (Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Escape)) return;
            e.Handled = true;
            End(take: e.Key == Windows.System.VirtualKey.Enter);
            slider.Focus(FocusState.Programmatic);
        };
        Watch(property, Sync);
        Sync();
        return Row(slider, box);
    }

    FrameworkElement Colours() => Colours(nameof(Settings.SungColor), () => _settings.SungColor, v => _settings.SungColor = v);

    FrameworkElement Colours(string property, Func<string> get, Action<string> set)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var swatches = new List<(Button Button, string Hex)>();
        foreach (var hex in PresetColours)
        {
            var swatch = Swatch(DesktopLyricsWindow.ParseColor(hex));
            swatch.Click += (_, _) => set(hex);
            ToolTipService.SetToolTip(swatch, hex);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(swatch, hex);
            swatches.Add((swatch, hex));
            row.Children.Add(swatch);
        }
        var picker = new ColorPicker
        {
            Color = DesktopLyricsWindow.ParseColor(get()), IsAlphaEnabled = false,
            IsMoreButtonVisible = false, IsColorChannelTextInputVisible = false,
        };
        picker.ColorChanged += (_, e) => set(Hex(e.NewColor));
        var custom = new Button
        {
            Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(16),
            Content = new FontIcon { Glyph = "\uE790", FontSize = 14 }, // Color
            Flyout = new Flyout { Content = picker },
        };
        L.Tip(custom, "CustomColour");
        row.Children.Add(custom);

        void Sync()
        {
            var current = get().ToUpperInvariant();
            foreach (var (button, hex) in swatches) button.BorderThickness = new Thickness(hex == current ? 3 : 1);
            custom.BorderThickness = new Thickness(PresetColours.Contains(current) ? 1 : 3);
        }
        Watch(property, Sync);
        Sync();
        return row;
    }

    static Button Swatch(Windows.UI.Color colour) => new()
    {
        Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(16),
        Background = new SolidColorBrush(colour), BorderBrush = new SolidColorBrush(Colors.Gray),
        Resources = { ["ButtonBackgroundPointerOver"] = new SolidColorBrush(colour), ["ButtonBackgroundPressed"] = new SolidColorBrush(colour) },
    };

    static string Hex(Windows.UI.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>A timing offset: −, the value, +, Reset.</summary>
    FrameworkElement Offset(Func<double> get, Action<double> set, Func<bool> enabled, string? property)
    {
        var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 64, TextAlignment = TextAlignment.Center };
        var minus = new Button { Content = new FontIcon { Glyph = "\uE738", FontSize = 12 }, Padding = new Thickness(10, 8, 10, 8) };
        var plus = new Button { Content = new FontIcon { Glyph = "\uE710", FontSize = 12 }, Padding = new Thickness(10, 8, 10, 8) };
        var reset = new Button { Content = L.Get("Reset") };
        L.Tip(minus, "OffsetLater");
        L.Tip(plus, "OffsetEarlier");
        minus.Click += (_, _) => set(Math.Clamp(get() - 0.25, -10, 10));
        plus.Click += (_, _) => set(Math.Clamp(get() + 0.25, -10, 10));
        reset.Click += (_, _) => set(0);
        void Sync()
        {
            bool on = enabled();
            value.Text = get().ToString("+0.00 s;-0.00 s;0.00 s", CultureInfo.CurrentCulture);
            value.Opacity = on ? 1 : 0.5;
            minus.IsEnabled = plus.IsEnabled = on;
            reset.IsEnabled = on && get() != 0;
        }
        if (property != null) Watch(property, Sync); else _songWatchers.Add(Sync);
        Sync();
        return Row(minus, value, plus, reset);
    }
}
