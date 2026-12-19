using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ColorGrade.Core.Models;

namespace ColorGrade.Core.Services;

public static class ImageFileService
{
    public const string OpenFileFilter =
        "影像檔案 (*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.webp|所有檔案 (*.*)|*.*";

    public const string SaveFileFilter =
        "PNG 影像 (*.png)|*.png|JPEG 影像 (*.jpg)|*.jpg|BMP 影像 (*.bmp)|*.bmp|TIFF 影像 (*.tif)|*.tif";

    public static ImageData LoadImage(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("找不到指定的影像檔案。", path);
        }

        // Read bytes into memory first so the OS file handle is released immediately
        // (allowing Save to overwrite the original file), while keeping the MemoryStream
        // OPEN throughout decode, color conversion, and CopyPixels (critical for JPEG!).
        byte[] fileBytes = File.ReadAllBytes(path);
        using var ms = new MemoryStream(fileBytes, writable: false);

        BitmapFrame frame = DecodeFirstFrame(ms);
        bool sourceHasAlpha = HasAlphaChannel(frame.Format);

        // Apply EXIF Orientation (common on phone/camera JPEGs) before reading pixels.
        BitmapSource current = ApplyExifOrientation(frame);

        // Handle CMYK JPEGs and embedded ICC profiles (e.g. Display P3 / AdobeRGB).
        if (current.Format == PixelFormats.Cmyk32)
        {
            var cmykConverted = TryConvertColorProfile(
                current,
                frame.ColorContexts,
                new ColorContext(PixelFormats.Cmyk32),
                new ColorContext(PixelFormats.Bgra32));

            if (cmykConverted is not null)
            {
                current = cmykConverted;
            }
            else
            {
                var fallback = ConvertCmykManuallyToBgra(current);
                return new ImageData
                {
                    Width = fallback.Width,
                    Height = fallback.Height,
                    BgraPixels = fallback.Pixels,
                    FilePath = Path.GetFullPath(path)
                };
            }
        }
        else if (frame.ColorContexts is { Count: > 0 })
        {
            var iccConverted = TryConvertColorProfile(
                current,
                frame.ColorContexts,
                fallbackSource: null,
                new ColorContext(PixelFormats.Bgra32));
            if (iccConverted is not null)
            {
                current = iccConverted;
            }
        }

        if (current.Format != PixelFormats.Bgra32)
        {
            current = new FormatConvertedBitmap(current, PixelFormats.Bgra32, null, 0);
        }

        int width = current.PixelWidth;
        int height = current.PixelHeight;
        int stride = width * 4;
        var pixels = new byte[stride * height];
        current.CopyPixels(pixels, stride, 0);

        // Ensure opaque formats (such as JPEG / RGB / Grayscale) always have Alpha = 255.
        if (!sourceHasAlpha)
        {
            for (int i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }
        }

