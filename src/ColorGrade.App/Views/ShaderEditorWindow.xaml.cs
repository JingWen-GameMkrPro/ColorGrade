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
    private bool _isDirty;
    private bool _suppressTextChanged;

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

        SetEditorText(File.Exists(definition.FilePath)
            ? File.ReadAllText(definition.FilePath)
            : definition.RawSource);

        UpdateDiagnostic(definition.CompileError, isTemplate: false);
        AttachEvents();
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
            "API：SamplePrevious(uv) · SampleOriginal(uv) · SampleInput(uv) · IsOriginalInput() · InputIsOriginal · PassIndex · ImageSize · TexelSize · SrgbToLinear(c) · LinearToSrgb(c) · Luminance(c)";

        SetEditorText(repository.GetCustomTemplateSource());
        UpdateDiagnostic(repository.ValidateTemplateSource(CodeTextBox.Text), isTemplate: true);
        AttachEvents();
    }

    private void AttachEvents()
    {
        CodeTextBox.TextChanged += (_, _) =>
        {
            if (!_suppressTextChanged)
            {
                _isDirty = true;
            }
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                SaveCurrent();
            }
        };

        if (!_isTemplateMode)
        {
            _repository.FeatureChanged += OnRepositoryFeatureChanged;
            Closed += (_, _) => _repository.FeatureChanged -= OnRepositoryFeatureChanged;
        }
    }

    private void SetEditorText(string text)
    {
        _suppressTextChanged = true;
        try
        {
            CodeTextBox.Text = text;
            _isDirty = false;
        }
        finally
        {
            _suppressTextChanged = false;
        }
    }

    private void OnRepositoryFeatureChanged(object? sender, FeatureReloadedEventArgs e)
    {
        if (e.WasDeleted || e.Definition is null) return;
        if (!string.Equals(e.FilePath, _targetFilePath, StringComparison.OrdinalIgnoreCase)) return;

        Dispatcher.BeginInvoke(() =>
        {
            if (_isDirty) return;

            _definition = e.Definition;
            HeaderTitleText.Text = $"{e.Definition.Metadata.Name}  ({e.Definition.FileName})";
            SetEditorText(e.Definition.RawSource);

            if (string.IsNullOrWhiteSpace(e.Definition.CompileError))
            {
                string srcLabel = e.Definition.Metadata.DefaultInputSource == InputSourceMode.OriginalImage
                    ? "原始圖 (original)"
                    : "上一層 (previous)";
                DiagnosticBorder.Background = new SolidColorBrush(Color.FromArgb(0x28, 0x34, 0xD3, 0x99));
                DiagnosticBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x34, 0xD3, 0x99));
                DiagnosticText.Foreground = (Brush)FindResource("AccentEmeraldBrush");
                DiagnosticText.Text = $"↻ 已同步變更 ({DateTime.Now:HH:mm:ss}) — 輸入來源：{srcLabel}";
            }
            else
            {
                UpdateDiagnostic(e.Definition.CompileError, isTemplate: false);
            }
        });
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
                _isDirty = false;
                var validationErr = _repository.ValidateTemplateSource(CodeTextBox.Text);
                UpdateDiagnostic(validationErr, isTemplate: true);
            }
            else if (_definition is not null)
            {
                _definition = _repository.SaveFeatureSource(_definition.FilePath, CodeTextBox.Text);
                _isDirty = false;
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

        SetEditorText(_repository.ResetCustomTemplateToDefault());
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
