using System.IO;
using System.Windows;
using System.Windows.Input;
using ColorGrade.App.Helpers;
using ColorGrade.App.Services;
using Microsoft.Win32;

namespace ColorGrade.App.Views;

public partial class ExternalEditorPickerDialog : Window
{
    private readonly AppSettings _settings;
    private readonly List<ExternalEditorOption> _editors;

    public ExternalEditorOption? SelectedEditor { get; private set; }

    public ExternalEditorPickerDialog(string targetFilePath, AppSettings settings)
    {
        InitializeComponent();
        WindowBackdropHelper.ApplyDarkGlassFrame(this);
        _settings = settings;

        TargetFileText.Text = $"檔案：{Path.GetFileName(targetFilePath)}  ({targetFilePath})";
        _editors = ExternalEditorService.DetectAvailableEditors(settings);
        EditorListBox.ItemsSource = _editors;
        if (_editors.Count > 0)
        {
            EditorListBox.SelectedIndex = 0;
        }
    }

    public static bool PromptAndLaunch(Window? owner, string filePath, AppSettings settings)
    {
        var dialog = new ExternalEditorPickerDialog(filePath, settings)
        {
            Owner = owner
        };

        if (dialog.ShowDialog() != true || dialog.SelectedEditor is null)
        {
            return false;
        }

        try
        {
            ExternalEditorService.LaunchEditor(filePath, dialog.SelectedEditor, settings);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                owner ?? Application.Current.MainWindow,
                $"無法啟動外部編輯器：\n{ex.Message}",
                "啟動失敗",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }
    }

    private void OnBrowseExeClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "選擇外部編輯器執行檔",
            Filter = "應用程式 (*.exe;*.cmd;*.bat)|*.exe;*.cmd;*.bat|所有檔案 (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true) return;

        var fullPath = Path.GetFullPath(dialog.FileName);
        var existing = _editors.FirstOrDefault(o =>
            string.Equals(o.ExecutablePath, fullPath, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            var entry = new ExternalEditorOption(
                Path.GetFileNameWithoutExtension(fullPath),
                fullPath,
                ExternalEditorKind.Custom,
                fullPath,
                IsLastUsed: false);

            _editors.Insert(0, entry);
            EditorListBox.Items.Refresh();
            EditorListBox.SelectedItem = entry;

            if (!_settings.CustomExternalEditors.Any(x =>
                    string.Equals(x.ExecutablePath, fullPath, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.CustomExternalEditors.Add(new SavedEditorEntry
                {
                    Name = entry.Name,
                    ExecutablePath = fullPath
                });
                AppSettingsService.Save(_settings);
            }
        }
        else
        {
            EditorListBox.SelectedItem = existing;
        }
    }

    private void OnEditorDoubleClick(object sender, MouseButtonEventArgs e)
    {
        ConfirmSelection();
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        ConfirmSelection();
    }

    private void ConfirmSelection()
    {
        if (EditorListBox.SelectedItem is ExternalEditorOption option)
        {
            SelectedEditor = option;
            DialogResult = true;
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
