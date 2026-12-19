namespace ColorGrade.Core.Models;

public sealed class CommonLibraryFile
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string RawSource { get; init; } = string.Empty;
    public DateTime LastModifiedUtc { get; init; }
    public string? CompileError { get; init; }
    public IReadOnlyList<string> FunctionNames { get; init; } = Array.Empty<string>();
}
