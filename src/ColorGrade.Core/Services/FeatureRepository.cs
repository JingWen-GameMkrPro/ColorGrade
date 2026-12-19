using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ColorGrade.Core.Models;
using ColorGrade.Core.Shaders;

namespace ColorGrade.Core.Services;

public sealed class FeatureReloadedEventArgs : EventArgs
{
    public FeatureReloadedEventArgs(FeatureDefinition? definition, string filePath, bool wasDeleted = false)
    {
        Definition = definition;
        FilePath = filePath;
        WasDeleted = wasDeleted;
    }

    public FeatureDefinition? Definition { get; }
    public string FilePath { get; }
    public bool WasDeleted { get; }
}

public sealed class CommonLibraryReloadedEventArgs : EventArgs
{
    public CommonLibraryReloadedEventArgs(
        string filePath,
        string fileName,
        bool wasDeleted,
        string? compileError,
        int reloadedFeatureCount)
    {
        FilePath = filePath;
        FileName = fileName;
        WasDeleted = wasDeleted;
        CompileError = compileError;
        ReloadedFeatureCount = reloadedFeatureCount;
    }

    public string FilePath { get; }
    public string FileName { get; }
    public bool WasDeleted { get; }
    public string? CompileError { get; }
    public int ReloadedFeatureCount { get; }
}

public sealed partial class FeatureRepository : IDisposable
{
    private static readonly FeatureMetadata ValidationDummyMetadata = new()
    {
        Id = "common.validation",
        Name = "CommonValidation"
    };

    private const string ValidationDummyProcess = "float4 Process(float2 uv) { return Sample(uv); }";

    [GeneratedRegex(@"^\s*(?:float[1-4](?:x[1-4])?|float|half[1-4]?|int[1-4]?|uint[1-4]?|bool|void)\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.Multiline)]
    private static partial Regex TopLevelFunctionRegex();

    private readonly object _lock = new();
    private readonly Dictionary<string, FeatureDefinition> _definitionsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pathToId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime LastWriteUtc, long Length)> _trackedFileStamps = new(StringComparer.OrdinalIgnoreCase);
    private List<CommonLibraryFile> _commonLibraries = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly ConcurrentDictionary<string, Timer> _debounceTimers = new(StringComparer.OrdinalIgnoreCase);
    private Timer? _pollTimer;
    private int _pollRunning;
    private bool _disposed;

    public const string TemplateFileName = "_Template.hlsl";

    public string FeaturesRootDirectory { get; }
    public string BuiltInDirectory { get; }
    public string CustomDirectory { get; }
    public string CommonDirectory { get; }
    public string TemplateFilePath => Path.Combine(CustomDirectory, TemplateFileName);

    public event EventHandler<FeatureReloadedEventArgs>? FeatureChanged;
    public event EventHandler<CommonLibraryReloadedEventArgs>? CommonLibraryChanged;
    public event EventHandler? RepositoryReloaded;

    public FeatureRepository(string? explicitRootDirectory = null)
    {
        FeaturesRootDirectory = explicitRootDirectory ?? ResolveFeaturesRootDirectory();
        BuiltInDirectory = Path.Combine(FeaturesRootDirectory, "BuiltIn");
        CustomDirectory = Path.Combine(FeaturesRootDirectory, "Custom");
        CommonDirectory = Path.Combine(FeaturesRootDirectory, "Common");

        Directory.CreateDirectory(BuiltInDirectory);
        Directory.CreateDirectory(CustomDirectory);
        Directory.CreateDirectory(CommonDirectory);
        EnsureTemplateExists();
    }

    public static string ResolveFeaturesRootDirectory()
    {
        // During development, prefer the repo's Features/ folder so Hot-Reload works directly with source files.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var slnPath = Path.Combine(dir.FullName, "ColorGrade.sln");
            var featuresPath = Path.Combine(dir.FullName, "Features");
            if (File.Exists(slnPath) && Directory.Exists(featuresPath))
            {
                return featuresPath;
            }
            dir = dir.Parent;
        }

        return Path.Combine(AppContext.BaseDirectory, "Features");
    }

