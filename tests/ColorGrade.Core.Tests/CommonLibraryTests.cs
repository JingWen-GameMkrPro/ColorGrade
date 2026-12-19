using System.IO;
using ColorGrade.Core.Engine;
using ColorGrade.Core.Models;
using ColorGrade.Core.Services;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class CommonLibraryTests
{
    private static double SrgbToLinear(byte value)
    {
        double s = value / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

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
    public void CommonLibrary_FunctionsAreUsableDirectlyInFeatureProcess_OnRealD3D11Gpu()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ColorGrade_CommonGpu_{Guid.NewGuid():N}");
        try
        {
            using var repo = new FeatureRepository(tempRoot);
            var libPath = Path.Combine(repo.CommonDirectory, "MyLib.hlsl");
            File.WriteAllText(libPath, """
                float3 BoostRed(float3 rgb, float factor)
                {
                    return float3(rgb.r * factor, rgb.g, rgb.b);
                }
                """);

            var featPath = Path.Combine(repo.CustomDirectory, "UseCommon.hlsl");
            File.WriteAllText(featPath, """
                /* @feature
                {
                  "id": "custom.usecommon",
                  "name": "UseCommon",
                  "inputSource": "previous",
                  "params": []
                }
                */
                float4 Process(float2 uv)
                {
                    float4 c = Sample(uv);
                    c.rgb = BoostRed(c.rgb, 2.0);
                    return c;
                }
                """);

            repo.ScanAndLoadAll();

            var commonLibs = repo.GetCommonLibraries();
            Assert.Single(commonLibs);
            Assert.Null(commonLibs[0].CompileError);
            Assert.Contains("BoostRed", commonLibs[0].FunctionNames);

            var def = repo.GetById("custom.usecommon");
            Assert.NotNull(def);
            Assert.Null(def!.CompileError);

            using var engine = new D3D11PipelineEngine();
            const byte baseVal = 118; // ~0.18 linear
            engine.SetSourceImage(CreateSolidImage(8, 8, baseVal, baseVal, baseVal));
            double baseLinear = SrgbToLinear(baseVal);

            var node = new FeatureNode { DefinitionId = def.Id };
            var res = engine.Render(new[] { node }, repo.GetAllDefinitionsSnapshot());
            Assert.Empty(res.NodeErrors);

            double outRedLinear = SrgbToLinear(res.BgraPixels[2]);
            Assert.InRange(outRedLinear, baseLinear * 1.9, baseLinear * 2.1);
            Assert.InRange(res.BgraPixels[1], baseVal - 1, baseVal + 1); // G unchanged
            Assert.InRange(res.BgraPixels[0], baseVal - 1, baseVal + 1); // B unchanged
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void CommonLibrary_SaveRecompilesAllFeatures_AndReportsExactCommonLineOnError()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ColorGrade_CommonReload_{Guid.NewGuid():N}");
        try
        {
            using var repo = new FeatureRepository(tempRoot);
            var libPath = Path.Combine(repo.CommonDirectory, "MyMath.hlsl");
            File.WriteAllText(libPath, """
                float3 ScaleAll(float3 rgb)
                {
                    return rgb * 2.0;
                }
                """);

            var featPath = Path.Combine(repo.CustomDirectory, "Caller.hlsl");
            File.WriteAllText(featPath, """
                /* @feature { "id": "custom.caller", "name": "Caller" } */
                float4 Process(float2 uv)
                {
                    float4 c = Sample(uv);
                    c.rgb = ScaleAll(c.rgb);
                    return c;
                }
                """);

            repo.ScanAndLoadAll();
            Assert.Null(repo.GetById("custom.caller")!.CompileError);

            // Introduce syntax error on line 4 of Common/MyMath.hlsl
            var (_, err) = repo.SaveCommonLibrarySource(libPath, """
                // line 1
                float3 ScaleAll(float3 rgb)
                {
                    return undefined_symbol_here;
                }
                """);

            Assert.NotNull(err);
            Assert.Contains("Common/MyMath.hlsl(4,", err);
            Assert.NotNull(repo.GetById("custom.caller")!.CompileError);

            // Fix common library -> feature automatically recompiles cleanly and updates behavior
            var (fixedLib, fixedErr) = repo.SaveCommonLibrarySource(libPath, """
                float3 ScaleAll(float3 rgb)
                {
                    return rgb * 0.5;
                }
                """);

            Assert.Null(fixedErr);
            Assert.NotNull(fixedLib);
            Assert.Null(fixedLib!.CompileError);
            Assert.Null(repo.GetById("custom.caller")!.CompileError);

            using var engine = new D3D11PipelineEngine();
            const byte baseVal = 150;
            engine.SetSourceImage(CreateSolidImage(4, 4, baseVal, baseVal, baseVal));
            var res = engine.Render(
                new[] { new FeatureNode { DefinitionId = "custom.caller" } },
                repo.GetAllDefinitionsSnapshot());
            Assert.Empty(res.NodeErrors);
            Assert.InRange(SrgbToLinear(res.BgraPixels[2]), SrgbToLinear(baseVal) * 0.45, SrgbToLinear(baseVal) * 0.55);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void CreateCommonLibrary_ScaffoldsCompilableFile_AndIsExcludedFromFeatureLists()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ColorGrade_CreateCommon_{Guid.NewGuid():N}");
        try
        {
            using var repo = new FeatureRepository(tempRoot);
            var created = repo.CreateCommonLibrary("ToneMap");

            Assert.True(File.Exists(created.FilePath));
            Assert.Equal("ToneMap.hlsl", created.FileName);
            Assert.Null(created.CompileError);
            Assert.Contains("ApplyToneMap", created.FunctionNames);

            Assert.Single(repo.GetCommonLibraries());
            Assert.Empty(repo.GetByCategory(FeatureCategory.Custom));
            Assert.Empty(repo.GetByCategory(FeatureCategory.BuiltIn));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }
}
