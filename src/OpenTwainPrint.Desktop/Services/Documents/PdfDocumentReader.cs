using System.Runtime.InteropServices;
using SkiaSharp;
using static OpenTwainPrint.Desktop.Services.Documents.PdfiumNative;

namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class PdfDocumentReader
{
    public static (double Width, double Height)[] ReadSizes(byte[] bytes) => WithDocument(bytes, doc =>
    {
        var count = FPDF_GetPageCount(doc);
        if (count is < 1 or > DocumentLimits.MaxSourcePages)
            throw new DocumentException("PDF 必须包含 1 至 50 页");
        var sizes = new (double Width, double Height)[count];
        for (var index = 0; index < count; index++)
        {
            if (FPDF_GetPageSizeByIndexF(doc, index, out var size) == 0 ||
                !float.IsFinite(size.Width) || !float.IsFinite(size.Height) || size.Width <= 0 || size.Height <= 0)
                throw new DocumentException("PDF 页面尺寸无效");
            sizes[index] = (size.Width, size.Height);
        }
        return sizes;
    });

    public static SKBitmap Render(byte[] bytes, int index, int width, int height) => WithDocument(bytes, doc =>
    {
        var page = FPDF_LoadPage(doc, index);
        if (page == 0)
            throw new DocumentException("无法读取 PDF 页面");
        try
        {
            using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var target = FPDFBitmap_CreateEx(width, height, 3, bitmap.GetPixels(), bitmap.RowBytes);
            if (target == 0)
                throw new DocumentException("无法创建 PDF 预览");
            try
            {
                FPDFBitmap_FillRect(target, 0, 0, width, height, 0xffffffff);
                FPDF_RenderPageBitmap(target, page, 0, 0, width, height, 0, 0x800 | 1);
                var result = bitmap.Copy();
                return result ?? throw new DocumentException("无法创建 PDF 预览");
            }
            finally { FPDFBitmap_Destroy(target); }
        }
        finally { FPDF_ClosePage(page); }
    });

    private static T WithDocument<T>(byte[] bytes, Func<nint, T> action)
    {
        lock (Gate)
        {
            Ensure();
            var input = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var doc = FPDF_LoadMemDocument(input.AddrOfPinnedObject(), bytes.Length, 0);
                if (doc == 0)
                    throw new DocumentException("无法读取 PDF，请检查文件是否损坏或受密码保护");
                try { return action(doc); }
                finally { FPDF_CloseDocument(doc); }
            }
            finally { input.Free(); }
        }
    }
}
