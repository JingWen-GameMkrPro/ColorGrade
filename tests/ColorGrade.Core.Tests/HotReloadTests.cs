using System.IO;
using ColorGrade.Core.Engine;
using ColorGrade.Core.Models;
using ColorGrade.Core.Services;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class HotReloadTests
{
    private static ImageData CreateSolidImage(int width, int height, byte r, byte g, byte b)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 0] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = 255;
        }
        return new ImageData { Width = width, Height = height, BgraPixels = pixels };
    }

    [Fact]
    public void ReloadAll_RecompilesModifiedFeatureFromDisk_AndChangesGpuOutput()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ColorGrade_ReloadAll_{Guid.NewGuid():N}");
        try
        {
            using var repo = new FeatureRepository(tempRoot);
            var filePath = Path.Combine(repo.CustomDirectory, "Tint.hlsl");
            File.WriteAllText(filePath, """
                /* @feature { "id": "custom.tint", "name": "Tint" } */
                float4 Process(float2 uv)
                {
                    return float4(0.0, 0.0, 1.0, 1.0); // Pure Blue
                }
                """);

            repo.ScanAndLoadAll();
            using var engine = new D3D11PipelineEngine();
            engine.SetSourceImage(CreateSolidImage(4, 4, 128, 128, 128));
            var node = new FeatureNode { DefinitionId = "custom.tint" };

            var resBlue = engine.Render(new[] { node }, repo.GetAllDefinitionsSnapshot());
            Assert.Empty(resBlue.NodeErrors);
            Assert.True(resBlue.BgraPixels[0] > 240 && resBlue.BgraPixels[2] < 10);

            // Simulate external modification directly on disk
            File.WriteAllText(filePath, """
                /* @feature { "id": "custom.tint", "name": "Tint" } */
                float4 Process(float2 uv)
                {
                    return float4(1.0, 0.0, 0.0, 1.0); // Pure Red
                }
                """);

            var (featureCount, _, errorCount) = repo.ReloadAll();
            Assert.Equal(1, featureCount);
            Assert.Equal(0, errorCount);

            engine.EvictAllShaderCaches();
            var resRed = engine.Render(new[] { node }, repo.GetAllDefinitionsSnapshot());
            Assert.Empty(resRed.NodeErrors);
            Assert.True(resRed.BgraPixels[2] > 240 && resRed.BgraPixels[0] < 10);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void WatcherAndPollingFallback_AutoDetectsAtomicSafeSaveReplace()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ColorGrade_AtomicSave_{Guid.NewGuid():N}");
        try
        {
            using var repo = new FeatureRepository(tempRoot);
            var filePath = Path.Combine(repo.CustomDirectory, "Live.hlsl");
            File.WriteAllText(filePath, """
                /* @feature { "id": "custom.live", "name": "Live" } */
                float4 Process(float2 uv) { return float4(0.0, 0.0, 1.0, 1.0); }
                """);

            repo.ScanAndLoadAll();
            repo.StartWatching();

            using var reloadedSignal = new ManualResetEventSlim(false);
            FeatureReloadedEventArgs? lastEvent = null;
            repo.FeatureChanged += (_, e) =>
            {
                if (string.Equals(e.FilePath, filePath, StringComparison.OrdinalIgnoreCase) &&
                    !e.WasDeleted &&
                    e.Definition is not null &&
                    e.Definition.RawSource.Contains("1.0, 0.0, 0.0"))
                {
                    lastEvent = e;
                    reloadedSignal.Set();
                }
            };

            // Simulate VS Code / Visual Studio atomic temp-file save & replace
            var tmpPath = Path.Combine(repo.CustomDirectory, $"Live.hlsl.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(tmpPath, """
                /* @feature { "id": "custom.live", "name": "Live" } */
                float4 Process(float2 uv) { return float4(1.0, 0.0, 0.0, 1.0); }
                """);
            File.Move(tmpPath, filePath, overwrite: true);

            bool signaled = reloadedSignal.Wait(TimeSpan.FromSeconds(3));
            Assert.True(signaled, "原子覆寫存檔後應自動觸發 Hot-Reload（不得誤判為刪除）。");
            Assert.NotNull(lastEvent?.Definition);
            Assert.Null(lastEvent!.Definition!.CompileError);

            using var engine = new D3D11PipelineEngine();
            engine.SetSourceImage(CreateSolidImage(4, 4, 128, 128, 128));
            var res = engine.Render(
                new[] { new FeatureNode { DefinitionId = "custom.live" } },
                repo.GetAllDefinitionsSnapshot());
            Assert.Empty(res.NodeErrors);
            Assert.True(res.BgraPixels[2] > 240 && res.BgraPixels[0] < 10);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }
}
