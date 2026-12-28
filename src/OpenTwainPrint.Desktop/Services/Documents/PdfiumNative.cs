using System.Runtime.InteropServices;

namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class PdfiumNative
{
    public static readonly object Gate = new();
    private static int _init;

    public static void Ensure()
    {
        if (Interlocked.CompareExchange(ref _init, 1, 0) == 0)
            FPDF_InitLibrary();
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PageSize { public float Width, Height; }

    [DllImport("pdfium")] public static extern void FPDF_InitLibrary();
    [DllImport("pdfium")] public static extern nint FPDF_LoadMemDocument(nint data, int length, nint password);
    [DllImport("pdfium")] public static extern void FPDF_CloseDocument(nint doc);
    [DllImport("pdfium")] public static extern int FPDF_GetPageCount(nint doc);
    [DllImport("pdfium")] public static extern int FPDF_GetPageSizeByIndexF(nint doc, int index, out PageSize size);
    [DllImport("pdfium")] public static extern nint FPDF_LoadPage(nint doc, int index);
    [DllImport("pdfium")] public static extern void FPDF_ClosePage(nint page);
    [DllImport("pdfium")] public static extern nint FPDFBitmap_Create(int width, int height, int alpha);
    [DllImport("pdfium")] public static extern nint FPDFBitmap_CreateEx(int width, int height, int format, nint firstScan, int stride);
    [DllImport("pdfium")] public static extern void FPDFBitmap_Destroy(nint bitmap);
    [DllImport("pdfium")] public static extern nint FPDFBitmap_GetBuffer(nint bitmap);
    [DllImport("pdfium")] public static extern int FPDFBitmap_GetStride(nint bitmap);
    [DllImport("pdfium")] public static extern void FPDFBitmap_FillRect(nint bitmap, int x, int y, int width, int height, uint color);
    [DllImport("pdfium")] public static extern void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int width, int height, int rotate, int flags);
}
