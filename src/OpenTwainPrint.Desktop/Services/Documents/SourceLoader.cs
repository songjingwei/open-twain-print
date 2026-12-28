namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class SourceLoader
{
    public static async Task<List<LoadedPage>> LoadFilesAsync(
        IReadOnlyList<string> paths, int existingPages, CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
            throw new DocumentException("请选择文件");
        if (paths.Count > DocumentLimits.MaxFiles)
            throw new DocumentException("一次最多选择 20 个文件");

        var pages = new List<LoadedPage>();
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            pages.AddRange(await LoadFileAsync(path, cancellationToken).ConfigureAwait(false));
            if (existingPages + pages.Count > DocumentLimits.MaxSourcePages)
                throw new DocumentException("合计不能超过 50 页");
        }
        return pages;
    }

    private static async Task<IReadOnlyList<LoadedPage>> LoadFileAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new DocumentException("找不到文件");
        await using var file = File.OpenRead(path);
        if (file.Length <= 0)
            throw new DocumentException("文件为空");
        if (file.Length > DocumentLimits.MaxFileBytes)
            throw new DocumentException("单个文件不能超过 10 MB");
        var bytes = new byte[(int)file.Length];
        await file.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        var name = System.IO.Path.GetFileName(path);
        if (LooksLikePdf(bytes))
            return LoadPdf(path, name, bytes);
        if (ImageCodec.LooksLikeJpeg(bytes) || ImageCodec.LooksLikePng(bytes))
            return [LoadImage(path, name, bytes)];
        throw new DocumentException("只支持 PDF、JPG、PNG");
    }

    private static bool LooksLikePdf(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8 && bytes.StartsWith("%PDF-"u8);

    private static List<LoadedPage> LoadPdf(string path, string name, byte[] bytes)
    {
        var sizes = PdfDocumentReader.ReadSizes(bytes);
        return sizes.Select((size, i) => new LoadedPage
        {
            Kind = SourceKind.Pdf, Bytes = bytes, Path = path, FileName = name,
            FilePage = i, WidthPt = size.Width, HeightPt = size.Height,
        }).ToList();
    }

    private static LoadedPage LoadImage(string path, string name, byte[] bytes)
    {
        var (w, h) = ImageCodec.Size(bytes);
        return new LoadedPage
        {
            Kind = SourceKind.Image, Bytes = bytes, Path = path, FileName = name,
            FilePage = 0, WidthPt = w * 72.0 / 96.0, HeightPt = h * 72.0 / 96.0,
        };
    }
}
