namespace ColorGrade.Core.Analysis;

public enum HistogramDisplayMode
{
    Luminosity = 0,
    RgbOverlay = 1,
    RgbChannels = 2
}

public enum WaveformDisplayMode
{
    LumaWaveform = 0,
    RgbParade = 1
}

public sealed class ColorAnalysisData
{
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
    public int SampledPixelCount { get; init; }

    public int[] LumaBins { get; init; } = new int[256];
    public int[] RedBins { get; init; } = new int[256];
    public int[] GreenBins { get; init; } = new int[256];
    public int[] BlueBins { get; init; } = new int[256];

    public double MeanLuma { get; init; }
    public double StdDevLuma { get; init; }
    public int MedianLuma { get; init; }

    public double MeanR { get; init; }
    public double MeanG { get; init; }
    public double MeanB { get; init; }

    public double ShadowClipPercent { get; init; }
    public double HighlightClipPercent { get; init; }
    public double AvgSaturationPercent { get; init; }

    public int WaveformWidth { get; init; }
    public int WaveformHeight { get; init; }
    public byte[] LumaWaveformBgra { get; init; } = Array.Empty<byte>();
    public byte[] RgbParadeBgra { get; init; } = Array.Empty<byte>();

    public int VectorscopeSize { get; init; }
    public byte[] VectorscopeBgra { get; init; } = Array.Empty<byte>();
}

public static class ColorAnalysisService
{
    public const int DefaultHistogramWidth = 256;
    public const int DefaultHistogramHeight = 120;
    public const int DefaultWaveformWidth = 240;
    public const int DefaultWaveformHeight = 116;
    public const int DefaultVectorscopeSize = 180;

