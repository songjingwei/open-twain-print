namespace OpenTwainPrint.Agent;

public sealed record DeviceDto(string DeviceId, string Name, string Status, bool Mock, bool CanScan, bool CanPrint);

public sealed record CapabilitiesDto(
    int[] Dpi,
    string[] ColorModes,
    string[] PaperSources,
    string[] PageSizes,
    string[] Formats,
    string[] PaperTrays,
    int MaxPages,
    string[]? MockScanScenarios = null,
    string[]? MockPrintScenarios = null);

public sealed record HealthDto(string Status, string Mode);

public sealed record VersionDto(string Version);

public sealed record TicketDto(string Ticket);

public sealed record ErrorBody(string Code, string Message);

public sealed record ErrorEnvelope(ErrorBody Error);
