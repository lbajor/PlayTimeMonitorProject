namespace PlayTimeMonitor;

public sealed record PlayRecord(
    string Platform,
    string PlayerId,
    string PlayerName,
    string ExternalId,
    string Title,
    string? ImageUrl,
    DateOnly Date,
    int Minutes);

public sealed record SwitchFetchResult(
    string SessionToken,
    List<PlayRecord> Records);