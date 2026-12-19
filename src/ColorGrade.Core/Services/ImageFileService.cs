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

        // Open with FileStream + BitmapCacheOption.OnLoad so the file handle is released immediately.
        // This guarantees Save (overwrite original) never hits a sharing violation.
        BitmapSource decoded;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var decoder = BitmapDecoder.Create(
                fs,
                BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.OnLoad);

            if (decoder.Frames.Count == 0)
            {
                throw new InvalidDataException("影像檔案不包含任何影格資料。");
            }
            decoded = decoder.Frames[0];
        }

        BitmapSource bgra = decoded.Format == PixelFormats.Bgra32
            ? decoded
            : new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0);

        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        int stride = width * 4;
        var pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);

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

    private static BitmapEncoder CreateEncoderForExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
        ".bmp" => new BmpBitmapEncoder(),
        ".tif" or ".tiff" => new TiffBitmapEncoder(),
        _ => new PngBitmapEncoder()
    };
}
