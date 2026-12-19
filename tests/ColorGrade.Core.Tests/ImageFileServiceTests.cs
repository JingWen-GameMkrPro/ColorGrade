using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ColorGrade.Core.Engine;
using ColorGrade.Core.Models;
using ColorGrade.Core.Services;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class ImageFileServiceTests
{
    private static (byte R, byte G, byte B, byte A) SamplePixel(byte[] bgra, int width, int x, int y)
    {
        int idx = (y * width + x) * 4;
        return (bgra[idx + 2], bgra[idx + 1], bgra[idx + 0], bgra[idx + 3]);
    }

    private static BitmapSource CreateQuadrantBitmap(int width, int height)
    {
        int stride = width * 4;
        var pixels = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            bool top = y < height / 2;
            for (int x = 0; x < width; x++)
            {
                bool left = x < width / 2;
                byte r, g, b;
                if (top && left) { r = 240; g = 20; b = 20; }         // Red (TL)
                else if (top && !left) { r = 20; g = 230; b = 20; }   // Green (TR)
                else if (!top && left) { r = 20; g = 40; b = 240; }   // Blue (BL)
                else { r = 240; g = 230; b = 20; }                    // Yellow (BR)

                int idx = y * stride + x * 4;
                pixels[idx + 0] = b;
                pixels[idx + 1] = g;
                pixels[idx + 2] = r;
                pixels[idx + 3] = 255;
            }
        }

        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }

    [Fact]
    public void LoadImage_LargeNonSquareJpeg_LoadsFullDimensionsAndExactCornerColors()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"ColorGrade_Quad_{Guid.NewGuid():N}.jpg");
        try
        {
            const int width = 1600;
            const int height = 900;
            var bmp = CreateQuadrantBitmap(width, height);
            var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }

            var loaded = ImageFileService.LoadImage(tempPath);
            Assert.Equal(width, loaded.Width);
            Assert.Equal(height, loaded.Height);
            Assert.Equal(width * height * 4, loaded.BgraPixels.Length);

            // Check opaque alpha & quadrant colors
            var tl = SamplePixel(loaded.BgraPixels, width, 100, 100);
            var tr = SamplePixel(loaded.BgraPixels, width, width - 100, 100);
            var bl = SamplePixel(loaded.BgraPixels, width, 100, height - 100);
            var br = SamplePixel(loaded.BgraPixels, width, width - 100, height - 100);

            Assert.Equal(255, tl.A);
            Assert.True(tl.R > 200 && tl.G < 60 && tl.B < 60, $"Unexpected TL: {tl}");
            Assert.True(tr.G > 190 && tr.R < 60 && tr.B < 60, $"Unexpected TR: {tr}");
            Assert.True(bl.B > 200 && bl.R < 60 && bl.G < 80, $"Unexpected BL: {bl}");
            Assert.True(br.R > 200 && br.G > 190 && br.B < 60, $"Unexpected BR: {br}");

            // Pass through D3D11 engine with 0 nodes to confirm no cropping/flipping/swapping.
            using var engine = new D3D11PipelineEngine();
            engine.SetSourceImage(loaded);
            var rendered = engine.Render(Array.Empty<FeatureNode>(), new Dictionary<string, FeatureDefinition>());
            Assert.Equal(width, rendered.Width);
            Assert.Equal(height, rendered.Height);

            var rTl = SamplePixel(rendered.BgraPixels, width, 100, 100);
            var rTr = SamplePixel(rendered.BgraPixels, width, width - 100, 100);
            var rBl = SamplePixel(rendered.BgraPixels, width, 100, height - 100);
            var rBr = SamplePixel(rendered.BgraPixels, width, width - 100, height - 100);

            Assert.InRange(rTl.R, tl.R - 2, tl.R + 2);
            Assert.InRange(rTr.G, tr.G - 2, tr.G + 2);
            Assert.InRange(rBl.B, bl.B - 2, bl.B + 2);
            Assert.InRange(rBr.R, br.R - 2, br.R + 2);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void LoadImage_JpegWithExifOrientation6_RotatesUpright()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"ColorGrade_Exif6_{Guid.NewGuid():N}.jpg");
        try
        {
            const int width = 120;
            const int height = 60;
            int stride = width * 4;
            var pixels = new byte[stride * height];
            for (int y = 0; y < height; y++)
            {
                bool top = y < height / 2;
                for (int x = 0; x < width; x++)
                {
                    // Top half Red, Bottom half Blue -> after 90° CW rotation: Right half Red, Left half Blue
                    byte r = top ? (byte)240 : (byte)20;
                    byte g = 20;
                    byte b = top ? (byte)20 : (byte)240;
                    int idx = y * stride + x * 4;
                    pixels[idx + 0] = b;
                    pixels[idx + 1] = g;
                    pixels[idx + 2] = r;
                    pixels[idx + 3] = 255;
                }
            }

            var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            var meta = new BitmapMetadata("jpg");
            meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6); // Orientation = Rotate 90° CW

            var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
            encoder.Frames.Add(BitmapFrame.Create(bmp, thumbnail: null, metadata: meta, colorContexts: null));
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }

            var loaded = ImageFileService.LoadImage(tempPath);
            Assert.Equal(height, loaded.Width);  // 60
            Assert.Equal(width, loaded.Height);  // 120

            var leftPixel = SamplePixel(loaded.BgraPixels, loaded.Width, 10, 60);
            var rightPixel = SamplePixel(loaded.BgraPixels, loaded.Width, loaded.Width - 10, 60);
            Assert.True(leftPixel.B > 190 && leftPixel.R < 60, $"Expected Blue on left after 90° CW: {leftPixel}");
            Assert.True(rightPixel.R > 190 && rightPixel.B < 60, $"Expected Red on right after 90° CW: {rightPixel}");
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void LoadAndSave_OverwriteOriginalJpeg_SucceedsWithoutFileLock()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"ColorGrade_Overwrite_{Guid.NewGuid():N}.jpg");
        try
        {
            var bmp = CreateQuadrantBitmap(80, 60);
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }

            var loaded = ImageFileService.LoadImage(tempPath);
            ImageFileService.SaveImage(tempPath, loaded.Width, loaded.Height, loaded.BgraPixels);

            var reloaded = ImageFileService.LoadImage(tempPath);
            Assert.Equal(80, reloaded.Width);
            Assert.Equal(60, reloaded.Height);
            Assert.Equal(255, reloaded.BgraPixels[3]);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
