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
    private readonly bool _isTemplateMode;
    private readonly string _targetFilePath;
    private FeatureDefinition? _definition;

    /// <summary>Opens an existing Feature .hlsl shader for editing & live hot-reload.</summary>
    public ShaderEditorWindow(FeatureRepository repository, FeatureDefinition definition)
    {
        InitializeComponent();
        WindowBackdropHelper.ApplyDarkGlassFrame(this);
        _repository = repository;
        _definition = definition;
        _isTemplateMode = false;
        _targetFilePath = definition.FilePath;

        Title = $"HLSL 編輯器 — {definition.FileName}";
        HeaderTitleText.Text = $"{definition.Metadata.Name}  ({definition.FileName})";
        HeaderPathText.Text = definition.FilePath;

        CodeTextBox.Text = File.Exists(definition.FilePath)
            ? File.ReadAllText(definition.FilePath)
            : definition.RawSource;

        UpdateDiagnostic(definition.CompileError, isTemplate: false);
        AttachShortcuts();
    }

    /// <summary>Opens the editable Custom Feature template (Features/Custom/_Template.hlsl).</summary>
    public ShaderEditorWindow(FeatureRepository repository)
    {
        InitializeComponent();
        WindowBackdropHelper.ApplyDarkGlassFrame(this);
        _repository = repository;
        _isTemplateMode = true;
        _targetFilePath = repository.TemplateFilePath;

        Title = "編輯自定義 Feature 模板 — _Template.hlsl";
        HeaderTitleText.Text = "自定義 Feature 模板  (_Template.hlsl)";
        HeaderPathText.Text = repository.TemplateFilePath;
        SaveButtonText.Text = "儲存並驗證模板 (Ctrl+S)";
        ResetTemplateButton.Visibility = Visibility.Visible;
        ApiHintText.Text =
            "可用佔位符：{{ID}}（Feature ID） · {{NAME}}（顯示名稱）  |  " +
            "API：SampleInput(uv) · SampleOriginal(uv) · IsOriginalInput() · InputIsOriginal · PassIndex · ImageSize · TexelSize · SrgbToLinear(c) · LinearToSrgb(c) · Luminance(c)";

        CodeTextBox.Text = repository.GetCustomTemplateSource();
        UpdateDiagnostic(repository.ValidateTemplateSource(CodeTextBox.Text), isTemplate: true);
        AttachShortcuts();
    }

    private void AttachShortcuts()
    {
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                SaveCurrent();
            }
        };
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        SaveCurrent();
    }

    private void SaveCurrent()
    {
        try
        {
            if (_isTemplateMode)
            {
                _repository.SaveCustomTemplateSource(CodeTextBox.Text);
                var validationErr = _repository.ValidateTemplateSource(CodeTextBox.Text);
                UpdateDiagnostic(validationErr, isTemplate: true);
            }
            else if (_definition is not null)
            {
                _definition = _repository.SaveFeatureSource(_definition.FilePath, CodeTextBox.Text);
                HeaderTitleText.Text = $"{_definition.Metadata.Name}  ({_definition.FileName})";
                UpdateDiagnostic(_definition.CompileError, isTemplate: false);
            }
        }
        catch (Exception ex)
        {
            UpdateDiagnostic($"儲存失敗：{ex.Message}", isTemplate: _isTemplateMode);
        }
    }

    private void OnResetTemplateClick(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            this,
            "確定要將 _Template.hlsl 還原為內建預設模板嗎？目前模板內容將會被覆寫。",
            "重設預設模板",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        CodeTextBox.Text = _repository.ResetCustomTemplateToDefault();
        UpdateDiagnostic(_repository.ValidateTemplateSource(CodeTextBox.Text), isTemplate: true);
    }

    private void UpdateDiagnostic(string? error, bool isTemplate)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            DiagnosticBorder.Background = new SolidColorBrush(Color.FromArgb(0x28, 0x34, 0xD3, 0x99));
            DiagnosticBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x34, 0xD3, 0x99));
            DiagnosticText.Foreground = (Brush)FindResource("AccentEmeraldBrush");
            DiagnosticText.Text = isTemplate
                ? $"✓ 模板語法驗證通過 ({DateTime.Now:HH:mm:ss}) — 之後建立的自定義 Feature 將套用此模板。"
                : $"✓ 編譯成功 ({DateTime.Now:HH:mm:ss}) — 已熱重載至管線。";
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
        ExternalEditorPickerDialog.PromptAndLaunch(this, _targetFilePath, App.Settings);
    }
}
