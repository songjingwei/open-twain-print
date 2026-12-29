using System.Text.Json.Serialization;

namespace OpenTwainPrint.Core;

public sealed record JobProgress(string Stage, int Current,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? Total);

public record Job(
    string JobId,
    string Kind,
    string DeviceId,
    string Status,
    long Revision,
    int PageCount,
    DateTimeOffset CreatedAt,
    string? ErrorCode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JobProgress? Progress = null);

public record Page(string PageId, int Sequence);

public record JobEvent(
    string Type,
    string JobId,
    long Revision,
    string? PageId = null,
    int? Sequence = null);
