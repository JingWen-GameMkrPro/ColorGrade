using ColorGrade.Core.Analysis;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class ColorAnalysisServiceTests
{
    private static byte[] CreateSolidBgra(int width, int height, byte r, byte g, byte b)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 0] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = 255;
        }
        return pixels;
    }

    [Fact]
    public void Analyze_SolidMidGray_ComputesExactMeanStdDevMedianAndNoClipping()
    {
        const byte gray = 128;
        var pixels = CreateSolidBgra(64, 48, gray, gray, gray);

        var data = ColorAnalysisService.Analyze(64, 48, pixels);

        Assert.Equal(64 * 48, data.SampledPixelCount);
        Assert.Equal(128.0, data.MeanLuma, 1);
        Assert.Equal(0.0, data.StdDevLuma, 1);
        Assert.Equal(128, data.MedianLuma);
        Assert.Equal(128.0, data.MeanR, 1);
        Assert.Equal(128.0, data.MeanG, 1);
        Assert.Equal(128.0, data.MeanB, 1);
        Assert.Equal(0.0, data.ShadowClipPercent, 2);
        Assert.Equal(0.0, data.HighlightClipPercent, 2);
        Assert.Equal(0.0, data.AvgSaturationPercent, 2);
        Assert.Equal(64 * 48, data.LumaBins[128]);
    }

    [Fact]
    public void Analyze_HalfBlackHalfWhite_Computes50PercentShadowAndHighlightClipping()
    {
        const int w = 40;
        const int h = 20;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                byte v = x < w / 2 ? (byte)0 : (byte)255;
                int idx = (y * w + x) * 4;
                pixels[idx + 0] = v;
                pixels[idx + 1] = v;
                pixels[idx + 2] = v;
                pixels[idx + 3] = 255;
            }
        }

        var data = ColorAnalysisService.Analyze(w, h, pixels);

        Assert.Equal(127.5, data.MeanLuma, 1);
        Assert.Equal(127.5, data.StdDevLuma, 1);
        Assert.Equal(50.0, data.ShadowClipPercent, 1);
        Assert.Equal(50.0, data.HighlightClipPercent, 1);
    }

    [Fact]
    public void Analyze_RedLeftBlueRight_ProducesValidHistogramWaveformParadeAndVectorscope()
    {
        const int w = 80;
        const int h = 40;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool left = x < w / 2;
                int idx = (y * w + x) * 4;
                pixels[idx + 0] = left ? (byte)0 : (byte)255; // B
                pixels[idx + 1] = 0;                          // G
                pixels[idx + 2] = left ? (byte)255 : (byte)0; // R
                pixels[idx + 3] = 255;
            }
        }

        var data = ColorAnalysisService.Analyze(w, h, pixels);

        Assert.Equal(100.0, data.AvgSaturationPercent, 1);
        Assert.Equal(127.5, data.MeanR, 1);
        Assert.Equal(0.0, data.MeanG, 1);
        Assert.Equal(127.5, data.MeanB, 1);

        Assert.Equal(data.WaveformWidth * data.WaveformHeight * 4, data.LumaWaveformBgra.Length);
        Assert.Equal(data.WaveformWidth * data.WaveformHeight * 4, data.RgbParadeBgra.Length);
        Assert.Equal(data.VectorscopeSize * data.VectorscopeSize * 4, data.VectorscopeBgra.Length);

        foreach (var mode in Enum.GetValues<HistogramDisplayMode>())
        {
            var histL = ColorAnalysisService.RenderHistogram(data, mode, useLogScale: false);
            var histLog = ColorAnalysisService.RenderHistogram(data, mode, useLogScale: true);
            Assert.Equal(ColorAnalysisService.DefaultHistogramWidth * ColorAnalysisService.DefaultHistogramHeight * 4, histL.Length);
            Assert.Equal(histL.Length, histLog.Length);
        }
    }

    [Fact]
    public void Analyze_EmptyOrInvalidInput_ReturnsSafeZeroedResult()
    {
        var data = ColorAnalysisService.Analyze(0, 0, Array.Empty<byte>());
        Assert.Equal(0, data.SampledPixelCount);
        Assert.Equal(0.0, data.MeanLuma);
        Assert.Equal(256, data.LumaBins.Length);
        Assert.NotEmpty(data.LumaWaveformBgra);
        Assert.NotEmpty(data.RgbParadeBgra);
        Assert.NotEmpty(data.VectorscopeBgra);
    }
}
