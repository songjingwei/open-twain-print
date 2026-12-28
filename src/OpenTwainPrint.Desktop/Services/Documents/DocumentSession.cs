namespace OpenTwainPrint.Desktop.Services.Documents;

internal sealed class DocumentSession : IDocumentSession
{
    private readonly List<LoadedPage> _pages = [];
    private bool _disposed;

    public IReadOnlyList<SourcePage> Pages => _pages.Select(ToSource).ToArray();
    public int PageCount => _pages.Count;

    public async Task LoadAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        Ensure();
        var loaded = await SourceLoader.LoadFilesAsync(paths, 0, cancellationToken).ConfigureAwait(false);
        _pages.Clear();
        _pages.AddRange(loaded);
    }

    public async Task AddAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        Ensure();
        var loaded = await SourceLoader.LoadFilesAsync(paths, _pages.Count, cancellationToken).ConfigureAwait(false);
        _pages.AddRange(loaded);
    }

    public void Clear()
    {
        Ensure();
        _pages.Clear();
    }

    public IReadOnlyList<int> ResolveRange(string? pageRange, int? currentPage = null)
    {
        Ensure();
        return PageRanges.Resolve(_pages.Count, pageRange, currentPage);
    }

    public Task<byte[]> RenderPageAsync(int pageIndex, RasterOptions? options = null, CancellationToken cancellationToken = default)
    {
        Ensure();
        if (pageIndex < 0 || pageIndex >= _pages.Count)
            throw new DocumentException("预览页超出范围");
        var page = _pages[pageIndex];
        var raster = options ?? new RasterOptions();
        return RunAsync(() => PageRenderer.RenderPage(page, raster), cancellationToken);
    }

    public int SheetCount(PrintLayout layout)
    {
        Ensure();
        var selected = PageRanges.Resolve(_pages.Count, layout.PageRange, layout.CurrentPage);
        return PrintLayoutMath.SheetCount(selected.Count, layout.NUp);
    }

    public Task<byte[]> RenderSheetAsync(int sheetIndex, PrintLayout layout, RasterOptions? options = null, CancellationToken cancellationToken = default)
    {
        Ensure();
        var selected = PageRanges.Resolve(_pages.Count, layout.PageRange, layout.CurrentPage);
        var snapshot = _pages.ToArray();
        var raster = options ?? new RasterOptions();
        return RunAsync(() => SheetComposer.RenderSheet(snapshot, selected, sheetIndex, layout, raster), cancellationToken);
    }

    public Task<ComposeResult> ComposePrintPdfAsync(PrintLayout layout, CancellationToken cancellationToken = default)
    {
        Ensure();
        var selected = PageRanges.Resolve(_pages.Count, layout.PageRange, layout.CurrentPage);
        var paper = PrintLayoutMath.Physical(layout);
        var snapshot = _pages.ToArray();
        if (CanPassThrough(layout, selected, snapshot))
        {
            var original = snapshot[0].Bytes;
            return Task.FromResult(new ComposeResult(original, selected.Count, true, paper));
        }

        return RunAsync(() =>
        {
            var pdf = PrintPdfBuilder.Compose(snapshot, layout, selected);
            return new ComposeResult(pdf, PrintLayoutMath.SheetCount(selected.Count, layout.NUp), false, paper);
        }, cancellationToken);
    }

    public Task<byte[]> MergeScanJpegToPdfAsync(PaperMm paper, CancellationToken cancellationToken = default)
    {
        Ensure();
        if (_pages.Count == 0 || _pages.Any(p => p.Kind != SourceKind.Image))
            throw new DocumentException("只能合并扫描图片");
        var images = _pages.Select(p => p.Bytes).ToArray();
        return RunAsync(() => ImagePdfBuilder.Merge(images, paper), cancellationToken);
    }

    public Task<byte[]> MergeImagesToPdfAsync(IReadOnlyList<byte[]> images, PaperMm paper, CancellationToken cancellationToken = default)
    {
        Ensure();
        var snapshot = images.ToArray();
        return RunAsync(() => ImagePdfBuilder.Merge(snapshot, paper), cancellationToken);
    }

    private static Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return work();
        }, cancellationToken);

    public ValueTask DisposeAsync()
    {
        _pages.Clear();
        _disposed = true;
        return ValueTask.CompletedTask;
    }

    private static bool CanPassThrough(PrintLayout layout, IReadOnlyList<int> selected, IReadOnlyList<LoadedPage> pages)
    {
        if (layout.NUp != NUp.One || layout.Orientation != PageOrientation.Portrait)
            return false;
        if (pages.Count == 0 || selected.Count != pages.Count || selected.Where((v, i) => v != i).Any())
            return false;
        if (pages.Any(p => p.Kind != SourceKind.Pdf) || pages.Select(p => p.Path).Distinct().Count() != 1)
            return false;
        var paper = PrintLayoutMath.Physical(layout);
        return pages.All(p => ContentFit.MatchesPaper(p, paper));
    }

    private static SourcePage ToSource(LoadedPage page, int index) =>
        new(index, page.Path, page.FileName, page.FilePage, page.WidthPt, page.HeightPt);

    private void Ensure()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
