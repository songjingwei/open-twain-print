using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using OpenTwainPrint.Desktop.Services.Documents;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed partial class OfficeViewModel
{
    [ObservableProperty] private bool _canSaveScanPdf;

    private void ClearScanPreview()
    {
        _previewSession.Invalidate();
        _previewJobId = null;
        _pages = [];
        CanSaveJpeg = false;
        CanSaveScanPdf = false;
        ScanViewer.Reset();
    }

    private async Task ShowScanJobAsync(JobDto job, CancellationToken ct)
    {
        var changed = _previewJobId != job.JobId;
        var gen = _previewSession.Begin(job.JobId);
        _previewJobId = job.JobId;
        CanSaveJpeg = false;
        CanSaveScanPdf = false;
        if (changed)
        {
            _pages = [];
            ScanViewer.Reset();
        }
        var oldPages = _pages;
        var pages = (await _client.GetPagesAsync(job.JobId, ct)).OrderBy(p => p.Sequence).ToArray();
        if (gen != _previewSession.Generation || _disposed)
            return;

        _pages = pages;
        CanSaveScanPdf = IsCompleteScan(job, pages.Length);
        if (!oldPages.Select(p => p.PageId).SequenceEqual(pages.Select(p => p.PageId)))
            ScanViewer.ReplaceThumbs(pages.Select((p, i) => new ThumbItem(i, $"第 {p.Sequence} 页", null)).ToArray());
        ScanViewer.SetPageCount(pages.Length, $"扫描{UiText.JobStatus(job.Status)} · {pages.Length} 页");
        if (pages.Length == 0)
            return;
        var index = job.Status is JobStatuses.Running or JobStatuses.Accepted
            ? pages.Length - 1 : Math.Clamp(ScanViewer.PageIndex, 0, pages.Length - 1);
        await LoadScanViewerPageAsync(index);
        _ = LoadScanThumbnailsAsync(job.JobId, pages, ct);
    }

    private async Task LoadScanViewerPageAsync(int index)
    {
        if (_previewJobId is not { } jobId || index < 0 || index >= _pages.Count || _disposed)
            return;
        var page = _pages[index];
        var generation = _previewSession.BeginPage(jobId, page.PageId, page.Sequence);
        CanSaveJpeg = false;
        try
        {
            var bytes = await _client.GetPageAsync(jobId, page.PageId, _cts.Token);
            if (_disposed || !_previewSession.TryCommit(generation, jobId, page.PageId, page.Sequence, bytes))
                return;
            ScanViewer.ShowPage(index, ToBitmap(bytes), $"第 {index + 1} / {_pages.Count} 页");
            CanSaveJpeg = true;
            SetScanThumbnail(index, bytes);
        }
        catch (Exception ex) when (!_disposed && generation == _previewSession.Generation) { Error = FormatError(ex); }
        catch (Exception) when (_disposed || generation != _previewSession.Generation) { }
    }

    private async Task LoadScanThumbnailsAsync(string jobId, ScanPageDto[] pages, CancellationToken ct)
    {
        for (var i = 0; i < pages.Length && ReferenceEquals(_pages, pages) && !_disposed; i++)
        {
            if (ScanViewer.Thumbs[i].Image is not null)
                continue;
            try
            {
                var bytes = await _client.GetPageAsync(jobId, pages[i].PageId, ct);
                if (ReferenceEquals(_pages, pages) && !_disposed)
                    SetScanThumbnail(i, bytes);
            }
            catch (Exception) when (_disposed || ct.IsCancellationRequested) { return; }
            catch (Exception) { /* A page can still be opened even if its thumbnail failed. */ }
        }
    }

    private void SetScanThumbnail(int index, byte[] jpeg)
    {
        if (index >= ScanViewer.Thumbs.Count || ScanViewer.Thumbs[index].Image is not null)
            return;
        using var stream = new MemoryStream(jpeg, writable: false);
        ScanViewer.Thumbs[index].SetImage(Bitmap.DecodeToWidth(stream, DocumentLimits.ThumbnailMaxEdgePx));
    }

    [RelayCommand]
    private Task SaveJpegAsync() => SaveScanImageAsync(png: false);

    [RelayCommand]
    private Task SavePngAsync() => SaveScanImageAsync(png: true);

    private async Task SaveScanImageAsync(bool png)
    {
        if (!_previewSession.TrySnapshotSave(out var jobId, out var pageId, out var sequence, out _))
            return;
        var rotation = ScanViewer.Rotation;
        try
        {
            var path = png ? await _dialogs.PickSavePngAsync($"scan-{sequence:000}.png")
                : await _dialogs.PickSaveJpegAsync($"scan-{sequence:000}.jpg");
            if (string.IsNullOrEmpty(path))
                return;
            if (!_previewSession.TrySnapshotSave(out var activeJob, out var activePage, out _, out var bytes) ||
                jobId != activeJob || pageId != activePage || !IsScanTab)
                throw new DocumentException("预览已切换，未保存图片。");
            if (rotation != 0)
                bytes = await Task.Run(() => ImageTools.Rotate(bytes, rotation), _cts.Token);
            if (png)
            {
                using var bitmap = ToBitmap(bytes);
                using var output = new MemoryStream();
                bitmap.Save(output);
                bytes = output.ToArray();
            }
            if (!_previewSession.TrySnapshotSave(out activeJob, out activePage, out _, out _) ||
                jobId != activeJob || pageId != activePage || !IsScanTab)
                throw new DocumentException("预览已切换，未保存图片。");
            await ImageTools.SaveAsync(path, bytes, _cts.Token);
            Progress = $"已保存第 {sequence} 页 {(png ? "PNG" : "JPG")}";
        }
        catch (Exception ex) { if (!_disposed) Error = FormatError(ex); }
    }

    [RelayCommand]
    private async Task SaveScanPdfAsync()
    {
        if (_previewJobId is not { } jobId || !CanSaveScanPdf)
            return;
        var ct = _cts.Token;
        var rotations = _pages.Select((page, index) => (page.PageId, Rotation: ScanViewer.RotationForPage(index)))
            .Where(page => page.Rotation != 0).ToDictionary(page => page.PageId, page => page.Rotation);
        try
        {
            var path = await _dialogs.PickSavePdfAsync("scan.pdf");
            if (string.IsNullOrEmpty(path))
                return;
            EnsureSameScanJob(jobId);
            var job = await _client.GetJobAsync(JobKind.Scan, jobId, ct);
            var pages = (await _client.GetPagesAsync(jobId, ct)).OrderBy(p => p.Sequence).ToArray();
            if (!IsCompleteScan(job, pages.Length))
                throw new DocumentException("扫描尚未结束或页面未齐，请稍后再合并 PDF。");
            if (pages.Length > DocumentLimits.MaxOutputPages)
                throw new DocumentException("合并 PDF 最多支持 50 页。");
            var images = new List<byte[]>(pages.Length);
            foreach (var page in pages)
            {
                EnsureSameScanJob(jobId);
                var bytes = await _client.GetPageAsync(jobId, page.PageId, ct);
                if (rotations.TryGetValue(page.PageId, out var rotation))
                    bytes = await Task.Run(() => ImageTools.Rotate(bytes, rotation), ct);
                images.Add(bytes);
            }
            var pdf = await Task.Run(async () =>
            {
                await using var session = DocumentSessionFactory.Create();
                return await session.MergeImagesToPdfAsync(images, PaperMm.A4, ct);
            }, ct);
            EnsureSameScanJob(jobId);
            await ImageTools.SaveAsync(path, pdf, ct);
            Progress = $"已保存 {pages.Length} 页 PDF";
        }
        catch (Exception ex) { if (!_disposed) Error = FormatError(ex); }
    }

    private static bool IsCompleteScan(JobDto job, int count) => count > 0 && count == job.PageCount &&
        job.Status is JobStatuses.Completed or JobStatuses.Failed or JobStatuses.Cancelled;

    private void EnsureSameScanJob(string jobId)
    {
        if (!IsScanTab || _previewJobId != jobId)
            throw new DocumentException("扫描任务已切换，未保存 PDF。");
    }
}