    public static ColorAnalysisData Analyze(
        int width,
        int height,
        byte[] bgraPixels,
        int waveformWidth = DefaultWaveformWidth,
        int waveformHeight = DefaultWaveformHeight,
        int vectorscopeSize = DefaultVectorscopeSize)
    {
        if (width <= 0 || height <= 0 || bgraPixels.Length < width * height * 4)
        {
            return new ColorAnalysisData
            {
                WaveformWidth = waveformWidth,
                WaveformHeight = waveformHeight,
                LumaWaveformBgra = new byte[waveformWidth * waveformHeight * 4],
                RgbParadeBgra = new byte[waveformWidth * waveformHeight * 4],
                VectorscopeSize = vectorscopeSize,
                VectorscopeBgra = new byte[vectorscopeSize * vectorscopeSize * 4]
            };
        }

        var lumaBins = new int[256];
        var redBins = new int[256];
        var greenBins = new int[256];
        var blueBins = new int[256];

        // Adaptive sampling stride keeps analysis fast even for 4K/8K images while staying exact for typical photos.
        long totalPixels = (long)width * height;
        int step = totalPixels > 400_000
            ? Math.Max(1, (int)Math.Ceiling(Math.Sqrt(totalPixels / 320_000.0)))
            : 1;

        var lumaWaveAcc = new int[waveformWidth * waveformHeight];
        int paradePanelW = Math.Max(8, (waveformWidth - 4) / 3);
        var paradeRAcc = new int[paradePanelW * waveformHeight];
        var paradeGAcc = new int[paradePanelW * waveformHeight];
        var paradeBAcc = new int[paradePanelW * waveformHeight];

        var scopeCount = new int[vectorscopeSize * vectorscopeSize];
        var scopeSumR = new int[vectorscopeSize * vectorscopeSize];
        var scopeSumG = new int[vectorscopeSize * vectorscopeSize];
        var scopeSumB = new int[vectorscopeSize * vectorscopeSize];

        double sumLuma = 0;
        double sumLumaSq = 0;
        double sumR = 0;
        double sumG = 0;
        double sumB = 0;
        double sumSat = 0;
        int shadowClip = 0;
        int highlightClip = 0;
        int sampled = 0;

        double scopeCenter = (vectorscopeSize - 1) * 0.5;
        double scopeRadius = scopeCenter * 0.86;

        for (int y = 0; y < height; y += step)
        {
            int rowBase = y * width * 4;
            for (int x = 0; x < width; x += step)
            {
                int idx = rowBase + x * 4;
                byte b = bgraPixels[idx + 0];
                byte g = bgraPixels[idx + 1];
                byte r = bgraPixels[idx + 2];

                // Rec.709 perceived luminance
                double yVal = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                int lumaBin = (int)Math.Clamp(Math.Round(yVal), 0, 255);

                lumaBins[lumaBin]++;
                redBins[r]++;
                greenBins[g]++;
                blueBins[b]++;

                sumLuma += yVal;
                sumLumaSq += yVal * yVal;
                sumR += r;
                sumG += g;
                sumB += b;

                byte maxC = Math.Max(r, Math.Max(g, b));
                byte minC = Math.Min(r, Math.Min(g, b));
                if (maxC > 0)
                {
                    sumSat += (double)(maxC - minC) / maxC;
                }

                if (r == 0 && g == 0 && b == 0) shadowClip++;
                if (r == 255 || g == 255 || b == 255) highlightClip++;

                // Luma waveform accumulation
                int wx = (int)((long)x * waveformWidth / width);
                if (wx >= waveformWidth) wx = waveformWidth - 1;
                int wy = waveformHeight - 1 - (lumaBin * (waveformHeight - 1) / 255);
                lumaWaveAcc[wy * waveformWidth + wx]++;

                // RGB Parade accumulation
                int px = (int)((long)x * paradePanelW / width);
                if (px >= paradePanelW) px = paradePanelW - 1;
                int ry = waveformHeight - 1 - (r * (waveformHeight - 1) / 255);
                int gy = waveformHeight - 1 - (g * (waveformHeight - 1) / 255);
                int by = waveformHeight - 1 - (b * (waveformHeight - 1) / 255);
                paradeRAcc[ry * paradePanelW + px]++;
                paradeGAcc[gy * paradePanelW + px]++;
                paradeBAcc[by * paradePanelW + px]++;

                // Vectorscope (Rec.709 Cb/Cr)
                double rn = r / 255.0;
                double gn = g / 255.0;
                double bn = b / 255.0;
                double yn = 0.2126 * rn + 0.7152 * gn + 0.0722 * bn;
                double cb = (bn - yn) / 1.8556; // [-0.5 .. 0.5]
                double cr = (rn - yn) / 1.5748; // [-0.5 .. 0.5]

                int sx = (int)Math.Round(scopeCenter + cb * 2.0 * scopeRadius);
                int sy = (int)Math.Round(scopeCenter - cr * 2.0 * scopeRadius);
                if (sx >= 0 && sx < vectorscopeSize && sy >= 0 && sy < vectorscopeSize)
                {
                    int sIdx = sy * vectorscopeSize + sx;
                    scopeCount[sIdx]++;
                    scopeSumR[sIdx] += r;
                    scopeSumG[sIdx] += g;
                    scopeSumB[sIdx] += b;
                }

                sampled++;
            }
        }

        double meanLuma = sampled > 0 ? sumLuma / sampled : 0;
        double variance = sampled > 0 ? Math.Max(0, sumLumaSq / sampled - meanLuma * meanLuma) : 0;
        double stdDev = Math.Sqrt(variance);
        int median = ComputeMedian(lumaBins, sampled);

        return new ColorAnalysisData
        {
            ImageWidth = width,
            ImageHeight = height,
            SampledPixelCount = sampled,
            LumaBins = lumaBins,
            RedBins = redBins,
            GreenBins = greenBins,
            BlueBins = blueBins,
            MeanLuma = meanLuma,
            StdDevLuma = stdDev,
            MedianLuma = median,
            MeanR = sampled > 0 ? sumR / sampled : 0,
            MeanG = sampled > 0 ? sumG / sampled : 0,
            MeanB = sampled > 0 ? sumB / sampled : 0,
            ShadowClipPercent = sampled > 0 ? shadowClip * 100.0 / sampled : 0,
            HighlightClipPercent = sampled > 0 ? highlightClip * 100.0 / sampled : 0,
            AvgSaturationPercent = sampled > 0 ? sumSat * 100.0 / sampled : 0,
            WaveformWidth = waveformWidth,
            WaveformHeight = waveformHeight,
            LumaWaveformBgra = RenderLumaWaveform(lumaWaveAcc, waveformWidth, waveformHeight),
            RgbParadeBgra = RenderRgbParade(paradeRAcc, paradeGAcc, paradeBAcc, paradePanelW, waveformWidth, waveformHeight),
            VectorscopeSize = vectorscopeSize,
            VectorscopeBgra = RenderVectorscope(scopeCount, scopeSumR, scopeSumG, scopeSumB, vectorscopeSize)
        };
    }