    public IReadOnlyDictionary<string, FeatureDefinition> GetAllDefinitionsSnapshot()
    {
        lock (_lock)
        {
            return new Dictionary<string, FeatureDefinition>(_definitionsById, StringComparer.Ordinal);
        }
    }

    public IReadOnlyList<FeatureDefinition> GetByCategory(FeatureCategory category)
    {
        lock (_lock)
        {
            return _definitionsById.Values
                .Where(d => d.Category == category)
                .OrderBy(d => d.Metadata.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public FeatureDefinition? GetById(string id)
    {
        lock (_lock)
        {
            return _definitionsById.TryGetValue(id, out var def) ? def : null;
        }
    }

    public IReadOnlyList<CommonLibraryFile> GetCommonLibraries()
    {
        lock (_lock)
        {
            return _commonLibraries.ToList();
        }
    }

    public CommonLibraryFile? GetCommonLibraryByPath(string filePath)
    {
        lock (_lock)
        {
            return _commonLibraries.FirstOrDefault(c =>
                string.Equals(c.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void ScanAndLoadAll()
    {
        lock (_lock)
        {
            _trackedFileStamps.Clear();
            LoadCommonLibrariesLocked();
            _definitionsById.Clear();
            _pathToId.Clear();

            LoadDirectoryLocked(BuiltInDirectory, FeatureCategory.BuiltIn);
            LoadDirectoryLocked(CustomDirectory, FeatureCategory.Custom);
        }

        RepositoryReloaded?.Invoke(this, EventArgs.Empty);
    }

    public (int FeatureCount, int CommonCount, int ErrorCount) ReloadAll()
    {
        int featureCount;
        int commonCount;
        int errorCount;

        lock (_lock)
        {
            _trackedFileStamps.Clear();
            LoadCommonLibrariesLocked();
            _definitionsById.Clear();
            _pathToId.Clear();

            LoadDirectoryLocked(BuiltInDirectory, FeatureCategory.BuiltIn);
            LoadDirectoryLocked(CustomDirectory, FeatureCategory.Custom);

            featureCount = _definitionsById.Count;
            commonCount = _commonLibraries.Count;
            errorCount = _definitionsById.Values.Count(d => !string.IsNullOrEmpty(d.CompileError)) +
                         _commonLibraries.Count(c => !string.IsNullOrEmpty(c.CompileError));
        }

        RepositoryReloaded?.Invoke(this, EventArgs.Empty);
        return (featureCount, commonCount, errorCount);
    }

    public void StartWatching()
    {
        StopWatching();
        AttachFeatureWatcher(BuiltInDirectory, FeatureCategory.BuiltIn);
        AttachFeatureWatcher(CustomDirectory, FeatureCategory.Custom);
        AttachCommonWatcher(CommonDirectory);

        // Lightweight fallback poll (500ms) guarantees Hot-Reload even when editors use atomic
        // temp-file renames or OS/sync-folder watchers drop FileSystemWatcher notifications.
        _pollTimer = new Timer(_ => PollForMissedFileChanges(), null, 500, 500);
    }

    public void StopWatching()
    {
        _pollTimer?.Dispose();
        _pollTimer = null;

        foreach (var watcher in _watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        _watchers.Clear();

        foreach (var timer in _debounceTimers.Values)
        {
            timer.Dispose();
        }
        _debounceTimers.Clear();
    }

    public static string GetDefaultTemplateSource() =>
        """
        /* @feature
        {
          "id": "custom.{{ID}}",
          "name": "{{NAME}}",
          "inputSource": "previous",
          "description": "自定義 HLSL 著色器：修改並儲存後會立即熱重載。",
          "author": "User",
          "params": [
            {
              "name": "Strength",
              "label": "強度",
              "type": "float",
              "default": 0.5,
              "min": 0.0,
              "max": 1.0,
              "step": 0.01
            }
          ]
        }
        */

        // 可用佔位符（建立新 Feature 時自動替換）：
        //   {{ID}}   -> 檔案識別名稱（小寫英數）
        //   {{NAME}} -> 顯示名稱
        //
        // 內建介面與輔助函式：
        //   Sample(uv)          -> 系統自動依 JSON inputSource ("previous" / "original") 決定取樣來源（Linear RGBA16F）
        //   SamplePrevious(uv)  -> 永遠讀取上一層 Feature 的輸出（Linear RGBA16F）
        //   SampleOriginal(uv)  -> 永遠讀取原始影像（Linear RGBA16F）
        //   IsOriginalInput()   -> 回傳 bool：true 代表目前輸入為「原始圖」，false 代表「上一層輸出」
        //   InputIsOriginal     -> int（1 = 原始圖、0 = 上一層輸出）
        //   PassIndex           -> int（目前位於第幾個啟用的計算 Pass，從 0 開始）
        //   ImageSize / TexelSize / SrgbToLinear(c) / LinearToSrgb(c) / Luminance(c)
        //   共通函式庫 (Features/Common/*.hlsl) 內的所有函式皆可直接呼叫，無需 #include

        float4 Process(float2 uv)
        {
            // Sample(uv) 會自動依照上方 JSON inputSource 或卡片切換狀態取樣，系統不會修改此程式碼
            float4 color = Sample(uv);
            float luma = Luminance(color.rgb);

            color.rgb = lerp(color.rgb, float3(luma, luma, luma), Strength);
            return color;
        }
        """;

    public string GetCustomTemplateSource()
    {
        EnsureTemplateExists();
        return ReadFileWithRetry(TemplateFilePath);
    }

    public void SaveCustomTemplateSource(string templateSource)
    {
        Directory.CreateDirectory(CustomDirectory);
        File.WriteAllText(TemplateFilePath, templateSource, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public string ResetCustomTemplateToDefault()
    {
        var defaultTemplate = GetDefaultTemplateSource();
        SaveCustomTemplateSource(defaultTemplate);
        return defaultTemplate;
    }

    public string? ValidateTemplateSource(string templateSource)
    {
        var previewSource = ApplyTemplatePlaceholders(templateSource, "template_preview", "Template Preview");
        var commonSnapshot = GetCommonLibraries();
        var def = CompileFromSource(TemplateFileName, previewSource, FeatureCategory.Custom, DateTime.UtcNow, commonSnapshot);
        return def.CompileError;
    }

    public CommonLibraryFile CreateCommonLibrary(string requestedName)
    {
        var safeName = Regex.Replace(requestedName.Trim(), @"[^A-Za-z0-9_\-]", string.Empty);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = $"CommonUtils_{DateTime.Now:HHmmss}";
        }

        var filePath = Path.Combine(CommonDirectory, $"{safeName}.hlsl");
        if (File.Exists(filePath))
        {
            int suffix = 2;
            while (File.Exists(Path.Combine(CommonDirectory, $"{safeName}_{suffix}.hlsl")))
            {
                suffix++;
            }
            safeName = $"{safeName}_{suffix}";
            filePath = Path.Combine(CommonDirectory, $"{safeName}.hlsl");
        }

        var fnSuffix = Regex.Replace(safeName, @"[^A-Za-z0-9_]", string.Empty);
        if (string.IsNullOrEmpty(fnSuffix) || char.IsDigit(fnSuffix[0]))
        {
            fnSuffix = "Custom" + fnSuffix;
        }

        var starter = $$"""
            // ============================================================================
            // 自定義共通 HLSL 函式庫 (Features/Common/{{safeName}}.hlsl)
            // 在這裡宣告的函式會自動注入至每個 Feature，存檔即觸發所有 Feature 熱重載！
            // ============================================================================

            float3 Apply{{fnSuffix}}(float3 linearRgb, float amount)
            {
                float luma = Luminance(linearRgb);
                return lerp(linearRgb, float3(luma, luma, luma), saturate(amount));
            }
            """;

        File.WriteAllText(filePath, starter, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var (file, _) = ReloadCommonAndAllFeatures(filePath, wasDeleted: false);
        return file ?? new CommonLibraryFile
        {
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            RawSource = starter,
            LastModifiedUtc = DateTime.UtcNow
        };
    }

    public (CommonLibraryFile? File, string? ValidationError) SaveCommonLibrarySource(string filePath, string newSource)
    {
        Directory.CreateDirectory(CommonDirectory);
        File.WriteAllText(filePath, newSource, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return ReloadCommonAndAllFeatures(filePath, wasDeleted: false);
    }

    private void EnsureTemplateExists()
    {
        if (!File.Exists(TemplateFilePath))
        {
            SaveCustomTemplateSource(GetDefaultTemplateSource());
        }
    }

    private static bool IsIgnoredFile(string path)
    {
        var fileName = Path.GetFileName(path);
        return fileName.StartsWith("_", StringComparison.Ordinal);
    }

    private static bool IsCommonShaderExtension(string path)
    {
        return path.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".hlsli", StringComparison.OrdinalIgnoreCase);
    }

    private static string ApplyTemplatePlaceholders(string template, string idValue, string displayNameEscaped)
    {
        return template
            .Replace("{{ID}}", idValue, StringComparison.Ordinal)
            .Replace("{{NAME}}", displayNameEscaped, StringComparison.Ordinal);
    }

    public FeatureDefinition CreateCustomFeature(string requestedName, string displayName)
    {
        var safeName = Regex.Replace(requestedName.Trim(), @"[^A-Za-z0-9_\-]", string.Empty);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = $"CustomEffect_{DateTime.Now:HHmmss}";
        }

        var filePath = Path.Combine(CustomDirectory, $"{safeName}.hlsl");
        if (File.Exists(filePath))
        {
            int suffix = 2;
            while (File.Exists(Path.Combine(CustomDirectory, $"{safeName}_{suffix}.hlsl")))
            {
                suffix++;
            }
            safeName = $"{safeName}_{suffix}";
            filePath = Path.Combine(CustomDirectory, $"{safeName}.hlsl");
        }

        var cleanDisplayName = string.IsNullOrWhiteSpace(displayName) ? safeName : displayName.Trim();
        var escapedDisplay = cleanDisplayName.Replace("\"", "\\\"");
        var template = GetCustomTemplateSource();
        var generated = ApplyTemplatePlaceholders(template, safeName.ToLowerInvariant(), escapedDisplay);

        File.WriteAllText(filePath, generated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var def = LoadSingleFile(filePath, FeatureCategory.Custom);
        FeatureChanged?.Invoke(this, new FeatureReloadedEventArgs(def, filePath));
        return def;
    }

    public FeatureDefinition SaveFeatureSource(string filePath, string newSource)
    {
        var category = IsUnderDirectory(filePath, BuiltInDirectory)
            ? FeatureCategory.BuiltIn
            : FeatureCategory.Custom;

        File.WriteAllText(filePath, newSource, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var def = LoadSingleFile(filePath, category);
        FeatureChanged?.Invoke(this, new FeatureReloadedEventArgs(def, filePath));
        return def;
    }

    public FeatureDefinition UpdateFeatureInputSource(string filePath, InputSourceMode mode)
    {
        string current = ReadFileWithRetry(filePath);
        string updated = FeatureInputSourceSync.ApplyInputSourceToSource(current, mode);
        if (updated == current)
        {
            return LoadSingleFile(
                filePath,
                IsUnderDirectory(filePath, BuiltInDirectory) ? FeatureCategory.BuiltIn : FeatureCategory.Custom);
        }

        return SaveFeatureSource(filePath, updated);
    }

    public static FeatureDefinition CompileFromSource(
        string filePath,
        string rawSource,
        FeatureCategory category,
        DateTime lastModifiedUtc,
        IReadOnlyList<CommonLibraryFile>? commonLibraries = null)
    {
        var fileName = Path.GetFileName(filePath);
        var fileNameWithoutExt = Path.GetFileNameWithoutExtension(filePath);
        var (metadata, parseError) = FeatureMetadataParser.Parse(rawSource, fileNameWithoutExt, category);

        if (parseError is not null)
        {
            return new FeatureDefinition
            {
                Id = metadata.Id,
                FilePath = filePath,
                FileName = fileName,
                Category = category,
                Metadata = metadata,
                RawSource = rawSource,
                WrappedSource = string.Empty,
                CompiledBytecode = null,
                BytecodeHash = null,
                CompileError = parseError,
                LastModifiedUtc = lastModifiedUtc
            };
        }

        var wrappedSource = HlslWrapperGenerator.Generate(metadata, rawSource, fileName, commonLibraries);
        var (bytecode, compileError) = HlslCompilerService.CompilePixelShader(wrappedSource, fileName);

        return new FeatureDefinition
        {
            Id = metadata.Id,
            FilePath = filePath,
            FileName = fileName,
            Category = category,
            Metadata = metadata,
            RawSource = rawSource,
            WrappedSource = wrappedSource,
            CompiledBytecode = bytecode,
            BytecodeHash = bytecode is not null ? HlslCompilerService.ComputeBytecodeHash(bytecode) : null,
            CompileError = compileError,
            LastModifiedUtc = lastModifiedUtc
        };
    }

    private (CommonLibraryFile? File, string? ValidationError) ReloadCommonAndAllFeatures(string triggerPath, bool wasDeleted)
    {
        int reloadedFeatureCount;
        string? combinedValidationError;
        CommonLibraryFile? targetFile;

        lock (_lock)
        {
            combinedValidationError = LoadCommonLibrariesLocked();
            targetFile = _commonLibraries.FirstOrDefault(c =>
                string.Equals(c.FilePath, triggerPath, StringComparison.OrdinalIgnoreCase));

            _definitionsById.Clear();
            _pathToId.Clear();
            LoadDirectoryLocked(BuiltInDirectory, FeatureCategory.BuiltIn);
            LoadDirectoryLocked(CustomDirectory, FeatureCategory.Custom);
            reloadedFeatureCount = _definitionsById.Count;
        }

        var errorToReport = targetFile?.CompileError ?? combinedValidationError;
        CommonLibraryChanged?.Invoke(
            this,
            new CommonLibraryReloadedEventArgs(
                triggerPath,
                Path.GetFileName(triggerPath),
                wasDeleted,
                errorToReport,
                reloadedFeatureCount));

        RepositoryReloaded?.Invoke(this, EventArgs.Empty);
        return (targetFile, errorToReport);
    }

    private string? LoadCommonLibrariesLocked()
    {
        if (!Directory.Exists(CommonDirectory))
        {
            _commonLibraries = new List<CommonLibraryFile>();
            return null;
        }

        var files = Directory.EnumerateFiles(CommonDirectory, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => IsCommonShaderExtension(f) && !IsIgnoredFile(f))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var loaded = new List<CommonLibraryFile>(files.Count);
        foreach (var path in files)
        {
            string raw = ReadFileWithRetry(path);
            RecordFileStampLocked(path);
            loaded.Add(new CommonLibraryFile
            {
                FilePath = path,
                FileName = Path.GetFileName(path),
                RawSource = raw,
                LastModifiedUtc = File.GetLastWriteTimeUtc(path),
                FunctionNames = ExtractFunctionNames(raw)
            });
        }

        // Validate combined common libraries against a minimal dummy shader to catch syntax/type errors.
        string? combinedError = null;
        if (loaded.Count > 0)
        {
            var testWrapped = HlslWrapperGenerator.Generate(
                ValidationDummyMetadata,
                ValidationDummyProcess,
                "CommonValidation.hlsl",
                loaded);
            var (_, compileErr) = HlslCompilerService.CompilePixelShader(testWrapped, "CommonValidation.hlsl");
            combinedError = compileErr;

            if (!string.IsNullOrWhiteSpace(compileErr))
            {
                // Associate errors matching Common/<FileName> directly onto the offending file(s).
                for (int i = 0; i < loaded.Count; i++)
                {
                    var lib = loaded[i];
                    var marker = $"Common/{lib.FileName}";
                    bool fileMentioned = compileErr.Contains(marker, StringComparison.OrdinalIgnoreCase);
                    if (fileMentioned || loaded.Count == 1)
                    {
                        loaded[i] = new CommonLibraryFile
                        {
                            FilePath = lib.FilePath,
                            FileName = lib.FileName,
                            RawSource = lib.RawSource,
                            LastModifiedUtc = lib.LastModifiedUtc,
                            FunctionNames = lib.FunctionNames,
                            CompileError = compileErr
                        };
                    }
                }
            }
        }

        _commonLibraries = loaded;
        return combinedError;
    }

    private static IReadOnlyList<string> ExtractFunctionNames(string source)
    {
        // Strip comments first so commented-out examples don't appear as functions.
        var withoutBlock = Regex.Replace(source, @"/\*[\s\S]*?\*/", string.Empty);
        var withoutLine = Regex.Replace(withoutBlock, @"//[^\r\n]*", string.Empty);

        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in TopLevelFunctionRegex().Matches(withoutLine))
        {
            var fn = m.Groups[1].Value;
            if (seen.Add(fn))
            {
                names.Add(fn);
            }
        }
        return names;
    }

    private void LoadDirectoryLocked(string directory, FeatureCategory category)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, "*.hlsl", SearchOption.TopDirectoryOnly))
        {
            if (IsIgnoredFile(file)) continue;
            LoadSingleFileLocked(file, category);
        }
    }

    private FeatureDefinition LoadSingleFile(string filePath, FeatureCategory category)
    {
        lock (_lock)
        {
            return LoadSingleFileLocked(filePath, category);
        }
    }

    private FeatureDefinition LoadSingleFileLocked(string filePath, FeatureCategory category)
    {
        string rawSource = ReadFileWithRetry(filePath);
        DateTime lastWriteUtc = File.GetLastWriteTimeUtc(filePath);
        RecordFileStampLocked(filePath);
        var def = CompileFromSource(filePath, rawSource, category, lastWriteUtc, _commonLibraries);

        if (_pathToId.TryGetValue(filePath, out var previousId) && previousId != def.Id)
        {
            _definitionsById.Remove(previousId);
        }

        _pathToId[filePath] = def.Id;
        _definitionsById[def.Id] = def;
        return def;
    }

    private void RecordFileStampLocked(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (info.Exists)
            {
                _trackedFileStamps[filePath] = (info.LastWriteTimeUtc, info.Length);
            }
        }
        catch
        {
            // Ignore transient stat failure.
        }
    }

    private void PollForMissedFileChanges()
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _pollRunning, 1, 0) != 0) return;

        try
        {
            // 1. Check Common libraries
            if (Directory.Exists(CommonDirectory))
            {
                var currentCommonFiles = Directory.EnumerateFiles(CommonDirectory, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(f => IsCommonShaderExtension(f) && !IsIgnoredFile(f))
                    .ToList();

                foreach (var path in currentCommonFiles)
                {
                    if (HasStampChanged(path))
                    {
                        ScheduleCommonReload(path, deleted: false);
                        return;
                    }
                }

                List<string> trackedCommons;
                lock (_lock)
                {
                    trackedCommons = _commonLibraries.Select(c => c.FilePath).ToList();
                }
                foreach (var oldPath in trackedCommons)
                {
                    if (!File.Exists(oldPath))
                    {
                        ScheduleCommonReload(oldPath, deleted: true);
                        return;
                    }
                }
            }

            // 2. Check BuiltIn & Custom features
            CheckFeatureDirectoryStamps(BuiltInDirectory, FeatureCategory.BuiltIn);
            CheckFeatureDirectoryStamps(CustomDirectory, FeatureCategory.Custom);
        }
        catch
        {
            // Never crash background poll timer.
        }
        finally
        {
            Interlocked.Exchange(ref _pollRunning, 0);
        }
    }

    private void CheckFeatureDirectoryStamps(string directory, FeatureCategory category)
    {
        if (!Directory.Exists(directory)) return;

        var currentFiles = Directory.EnumerateFiles(directory, "*.hlsl", SearchOption.TopDirectoryOnly)
            .Where(f => !IsIgnoredFile(f))
            .ToList();

        foreach (var path in currentFiles)
        {
            if (HasStampChanged(path))
            {
                ScheduleFeatureReload(path, category, deleted: false);
            }
        }

        List<string> trackedPaths;
        lock (_lock)
        {
            trackedPaths = _pathToId.Keys
                .Where(p => IsUnderDirectory(p, directory))
                .ToList();
        }
        foreach (var oldPath in trackedPaths)
        {
            if (!File.Exists(oldPath))
            {
                ScheduleFeatureReload(oldPath, category, deleted: true);
            }
        }
    }

    private bool HasStampChanged(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists) return false;

            lock (_lock)
            {
                if (!_trackedFileStamps.TryGetValue(filePath, out var prev))
                {
                    return true;
                }
                return prev.LastWriteUtc != info.LastWriteTimeUtc || prev.Length != info.Length;
            }
        }
        catch
        {
            return false;
        }
    }

    private static string ReadFileWithRetry(string path)
    {
        const int maxAttempts = 6;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                Thread.Sleep(50);
            }
        }

        return File.ReadAllText(path, Encoding.UTF8);
    }

