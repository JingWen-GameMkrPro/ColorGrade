using System.Buffers.Binary;
using ColorGrade.Core.Engine;
using ColorGrade.Core.Models;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class ConstantBufferPackerTests
{
    [Fact]
    public void ComputeLayout_EmptyParams_Returns16Bytes()
    {
        var layout = ConstantBufferPacker.ComputeLayout(Array.Empty<FeatureParameterDef>());
        Assert.Empty(layout.Fields);
        Assert.Equal(16, layout.TotalSizeBytes);
    }

    [Fact]
    public void ComputeLayout_FloatThenColor_FitsInSingle16ByteRegister()
    {
        var paramsDef = new[]
        {
            new FeatureParameterDef { Name = "A", Type = FeatureParamType.Float, DefaultValue = 1.0 },
            new FeatureParameterDef { Name = "C", Type = FeatureParamType.Color, DefaultValue = new[] { 0.2f, 0.3f, 0.4f } }
        };

        var layout = ConstantBufferPacker.ComputeLayout(paramsDef);
        Assert.Equal(0, layout.Fields[0].OffsetBytes);
        Assert.Equal(4, layout.Fields[1].OffsetBytes);
        Assert.Equal(16, layout.TotalSizeBytes);
    }

    [Fact]
    public void ComputeLayout_TwoFloatsThenColor_JumpsColorToNextRegister()
    {
        var paramsDef = new[]
        {
            new FeatureParameterDef { Name = "A", Type = FeatureParamType.Float, DefaultValue = 1.0 },
            new FeatureParameterDef { Name = "B", Type = FeatureParamType.Float, DefaultValue = 2.0 },
            new FeatureParameterDef { Name = "C", Type = FeatureParamType.Color, DefaultValue = new[] { 0.2f, 0.3f, 0.4f } }
        };

        var layout = ConstantBufferPacker.ComputeLayout(paramsDef);
        Assert.Equal(0, layout.Fields[0].OffsetBytes);
        Assert.Equal(4, layout.Fields[1].OffsetBytes);
        Assert.Equal(16, layout.Fields[2].OffsetBytes);
        Assert.Equal(32, layout.TotalSizeBytes);
    }

    [Fact]
    public void Pack_BoolAndFloat_WritesExpectedLittleEndianValues()
    {
        var paramsDef = new[]
        {
            new FeatureParameterDef { Name = "Flag", Type = FeatureParamType.Bool, DefaultValue = false },
            new FeatureParameterDef { Name = "Gain", Type = FeatureParamType.Float, DefaultValue = 1.0 }
        };

        var values = new Dictionary<string, object>
        {
            ["Flag"] = true,
            ["Gain"] = 2.5
        };

        var bytes = ConstantBufferPacker.Pack(paramsDef, values);
        Assert.Equal(16, bytes.Length);
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0, 4)));
        Assert.Equal(2.5f, BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(4, 4)), 4);
    }
}