    public static byte[] RenderHistogram(
        ColorAnalysisData data,
        HistogramDisplayMode mode,
        bool useLogScale,
        int width = DefaultHistogramWidth,
        int height = DefaultHistogramHeight)
    {
        var bgra = new byte[width * height * 4];
        FillBackgroundAndGrid(bgra, width, height, horizontalLines: 3, verticalLines: 3);

        if (data.SampledPixelCount <= 0)
        {
            return bgra;
        }

        switch (mode)
        {
            case HistogramDisplayMode.Luminosity:
            {
                double peak = FindRobustPeak(data.LumaBins, useLogScale);
                for (int x = 0; x < width; x++)
                {
                    int bin = Math.Clamp(x * 256 / width, 0, 255);
                    int barH = ComputeBarHeight(data.LumaBins[bin], peak, useLogScale, height - 4);
                    for (int dy = 0; dy < barH; dy++)
                    {
                        int y = height - 1 - dy;
                        double grad = 0.72 + 0.28 * ((double)dy / Math.Max(1, barH));
                        byte v = (byte)Math.Clamp(Math.Round(228 * grad), 0, 255);
                        BlendAdd(bgra, width, x, y, (byte)(v * 0.85), (byte)(v * 0.94), v, 0.86);
                    }
                    if (barH > 0)
                    {
                        int capY = Math.Max(0, height - 1 - barH);
                        BlendAdd(bgra, width, x, capY, 180, 232, 255, 0.95);
                    }
                }
                break;
            }

            case HistogramDisplayMode.RgbOverlay:
            {
                double peak = Math.Max(
                    FindRobustPeak(data.RedBins, useLogScale),
                    Math.Max(FindRobustPeak(data.GreenBins, useLogScale), FindRobustPeak(data.BlueBins, useLogScale)));

                for (int x = 0; x < width; x++)
                {
                    int bin = Math.Clamp(x * 256 / width, 0, 255);
                    int hR = ComputeBarHeight(data.RedBins[bin], peak, useLogScale, height - 4);
                    int hG = ComputeBarHeight(data.GreenBins[bin], peak, useLogScale, height - 4);
                    int hB = ComputeBarHeight(data.BlueBins[bin], peak, useLogScale, height - 4);

                    int maxH = Math.Max(hR, Math.Max(hG, hB));
                    for (int dy = 0; dy < maxH; dy++)
                    {
                        int y = height - 1 - dy;
                        // Additive RGB overlap mimics Photoshop's "Colors" Histogram (R+G+B = crisp white).
                        byte cr = dy < hR ? (byte)235 : (byte)0;
                        byte cg = dy < hG ? (byte)225 : (byte)0;
                        byte cb = dy < hB ? (byte)245 : (byte)0;
                        BlendAdd(bgra, width, x, y, cr, cg, cb, 0.78);
                    }
                }
                break;
            }

            case HistogramDisplayMode.RgbChannels:
            {
                int bandH = Math.Max(16, (height - 4) / 3);
                DrawChannelBand(bgra, width, height, 0, bandH, data.RedBins, useLogScale, 248, 113, 133);
                DrawChannelBand(bgra, width, height, bandH + 2, bandH, data.GreenBins, useLogScale, 52, 211, 153);
                DrawChannelBand(bgra, width, height, (bandH + 2) * 2, height - (bandH + 2) * 2, data.BlueBins, useLogScale, 56, 189, 248);
                break;
            }
        }

        return bgra;
    }

