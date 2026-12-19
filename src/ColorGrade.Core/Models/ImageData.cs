namespace ColorGrade.Core.Models;

public sealed class ImageData
{
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] BgraPixels { get; init; } = Array.Empty<byte>();
    public string? FilePath { get; init; }
}

public sealed class PipelineRenderResult
{
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] BgraPixels { get; init; } = Array.Empty<byte>();
    public double RenderTimeMs { get; init; }
    public bool UsedWarpFallback { get; init; }
    public Dictionary<Guid, string> NodeErrors { get; init; } = new();
}
