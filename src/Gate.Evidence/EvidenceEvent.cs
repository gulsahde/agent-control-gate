namespace Gate.Evidence;

/// <summary>One row of the append-only ledger. Rows are never changed after insert.</summary>
public sealed class EvidenceEvent
{
    public long Id { get; set; }

    /// <summary>UTC, in whole microseconds: the precision PostgreSQL stores.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    public required string EventType { get; set; }

    public required string AgentId { get; set; }

    public required string Tool { get; set; }

    public string? PolicyVersion { get; set; }

    /// <summary>JSON text, stored exactly as it was hashed.</summary>
    public required string Payload { get; set; }

    public required byte[] PrevHash { get; set; }

    public byte[] Hash { get; set; } = [];
}

/// <param name="Payload">Any object; it is stored as JSON.</param>
public sealed record NewEvidenceEvent(
    string EventType, string AgentId, string Tool, string? PolicyVersion, object Payload);
