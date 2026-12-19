using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ColorGrade.Core.Engine;
using ColorGrade.Core.Models;
using ColorGrade.Core.Services;
using Microsoft.Win32;

namespace ColorGrade.App.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly D3D11PipelineEngine _engine;
    private readonly FeatureRepository _repository;
    private readonly Dispatcher _dispatcher;

    private string? _currentFilePath;
    private ImageData? _sourceImage;
    private WriteableBitmap? _displayBitmap;
    private byte[]? _lastRenderedPixels;
    private bool _hasImage;
    private bool _isDirty;
    private bool _isComparingOriginal;
    private int _imageWidth;
    private int _imageHeight;
    private double _renderTimeMs;
    private double _zoomLevel = 1.0;
    private string _zoomText = "符合";
    private string _pixelInspectorText = "滑鼠移至影像上檢視像素色彩";
    private string _hotReloadStatusText = "Hot-Reload 監聽中";
    private bool _hotReloadHasError;
    private string _statusMessage = string.Empty;

    private bool _renderScheduled;
    private bool _disposed;

    public string AppVersion { get; }
    public string EngineBadgeText { get; }

    public ObservableCollection<FeatureNodeViewModel> FeatureStack { get; } = new();
    public bool HasFeatures => FeatureStack.Count > 0;

    public FeatureRepository Repository => _repository;
    public ColorAnalysisViewModel ColorAnalysis { get; } = new();

    public string? CurrentFilePath
    {
        get => _currentFilePath;
        private set
        {
            if (SetProperty(ref _currentFilePath, value))
            {
                OnPropertyChanged(nameof(CurrentFileName));
                OnPropertyChanged(nameof(WindowTitle));
            }
        }
    }

    public string CurrentFileName => string.IsNullOrEmpty(_currentFilePath)
        ? "未開啟影像"
        : Path.GetFileName(_currentFilePath);

    public string WindowTitle => string.IsNullOrEmpty(_currentFilePath)
        ? $"ColorGrade {AppVersion}"
        : $"{Path.GetFileName(_currentFilePath)}{(_isDirty ? " *" : "")} — ColorGrade {AppVersion}";

    public WriteableBitmap? DisplayBitmap
    {
        get => _displayBitmap;
        private set => SetProperty(ref _displayBitmap, value);
    }

    public bool HasImage
    {
        get => _hasImage;
        private set => SetProperty(ref _hasImage, value);
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (SetProperty(ref _isDirty, value))
            {
                OnPropertyChanged(nameof(WindowTitle));
            }
        }
    }

    public bool IsComparingOriginal
    {
        get => _isComparingOriginal;
        set
        {
            if (SetProperty(ref _isComparingOriginal, value))
            {
                RequestRender(markDirty: false);
            }
        }
    }

    public int ImageWidth
    {
        get => _imageWidth;
        private set
        {
            if (SetProperty(ref _imageWidth, value))
            {
                OnPropertyChanged(nameof(ResolutionText));
            }
        }
    }

    public int ImageHeight
    {
        get => _imageHeight;
        private set
        {
            if (SetProperty(ref _imageHeight, value))
            {
                OnPropertyChanged(nameof(ResolutionText));
            }
        }
    }

    public string ResolutionText => _hasImage ? $"{_imageWidth} × {_imageHeight}" : "—";

    public double RenderTimeMs
    {
        get => _renderTimeMs;
        private set
        {
            if (SetProperty(ref _renderTimeMs, value))
            {
                OnPropertyChanged(nameof(RenderTimeText));
            }
        }
    }

    public string RenderTimeText => _hasImage ? $"{_renderTimeMs:0.0} ms" : "—";

    public double ZoomLevel
    {
        get => _zoomLevel;
        set
        {
            var clamped = Math.Clamp(value, 0.02, 16.0);
            if (SetProperty(ref _zoomLevel, clamped))
            {
                ZoomText = $"{clamped * 100:0}%";
            }
        }
    }

    public string ZoomText
    {
        get => _zoomText;
        set => SetProperty(ref _zoomText, value);
    }

    public string PixelInspectorText
    {
        get => _pixelInspectorText;
        private set => SetProperty(ref _pixelInspectorText, value);
    }

    public string HotReloadStatusText
    {
        get => _hotReloadStatusText;
        private set => SetProperty(ref _hotReloadStatusText, value);
    }

    public bool HotReloadHasError
    {
        get => _hotReloadHasError;
        private set => SetProperty(ref _hotReloadHasError, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public RelayCommand OpenImageCommand { get; }
    public RelayCommand SaveImageCommand { get; }
    public RelayCommand SaveImageAsCommand { get; }
    public RelayCommand OpenCustomFolderCommand { get; }
    public RelayCommand ReloadShadersCommand { get; }

    public event EventHandler<FeatureDefinition>? EditShaderRequested;
    public event EventHandler<FeatureDefinition>? ExternalEditRequested;
    public event EventHandler? FitZoomRequested;
    public event EventHandler? ImageLoaded;

    public MainViewModel()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        AppVersion = ver is null ? "v0.1.0" : $"v{ver.Major}.{ver.Minor}.{ver.Build}";

        _engine = new D3D11PipelineEngine();
        EngineBadgeText = _engine.UsedWarpFallback
            ? $"D3D11 WARP · RGBA16F"
            : $"Direct3D 11 · RGBA16F";

        _repository = new FeatureRepository();
        _repository.ScanAndLoadAll();
        _repository.FeatureChanged += OnFeatureFileChanged;
        _repository.CommonLibraryChanged += OnCommonLibraryChanged;
        _repository.StartWatching();

        OpenImageCommand = new RelayCommand(ExecuteOpenImage);
        SaveImageCommand = new RelayCommand(ExecuteSaveImage, () => HasImage);
        SaveImageAsCommand = new RelayCommand(ExecuteSaveImageAs, () => HasImage);
        OpenCustomFolderCommand = new RelayCommand(ExecuteOpenCustomFolder);
        ReloadShadersCommand = new RelayCommand(ExecuteReloadShaders);

        // Start with the built-in Exposure feature ready to use in the pipeline.
        var exposureDef = _repository.GetById("builtin.exposure");
        if (exposureDef is not null)
        {
            AddFeature(exposureDef, markDirty: false);
        }

        UpdateHotReloadSummary();
    }

    public void LoadImageFromPath(string path)
    {
        try
        {
            var data = ImageFileService.LoadImage(path);
            _sourceImage = data;
            CurrentFilePath = data.FilePath;
            ImageWidth = data.Width;
            ImageHeight = data.Height;
            HasImage = true;
            IsDirty = false;

            _engine.SetSourceImage(data);

            DisplayBitmap = new WriteableBitmap(
                data.Width,
                data.Height,
                96,
                96,
                PixelFormats.Bgra32,
                null);

            StatusMessage = $"已開啟：{Path.GetFileName(path)}";
            RequestRender(markDirty: false);
            ImageLoaded?.Invoke(this, EventArgs.Empty);
            FitZoomRequested?.Invoke(this, EventArgs.Empty);
            CommandManager.InvalidateRequerySuggested();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"無法開啟影像檔案：\n{ex.Message}",
                "讀取失敗",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    public void AddFeature(FeatureDefinition definition, bool markDirty = true)
    {
        var node = new FeatureNodeViewModel(definition, FeatureStack.Count + 1);
        node.StateChanged += OnNodeStateChanged;
        node.InputSourceChangedByUser += OnNodeInputSourceChangedByUser;
        node.EditRequested += (_, _) => EditShaderRequested?.Invoke(this, node.Definition);
        node.ExternalEditRequested += (_, _) => ExternalEditRequested?.Invoke(this, node.Definition);
        node.RemoveRequested += (_, _) => RemoveFeature(node);

        FeatureStack.Add(node);
        OnPropertyChanged(nameof(HasFeatures));
        ReindexSteps();
        RequestRender(markDirty);
    }

    public void RemoveFeature(FeatureNodeViewModel node)
    {
        if (FeatureStack.Remove(node))
        {
            node.StateChanged -= OnNodeStateChanged;
            node.InputSourceChangedByUser -= OnNodeInputSourceChangedByUser;
            OnPropertyChanged(nameof(HasFeatures));
            ReindexSteps();
            RequestRender(markDirty: true);
        }
    }

    public void MoveFeature(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= FeatureStack.Count) return;
        if (newIndex < 0) newIndex = 0;
        if (newIndex >= FeatureStack.Count) newIndex = FeatureStack.Count - 1;
        if (oldIndex == newIndex) return;

        FeatureStack.Move(oldIndex, newIndex);
        ReindexSteps();
        RequestRender(markDirty: true);
    }

    public void UpdateHoveredPixel(int x, int y)
    {
        if (!_hasImage || _lastRenderedPixels is null || x < 0 || y < 0 || x >= _imageWidth || y >= _imageHeight)
        {
            PixelInspectorText = "滑鼠移至影像上檢視像素色彩";
            return;
        }

        int idx = (y * _imageWidth + x) * 4;
        if (idx + 3 >= _lastRenderedPixels.Length) return;

        byte b = _lastRenderedPixels[idx + 0];
        byte g = _lastRenderedPixels[idx + 1];
        byte r = _lastRenderedPixels[idx + 2];
        double luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;

        PixelInspectorText = $"({x}, {y})  ·  RGB({r}, {g}, {b})  ·  #{r:X2}{g:X2}{b:X2}  ·  Y={luma:0}";
    }

    public void ClearHoveredPixel()
    {
        PixelInspectorText = _hasImage ? $"{_imageWidth} × {_imageHeight} px" : "滑鼠移至影像上檢視像素色彩";
    }

    public void RequestRender(bool markDirty = false)
    {
        if (markDirty && _hasImage)
        {
            IsDirty = true;
        }

        if (!_hasImage || _renderScheduled || _disposed)
        {
            return;
        }

        _renderScheduled = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _renderScheduled = false;
            ExecuteRender();
        });
    }

    private void ExecuteRender()
    {
        if (_disposed || !_hasImage || _displayBitmap is null || _sourceImage is null)
        {
            return;
        }

        var nodes = FeatureStack.Select(n => n.ToModel()).ToList();
        var definitions = _repository.GetAllDefinitionsSnapshot();

        var result = _engine.Render(nodes, definitions, _isComparingOriginal);
        if (result.Width <= 0 || result.Height <= 0)
        {
            return;
        }

        _lastRenderedPixels = result.BgraPixels;
        RenderTimeMs = result.RenderTimeMs;

        // WritePixels manages its own lock and AddDirtyRect, ensuring WPF repaints immediately
        // even when triggered from background Hot-Reload while the window is unfocused.
        _displayBitmap.WritePixels(
            new Int32Rect(0, 0, result.Width, result.Height),
            result.BgraPixels,
            result.Width * 4,
            0);

        ColorAnalysis.ScheduleAnalyze(result.Width, result.Height, result.BgraPixels);

        foreach (var nodeVm in FeatureStack)
        {
            if (result.NodeErrors.TryGetValue(nodeVm.InstanceId, out var err))
            {
                nodeVm.CompileError = err;
            }
            else if (definitions.TryGetValue(nodeVm.DefinitionId, out var def))
            {
                nodeVm.CompileError = def.CompileError;
            }
        }
    }

    private void ExecuteOpenImage()
    {
        var dialog = new OpenFileDialog
        {
            Title = "讀取影像",
            Filter = ImageFileService.OpenFileFilter,
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true)
        {
            LoadImageFromPath(dialog.FileName);
        }
    }

    private void ExecuteSaveImage()
    {
        if (!_hasImage) return;

        if (string.IsNullOrEmpty(_currentFilePath))
        {
            ExecuteSaveImageAs();
            return;
        }

        SaveToPath(_currentFilePath);
    }

    private void ExecuteSaveImageAs()
    {
        if (!_hasImage) return;

        var dialog = new SaveFileDialog
        {
            Title = "另存影像",
            Filter = ImageFileService.SaveFileFilter,
            FileName = string.IsNullOrEmpty(_currentFilePath)
                ? "ColorGrade_Output.png"
                : $"{Path.GetFileNameWithoutExtension(_currentFilePath)}_graded{Path.GetExtension(_currentFilePath)}",
            DefaultExt = ".png",
            OverwritePrompt = true
        };

        if (dialog.ShowDialog() == true)
        {
            SaveToPath(dialog.FileName);
        }
    }

    private void SaveToPath(string path)
    {
        try
        {
            // Render the pipeline with compare mode OFF so saved output always reflects the real Feature stack.
            var nodes = FeatureStack.Select(n => n.ToModel()).ToList();
            var definitions = _repository.GetAllDefinitionsSnapshot();
            var result = _engine.Render(nodes, definitions, showOriginalOnly: false);

            ImageFileService.SaveImage(path, result.Width, result.Height, result.BgraPixels);
            CurrentFilePath = Path.GetFullPath(path);
            IsDirty = false;
            StatusMessage = $"已儲存：{Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"儲存影像失敗：\n{ex.Message}",
                "儲存失敗",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void ExecuteOpenCustomFolder()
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

    public void ExecuteReloadShaders()
    {
        if (_disposed) return;

        var (featureCount, commonCount, errorCount) = _repository.ReloadAll();
        _engine.EvictAllShaderCaches();

        var allDefs = _repository.GetAllDefinitionsSnapshot();
        var defsByPath = allDefs.Values
            .GroupBy(d => d.FilePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var node in FeatureStack)
        {
            if (defsByPath.TryGetValue(node.Definition.FilePath, out var byPath))
            {
                node.UpdateDefinition(byPath);
            }
            else if (allDefs.TryGetValue(node.DefinitionId, out var byId))
            {
                node.UpdateDefinition(byId);
            }
        }

        if (errorCount > 0)
        {
            HotReloadHasError = true;
            HotReloadStatusText = $"重新編譯完成：{errorCount} 個 Shader 錯誤 ({DateTime.Now:HH:mm:ss})";
            StatusMessage = $"已更新所有 Shader（有 {errorCount} 個編譯錯誤）";
        }
        else
        {
            HotReloadHasError = false;
            HotReloadStatusText = $"已更新影像 · {featureCount} Feature · {commonCount} 共通庫 ({DateTime.Now:HH:mm:ss})";
            StatusMessage = $"已重新編譯所有 Feature 並更新影像 ({DateTime.Now:HH:mm:ss})";
        }

        // Force an immediate GPU re-render and bitmap refresh right now.
        _renderScheduled = false;
        ExecuteRender();
    }

    private void OnFeatureFileChanged(object? sender, FeatureReloadedEventArgs e)
    {
        if (_disposed) return;

        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;

            if (e.WasDeleted)
            {
                HotReloadStatusText = $"已移除：{Path.GetFileName(e.FilePath)}";
                HotReloadHasError = false;
                RequestRender(markDirty: false);
                return;
            }

            if (e.Definition is null) return;

            _engine.EvictShaderCache(e.Definition.Id);

            foreach (var node in FeatureStack)
            {
                if (string.Equals(node.DefinitionId, e.Definition.Id, StringComparison.Ordinal) ||
                    string.Equals(node.Definition.FilePath, e.FilePath, StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.Equals(node.DefinitionId, e.Definition.Id, StringComparison.Ordinal))
                    {
                        _engine.EvictShaderCache(node.DefinitionId);
                    }
                    node.UpdateDefinition(e.Definition);
                }
            }

            if (string.IsNullOrEmpty(e.Definition.CompileError))
            {
                HotReloadStatusText = $"已熱重載：{e.Definition.FileName} ({DateTime.Now:HH:mm:ss})";
                HotReloadHasError = false;
            }
            else
            {
                HotReloadStatusText = $"編譯錯誤：{e.Definition.FileName}";
                HotReloadHasError = true;
            }

            // Re-render immediately so background Hot-Reload changes reflect on screen without delay.
            _renderScheduled = false;
            ExecuteRender();
        });
    }

    private void OnCommonLibraryChanged(object? sender, CommonLibraryReloadedEventArgs e)
    {
        if (_disposed) return;

        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;

            _engine.EvictAllShaderCaches();
            var allDefs = _repository.GetAllDefinitionsSnapshot();

            foreach (var node in FeatureStack)
            {
                if (allDefs.TryGetValue(node.DefinitionId, out var updatedDef))
                {
                    node.UpdateDefinition(updatedDef);
                }
            }

            if (string.IsNullOrEmpty(e.CompileError))
            {
                string action = e.WasDeleted ? "已移除" : "已熱重載";
                HotReloadStatusText = $"共通函式庫{action}：{e.FileName} ({DateTime.Now:HH:mm:ss})";
                HotReloadHasError = false;
                StatusMessage = $"共通函式庫 {e.FileName} 更新，已重編 {e.ReloadedFeatureCount} 個 Feature";
            }
            else
            {
                HotReloadStatusText = $"共通函式庫錯誤：{e.FileName}";
                HotReloadHasError = true;
            }

            _renderScheduled = false;
            ExecuteRender();
        });
    }

    private void UpdateHotReloadSummary()
    {
        var all = _repository.GetAllDefinitionsSnapshot().Values.ToList();
        var commons = _repository.GetCommonLibraries();
        int errCount = all.Count(d => !string.IsNullOrEmpty(d.CompileError)) +
                       commons.Count(c => !string.IsNullOrEmpty(c.CompileError));
        HotReloadHasError = errCount > 0;
        HotReloadStatusText = errCount > 0
            ? $"Hot-Reload：{errCount} 個 Shader 編譯錯誤"
            : $"Hot-Reload 就緒 · {all.Count} Feature · {commons.Count} 共通庫";
    }

    private void OnNodeStateChanged(object? sender, EventArgs e)
    {
        RequestRender(markDirty: true);
    }

    private void OnNodeInputSourceChangedByUser(object? sender, InputSourceMode mode)
    {
        if (sender is not FeatureNodeViewModel node || node.IsBuiltIn)
        {
            return;
        }

        if (!File.Exists(node.Definition.FilePath))
        {
            return;
        }

        try
        {
            var updated = _repository.UpdateFeatureInputSource(node.Definition.FilePath, mode);
            string label = mode == InputSourceMode.OriginalImage ? "原始圖 (original)" : "上一層 (previous)";
            StatusMessage = $"已更新 {updated.FileName} JSON inputSource：{label}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"同步輸入來源失敗：{ex.Message}";
        }
    }

    private void ReindexSteps()
    {
        for (int i = 0; i < FeatureStack.Count; i++)
        {
            FeatureStack[i].StepIndex = i + 1;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _repository.FeatureChanged -= OnFeatureFileChanged;
        _repository.CommonLibraryChanged -= OnCommonLibraryChanged;
        _repository.Dispose();
        _engine.Dispose();
    }
}
