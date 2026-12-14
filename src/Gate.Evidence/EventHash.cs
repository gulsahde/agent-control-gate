using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Gate.Evidence;

/// <summary>
/// hash = SHA-256(prev_hash || UTF-8 JSON of the event's content).
/// Changing this format breaks the verification of every existing ledger.
/// </summary>
public static class EventHash
{
    public const int Length = 32;

    /// <summary>The previous hash of the first event: 32 zero bytes. A new array each time.</summary>
    public static byte[] Genesis => new byte[Length];

    public static byte[] Compute(EvidenceEvent e)
    {
        // Property order is fixed by this record, so the JSON is the same on every machine.
        var content = new HashedContent(
            e.OccurredAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture),
            e.EventType,
            e.AgentId,
            e.Tool,
            e.PolicyVersion,
            e.Payload);
        var json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(content));

        return SHA256.HashData([.. e.PrevHash, .. json]);
    }

    private sealed record HashedContent(
        string OccurredAt, string EventType, string AgentId, string Tool, string? PolicyVersion, string Payload);
}
