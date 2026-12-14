namespace Gate.Evidence.Tests;

public class EventHashTests
{
    // Pins the hash format. If this value changes, existing ledgers can no longer be verified.
    // The expected value was computed separately with Python hashlib from the documented format.
    [Fact]
    public void Hash_format_does_not_change()
    {
        var hash = EventHash.Compute(Sample());

        Assert.Equal("301f2ee9bf36251a7afba74ca162dcded71a5ee10eea10eb68757ac8e8ec199a", Convert.ToHexStringLower(hash));
    }

    [Fact]
    public void Every_field_is_part_of_the_hash()
    {
        var original = EventHash.Compute(Sample());

        EvidenceEvent[] changed =
        [
            Sample(e => e.OccurredAt = e.OccurredAt.AddTicks(10)),
            Sample(e => e.EventType = "other"),
            Sample(e => e.AgentId = "other"),
            Sample(e => e.Tool = "other"),
            Sample(e => e.PolicyVersion = null),
            Sample(e => e.Payload = "{}"),
            Sample(e => e.PrevHash = Enumerable.Repeat((byte)1, 32).ToArray()),
        ];

        Assert.All(changed, e => Assert.NotEqual(original, EventHash.Compute(e)));
    }

    private static EvidenceEvent Sample(Action<EvidenceEvent>? change = null)
    {
        var e = new EvidenceEvent
        {
            OccurredAt = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero),
            EventType = "decision",
            AgentId = "ap-agent-dev",
            Tool = "register_vendor_bill",
            PolicyVersion = "sha256:abc",
            Payload = """{"amount":7500.00}""",
            PrevHash = new byte[32],
        };
        change?.Invoke(e);
        return e;
    }
}
