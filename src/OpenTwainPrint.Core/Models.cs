namespace OpenTwainPrint.Core;

public record Job(
    string JobId,
    string Kind,
    string DeviceId,
    string Status,
    long Revision,
    int PageCount,
    DateTimeOffset CreatedAt,
    string? ErrorCode = null);

public record Page(string PageId, int Sequence);

public record JobEvent(
    string Type,
    string JobId,
    long Revision,
    string? PageId = null,
    int? Sequence = null);
