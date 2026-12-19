using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ColorGrade.App.Helpers;
using ColorGrade.Core.Models;
using ColorGrade.Core.Services;

namespace ColorGrade.App.Views;

public partial class AddFeatureDialog : Window
{
    private readonly FeatureRepository _repository;

    public FeatureDefinition? SelectedFeature { get; private set; }
    public bool ShouldOpenEditor { get; private set; }

    public AddFeatureDialog(FeatureRepository repository)
    {
        InitializeComponent();
        WindowBackdropHelper.ApplyDarkGlassFrame(this);
        _repository = repository;
        LoadLists();
    }

    private void LoadLists()
    {
        var builtIns = _repository.GetByCategory(FeatureCategory.BuiltIn)
            .Select(d => new FeatureItemDisplay(d))
            .ToList();
        var customs = _repository.GetByCategory(FeatureCategory.Custom)
            .Select(d => new FeatureItemDisplay(d))
            .ToList();

        BuiltInList.ItemsSource = builtIns;
        CustomList.ItemsSource = customs;
        EmptyCustomHint.Visibility = customs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSelectFeatureClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FeatureItemDisplay item })
        {
            SelectedFeature = item.Definition;
            ShouldOpenEditor = false;
            DialogResult = true;
        }
    }

    private void OnCreateCustomFeatureClick(object sender, RoutedEventArgs e)
    {
        var name = NewFeatureNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "MyShader";
        }

        try
        {
            var created = _repository.CreateCustomFeature(name, name);
            SelectedFeature = created;
            ShouldOpenEditor = true;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"建立自定義 Feature 失敗：\n{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnManageCommonLibrariesClick(object sender, RoutedEventArgs e)
    {
        var dialog = new CommonLibraryManagerDialog(_repository) { Owner = this };
        dialog.ShowDialog();
        LoadLists();
    }

    private void OnEditTemplateClick(object sender, RoutedEventArgs e)
    {
        var editor = new ShaderEditorWindow(_repository) { Owner = this };
        editor.ShowDialog();
    }

    private void OnOpenCustomFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_repository.CustomDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _repository.CustomDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"無法開啟資料夾：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private sealed class FeatureItemDisplay
    {
        public FeatureDefinition Definition { get; }
        public FeatureMetadata Metadata => Definition.Metadata;
        public string FileName => Definition.FileName;
        public bool HasCompileError => !string.IsNullOrWhiteSpace(Definition.CompileError);

        public FeatureItemDisplay(FeatureDefinition definition)
        {
            Definition = definition;
        }
    }
}
