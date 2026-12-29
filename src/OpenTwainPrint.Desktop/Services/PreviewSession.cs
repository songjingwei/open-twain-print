namespace OpenTwainPrint.Desktop.Services;

/// <summary>
/// Guards scan-page preview/save against stale HTTP completions when the user
/// flips pages or switches jobs before an in-flight download returns.
/// </summary>
public sealed class PreviewSession
{
    private int _generation;
    private string? _jobId;
    private string? _pageId;
    private int _sequence;
    private byte[]? _jpeg;

    public int Generation => Volatile.Read(ref _generation);
    public string? JobId => _jobId;
    public string? PageId => _pageId;
    public int Sequence => _sequence;
    public byte[]? Jpeg => _jpeg;

    public int Begin(string jobId)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobId);
        _jobId = jobId;
        _pageId = null;
        _sequence = 0;
        _jpeg = null;
        return Interlocked.Increment(ref _generation);
    }

    public int Invalidate()
    {
        _jobId = null;
        _pageId = null;
        _sequence = 0;
        _jpeg = null;
        return Interlocked.Increment(ref _generation);
    }

    public int BeginPage(string jobId, string pageId, int sequence)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobId);
        ArgumentException.ThrowIfNullOrEmpty(pageId);
        if (!string.Equals(_jobId, jobId, StringComparison.Ordinal))
            Begin(jobId);
        _pageId = pageId;
        _sequence = sequence;
        _jpeg = null;
        return Interlocked.Increment(ref _generation);
    }

    public bool TryCommit(int generation, string jobId, string pageId, int sequence, byte[] jpeg)
    {
        if (generation != Volatile.Read(ref _generation))
            return false;
        if (!string.Equals(_jobId, jobId, StringComparison.Ordinal))
            return false;
        if (!string.Equals(_pageId, pageId, StringComparison.Ordinal))
            return false;
        _sequence = sequence;
        _jpeg = jpeg;
        return true;
    }

    public bool TrySnapshotSave(out string jobId, out string pageId, out int sequence, out byte[] jpeg)
    {
        jobId = _jobId ?? "";
        pageId = _pageId ?? "";
        sequence = _sequence;
        jpeg = _jpeg ?? [];
        return _jpeg is { Length: > 0 } && !string.IsNullOrEmpty(_jobId) && !string.IsNullOrEmpty(_pageId);
    }
}