        return new ImageData
        {
            Width = width,
            Height = height,
            BgraPixels = pixels,
            FilePath = Path.GetFullPath(path)
        };
    }

    public static void SaveImage(string path, int width, int height, byte[] bgraPixels)
    {
        var fullPath = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        int stride = width * 4;
        var bitmap = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            bgraPixels,
            stride);
        bitmap.Freeze();

        BitmapEncoder encoder = CreateEncoderForExtension(Path.GetExtension(fullPath));
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        // Write to a temporary file and atomically replace to prevent corrupting the user's image.
        var tempPath = Path.Combine(
            dir ?? Path.GetTempPath(),
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                encoder.Save(fs);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* ignore cleanup failure */ }
            }
            throw;
        }
    }

    private static BitmapFrame DecodeFirstFrame(MemoryStream ms)
    {
        BitmapDecoder decoder;
        try
        {
            decoder = BitmapDecoder.Create(
                ms,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
        }
        catch
        {
            ms.Position = 0;
            decoder = BitmapDecoder.Create(
                ms,
                BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnLoad);
        }

        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException("影像檔案不包含任何影格資料。");
        }
        return decoder.Frames[0];
    }

    private static BitmapSource ApplyExifOrientation(BitmapFrame frame)
    {
        int orientation = ReadExifOrientation(frame.Metadata as BitmapMetadata);
        if (orientation <= 1 || orientation > 8)
        {
            return frame;
        }

        Transform transform = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => CreateGroup(new RotateTransform(90), new ScaleTransform(-1, 1)),
            6 => new RotateTransform(90),
            7 => CreateGroup(new RotateTransform(270), new ScaleTransform(-1, 1)),
            8 => new RotateTransform(270),
            _ => Transform.Identity
        };

        return new TransformedBitmap(frame, transform);
    }

    private static TransformGroup CreateGroup(params Transform[] transforms)
    {
        var group = new TransformGroup();
        foreach (var t in transforms)
        {
            group.Children.Add(t);
        }
        return group;
    }

    private static int ReadExifOrientation(BitmapMetadata? metadata)
    {
        if (metadata is null) return 1;

        foreach (var query in new[] { "/app1/ifd/{ushort=274}", "/xmp/tiff:Orientation" })
        {
            try
            {
                if (metadata.ContainsQuery(query))
                {
                    var val = metadata.GetQuery(query);
                    if (val is ushort u) return u;
                    if (val is short s) return s;
                    if (val is int i) return i;
                    if (val is string str && int.TryParse(str, out var parsed)) return parsed;
                }
            }
            catch
            {
                // Ignore unsupported metadata queries on formats without EXIF/XMP.
            }
        }
        return 1;
    }

    private static BitmapSource? TryConvertColorProfile(
        BitmapSource source,
        System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? sourceContexts,
        ColorContext? fallbackSource,
        ColorContext destinationContext)
    {
        try
        {
            ColorContext? srcCtx = sourceContexts is { Count: > 0 } ? sourceContexts[0] : fallbackSource;
            if (srcCtx is null) return null;

            return new ColorConvertedBitmap(source, srcCtx, destinationContext, PixelFormats.Bgra32);
        }
        catch
        {
            return null;
        }
    }

    private static (int Width, int Height, byte[] Pixels) ConvertCmykManuallyToBgra(BitmapSource source)
    {
        int width = source.PixelWidth;
        int height = source.PixelHeight;
        int cmykStride = width * 4;
        var cmyk = new byte[cmykStride * height];
        source.CopyPixels(cmyk, cmykStride, 0);

        var bgra = new byte[width * height * 4];
        for (int i = 0; i < cmyk.Length; i += 4)
        {
            // WIC Cmyk32 byte order is C, M, Y, K (0..255).
            double c = cmyk[i + 0] / 255.0;
            double m = cmyk[i + 1] / 255.0;
            double y = cmyk[i + 2] / 255.0;
            double k = cmyk[i + 3] / 255.0;

            bgra[i + 0] = (byte)Math.Clamp(Math.Round(255.0 * (1.0 - y) * (1.0 - k)), 0, 255); // B
            bgra[i + 1] = (byte)Math.Clamp(Math.Round(255.0 * (1.0 - m) * (1.0 - k)), 0, 255); // G
            bgra[i + 2] = (byte)Math.Clamp(Math.Round(255.0 * (1.0 - c) * (1.0 - k)), 0, 255); // R
            bgra[i + 3] = 255;                                                                 // A
        }
        return (width, height, bgra);
    }

    private static bool HasAlphaChannel(PixelFormat format)
    {
        return format == PixelFormats.Bgra32 ||
               format == PixelFormats.Pbgra32 ||
               format == PixelFormats.Rgba64 ||
               format == PixelFormats.Prgba64 ||
               format == PixelFormats.Rgba128Float ||
               format == PixelFormats.Prgba128Float ||
               format == PixelFormats.Indexed8 ||
               format == PixelFormats.Indexed4 ||
               format == PixelFormats.Indexed2 ||
               format == PixelFormats.Indexed1;
    }

    private static BitmapEncoder CreateEncoderForExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
        ".bmp" => new BmpBitmapEncoder(),
        ".tif" or ".tiff" => new TiffBitmapEncoder(),
        _ => new PngBitmapEncoder()
    };
}
