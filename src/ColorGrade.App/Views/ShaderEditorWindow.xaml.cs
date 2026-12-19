using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ColorGrade.App.Helpers;
using ColorGrade.Core.Models;
using ColorGrade.Core.Services;

namespace ColorGrade.App.Views;

public partial class ShaderEditorWindow : Window
{
    private readonly FeatureRepository _repository;
    private FeatureDefinition _definition;

    public ShaderEditorWindow(FeatureRepository repository, FeatureDefinition definition)
    {
        InitializeComponent();
        WindowBackdropHelper.ApplyDarkGlassFrame(this);
        _repository = repository;
        _definition = definition;

        Title = $"HLSL 編輯器 — {definition.FileName}";
        HeaderTitleText.Text = $"{definition.Metadata.Name}  ({definition.FileName})";
        HeaderPathText.Text = definition.FilePath;

        CodeTextBox.Text = File.Exists(definition.FilePath)
            ? File.ReadAllText(definition.FilePath)
            : definition.RawSource;

        UpdateDiagnostic(definition.CompileError);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                SaveAndReload();
            }
        };
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        SaveAndReload();
    }

    private void SaveAndReload()
    {
        try
        {
            _definition = _repository.SaveFeatureSource(_definition.FilePath, CodeTextBox.Text);
            HeaderTitleText.Text = $"{_definition.Metadata.Name}  ({_definition.FileName})";
            UpdateDiagnostic(_definition.CompileError);
        }
        catch (Exception ex)
        {
            UpdateDiagnostic($"儲存失敗：{ex.Message}");
        }
    }

    private void UpdateDiagnostic(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            DiagnosticBorder.Background = new SolidColorBrush(Color.FromArgb(0x28, 0x34, 0xD3, 0x99));
            DiagnosticBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x34, 0xD3, 0x99));
            DiagnosticText.Foreground = (Brush)FindResource("AccentEmeraldBrush");
            DiagnosticText.Text = $"✓ 編譯成功 ({DateTime.Now:HH:mm:ss}) — 已熱重載至管線。";
        }
        else
        {
            DiagnosticBorder.Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFB, 0x71, 0x85));
            DiagnosticBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 0xFB, 0x71, 0x85));
            DiagnosticText.Foreground = (Brush)FindResource("AccentDangerBrush");
            DiagnosticText.Text = $"✕ {error}";
        }
    }

    private void OnOpenExternalClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _definition.FilePath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"無法以外部程式開啟：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
