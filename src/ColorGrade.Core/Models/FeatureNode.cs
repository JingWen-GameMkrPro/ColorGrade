namespace ColorGrade.Core.Models;

public sealed class FeatureNode
{
    public Guid InstanceId { get; init; } = Guid.NewGuid();
    public string DefinitionId { get; init; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public InputSourceMode InputSource { get; set; } = InputSourceMode.PreviousOutput;
    public Dictionary<string, object> ParameterValues { get; init; } = new(StringComparer.Ordinal);
}
