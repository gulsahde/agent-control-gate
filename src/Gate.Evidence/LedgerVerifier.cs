using Microsoft.EntityFrameworkCore;

namespace Gate.Evidence;

/// <param name="BrokenAtId">The first event that does not fit the chain, if any.</param>
public sealed record LedgerCheck(bool IsIntact, long EventCount, long? BrokenAtId, string Message);

public static class LedgerVerifier
{
    /// <summary>Recomputes every hash from the first event to the last.</summary>
    public static async Task<LedgerCheck> VerifyAsync(EvidenceDbContext db, CancellationToken cancellationToken)
    {
        var expectedPrevious = EventHash.Genesis;
        long count = 0;

        var events = db.Events.AsNoTracking().OrderBy(e => e.Id).AsAsyncEnumerable();
        await foreach (var e in events.WithCancellation(cancellationToken))
        {
            if (!e.PrevHash.AsSpan().SequenceEqual(expectedPrevious))
            {
                return Broken(count, e.Id,
                    "its previous hash does not match: an event before it was removed, added or changed.");
            }

            if (!EventHash.Compute(e).AsSpan().SequenceEqual(e.Hash))
            {
                return Broken(count, e.Id, "its content does not match its hash: the event was changed.");
            }

            expectedPrevious = e.Hash;
            count++;
        }

        var last = count == 0 ? "none" : Convert.ToHexStringLower(expectedPrevious);
        return new LedgerCheck(true, count, null, $"OK: {count} events, chain intact. Last hash: {last}");
    }

    private static LedgerCheck Broken(long count, long id, string reason) =>
        new(false, count, id, $"BROKEN at event {id}: {reason} {count} events before it are intact.");
}
