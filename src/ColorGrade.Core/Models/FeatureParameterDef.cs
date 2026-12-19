namespace ColorGrade.Core.Models;

public enum FeatureParamType
{
    Float,
    Int,
    Bool,
    Color,
    Vec2,
    Vec3
}

public sealed class FeatureParameterDef
{
    public string Name { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public FeatureParamType Type { get; init; } = FeatureParamType.Float;
    public object DefaultValue { get; init; } = 0.0;
    public double Min { get; init; } = 0.0;
    public double Max { get; init; } = 1.0;
    public double Step { get; init; } = 0.01;
    public string Unit { get; init; } = string.Empty;

    public object CloneDefaultValue() => DefaultValue switch
    {
        float[] arr => (float[])arr.Clone(),
        _ => DefaultValue
    };
}
