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

    [Fact]
    public void RealFeatureFiles_CompileWithoutErrors()
    {
        var root = FindRepoRoot();
        using var repo = new FeatureRepository(Path.Combine(root, "Features"));
        repo.ScanAndLoadAll();

        var exposure = repo.GetById("builtin.exposure");
        var vignette = repo.GetById("custom.vignette");

        Assert.NotNull(exposure);
        Assert.Null(exposure!.CompileError);
        Assert.NotNull(exposure.CompiledBytecode);

        Assert.NotNull(vignette);
        Assert.Null(vignette!.CompileError);
        Assert.NotNull(vignette.CompiledBytecode);
    }

    [Fact]
    public void Exposure_ZeroPlusOneMinusOne_MatchesLinearMath()
    {
        var root = FindRepoRoot();
        using var repo = new FeatureRepository(Path.Combine(root, "Features"));
        repo.ScanAndLoadAll();
        var defs = repo.GetAllDefinitionsSnapshot();

        using var engine = new D3D11PipelineEngine();
        // sRGB 118 ≈ linear 0.181 (classic middle gray)
        const byte midGray = 118;
        engine.SetSourceImage(CreateSolidImage(16, 16, midGray, midGray, midGray));
        double inputLinear = SrgbToLinear(midGray);

        // 0 EV -> identical within ±1
        var node0 = new FeatureNode
        {
            DefinitionId = "builtin.exposure",
            ParameterValues = { ["ExposureEV"] = 0.0 }
        };
        var res0 = engine.Render(new[] { node0 }, defs);
        Assert.InRange(res0.BgraPixels[2], midGray - 1, midGray + 1);

        // +1 EV -> linear ~2x
        var nodePlus1 = new FeatureNode
        {
            DefinitionId = "builtin.exposure",
            ParameterValues = { ["ExposureEV"] = 1.0 }
        };
        var resPlus1 = engine.Render(new[] { nodePlus1 }, defs);
        double actualPlus1 = SrgbToLinear(resPlus1.BgraPixels[2]);
        Assert.InRange(actualPlus1, inputLinear * 1.92, inputLinear * 2.08);

        // -1 EV -> linear ~0.5x
        var nodeMinus1 = new FeatureNode
        {
            DefinitionId = "builtin.exposure",
            ParameterValues = { ["ExposureEV"] = -1.0 }
        };
        var resMinus1 = engine.Render(new[] { nodeMinus1 }, defs);
        double actualMinus1 = SrgbToLinear(resMinus1.BgraPixels[2]);
        Assert.InRange(actualMinus1, inputLinear * 0.45, inputLinear * 0.55);
    }

    [Fact]
    public void InputSourceToggle_PreviousVsOriginal_ProducesExpectedLuminance()
    {
        var root = FindRepoRoot();
        using var repo = new FeatureRepository(Path.Combine(root, "Features"));
        repo.ScanAndLoadAll();
        var defs = repo.GetAllDefinitionsSnapshot();

        using var engine = new D3D11PipelineEngine();
        // sRGB 100 ≈ linear 0.127 -> 4x = 0.508 (still well below 1.0)
        const byte baseVal = 100;
        engine.SetSourceImage(CreateSolidImage(8, 8, baseVal, baseVal, baseVal));
        double inputLinear = SrgbToLinear(baseVal);

        var nodeA = new FeatureNode
        {
            DefinitionId = "builtin.exposure",
            InputSource = InputSourceMode.PreviousOutput,
            ParameterValues = { ["ExposureEV"] = 1.0 }
        };
        var nodeBPrev = new FeatureNode
        {
            DefinitionId = "builtin.exposure",
            InputSource = InputSourceMode.PreviousOutput,
            ParameterValues = { ["ExposureEV"] = 1.0 }
        };

        var resPrev = engine.Render(new[] { nodeA, nodeBPrev }, defs);
        double prevLinear = SrgbToLinear(resPrev.BgraPixels[2]);
        Assert.InRange(prevLinear, inputLinear * 3.8, inputLinear * 4.2);

        var nodeBOrig = new FeatureNode
        {
            DefinitionId = "builtin.exposure",
            InputSource = InputSourceMode.OriginalImage,
            ParameterValues = { ["ExposureEV"] = 1.0 }
        };
        var resOrig = engine.Render(new[] { nodeA, nodeBOrig }, defs);
        double origLinear = SrgbToLinear(resOrig.BgraPixels[2]);
        Assert.InRange(origLinear, inputLinear * 1.9, inputLinear * 2.1);
    }

    [Fact]
    public void HdrPingPongPipeline_Plus3ThenMinus3_DoesNotClipHighlights()
    {
        var root = FindRepoRoot();
        using var repo = new FeatureRepository(Path.Combine(root, "Features"));
        repo.ScanAndLoadAll();
        var defs = repo.GetAllDefinitionsSnapshot();

        using var engine = new D3D11PipelineEngine();
        // sRGB 200 ≈ linear 0.578 -> +3 EV = 4.62 (exceeds 1.0!) -> -3 EV = 0.578
        const byte brightVal = 200;
        engine.SetSourceImage(CreateSolidImage(8, 8, brightVal, brightVal, brightVal));

        var boost = new FeatureNode
        {
            DefinitionId = "builtin.exposure",
            ParameterValues = { ["ExposureEV"] = 3.0 }
        };
        var pullBack = new FeatureNode
        {
            DefinitionId = "builtin.exposure",
            ParameterValues = { ["ExposureEV"] = -3.0 }
        };

        var result = engine.Render(new[] { boost, pullBack }, defs);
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
