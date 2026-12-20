using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Studio;

public sealed partial class Rig
{
    // Texture pixels are only needed by the viewport, so decoding lives with the WPF code.
    static partial void DecodeTexture(Surface s, byte[] png)
    {
        using var ms = new MemoryStream(png);
        var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        var bitmap = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
        s.W = bitmap.PixelWidth; s.H = bitmap.PixelHeight; s.Pixels = new int[s.W * s.H];
        bitmap.CopyPixels(s.Pixels, s.W * 4, 0);
    }
}
