namespace OpenTwainPrint.Desktop.Services.Documents;

/// <summary>Limits aligned with the Agent print job (10 MB / 50 pages).</summary>
public static class DocumentLimits
{
    public const int MaxFileBytes = 10 * 1024 * 1024;
    public const int MaxSourcePages = 50;
    public const int MaxOutputPages = 50;
    public const int MaxFiles = 20;
    public const int PreviewMaxEdgePx = 1600;
    public const int ThumbnailMaxEdgePx = 240;
}

public enum PrintFitMode
{
    ActualSize = 0,
    Fit = 1,
}

public enum PageOrientation
{
    Portrait = 0,
    Landscape = 1,
}

public enum NUp
{
    One = 1,
    Two = 2,
    Four = 4,
    Six = 6,
    Nine = 9,
}

public enum RasterFormat
{
    Png = 0,
    Jpeg = 1,
}

public readonly record struct PaperMm(double WidthMm, double HeightMm)
{
    public static PaperMm A4 { get; } = new(210, 297);
    public static PaperMm A5 { get; } = new(148, 210);
    public static PaperMm Letter { get; } = new(215.9, 279.4);

    public PaperMm Portrait() => WidthMm <= HeightMm ? this : new(HeightMm, WidthMm);
}

public sealed record SourcePage(
    int Index,
    string Path,
    string FileName,
    int FilePage,
    double WidthPt,
    double HeightPt);

public sealed record RasterOptions
{
    public int Dpi { get; init; } = 96;
    public RasterFormat Format { get; init; } = RasterFormat.Png;
    public int JpegQuality { get; init; } = 85;
    public int MaxEdgePx { get; init; } = DocumentLimits.PreviewMaxEdgePx;
}

public sealed record PrintLayout
{
    public required PaperMm Paper { get; init; }
    public PageOrientation Orientation { get; init; } = PageOrientation.Portrait;
    public PrintFitMode Fit { get; init; } = PrintFitMode.Fit;
    public NUp NUp { get; init; } = NUp.One;
    /// <summary>1-based session pages, e.g. <c>1,3-5</c>. Null means all.</summary>
    public string? PageRange { get; init; }
    /// <summary>1-based session page. When set, only that page is printed (still respects N-up sheet of one).</summary>
    public int? CurrentPage { get; init; }
}

public sealed record ComposeResult(
    byte[] Pdf,
    int PageCount,
    bool Passthrough,
    PaperMm PhysicalPaper);

public sealed class DocumentException : InvalidOperationException
{
    public DocumentException(string message) : base(message) { }
}
