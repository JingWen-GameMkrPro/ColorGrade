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

public sealed class FeatureRepository : IDisposable
{
    private readonly object _lock = new();
    private readonly Dictionary<string, FeatureDefinition> _definitionsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pathToId = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly ConcurrentDictionary<string, Timer> _debounceTimers = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public string FeaturesRootDirectory { get; }
    public string BuiltInDirectory { get; }
    public string CustomDirectory { get; }

    public event EventHandler<FeatureReloadedEventArgs>? FeatureChanged;
    public event EventHandler? RepositoryReloaded;

    public FeatureRepository(string? explicitRootDirectory = null)
    {
        FeaturesRootDirectory = explicitRootDirectory ?? ResolveFeaturesRootDirectory();
        BuiltInDirectory = Path.Combine(FeaturesRootDirectory, "BuiltIn");
        CustomDirectory = Path.Combine(FeaturesRootDirectory, "Custom");

        Directory.CreateDirectory(BuiltInDirectory);
        Directory.CreateDirectory(CustomDirectory);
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

    public void ScanAndLoadAll()
    {
        lock (_lock)
        {
            _definitionsById.Clear();
            _pathToId.Clear();

            LoadDirectory(BuiltInDirectory, FeatureCategory.BuiltIn);
            LoadDirectory(CustomDirectory, FeatureCategory.Custom);
        }

        RepositoryReloaded?.Invoke(this, EventArgs.Empty);
    }

    public void StartWatching()
    {
        StopWatching();
        AttachWatcher(BuiltInDirectory, FeatureCategory.BuiltIn);
        AttachWatcher(CustomDirectory, FeatureCategory.Custom);
    }

    public void StopWatching()
    {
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
        var template = $$"""
            /* @feature
            {
              "id": "custom.{{safeName.ToLowerInvariant()}}",
              "name": "{{escapedDisplay}}",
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

            // 可用資源：
            //   SampleInput(uv)    -> 輸入影像 (Linear RGBA16F)
            //   SampleOriginal(uv) -> 原始影像 (Linear RGBA16F)
            //   ImageSize, TexelSize, InputIsOriginal, PassIndex
            //   SrgbToLinear(c), LinearToSrgb(c), Luminance(c)

            float4 Process(float2 uv)
            {
                float4 color = SampleInput(uv);
                float luma = Luminance(color.rgb);
                color.rgb = lerp(color.rgb, float3(luma, luma, luma), Strength);
                return color;
            }
            """;

        File.WriteAllText(filePath, template, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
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

    public static FeatureDefinition CompileFromSource(
        string filePath,
        string rawSource,
        FeatureCategory category,
        DateTime lastModifiedUtc)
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

        var wrappedSource = HlslWrapperGenerator.Generate(metadata, rawSource, fileName);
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

    private void LoadDirectory(string directory, FeatureCategory category)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, "*.hlsl", SearchOption.TopDirectoryOnly))
        {
            LoadSingleFile(file, category);
        }
    }

    private FeatureDefinition LoadSingleFile(string filePath, FeatureCategory category)
    {
        string rawSource = ReadFileWithRetry(filePath);
        DateTime lastWriteUtc = File.GetLastWriteTimeUtc(filePath);
        var def = CompileFromSource(filePath, rawSource, category, lastWriteUtc);

        lock (_lock)
        {
            if (_pathToId.TryGetValue(filePath, out var previousId) && previousId != def.Id)
            {
                _definitionsById.Remove(previousId);
            }

            _pathToId[filePath] = def.Id;
            _definitionsById[def.Id] = def;
        }

        return def;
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

    private void AttachWatcher(string directory, FeatureCategory category)
    {
        var watcher = new FileSystemWatcher(directory, "*.hlsl")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.Size,
            IncludeSubdirectories = false,
            EnableRaisingEvents = true
        };

        watcher.Changed += (_, e) => ScheduleReload(e.FullPath, category, deleted: false);
        watcher.Created += (_, e) => ScheduleReload(e.FullPath, category, deleted: false);
        watcher.Deleted += (_, e) => ScheduleReload(e.FullPath, category, deleted: true);
        watcher.Renamed += (_, e) =>
        {
            if (e.OldFullPath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase))
            {
                ScheduleReload(e.OldFullPath, category, deleted: true);
            }
            if (e.FullPath.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase))
            {
                ScheduleReload(e.FullPath, category, deleted: false);
            }
        };

        _watchers.Add(watcher);
    }

    private void ScheduleReload(string fullPath, FeatureCategory category, bool deleted)
    {
        if (_disposed) return;

        _debounceTimers.AddOrUpdate(
            fullPath,
            path => new Timer(_ => ExecuteReload(path, category, deleted), null, 150, Timeout.Infinite),
            (path, existing) =>
            {
                existing.Dispose();
                return new Timer(_ => ExecuteReload(path, category, deleted), null, 150, Timeout.Infinite);
            });
    }

    private void ExecuteReload(string fullPath, FeatureCategory category, bool deleted)
    {
        if (_disposed) return;

        if (_debounceTimers.TryRemove(fullPath, out var timer))
        {
            timer.Dispose();
        }

        if (deleted || !File.Exists(fullPath))
        {
            lock (_lock)
            {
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