    private void AttachFeatureWatcher(string directory, FeatureCategory category)
    {
        // Watch *.* and filter .hlsl in C# so atomic safe-save temp-file renames (VS Code, VS, Notepad++)
        // are always captured reliably on Windows.
        var watcher = new FileSystemWatcher(directory, "*.*")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size | NotifyFilters.Attributes,
            InternalBufferSize = 65536,
            IncludeSubdirectories = false,
            EnableRaisingEvents = true
        };

        watcher.Changed += (_, e) => ScheduleFeatureReload(e.FullPath, category, deleted: false);
        watcher.Created += (_, e) => ScheduleFeatureReload(e.FullPath, category, deleted: false);
        watcher.Deleted += (_, e) => ScheduleFeatureReload(e.FullPath, category, deleted: true);
        watcher.Renamed += (_, e) =>
        {
            if (e.OldFullPath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase))
            {
                ScheduleFeatureReload(e.OldFullPath, category, deleted: true);
            }
            if (e.FullPath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase))
            {
                ScheduleFeatureReload(e.FullPath, category, deleted: false);
            }
        };

        _watchers.Add(watcher);
    }

    private void AttachCommonWatcher(string directory)
    {
        var watcher = new FileSystemWatcher(directory, "*.*")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size | NotifyFilters.Attributes,
            InternalBufferSize = 65536,
            IncludeSubdirectories = false,
            EnableRaisingEvents = true
        };

        watcher.Changed += (_, e) => ScheduleCommonReload(e.FullPath, deleted: false);
        watcher.Created += (_, e) => ScheduleCommonReload(e.FullPath, deleted: false);
        watcher.Deleted += (_, e) => ScheduleCommonReload(e.FullPath, deleted: true);
        watcher.Renamed += (_, e) =>
        {
            if (IsCommonShaderExtension(e.OldFullPath))
            {
                ScheduleCommonReload(e.OldFullPath, deleted: true);
            }
            if (IsCommonShaderExtension(e.FullPath))
            {
                ScheduleCommonReload(e.FullPath, deleted: false);
            }
        };

        _watchers.Add(watcher);
    }

    private void ScheduleFeatureReload(string fullPath, FeatureCategory category, bool deleted)
    {
        if (_disposed || !fullPath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) || IsIgnoredFile(fullPath)) return;

        _debounceTimers.AddOrUpdate(
            fullPath,
            path => new Timer(_ => ExecuteFeatureReload(path, category), null, 150, Timeout.Infinite),
            (path, existing) =>
            {
                existing.Dispose();
                return new Timer(_ => ExecuteFeatureReload(path, category), null, 150, Timeout.Infinite);
            });
    }

    private void ScheduleCommonReload(string fullPath, bool deleted)
    {
        if (_disposed || !IsCommonShaderExtension(fullPath) || IsIgnoredFile(fullPath)) return;

        var debounceKey = $"common::{fullPath}";
        _debounceTimers.AddOrUpdate(
            debounceKey,
            _ => new Timer(_ => ExecuteCommonReload(fullPath), null, 150, Timeout.Infinite),
            (_, existing) =>
            {
                existing.Dispose();
                return new Timer(_ => ExecuteCommonReload(fullPath), null, 150, Timeout.Infinite);
            });
    }

    private void ExecuteCommonReload(string fullPath)
    {
        if (_disposed) return;

        var debounceKey = $"common::{fullPath}";
        if (_debounceTimers.TryRemove(debounceKey, out var timer))
        {
            timer.Dispose();
        }

        bool actuallyDeleted = !File.Exists(fullPath);
        if (actuallyDeleted)
        {
            lock (_lock) { _trackedFileStamps.Remove(fullPath); }
        }

        try
        {
            ReloadCommonAndAllFeatures(fullPath, actuallyDeleted);
        }
        catch (Exception ex)
        {
            CommonLibraryChanged?.Invoke(
                this,
                new CommonLibraryReloadedEventArgs(
                    fullPath,
                    Path.GetFileName(fullPath),
                    actuallyDeleted,
                    $"重載共通函式庫失敗：{ex.Message}",
                    0));
        }
    }

    private void ExecuteFeatureReload(string fullPath, FeatureCategory category)
    {
        if (_disposed) return;

        if (_debounceTimers.TryRemove(fullPath, out var timer))
        {
            timer.Dispose();
        }

        // Check actual file existence rather than trusting transient Deleted events
        // fired during atomic safe-save temp-file replacements!
        if (!File.Exists(fullPath))
        {
            lock (_lock)
            {
                _trackedFileStamps.Remove(fullPath);
                if (_pathToId.Remove(fullPath, out var removedId))
                {
                    _definitionsById.Remove(removedId);
                }
            }
            FeatureChanged?.Invoke(this, new FeatureReloadedEventArgs(null, fullPath, wasDeleted: true));
            return;
        }

        try
        {
            var def = LoadSingleFile(fullPath, category);
            FeatureChanged?.Invoke(this, new FeatureReloadedEventArgs(def, fullPath));
        }
        catch (Exception ex)
        {
            var fallbackDef = new FeatureDefinition
            {
                Id = Path.GetFileNameWithoutExtension(fullPath),
                FilePath = fullPath,
                FileName = Path.GetFileName(fullPath),
                Category = category,
                Metadata = new FeatureMetadata
                {
                    Id = Path.GetFileNameWithoutExtension(fullPath),
                    Name = Path.GetFileNameWithoutExtension(fullPath)
                },
                CompileError = $"讀取檔案失敗：{ex.Message}",
                LastModifiedUtc = DateTime.UtcNow
            };
            FeatureChanged?.Invoke(this, new FeatureReloadedEventArgs(fallbackDef, fullPath));
        }
    }

    private static bool IsUnderDirectory(string path, string directory)
    {
        var fullPath = Path.GetFullPath(path);
        var fullDir = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWatching();
    }
}
