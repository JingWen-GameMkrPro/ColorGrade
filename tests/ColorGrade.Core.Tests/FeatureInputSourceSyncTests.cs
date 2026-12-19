using ColorGrade.Core.Models;
using ColorGrade.Core.Services;
using ColorGrade.Core.Shaders;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class FeatureInputSourceSyncTests
{
    [Fact]
    public void FeatureMetadataParser_ParsesInputSourceValues_AndRejectsInvalid()
    {
        const string origHlsl = """
            /* @feature { "id": "t.o", "name": "Orig", "inputSource": "original" } */
            float4 Process(float2 uv) { return SampleOriginal(uv); }
            """;
        var (origMeta, origErr) = FeatureMetadataParser.Parse(origHlsl, "Orig", FeatureCategory.Custom);
        Assert.Null(origErr);
        Assert.True(origMeta.HasExplicitInputSource);
        Assert.Equal(InputSourceMode.OriginalImage, origMeta.DefaultInputSource);

        const string prevHlsl = """
            /* @feature { "id": "t.p", "name": "Prev", "inputSource": "previous" } */
            float4 Process(float2 uv) { return SamplePrevious(uv); }
            """;
        var (prevMeta, prevErr) = FeatureMetadataParser.Parse(prevHlsl, "Prev", FeatureCategory.Custom);
        Assert.Null(prevErr);
        Assert.True(prevMeta.HasExplicitInputSource);
        Assert.Equal(InputSourceMode.PreviousOutput, prevMeta.DefaultInputSource);

        const string badHlsl = """
            /* @feature { "id": "t.b", "name": "Bad", "inputSource": "unknown" } */
            float4 Process(float2 uv) { return SampleInput(uv); }
            """;
        var (_, badErr) = FeatureMetadataParser.Parse(badHlsl, "Bad", FeatureCategory.Custom);
        Assert.NotNull(badErr);
        Assert.Contains("inputSource", badErr);
    }

    [Fact]
    public void ApplyInputSourceToSource_LegacyShaderWithoutJsonField_InsertsAndRewritesBidirectionally()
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

        var toOriginal = FeatureInputSourceSync.ApplyInputSourceToSource(legacy, InputSourceMode.OriginalImage);
        Assert.Contains("\"inputSource\": \"original\"", toOriginal);
        Assert.Contains("SampleOriginal(uv)", toOriginal);
        var origDef = FeatureRepository.CompileFromSource("Legacy.hlsl", toOriginal, FeatureCategory.Custom, DateTime.UtcNow);
        Assert.Null(origDef.CompileError);
        Assert.Equal(InputSourceMode.OriginalImage, origDef.Metadata.DefaultInputSource);
        Assert.True(origDef.Metadata.HasExplicitInputSource);

        var toPrevious = FeatureInputSourceSync.ApplyInputSourceToSource(toOriginal, InputSourceMode.PreviousOutput);
        Assert.Contains("\"inputSource\": \"previous\"", toPrevious);
        Assert.DoesNotContain("\"inputSource\": \"original\"", toPrevious);
        Assert.Contains("SamplePrevious(uv)", toPrevious);
        var prevDef = FeatureRepository.CompileFromSource("Legacy.hlsl", toPrevious, FeatureCategory.Custom, DateTime.UtcNow);
        Assert.Null(prevDef.CompileError);
        Assert.Equal(InputSourceMode.PreviousOutput, prevDef.Metadata.DefaultInputSource);
    }

    [Fact]
    public void ApplyInputSourceToSource_WithMarker_OnlyUpdatesMarkedLine()
    {
        const string marked = """
            /* @feature
            {
              "id": "custom.marked",
              "name": "Marked",
              "inputSource": "previous"
            }
            */
            float4 Process(float2 uv)
            {
                // @input-source
                float4 primary = SamplePrevious(uv);
                float4 reference = SampleOriginal(uv);
                return lerp(primary, reference, 0.5);
            }
            """;

        var updated = FeatureInputSourceSync.ApplyInputSourceToSource(marked, InputSourceMode.OriginalImage);
        Assert.Contains("float4 primary = SampleOriginal(uv);", updated);
        Assert.Contains("float4 reference = SampleOriginal(uv);", updated);

        var backToPrev = FeatureInputSourceSync.ApplyInputSourceToSource(updated, InputSourceMode.PreviousOutput);
        Assert.Contains("float4 primary = SamplePrevious(uv);", backToPrev);
        // The unmarked reference line must stay SampleOriginal(uv)!
        Assert.Contains("float4 reference = SampleOriginal(uv);", backToPrev);
    }

    [Fact]
    public void ApplyInputSourceToSource_DualSampleWithoutMarker_UpdatesJsonOnly()
    {
        const string dual = """
            /* @feature
            {
              "id": "custom.dual",
              "name": "Dual",
              "inputSource": "previous"
            }
            */
            float4 Process(float2 uv)
            {
                float4 a = SamplePrevious(uv);
                float4 b = SampleOriginal(uv);
                return lerp(a, b, 0.5);
            }
            """;

        var updated = FeatureInputSourceSync.ApplyInputSourceToSource(dual, InputSourceMode.OriginalImage);
        Assert.Contains("\"inputSource\": \"original\"", updated);
        Assert.Contains("float4 a = SamplePrevious(uv);", updated);
        Assert.Contains("float4 b = SampleOriginal(uv);", updated);
    }
}
