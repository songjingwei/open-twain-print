using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenTwainPrint.Core;

// PDFium keeps the input buffer until the document closes and requires serialized calls.
[SupportedOSPlatform("windows")]
internal sealed class PdfPrintPages : IDisposable
{
    private static readonly object Gate = new();
    private GCHandle _input;
    private nint _document;
    public int Count { get; }
    public int Width { get; }
    public int Height { get; }

    static PdfPrintPages() => FPDF_InitLibrary();

    private readonly (int X, int Y, int Width, int Height)[] _targets;

    public PdfPrintPages(byte[] data, MediaSize media, bool fit = false)
    {
        Width = (int)Math.Round(media.WidthMm * 300 / 25.4);
        Height = (int)Math.Round(media.HeightMm * 300 / 25.4);
        lock (Gate)
        {
            _input = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                _document = FPDF_LoadMemDocument(_input.AddrOfPinnedObject(), data.Length, 0);
                if (_document == 0 || (Count = FPDF_GetPageCount(_document)) is < 1 or > 50)
                    throw InvalidPdf();
                _targets = new (int, int, int, int)[Count];
                // Validate every page before starting a spool job, including mixed-size PDFs.
                for (int i = 0; i < Count; i++)
                {
                    if (FPDF_GetPageSizeByIndexF(_document, i, out var size) == 0 ||
                        !float.IsFinite(size.Width) || !float.IsFinite(size.Height) || size.Width <= 0 || size.Height <= 0)
                        throw InvalidPdf();
                    if (!fit && !(Math.Abs(size.Width * 25.4 / 72 - media.WidthMm) <= 0.5 &&
                          Math.Abs(size.Height * 25.4 / 72 - media.HeightMm) <= 0.5))
                        throw new JobException(400, "print.pageSizeMismatch", "PDF pages must match the selected portrait paper size.");
                    var scale = Math.Min(Width / (double)size.Width, Height / (double)size.Height);
                    var w = fit ? Math.Max(1, (int)Math.Round(size.Width * scale)) : Width;
                    var h = fit ? Math.Max(1, (int)Math.Round(size.Height * scale)) : Height;
                    _targets[i] = ((Width - w) / 2, (Height - h) / 2, w, h);
                }
            }
            catch { Dispose(); throw; }
        }
    }

    private static JobException InvalidPdf() => new(400, "print.invalidPdf", "Expected a readable PDF with 1–50 pages.");

    public void Render(int index, Action<nint> draw)
    {
        lock (Gate)
        {
            var page = FPDF_LoadPage(_document, index);
            if (page == 0) throw InvalidPdf();
            try
            {
                var bitmap = FPDFBitmap_Create(Width, Height, 0);
                if (bitmap == 0) throw new OutOfMemoryException();
                try
                {
                    FPDFBitmap_FillRect(bitmap, 0, 0, Width, Height, 0xffffffff);
                    const int printingWithAnnotations = 0x800 | 1;
                    var target = _targets[index];
                    FPDF_RenderPageBitmap(bitmap, page, target.X, target.Y, target.Width, target.Height, 0, printingWithAnnotations);
                    draw(FPDFBitmap_GetBuffer(bitmap));
                }
                finally { FPDFBitmap_Destroy(bitmap); }
            }
            finally { FPDF_ClosePage(page); }
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (_document != 0) FPDF_CloseDocument(_document);
            _document = 0;
            if (_input.IsAllocated) _input.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct PageSize { public float Width, Height; }
    [DllImport("pdfium")] private static extern void FPDF_InitLibrary();
    [DllImport("pdfium")] private static extern nint FPDF_LoadMemDocument(nint data, int length, nint password);
    [DllImport("pdfium")] private static extern void FPDF_CloseDocument(nint doc);
    [DllImport("pdfium")] private static extern int FPDF_GetPageCount(nint doc);
    [DllImport("pdfium")] private static extern int FPDF_GetPageSizeByIndexF(nint doc, int index, out PageSize size);
    [DllImport("pdfium")] private static extern nint FPDF_LoadPage(nint doc, int index);
    [DllImport("pdfium")] private static extern void FPDF_ClosePage(nint page);
    [DllImport("pdfium")] private static extern nint FPDFBitmap_Create(int width, int height, int alpha);
    [DllImport("pdfium")] private static extern void FPDFBitmap_Destroy(nint bitmap);
    [DllImport("pdfium")] private static extern nint FPDFBitmap_GetBuffer(nint bitmap);
    [DllImport("pdfium")] private static extern void FPDFBitmap_FillRect(nint bitmap, int x, int y, int width, int height, uint color);
    [DllImport("pdfium")] private static extern void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int width, int height, int rotate, int flags);
}
