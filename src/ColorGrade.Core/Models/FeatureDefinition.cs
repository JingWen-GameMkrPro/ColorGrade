namespace ColorGrade.Core.Models;

public sealed class FeatureDefinition
{
    public string Id { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public FeatureCategory Category { get; init; } = FeatureCategory.Custom;
    public FeatureMetadata Metadata { get; init; } = new();
    public string RawSource { get; init; } = string.Empty;
    public string WrappedSource { get; init; } = string.Empty;
    public byte[]? CompiledBytecode { get; init; }
    public string? BytecodeHash { get; init; }
    public string? CompileError { get; init; }
    public DateTime LastModifiedUtc { get; init; }
}
