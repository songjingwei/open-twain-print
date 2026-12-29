using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenTwainPrint.Core;

[SupportedOSPlatform("windows")]
internal sealed class WindowsPrintContext : IDisposable
{
    private nint _dc;

    public WindowsPrintContext(PrinterSettings printer)
    {
        var mode = printer.GetHdevmode(printer.DefaultPageSettings);
        try
        {
            var ptr = GlobalLock(mode);
            if (ptr == 0) throw Unavailable();
            try { _dc = CreateDCW("WINSPOOL", printer.PrinterName, null, ptr); }
            finally { GlobalUnlock(mode); }
            if (_dc == 0) throw Unavailable();
        }
        finally { GlobalFree(mode); }
    }

    private static JobException Unavailable() => new(409, "print.queueUnavailable", "Cannot prepare the Windows print queue.");

    internal (int X, int Y, int Width, int Height) Layout(PrintRequest options)
    {
        const int dpiX = 88, dpiY = 90, physicalWidth = 110, physicalHeight = 111, offsetX = 112, offsetY = 113;
        var x = GetDeviceCaps(_dc, dpiX) / 25.4;
        var y = GetDeviceCaps(_dc, dpiY) / 25.4;
        var width = GetDeviceCaps(_dc, physicalWidth);
        var height = GetDeviceCaps(_dc, physicalHeight);
        if (x <= 0 || y <= 0 || Math.Abs(width / x - options.MediaSize.WidthMm) > 0.5 ||
            Math.Abs(height / y - options.MediaSize.HeightMm) > 0.5)
            throw new JobException(409, "device.capabilityMismatch", "Driver did not apply the selected paper size.");
        // GDI's origin is the printable area. Offsets in the API refer to the sheet edge.
        return ((int)Math.Round(options.OffsetMm.X * x) - GetDeviceCaps(_dc, offsetX),
            (int)Math.Round(options.OffsetMm.Y * y) - GetDeviceCaps(_dc, offsetY), width, height);
    }

    public int Submit(PdfPrintPages pdf, PrintRequest options, CancellationToken token, string? outputFile = null) =>
        Submit(pdf, options, NullProgress.Instance, token, outputFile);

    public int Submit(PdfPrintPages pdf, PrintRequest options, IProgress<JobProgress> progress, CancellationToken token, string? outputFile = null, string? documentName = null)
    {
        var target = Layout(options);
        var info = new DocInfo { Size = Marshal.SizeOf<DocInfo>(), Name = documentName ?? "OpenTwainPrint", Output = outputFile };
        var header = new BitmapHeader { Size = 40, Width = pdf.Width, Height = -pdf.Height, Planes = 1, Bits = 32 };
        token.ThrowIfCancellationRequested();
        var jobId = StartDocW(_dc, ref info);
        if (jobId <= 0) throw Unavailable();
        try
        {
            for (var page = 0; page < pdf.Count; page++)
            {
                token.ThrowIfCancellationRequested();
                pdf.Render(page, pixels =>
                {
                    const uint sourceCopy = 0x00CC0020;
                    if (StartPage(_dc) <= 0 || StretchDIBits(_dc, target.X, target.Y, target.Width, target.Height,
                        0, 0, pdf.Width, pdf.Height, pixels, ref header, 0, sourceCopy) <= 0 || EndPage(_dc) <= 0)
                        throw Unavailable();
                });
                progress.Report(new(JobProgressStages.Spooling, page + 1, pdf.Count));
            }
            if (EndDoc(_dc) <= 0) throw Unavailable();
            return jobId;
        }
        catch (JobException)
        {
            AbortDoc(_dc);
            throw;
        }
        catch
        {
            AbortDoc(_dc);
            throw new JobException(409, JobErrorCodes.PrintOutcomeUnknown, "Windows may have printed some pages. Check the queue and output.");
        }
    }

    public void Dispose()
    {
        if (_dc != 0) DeleteDC(_dc);
        _dc = 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo { public int Size; public string Name; public string? Output; public nint DataType; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public ushort Planes, Bits;
        public int Compression, ImageSize, XResolution, YResolution, ColorsUsed, ColorsImportant;
    }
    [DllImport("kernel32")] private static extern nint GlobalFree(nint handle);
    [DllImport("kernel32")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32")] private static extern bool GlobalUnlock(nint handle);
    [DllImport("gdi32", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint CreateDCW(string driver, string name, string? output, nint mode);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] private static extern int GetDeviceCaps(nint dc, int index);
    [DllImport("gdi32", ExactSpelling = true)] private static extern int StartDocW(nint dc, ref DocInfo info);
    [DllImport("gdi32")] private static extern int StartPage(nint dc);
    [DllImport("gdi32")] private static extern int EndPage(nint dc);
    [DllImport("gdi32")] private static extern int EndDoc(nint dc);
    [DllImport("gdi32")] private static extern int AbortDoc(nint dc);
    [DllImport("gdi32")] private static extern int StretchDIBits(nint dc, int x, int y, int width, int height,
        int srcX, int srcY, int srcWidth, int srcHeight, nint pixels, ref BitmapHeader header, uint usage, uint rop);
}