    private static void DrawChannelBand(
        byte[] bgra, int width, int totalHeight, int topY, int bandH,
        int[] bins, bool useLogScale, byte r, byte g, byte b)
    {
        if (bandH <= 2) return;
        double peak = FindRobustPeak(bins, useLogScale);

        if (topY > 0 && topY < totalHeight)
        {
            for (int x = 0; x < width; x++)
            {
                BlendAdd(bgra, width, x, topY, 255, 255, 255, 0.08);
            }
        }

        for (int x = 0; x < width; x++)
        {
            int bin = Math.Clamp(x * 256 / width, 0, 255);
            int barH = ComputeBarHeight(bins[bin], peak, useLogScale, bandH - 3);
            for (int dy = 0; dy < barH; dy++)
            {
                int y = Math.Clamp(topY + bandH - 1 - dy, 0, totalHeight - 1);
                BlendAdd(bgra, width, x, y, r, g, b, 0.80);
            }
        }
    }

    private static byte[] RenderLumaWaveform(int[] acc, int width, int height)
    {
        var bgra = new byte[width * height * 4];
        FillBackgroundAndGrid(bgra, width, height, horizontalLines: 3, verticalLines: 3);

        double norm = FindScopeNormalizer(acc);
        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                int c = acc[row + x];
                if (c <= 0) continue;

                double intensity = Math.Min(1.0, Math.Pow(c / norm, 0.48));
                byte r = (byte)Math.Clamp(Math.Round(70 + 185 * intensity), 0, 255);
                byte g = (byte)Math.Clamp(Math.Round(185 + 70 * intensity), 0, 255);
                byte b = (byte)Math.Clamp(Math.Round(235 + 20 * intensity), 0, 255);
                BlendAdd(bgra, width, x, y, r, g, b, 0.25 + 0.75 * intensity);
            }
        }

        return bgra;
    }

    private static byte[] RenderRgbParade(
        int[] rAcc, int[] gAcc, int[] bAcc,
        int panelW, int totalW, int height)
    {
        var bgra = new byte[totalW * height * 4];
        FillBackgroundAndGrid(bgra, totalW, height, horizontalLines: 3, verticalLines: 0);

        double norm = Math.Max(
            FindScopeNormalizer(rAcc),
            Math.Max(FindScopeNormalizer(gAcc), FindScopeNormalizer(bAcc)));

        int offsetG = panelW + 2;
        int offsetB = (panelW + 2) * 2;

        for (int y = 0; y < height; y++)
        {
            if (panelW + 1 < totalW) BlendAdd(bgra, totalW, panelW + 1, y, 255, 255, 255, 0.14);
            if (offsetB - 1 < totalW) BlendAdd(bgra, totalW, offsetB - 1, y, 255, 255, 255, 0.14);
        }

        DrawParadeChannel(bgra, totalW, height, 0, panelW, rAcc, norm, 251, 113, 133);
        DrawParadeChannel(bgra, totalW, height, offsetG, panelW, gAcc, norm, 52, 211, 153);
        DrawParadeChannel(bgra, totalW, height, offsetB, panelW, bAcc, norm, 56, 189, 248);
        return bgra;
    }

    private static void DrawParadeChannel(
        byte[] bgra, int totalW, int height, int xOffset, int panelW,
        int[] acc, double norm, byte cr, byte cg, byte cb)
    {
        for (int y = 0; y < height; y++)
        {
            int row = y * panelW;
            for (int x = 0; x < panelW; x++)
            {
                int dstX = xOffset + x;
                if (dstX >= totalW) break;
                int c = acc[row + x];
                if (c <= 0) continue;

                double intensity = Math.Min(1.0, Math.Pow(c / norm, 0.48));
                byte r = (byte)Math.Min(255, cr + (255 - cr) * intensity * 0.45);
                byte g = (byte)Math.Min(255, cg + (255 - cg) * intensity * 0.45);
                byte b = (byte)Math.Min(255, cb + (255 - cb) * intensity * 0.45);
                BlendAdd(bgra, totalW, dstX, y, r, g, b, 0.28 + 0.72 * intensity);
            }
        }
    }

    private static byte[] RenderVectorscope(
        int[] count, int[] sumR, int[] sumG, int[] sumB, int size)
    {
        var bgra = new byte[size * size * 4];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i + 0] = 0x16;
            bgra[i + 1] = 0x10;
            bgra[i + 2] = 0x0C;
            bgra[i + 3] = 0xFF;
        }

        double center = (size - 1) * 0.5;
        double radius = center * 0.86;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = x - center;
                double dy = y - center;
                double dist = Math.Sqrt(dx * dx + dy * dy);

                if (Math.Abs(dist - radius) < 0.85 || Math.Abs(dist - radius * 0.5) < 0.7)
                {
                    BlendAdd(bgra, size, x, y, 148, 163, 184, 0.28);
                }
                else if (dist < radius && (Math.Abs(dx) < 0.6 || Math.Abs(dy) < 0.6))
                {
                    BlendAdd(bgra, size, x, y, 148, 163, 184, 0.16);
                }
            }
        }

        // Skin tone reference I-line (~123° in Cb/Cr plane)
        double skinAngle = 123.0 * Math.PI / 180.0;
        for (double t = 0; t <= radius; t += 0.8)
        {
            int lx = (int)Math.Round(center + Math.Cos(skinAngle) * t);
            int ly = (int)Math.Round(center - Math.Sin(skinAngle) * t);
            if (lx >= 0 && lx < size && ly >= 0 && ly < size)
            {
                BlendAdd(bgra, size, lx, ly, 245, 158, 11, 0.34);
            }
        }

        // Standard Rec.709 75% color target markers (R, Mg, B, Cy, G, Yl)
        (double r, double g, double b, byte mr, byte mg, byte mb)[] targets =
        {
            (0.75, 0.00, 0.00, 251, 113, 133), // R
            (0.75, 0.00, 0.75, 232, 121, 249), // Mg
            (0.00, 0.00, 0.75, 56, 189, 248),  // B
            (0.00, 0.75, 0.75, 45, 212, 191),  // Cy
            (0.00, 0.75, 0.00, 52, 211, 153),  // G
            (0.75, 0.75, 0.00, 250, 204, 21)   // Yl
        };
        foreach (var t in targets)
        {
            double yn = 0.2126 * t.r + 0.7152 * t.g + 0.0722 * t.b;
            double cb = (t.b - yn) / 1.8556;
            double cr = (t.r - yn) / 1.5748;
            int tx = (int)Math.Round(center + cb * 2.0 * radius);
            int ty = (int)Math.Round(center - cr * 2.0 * radius);
            DrawMarkerBox(bgra, size, tx, ty, 3, t.mr, t.mg, t.mb);
        }

        double norm = FindScopeNormalizer(count);
        for (int y = 0; y < size; y++)
        {
            int row = y * size;
            for (int x = 0; x < size; x++)
            {
                int idx = row + x;
                int c = count[idx];
                if (c <= 0) continue;

                double intensity = Math.Min(1.0, Math.Pow(c / norm, 0.42));
                byte avgR = (byte)Math.Clamp(sumR[idx] / c, 0, 255);
                byte avgG = (byte)Math.Clamp(sumG[idx] / c, 0, 255);
                byte avgB = (byte)Math.Clamp(sumB[idx] / c, 0, 255);

                byte litR = (byte)Math.Min(255, avgR * 0.65 + 95);
                byte litG = (byte)Math.Min(255, avgG * 0.65 + 95);
                byte litB = (byte)Math.Min(255, avgB * 0.65 + 95);
                BlendAdd(bgra, size, x, y, litR, litG, litB, 0.35 + 0.65 * intensity);
            }
        }

        return bgra;
    }

    private static void DrawMarkerBox(byte[] bgra, int size, int cx, int cy, int halfSize, byte r, byte g, byte b)
    {
        for (int dx = -halfSize; dx <= halfSize; dx++)
        {
            PlotSafe(bgra, size, cx + dx, cy - halfSize, r, g, b, 0.72);
            PlotSafe(bgra, size, cx + dx, cy + halfSize, r, g, b, 0.72);
        }
        for (int dy = -halfSize + 1; dy <= halfSize - 1; dy++)
        {
            PlotSafe(bgra, size, cx - halfSize, cy + dy, r, g, b, 0.72);
            PlotSafe(bgra, size, cx + halfSize, cy + dy, r, g, b, 0.72);
        }
    }

    private static void PlotSafe(byte[] bgra, int size, int x, int y, byte r, byte g, byte b, double alpha)
    {
        if (x >= 0 && x < size && y >= 0 && y < size)
        {
            BlendAdd(bgra, size, x, y, r, g, b, alpha);
        }
    }

    private static void FillBackgroundAndGrid(byte[] bgra, int width, int height, int horizontalLines, int verticalLines)
    {
        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i + 0] = 0x16;
            bgra[i + 1] = 0x10;
            bgra[i + 2] = 0x0C;
            bgra[i + 3] = 0xFF;
        }

        for (int i = 1; i <= horizontalLines; i++)
        {
            int y = height * i / (horizontalLines + 1);
            for (int x = 0; x < width; x++)
            {
                BlendAdd(bgra, width, x, y, 148, 163, 184, 0.14);
            }
        }

        for (int i = 1; i <= verticalLines; i++)
        {
            int x = width * i / (verticalLines + 1);
            for (int y = 0; y < height; y++)
            {
                BlendAdd(bgra, width, x, y, 148, 163, 184, 0.14);
            }
        }
    }

    private static void BlendAdd(byte[] bgra, int width, int x, int y, byte r, byte g, byte b, double alpha)
    {
        int idx = (y * width + x) * 4;
        bgra[idx + 0] = (byte)Math.Min(255, bgra[idx + 0] + b * alpha);
        bgra[idx + 1] = (byte)Math.Min(255, bgra[idx + 1] + g * alpha);
        bgra[idx + 2] = (byte)Math.Min(255, bgra[idx + 2] + r * alpha);
        bgra[idx + 3] = 255;
    }

    private static double FindRobustPeak(int[] bins, bool useLogScale)
    {
        int interiorMax = 0;
        for (int i = 2; i <= 253; i++)
        {
            if (bins[i] > interiorMax) interiorMax = bins[i];
        }

        int fullMax = interiorMax;
        if (bins[0] > fullMax) fullMax = bins[0];
        if (bins[1] > fullMax) fullMax = bins[1];
        if (bins[254] > fullMax) fullMax = bins[254];
        if (bins[255] > fullMax) fullMax = bins[255];

        int chosen = interiorMax > 0 ? Math.Max(interiorMax, fullMax / 4) : fullMax;
        if (chosen <= 0) return 1.0;

        return useLogScale ? Math.Log(1.0 + chosen) : chosen;
    }

    private static int ComputeBarHeight(int count, double peak, bool useLogScale, int maxHeight)
    {
        if (count <= 0 || peak <= 0) return 0;
        double val = useLogScale ? Math.Log(1.0 + count) : count;
        double ratio = Math.Clamp(val / peak, 0.0, 1.0);
        return (int)Math.Round(ratio * maxHeight);
    }

    private static double FindScopeNormalizer(int[] acc)
    {
        int max = 0;
        for (int i = 0; i < acc.Length; i++)
        {
            if (acc[i] > max) max = acc[i];
        }
        return Math.Max(4.0, max * 0.35);
    }

    private static int ComputeMedian(int[] bins, int total)
    {
        if (total <= 0) return 0;
        int half = total / 2;
        int cumulative = 0;
        for (int i = 0; i < bins.Length; i++)
        {
            cumulative += bins[i];
            if (cumulative >= half) return i;
        }
        return 255;
    }
}
