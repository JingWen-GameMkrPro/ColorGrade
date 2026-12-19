namespace ColorGrade.Core.Models;

public sealed class FeatureMetadata
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;
    public InputSourceMode DefaultInputSource { get; init; } = InputSourceMode.PreviousOutput;
    public bool HasExplicitInputSource { get; init; }
    public IReadOnlyList<FeatureParameterDef> Params { get; init; } = Array.Empty<FeatureParameterDef>();
}
