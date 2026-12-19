using ColorGrade.Core.Models;
using ColorGrade.Core.Shaders;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class FeatureMetadataParserTests
{
    [Fact]
    public void Parse_ValidHeaderWithMultipleParamTypes_ReturnsExpectedMetadata()
    {
        const string source = """
            /* @feature
            {
              "id": "custom.test",
              "name": "測試效果",
              "description": "單元測試用",
              "params": [
                { "name": "Amount", "label": "強度", "type": "float", "default": 0.5, "min": 0.0, "max": 2.0, "step": 0.05 },
                { "name": "Steps", "type": "int", "default": 4, "min": 1, "max": 16 },
                { "name": "EnabledFlag", "type": "bool", "default": true },
                { "name": "Tint", "type": "color", "default": [0.1, 0.2, 0.3] }
              ]
            }
            */
            float4 Process(float2 uv) { return SampleInput(uv); }
            """;

        var (meta, err) = FeatureMetadataParser.Parse(source, "Test", FeatureCategory.Custom);

        Assert.Null(err);
        Assert.Equal("custom.test", meta.Id);
        Assert.Equal("測試效果", meta.Name);
        Assert.Equal(4, meta.Params.Count);
        Assert.Equal(FeatureParamType.Float, meta.Params[0].Type);
        Assert.Equal(0.5, (double)meta.Params[0].DefaultValue, 4);
        Assert.Equal(FeatureParamType.Int, meta.Params[1].Type);
        Assert.Equal(4, (int)meta.Params[1].DefaultValue);
        Assert.Equal(FeatureParamType.Bool, meta.Params[2].Type);
        Assert.True((bool)meta.Params[2].DefaultValue);
        Assert.Equal(FeatureParamType.Color, meta.Params[3].Type);
        var color = Assert.IsType<float[]>(meta.Params[3].DefaultValue);
        Assert.Equal(new[] { 0.1f, 0.2f, 0.3f }, color);
    }

    [Fact]
    public void Parse_MissingHeader_FallsBackToFilename()
    {
        const string source = "float4 Process(float2 uv) { return SampleInput(uv); }";

        var (meta, err) = FeatureMetadataParser.Parse(source, "MinimalShader", FeatureCategory.Custom);

        Assert.Null(err);
        Assert.Equal("custom.minimalshader", meta.Id);
        Assert.Equal("MinimalShader", meta.Name);
        Assert.Empty(meta.Params);
    }

    [Fact]
    public void Parse_MalformedJson_ReturnsErrorMessage()
    {
        const string source = """
            /* @feature
            { "id": "broken", "params": [ { invalid json } ] }
            */
            float4 Process(float2 uv) { return SampleInput(uv); }
            """;

        var (_, err) = FeatureMetadataParser.Parse(source, "Broken", FeatureCategory.Custom);

        Assert.NotNull(err);
        Assert.Contains("JSON", err);
    }
}
