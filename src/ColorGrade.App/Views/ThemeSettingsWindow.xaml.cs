using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ColorGrade.App.Helpers;
using ColorGrade.App.Services;

namespace ColorGrade.App.Views;

public partial class ThemeSettingsWindow : Window
{
    private readonly AppSettings _settings;
    private bool _suppressEvents;

    public ThemeSettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        WindowBackdropHelper.ApplyDarkGlassFrame(this);
        _settings = settings;

        BuildPresetButtons();
        SyncControlsFromSettings();
    }

    private void BuildPresetButtons()
    {
        TonePresetsPanel.Children.Clear();
        foreach (var preset in ThemeManager.TonePresets)
        {
            var swatchColor = ThemeManager.TryParseHexColor(preset.BgMidHex, out var c) ? c : Colors.Black;
            var btn = CreatePresetChip(
                preset.Id,
                preset.Name,
                new SolidColorBrush(swatchColor),
                () =>
                {
                    _settings.ThemeToneId = preset.Id;
                    _settings.CustomBaseHex = preset.BgMidHex;
                    ApplyAndPersist(refreshControls: true);
                });
            TonePresetsPanel.Children.Add(btn);
        }

        AccentPresetsPanel.Children.Clear();
        foreach (var preset in ThemeManager.AccentPresets)
        {
            var startCol = ThemeManager.TryParseHexColor(preset.StartHex, out var sc) ? sc : Colors.Cyan;
            var endCol = ThemeManager.TryParseHexColor(preset.EndHex, out var ec) ? ec : Colors.Violet;
            var grad = new LinearGradientBrush(startCol, endCol, new Point(0, 0), new Point(1, 1));
            var btn = CreatePresetChip(
                preset.Id,
                preset.Name,
                grad,
                () =>
                {
                    _settings.ButtonAccentId = preset.Id;
                    _settings.CustomButtonStartHex = preset.StartHex;
                    _settings.CustomButtonEndHex = preset.EndHex;
                    ApplyAndPersist(refreshControls: true);
                });
            AccentPresetsPanel.Children.Add(btn);
        }
    }

    private Button CreatePresetChip(string presetId, string label, Brush swatch, Action onClick)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(5),
            Background = swatch,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center
        });

        var btn = new Button
        {
            Style = (Style)FindResource("GlassButtonStyle"),
            Content = panel,
            Tag = presetId,
            Margin = new Thickness(0, 0, 7, 7),
            Padding = new Thickness(10, 6, 10, 6)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void SyncControlsFromSettings()
    {
        _suppressEvents = true;
        try
        {
            if (ThemeManager.TryParseHexColor(_settings.CustomBaseHex, out var baseCol))
            {
                BaseRSlider.Value = Math.Min(baseCol.R, (byte)90);
                BaseGSlider.Value = Math.Min(baseCol.G, (byte)90);
                BaseBSlider.Value = Math.Min(baseCol.B, (byte)90);
                CustomBaseHexBox.Text = ThemeManager.ColorToHex(baseCol);
                BaseSwatch.Background = new SolidColorBrush(baseCol);
            }

            if (ThemeManager.TryParseHexColor(_settings.CustomButtonStartHex, out var startCol))
            {
                StartRSlider.Value = startCol.R;
                StartGSlider.Value = startCol.G;
                StartBSlider.Value = startCol.B;
                CustomStartHexBox.Text = ThemeManager.ColorToHex(startCol);
                StartSwatch.Background = new SolidColorBrush(startCol);
            }

            if (ThemeManager.TryParseHexColor(_settings.CustomButtonEndHex, out var endCol))
            {
                EndRSlider.Value = endCol.R;
                EndGSlider.Value = endCol.G;
                EndBSlider.Value = endCol.B;
                CustomEndHexBox.Text = ThemeManager.ColorToHex(endCol);
                EndSwatch.Background = new SolidColorBrush(endCol);
            }

            HighlightActivePresetChips();
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void HighlightActivePresetChips()
    {
        var activeBorder = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
        var normalBorder = new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));

        foreach (var child in TonePresetsPanel.Children.OfType<Button>())
        {
            bool active = string.Equals(child.Tag as string, _settings.ThemeToneId, StringComparison.Ordinal);
            child.BorderBrush = active ? activeBorder : normalBorder;
            child.BorderThickness = active ? new Thickness(1.5) : new Thickness(1);
        }

        foreach (var child in AccentPresetsPanel.Children.OfType<Button>())
        {
            bool active = string.Equals(child.Tag as string, _settings.ButtonAccentId, StringComparison.Ordinal);
            child.BorderBrush = active ? activeBorder : normalBorder;
            child.BorderThickness = active ? new Thickness(1.5) : new Thickness(1);
        }
    }

    private void OnBaseRgbChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents) return;
        var c = Color.FromRgb((byte)BaseRSlider.Value, (byte)BaseGSlider.Value, (byte)BaseBSlider.Value);
        _settings.ThemeToneId = ThemeManager.CustomId;
        _settings.CustomBaseHex = ThemeManager.ColorToHex(c);
        ApplyAndPersist(refreshControls: true);
    }

    private void OnStartRgbChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents) return;
        var c = Color.FromRgb((byte)StartRSlider.Value, (byte)StartGSlider.Value, (byte)StartBSlider.Value);
        _settings.ButtonAccentId = ThemeManager.CustomId;
        _settings.CustomButtonStartHex = ThemeManager.ColorToHex(c);
        ApplyAndPersist(refreshControls: true);
    }

    private void OnEndRgbChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents) return;
        var c = Color.FromRgb((byte)EndRSlider.Value, (byte)EndGSlider.Value, (byte)EndBSlider.Value);
        _settings.ButtonAccentId = ThemeManager.CustomId;
        _settings.CustomButtonEndHex = ThemeManager.ColorToHex(c);
        ApplyAndPersist(refreshControls: true);
    }

    private void OnCustomHexChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (sender is not TextBox box) return;
        if (!ThemeManager.TryParseHexColor(box.Text, out var col)) return;

        _suppressEvents = true;
        try
        {
            if (box == CustomBaseHexBox)
            {
                _settings.ThemeToneId = ThemeManager.CustomId;
                _settings.CustomBaseHex = ThemeManager.ColorToHex(col);
                BaseRSlider.Value = Math.Min(col.R, (byte)90);
                BaseGSlider.Value = Math.Min(col.G, (byte)90);
                BaseBSlider.Value = Math.Min(col.B, (byte)90);
                BaseSwatch.Background = new SolidColorBrush(col);
            }
            else if (box == CustomStartHexBox)
            {
                _settings.ButtonAccentId = ThemeManager.CustomId;
                _settings.CustomButtonStartHex = ThemeManager.ColorToHex(col);
                StartRSlider.Value = col.R;
                StartGSlider.Value = col.G;
                StartBSlider.Value = col.B;
                StartSwatch.Background = new SolidColorBrush(col);
            }
            else if (box == CustomEndHexBox)
            {
                _settings.ButtonAccentId = ThemeManager.CustomId;
                _settings.CustomButtonEndHex = ThemeManager.ColorToHex(col);
                EndRSlider.Value = col.R;
                EndGSlider.Value = col.G;
                EndBSlider.Value = col.B;
                EndSwatch.Background = new SolidColorBrush(col);
            }

            ThemeManager.ApplyTheme(_settings);
            AppSettingsService.Save(_settings);
            HighlightActivePresetChips();
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void OnResetDefaultClick(object sender, RoutedEventArgs e)
    {
        _settings.ThemeToneId = "obsidian";
        _settings.CustomBaseHex = "#0C1120";
        _settings.ButtonAccentId = "aurora";
        _settings.CustomButtonStartHex = "#38BDF8";
        _settings.CustomButtonEndHex = "#8B5CF6";
        ApplyAndPersist(refreshControls: true);
    }

    private void ApplyAndPersist(bool refreshControls)
    {
        ThemeManager.ApplyTheme(_settings);
        AppSettingsService.Save(_settings);
        if (refreshControls)
        {
            SyncControlsFromSettings();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
