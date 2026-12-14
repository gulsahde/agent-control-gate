using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Gate.Evidence;

/// <summary>Appends events to the hash chain. Callers must treat a failure as "do not act".</summary>
public interface IEvidenceLedger
{
    Task<EvidenceEvent> AppendAsync(NewEvidenceEvent input, CancellationToken cancellationToken);
}

public sealed class EvidenceLedger(EvidenceDbContext db, TimeProvider clock) : IEvidenceLedger
{
    // Any constant works. Every writer must use the same one.
    private const long ChainLockKey = 0x4147435F4C4544;

    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web);

    public async Task<EvidenceEvent> AppendAsync(NewEvidenceEvent input, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Two writers must not both read the same last hash. The writer role has no right to
        // LOCK TABLE, but any role can take an advisory lock. It ends with the transaction.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({ChainLockKey})", cancellationToken);

        var previous = await db.Events
            .OrderByDescending(e => e.Id)
            .Select(e => e.Hash)
            .FirstOrDefaultAsync(cancellationToken);

        var evidence = new EvidenceEvent
        {
            OccurredAt = ToMicroseconds(clock.GetUtcNow()),
            EventType = input.EventType,
            AgentId = input.AgentId,
            Tool = input.Tool,
            PolicyVersion = input.PolicyVersion,
            Payload = JsonSerializer.Serialize(input.Payload, PayloadJson),
            PrevHash = previous ?? EventHash.Genesis,
        };
        evidence.Hash = EventHash.Compute(evidence);

        db.Events.Add(evidence);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return evidence;
    }

    // PostgreSQL keeps microseconds; .NET keeps 100-nanosecond ticks. Without this, the
    // hash of the stored row would differ from the hash computed here.
    private static DateTimeOffset ToMicroseconds(DateTimeOffset time) =>
        new(time.UtcTicks - time.UtcTicks % 10, TimeSpan.Zero);
}
