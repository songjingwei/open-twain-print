namespace OpenTwainPrint.Desktop.Services;

public readonly record struct PdfPickResult(bool Ok, byte[]? Bytes, string? Path, string FileLabel, string? Error);

/// <summary>Valid PDF only; invalid or oversized picks clear any previous file.</summary>
public static class PdfSelection
{
    public const int MaxBytes = 10 * 1024 * 1024;
    public const string EmptyLabel = "未选择 PDF";

    private const string TooLarge = "PDF 不能超过 10 MB，已清除原先选择";

    public static async Task<PdfPickResult> ReadAsync(string path, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(path);
        if (file.Length > MaxBytes)
            return Reject(TooLarge);
        var bytes = new byte[(int)file.Length];
        await file.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        if (file.Position != file.Length)
            return Reject("文件已变更，请重新选择");
        return Accept(path, bytes);
    }

    private static bool LooksLikePdf(ReadOnlySpan<byte> bytes)
    {
        return bytes.Length >= 8 && bytes.StartsWith("%PDF-"u8) &&
            bytes[5] is >= (byte)'0' and <= (byte)'9' && bytes[6] == (byte)'.' &&
            bytes[7] is >= (byte)'0' and <= (byte)'9' &&
            bytes.TrimEnd("\0\t\n\f\r "u8).EndsWith("%%EOF"u8);
    }

    public static string? RejectReason(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
            return "文件为空，已清除原先选择";
        if (bytes.Length > MaxBytes)
            return TooLarge;
        if (!LooksLikePdf(bytes))
            return "不是有效的 PDF，已清除原先选择";
        return null;
    }

    public static PdfPickResult Accept(string path, byte[] bytes)
    {
        var reason = RejectReason(bytes);
        if (reason is not null)
            return Reject(reason);
        var label = Path.GetFileName(path) + $"（{bytes.Length / 1024.0:0} KB）";
        return new PdfPickResult(true, bytes, path, label, null);
    }

    private static PdfPickResult Reject(string error) => new(false, null, null, EmptyLabel, error);
}
