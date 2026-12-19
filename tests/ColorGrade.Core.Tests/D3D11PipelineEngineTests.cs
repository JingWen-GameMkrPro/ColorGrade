using System.IO;
using ColorGrade.Core.Engine;
using ColorGrade.Core.Models;
using ColorGrade.Core.Services;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class D3D11PipelineEngineTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ColorGrade.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("無法找到 ColorGrade.sln 專案根目錄。");
    }

    private static double SrgbToLinear(byte value)
    {
        double s = value / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    private static ImageData CreateSolidImage(int width, int height, byte r, byte g, byte b, byte a = 255)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 0] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = a;
        }
        return new ImageData { Width = width, Height = height, BgraPixels = pixels };
    }

    private static FeatureDefinition CompileExposureFixture()
    {
        const string exposureHlsl = """
            /* @feature
            {
              "id": "fixture.exposure",
              "name": "Exposure Fixture",
              "params": [
                { "name": "ExposureEV", "label": "EV", "type": "float", "default": 0.0, "min": -5.0, "max": 5.0, "step": 0.05 }
              ]
            }
            */
            float4 Process(float2 uv)
            {
                float4 color = SampleInput(uv);
                color.rgb *= exp2(ExposureEV);
                return color;
            }
            """;

        var def = FeatureRepository.CompileFromSource("ExposureFixture.hlsl", exposureHlsl, FeatureCategory.BuiltIn, DateTime.UtcNow);
        Assert.Null(def.CompileError);
        Assert.NotNull(def.CompiledBytecode);
        return def;
    }

    [Fact]
    public void RealFeatureFiles_CompileWithoutErrors()
    {
        var root = FindRepoRoot();
        using var repo = new FeatureRepository(Path.Combine(root, "Features"));
        repo.ScanAndLoadAll();

        var allDefs = repo.GetAllDefinitionsSnapshot().Values.ToList();
        foreach (var def in allDefs)
        {
            Assert.True(string.IsNullOrEmpty(def.CompileError), $"Feature '{def.FileName}' 編譯失敗：{def.CompileError}");
            Assert.NotNull(def.CompiledBytecode);
        }

        var commonLibs = repo.GetCommonLibraries();
        Assert.Contains(commonLibs, c => c.FileName.Equals("ColorMath.hlsl", StringComparison.OrdinalIgnoreCase));
        foreach (var lib in commonLibs)
        {
            Assert.True(string.IsNullOrEmpty(lib.CompileError), $"共通函式庫 '{lib.FileName}' 編譯失敗：{lib.CompileError}");
        }

        var templateError = repo.ValidateTemplateSource(repo.GetCustomTemplateSource());
        Assert.True(string.IsNullOrEmpty(templateError), $"_Template.hlsl 語法驗證失敗：{templateError}");
    }

    [Fact]
    public void Exposure_ZeroPlusOneMinusOne_MatchesLinearMath()
    {
        var exposure = CompileExposureFixture();
        var defs = new Dictionary<string, FeatureDefinition> { [exposure.Id] = exposure };

        using var engine = new D3D11PipelineEngine();
        // sRGB 118 ≈ linear 0.181 (classic middle gray)
        const byte midGray = 118;
        engine.SetSourceImage(CreateSolidImage(16, 16, midGray, midGray, midGray));
        double inputLinear = SrgbToLinear(midGray);

        // 0 EV -> identical within ±1
        var node0 = new FeatureNode
        {
            DefinitionId = exposure.Id,
            ParameterValues = { ["ExposureEV"] = 0.0 }
        };
        var res0 = engine.Render(new[] { node0 }, defs);
        Assert.Empty(res0.NodeErrors);
        Assert.InRange(res0.BgraPixels[2], midGray - 1, midGray + 1);

        // +1 EV -> linear ~2x
        var nodePlus1 = new FeatureNode
        {
            DefinitionId = exposure.Id,
            ParameterValues = { ["ExposureEV"] = 1.0 }
        };
        var resPlus1 = engine.Render(new[] { nodePlus1 }, defs);
        Assert.Empty(resPlus1.NodeErrors);
        double actualPlus1 = SrgbToLinear(resPlus1.BgraPixels[2]);
        Assert.InRange(actualPlus1, inputLinear * 1.92, inputLinear * 2.08);

        // -1 EV -> linear ~0.5x
        var nodeMinus1 = new FeatureNode
        {
            DefinitionId = exposure.Id,
            ParameterValues = { ["ExposureEV"] = -1.0 }
        };
        var resMinus1 = engine.Render(new[] { nodeMinus1 }, defs);
        Assert.Empty(resMinus1.NodeErrors);
        double actualMinus1 = SrgbToLinear(resMinus1.BgraPixels[2]);
        Assert.InRange(actualMinus1, inputLinear * 0.45, inputLinear * 0.55);
    }

    [Fact]
    public void InputSourceToggle_PreviousVsOriginal_ProducesExpectedLuminance()
    {
        var exposure = CompileExposureFixture();
        var defs = new Dictionary<string, FeatureDefinition> { [exposure.Id] = exposure };

        using var engine = new D3D11PipelineEngine();
        // sRGB 100 ≈ linear 0.127 -> 4x = 0.508 (still well below 1.0)
        const byte baseVal = 100;
        engine.SetSourceImage(CreateSolidImage(8, 8, baseVal, baseVal, baseVal));
        double inputLinear = SrgbToLinear(baseVal);

        var nodeA = new FeatureNode
        {
            DefinitionId = exposure.Id,
            InputSource = InputSourceMode.PreviousOutput,
            ParameterValues = { ["ExposureEV"] = 1.0 }
        };
        var nodeBPrev = new FeatureNode
        {
            DefinitionId = exposure.Id,
            InputSource = InputSourceMode.PreviousOutput,
            ParameterValues = { ["ExposureEV"] = 1.0 }
        };

        var resPrev = engine.Render(new[] { nodeA, nodeBPrev }, defs);
        Assert.Empty(resPrev.NodeErrors);
        double prevLinear = SrgbToLinear(resPrev.BgraPixels[2]);
        Assert.InRange(prevLinear, inputLinear * 3.8, inputLinear * 4.2);

        var nodeBOrig = new FeatureNode
        {
            DefinitionId = exposure.Id,
            InputSource = InputSourceMode.OriginalImage,
            ParameterValues = { ["ExposureEV"] = 1.0 }
        };
        var resOrig = engine.Render(new[] { nodeA, nodeBOrig }, defs);
        Assert.Empty(resOrig.NodeErrors);
        double origLinear = SrgbToLinear(resOrig.BgraPixels[2]);
        Assert.InRange(origLinear, inputLinear * 1.9, inputLinear * 2.1);
    }

    [Fact]
    public void HdrPingPongPipeline_Plus3ThenMinus3_DoesNotClipHighlights()
    {
        var exposure = CompileExposureFixture();
        var defs = new Dictionary<string, FeatureDefinition> { [exposure.Id] = exposure };

        using var engine = new D3D11PipelineEngine();
        // sRGB 200 ≈ linear 0.578 -> +3 EV = 4.62 (exceeds 1.0!) -> -3 EV = 0.578
        const byte brightVal = 200;
        engine.SetSourceImage(CreateSolidImage(8, 8, brightVal, brightVal, brightVal));

        var boost = new FeatureNode
        {
            DefinitionId = exposure.Id,
            ParameterValues = { ["ExposureEV"] = 3.0 }
        };
        var pullBack = new FeatureNode
        {
            DefinitionId = exposure.Id,
            ParameterValues = { ["ExposureEV"] = -3.0 }
        };

        var result = engine.Render(new[] { boost, pullBack }, defs);
        Assert.Empty(result.NodeErrors);
        Assert.InRange(result.BgraPixels[2], brightVal - 1, brightVal + 1);
    }

    [Fact]
    public void ReorderingNonCommutativeShaders_ChangesOutput()
    {
        const string addHlsl = """
            /* @feature { "id": "test.add", "name": "Add", "params": [] } */
            float4 Process(float2 uv) { float4 c = SampleInput(uv); c.rgb += 0.2; return c; }
            """;
        const string mulHlsl = """
            /* @feature { "id": "test.mul", "name": "Mul", "params": [] } */
            float4 Process(float2 uv) { float4 c = SampleInput(uv); c.rgb *= 2.0; return c; }
            """;

        var addDef = FeatureRepository.CompileFromSource("Add.hlsl", addHlsl, FeatureCategory.Custom, DateTime.UtcNow);
        var mulDef = FeatureRepository.CompileFromSource("Mul.hlsl", mulHlsl, FeatureCategory.Custom, DateTime.UtcNow);
        Assert.Null(addDef.CompileError);
        Assert.Null(mulDef.CompileError);

        var defs = new Dictionary<string, FeatureDefinition>
        {
            [addDef.Id] = addDef,
            [mulDef.Id] = mulDef
        };

        using var engine = new D3D11PipelineEngine();
        engine.SetSourceImage(CreateSolidImage(8, 8, 90, 90, 90));

        var addNode = new FeatureNode { DefinitionId = addDef.Id };
        var mulNode = new FeatureNode { DefinitionId = mulDef.Id };

        // (x + 0.2) * 2.0 vs (x * 2.0) + 0.2
        var addThenMul = engine.Render(new[] { addNode, mulNode }, defs);
        var mulThenAdd = engine.Render(new[] { mulNode, addNode }, defs);

        Assert.True(addThenMul.BgraPixels[2] > mulThenAdd.BgraPixels[2] + 5);
    }

    [Fact]
    public void CustomFeature_CanDetectInputIsOriginal_InHlsl()
    {
        const string detectHlsl = """
            /* @feature { "id": "test.detect_input", "name": "DetectInput", "params": [] } */
            float4 Process(float2 uv)
            {
                if (IsOriginalInput())
                {
                    return float4(0.0, 1.0, 0.0, 1.0); // Green when OriginalImage
                }
                return float4(0.0, 0.0, 1.0, 1.0);     // Blue when PreviousOutput
            }
            """;

        var def = FeatureRepository.CompileFromSource("Detect.hlsl", detectHlsl, FeatureCategory.Custom, DateTime.UtcNow);
        Assert.Null(def.CompileError);

        var defs = new Dictionary<string, FeatureDefinition> { [def.Id] = def };
        using var engine = new D3D11PipelineEngine();
        engine.SetSourceImage(CreateSolidImage(4, 4, 128, 128, 128));

        var prevNode = new FeatureNode { DefinitionId = def.Id, InputSource = InputSourceMode.PreviousOutput };
        var prevResult = engine.Render(new[] { prevNode }, defs);
        Assert.True(prevResult.BgraPixels[0] > 240); // B high
        Assert.True(prevResult.BgraPixels[1] < 10);  // G low

        var origNode = new FeatureNode { DefinitionId = def.Id, InputSource = InputSourceMode.OriginalImage };
        var origResult = engine.Render(new[] { origNode }, defs);
        Assert.True(origResult.BgraPixels[1] > 240); // G high
        Assert.True(origResult.BgraPixels[0] < 10);  // B low
    }

    [Fact]
    public void Sample_AutoDispatchesBasedOnInputSource_WithoutModifyingUserCode()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ColorGrade_SyncGpu_{Guid.NewGuid():N}");
        try
        {
            using var repo = new FeatureRepository(tempRoot);
            var exposureDef = CompileExposureFixture();
            var customDef = repo.CreateCustomFeature("PassThrough", "PassThrough");
            Assert.Null(customDef.CompileError);
            Assert.Contains("\"inputSource\": \"previous\"", customDef.RawSource);
            Assert.Contains("Sample(uv)", customDef.RawSource);

            int headerEndBefore = customDef.RawSource.IndexOf("*/", StringComparison.Ordinal);
            string userCodeBefore = customDef.RawSource[(headerEndBefore + 2)..];

            using var engine = new D3D11PipelineEngine();
            const byte baseVal = 100;
            engine.SetSourceImage(CreateSolidImage(8, 8, baseVal, baseVal, baseVal));
            double baseLinear = SrgbToLinear(baseVal);

            var defs = new Dictionary<string, FeatureDefinition>
            {
                [exposureDef.Id] = exposureDef,
                [customDef.Id] = customDef
            };

            var expNode = new FeatureNode
            {
                DefinitionId = exposureDef.Id,
                InputSource = InputSourceMode.PreviousOutput,
                ParameterValues = { ["ExposureEV"] = 1.0 }
            };
            var customNode = new FeatureNode
            {
                DefinitionId = customDef.Id,
                InputSource = customDef.Metadata.DefaultInputSource,
                ParameterValues = { ["Strength"] = 0.0 }
            };

            // Pass 2 calls Sample(uv) with inputSource="previous" -> sees brightened Exposure (+1 EV) output (~2x linear)
            var prevRender = engine.Render(new[] { expNode, customNode }, defs);
            Assert.Empty(prevRender.NodeErrors);
            double prevLinear = SrgbToLinear(prevRender.BgraPixels[2]);
            Assert.InRange(prevLinear, baseLinear * 1.9, baseLinear * 2.1);

            // Switch custom feature inputSource to OriginalImage -> updates JSON ONLY; user code MUST stay identical!
            var updatedDef = repo.UpdateFeatureInputSource(customDef.FilePath, InputSourceMode.OriginalImage);
            Assert.Null(updatedDef.CompileError);
            Assert.Equal(InputSourceMode.OriginalImage, updatedDef.Metadata.DefaultInputSource);

            string fileTextAfter = File.ReadAllText(customDef.FilePath);
            Assert.Contains("\"inputSource\": \"original\"", fileTextAfter);
            int headerEndAfter = fileTextAfter.IndexOf("*/", StringComparison.Ordinal);
            string userCodeAfter = fileTextAfter[(headerEndAfter + 2)..];
            Assert.Equal(userCodeBefore, userCodeAfter);

            defs[updatedDef.Id] = updatedDef;
            engine.EvictShaderCache(updatedDef.Id);
            customNode.InputSource = updatedDef.Metadata.DefaultInputSource;

            // Sample(uv) automatically reads OriginalImage without modifying a single byte of Process()!
            var origRender = engine.Render(new[] { expNode, customNode }, defs);
            Assert.Empty(origRender.NodeErrors);
            Assert.InRange(origRender.BgraPixels[2], baseVal - 1, baseVal + 1);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void InvalidHlsl_ReportsExactLineNumber_AndRenderDoesNotCrash()
    {
        const string brokenHlsl = """
            /* @feature
            {
              "id": "test.broken",
              "name": "Broken"
            }
            */
            float4 Process(float2 uv)
            {
                return unknown_identifier_here;
            }
            """;

        var def = FeatureRepository.CompileFromSource("Broken.hlsl", brokenHlsl, FeatureCategory.Custom, DateTime.UtcNow);
        Assert.NotNull(def.CompileError);
        Assert.Contains("(9,", def.CompileError);

        var defs = new Dictionary<string, FeatureDefinition> { [def.Id] = def };
        using var engine = new D3D11PipelineEngine();
        engine.SetSourceImage(CreateSolidImage(4, 4, 128, 128, 128));

        var node = new FeatureNode { DefinitionId = def.Id };
        var result = engine.Render(new[] { node }, defs);

        Assert.True(result.NodeErrors.ContainsKey(node.InstanceId));
        Assert.InRange(result.BgraPixels[2], 127, 129);
    }
}
