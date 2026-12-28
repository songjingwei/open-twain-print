using SkiaSharp;

namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class ImageCodec
{
    public static bool LooksLikeJpeg(ReadOnlySpan<byte> b) =>
        b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    public static bool LooksLikePng(ReadOnlySpan<byte> b) =>
        b.Length > 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G';

    public static SKBitmap Decode(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data) ?? throw new DocumentException("不是有效的图片");
        var bmp = SKBitmap.Decode(codec) ?? throw new DocumentException("无法解码图片");
        return bmp;
    }

    public static (int Width, int Height) Size(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data) ?? throw new DocumentException("不是有效的图片");
        var s = codec.Info;
        return (s.Width, s.Height);
    }

    public static byte[] Encode(SKBitmap bitmap, RasterOptions options)
    {
        var max = Math.Max(1, options.MaxEdgePx);
        var w = bitmap.Width;
        var h = bitmap.Height;
        var scale = Math.Min(1.0, max / (double)Math.Max(w, h));
        var dw = Math.Max(1, (int)Math.Round(w * scale));
        var dh = Math.Max(1, (int)Math.Round(h * scale));
        using var resized = bitmap.Width == dw && bitmap.Height == dh
            ? bitmap.Copy()
            : bitmap.Resize(new SKImageInfo(dw, dh), SKFilterQuality.Medium);
        if (resized is null)
            throw new DocumentException("无法生成预览");
        using var image = SKImage.FromBitmap(resized);
        var format = options.Format == RasterFormat.Jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png;
        var quality = options.Format == RasterFormat.Jpeg ? Math.Clamp(options.JpegQuality, 1, 100) : 100;
        using var data = image.Encode(format, quality) ?? throw new DocumentException("无法编码预览");
        return data.ToArray();
    }

    public static byte[] Rotate(byte[] image, int degreesClockwise)
    {
        var deg = ((degreesClockwise % 360) + 360) % 360;
        if (deg is not (0 or 90 or 180 or 270))
            throw new DocumentException("只能旋转 90、180 或 270 度");
        using var src = Decode(image);
        if (deg == 0)
            return image;
        var swap = deg is 90 or 270;
        var w = swap ? src.Height : src.Width;
        var h = swap ? src.Width : src.Height;
        using var dst = new SKBitmap(w, h, src.ColorType, src.AlphaType);
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);
        canvas.Translate(w / 2f, h / 2f);
        canvas.RotateDegrees(deg);
        canvas.Translate(-src.Width / 2f, -src.Height / 2f);
        canvas.DrawBitmap(src, 0, 0);
        canvas.Flush();
        var jpeg = LooksLikeJpeg(image);
        using var encoded = SKImage.FromBitmap(dst).Encode(
            jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, jpeg ? 90 : 100);
        return encoded?.ToArray() ?? throw new DocumentException("无法保存旋转后的图片");
    }
}
