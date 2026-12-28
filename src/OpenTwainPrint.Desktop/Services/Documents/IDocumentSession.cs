namespace OpenTwainPrint.Desktop.Services.Documents;

/// <summary>
/// Ordered multi-file print/scan document session. UI/VM owns lifetime; call <see cref="IAsyncDisposable.DisposeAsync"/> when leaving print or clearing files.
/// Thread: instance is not thread-safe; marshal to one worker or the UI thread.
/// </summary>
public interface IDocumentSession : IAsyncDisposable
{
    IReadOnlyList<SourcePage> Pages { get; }
    int PageCount { get; }

    /// <summary>Replace the session with files in picker order. Existing pages are released. Throws <see cref="DocumentException"/> for a bad/oversized file (Chinese message).</summary>
    Task LoadAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>Append after current pages. Same validation as load.</summary>
    Task AddAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    void Clear();

    /// <summary>Parse a 1-based range such as <c>1,3-5</c> against <see cref="PageCount"/>. Empty/null = all.</summary>
    IReadOnlyList<int> ResolveRange(string? pageRange, int? currentPage = null);

    /// <summary>Preview/thumbnail of a 0-based session page. PNG or JPEG bytes, not Avalonia types.</summary>
    Task<byte[]> RenderPageAsync(int pageIndex, RasterOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>One physical sheet after N-up / fit / orientation. Sheet index is 0-based in the composed job.</summary>
    Task<byte[]> RenderSheetAsync(int sheetIndex, PrintLayout layout, RasterOptions? options = null, CancellationToken cancellationToken = default);

    int SheetCount(PrintLayout layout);

    /// <summary>
    /// Build a print PDF. Physical pages are always portrait millimetres matching <c>layout.Paper.Portrait()</c>
    /// so the Windows Agent page-size check passes; landscape content is rotated onto that sheet.
    /// When a single unmodified PDF can be sent as-is, <see cref="ComposeResult.Passthrough"/> is true.
    /// Output is at most 10 MB / 50 pages.
    /// </summary>
    Task<ComposeResult> ComposePrintPdfAsync(PrintLayout layout, CancellationToken cancellationToken = default);

    /// <summary>Merge this session's image pages into one PDF on portrait paper.</summary>
    Task<byte[]> MergeScanJpegToPdfAsync(PaperMm paper, CancellationToken cancellationToken = default);

    /// <summary>Merge in-memory JPEG/PNG scans (picker order) without a second engine. Same 10 MB / 50 page cap.</summary>
    Task<byte[]> MergeImagesToPdfAsync(IReadOnlyList<byte[]> images, PaperMm paper, CancellationToken cancellationToken = default);
}

public static class DocumentSessionFactory
{
    public static IDocumentSession Create() => new DocumentSession();
}

public static class ImageTools
{
    /// <summary>Rotate 90/180/270 clockwise. Same codec as input (JPEG or PNG).</summary>
    public static byte[] Rotate(byte[] image, int degreesClockwise) => ImageCodec.Rotate(image, degreesClockwise);

    public static Task SaveAsync(string path, byte[] bytes, CancellationToken cancellationToken = default) =>
        File.WriteAllBytesAsync(path, bytes, cancellationToken);
}
