using ColorGrade.Core.Models;
using ColorGrade.Core.Services;
using ColorGrade.Core.Shaders;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class FeatureInputSourceSyncTests
{
    private static string ExtractBodyAfterHeader(string source)
    {
        int end = source.IndexOf("*/", StringComparison.Ordinal);
        return end < 0 ? source : source[(end + 2)..];
    }

    [Fact]
    public void FeatureMetadataParser_ParsesInputSourceValues_AndRejectsInvalid()
    {
        const string origHlsl = """
            /* @feature { "id": "t.o", "name": "Orig", "inputSource": "original" } */
            float4 Process(float2 uv) { return Sample(uv); }
            """;
        var (origMeta, origErr) = FeatureMetadataParser.Parse(origHlsl, "Orig", FeatureCategory.Custom);
        Assert.Null(origErr);
        Assert.True(origMeta.HasExplicitInputSource);
        Assert.Equal(InputSourceMode.OriginalImage, origMeta.DefaultInputSource);

        const string prevHlsl = """
            /* @feature { "id": "t.p", "name": "Prev", "inputSource": "previous" } */
            float4 Process(float2 uv) { return Sample(uv); }
            """;
        var (prevMeta, prevErr) = FeatureMetadataParser.Parse(prevHlsl, "Prev", FeatureCategory.Custom);
        Assert.Null(prevErr);
        Assert.True(prevMeta.HasExplicitInputSource);
        Assert.Equal(InputSourceMode.PreviousOutput, prevMeta.DefaultInputSource);

        const string badHlsl = """
            /* @feature { "id": "t.b", "name": "Bad", "inputSource": "unknown" } */
            float4 Process(float2 uv) { return Sample(uv); }
            """;
        var (_, badErr) = FeatureMetadataParser.Parse(badHlsl, "Bad", FeatureCategory.Custom);
        Assert.NotNull(badErr);
        Assert.Contains("inputSource", badErr);
    }

    [Fact]
    public void ApplyInputSourceToSource_UpdatesOnlyJson_LeavesUserHlslCodeByteForByteUntouched()
    {
        const string source = """
            /* @feature
            {
              "id": "custom.iface",
              "name": "Interface Shader",
              "inputSource": "previous",
              "params": []
            }
            */

            // 使用者自訂註解與排版必須完全不被更動
            float4 Process(float2 uv)
            {
                float4 c = Sample(uv);
                float4 refOrig = SampleOriginal(uv);
                float4 refPrev = SamplePrevious(uv);
                return (c + refOrig + refPrev) * (1.0 / 3.0);
            }
            """;

        string originalBody = ExtractBodyAfterHeader(source);

        var toOriginal = FeatureInputSourceSync.ApplyInputSourceToSource(source, InputSourceMode.OriginalImage);
        Assert.Contains("\"inputSource\": \"original\"", toOriginal);
        Assert.Equal(originalBody, ExtractBodyAfterHeader(toOriginal));

        var toPrevious = FeatureInputSourceSync.ApplyInputSourceToSource(toOriginal, InputSourceMode.PreviousOutput);
        Assert.Contains("\"inputSource\": \"previous\"", toPrevious);
        Assert.DoesNotContain("\"inputSource\": \"original\"", toPrevious);
        Assert.Equal(originalBody, ExtractBodyAfterHeader(toPrevious));
    }

    [Fact]
    public void ApplyInputSourceToSource_LegacyShaderWithoutJsonField_InsertsInputSourceWithoutTouchingCode()
    {
        const string legacy = """
            /* @feature
            {
              "id": "custom.legacy",
              "name": "Legacy",
              "description": "legacy shader",
              "params": []
            }
            */
            float4 Process(float2 uv)
            {
                float4 color = SampleInput(uv);
                return color;
            }
            """;

        string originalBody = ExtractBodyAfterHeader(legacy);

        var toOriginal = FeatureInputSourceSync.ApplyInputSourceToSource(legacy, InputSourceMode.OriginalImage);
        Assert.Contains("\"inputSource\": \"original\"", toOriginal);
        Assert.Equal(originalBody, ExtractBodyAfterHeader(toOriginal));

        var origDef = FeatureRepository.CompileFromSource("Legacy.hlsl", toOriginal, FeatureCategory.Custom, DateTime.UtcNow);
        Assert.Null(origDef.CompileError);
        Assert.Equal(InputSourceMode.OriginalImage, origDef.Metadata.DefaultInputSource);
        Assert.True(origDef.Metadata.HasExplicitInputSource);
    }
}
