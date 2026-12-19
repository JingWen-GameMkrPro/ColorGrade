using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ColorGrade.App.Helpers;
using ColorGrade.Core.Models;
using ColorGrade.Core.Services;

namespace ColorGrade.App.Views;

public partial class CommonLibraryManagerDialog : Window
{
    private readonly FeatureRepository _repository;

    public CommonLibraryManagerDialog(FeatureRepository repository)
    {
        InitializeComponent();
        WindowBackdropHelper.ApplyDarkGlassFrame(this);
        _repository = repository;

        _repository.CommonLibraryChanged += OnCommonLibraryChanged;
        Closed += (_, _) => _repository.CommonLibraryChanged -= OnCommonLibraryChanged;

        RefreshList();
    }

    private void OnCommonLibraryChanged(object? sender, CommonLibraryReloadedEventArgs e)
    {
        Dispatcher.BeginInvoke(RefreshList);
    }

    private void RefreshList()
    {
        var items = _repository.GetCommonLibraries()
            .Select(lib => new CommonLibraryItemView(lib))
            .ToList();

        CommonFilesList.ItemsSource = items;
        EmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEditInternalClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CommonLibraryItemView item })
        {
            var editor = ShaderEditorWindow.ForCommonLibrary(_repository, item.FilePath);
            editor.Owner = this;
            editor.Show();
        }
    }

    private void OnOpenExternalClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CommonLibraryItemView item })
        {
            ExternalEditorPickerDialog.PromptAndLaunch(this, item.FilePath, App.Settings);
        }
    }

    private void OnCreateLibraryClick(object sender, RoutedEventArgs e)
    {
        var name = NewLibraryNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "MyColorUtils";
        }

        try
        {
            var created = _repository.CreateCommonLibrary(name);
            RefreshList();
            var editor = ShaderEditorWindow.ForCommonLibrary(_repository, created.FilePath);
            editor.Owner = this;
            editor.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"建立共通函式庫失敗：\n{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnOpenCommonFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_repository.CommonDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _repository.CommonDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"無法開啟資料夾：{ex.Message}", "錯誤", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private sealed class CommonLibraryItemView
    {
        public string FilePath { get; }
        public string FileName { get; }
        public string FunctionsSummary { get; }
        public string? CompileError { get; }
        public bool HasError => !string.IsNullOrWhiteSpace(CompileError);

        public CommonLibraryItemView(CommonLibraryFile lib)
        {
            FilePath = lib.FilePath;
            FileName = lib.FileName;
            CompileError = lib.CompileError;
            FunctionsSummary = lib.FunctionNames.Count > 0
                ? $"函式：{string.Join(" · ", lib.FunctionNames)}"
                : "（尚無偵測到頂層函式宣告）";
        }
    }
}
