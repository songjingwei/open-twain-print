namespace OpenTwainPrint.Desktop.Services.Documents;

internal enum SourceKind { Pdf, Image }

internal sealed class LoadedPage
{
    public required SourceKind Kind { get; init; }
    public required byte[] Bytes { get; init; }
    public required string Path { get; init; }
    public required string FileName { get; init; }
    public required int FilePage { get; init; }
    public required double WidthPt { get; init; }
    public required double HeightPt { get; init; }
}
