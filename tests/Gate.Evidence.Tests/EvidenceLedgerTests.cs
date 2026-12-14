using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gate.Evidence.Tests;

[Collection(nameof(LedgerServer))]
public sealed class EvidenceLedgerTests(LedgerServer server)
{
    private const string InsufficientPrivilege = "42501";

    [Fact]
    public async Task Links_each_event_to_the_one_before()
    {
        var database = await server.CreateDatabaseAsync();

        var first = await AppendAsync(database, "first");
        var second = await AppendAsync(database, "second");

        Assert.Equal(new byte[32], first.PrevHash);
        Assert.Equal(first.Hash, second.PrevHash);
        await using var reader = database.Reader();
        var check = await LedgerVerifier.VerifyAsync(reader, default);
        Assert.True(check.IsIntact, check.Message);
        Assert.Equal(2, check.EventCount);
    }

    // .NET clocks have 100 ns ticks; PostgreSQL keeps microseconds. The stored row must still verify.
    [Fact]
    public async Task Verifies_a_time_with_sub_microsecond_ticks()
    {
        var database = await server.CreateDatabaseAsync();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero).AddTicks(1234567));

        await AppendAsync(database, "precise", clock);

        await using var reader = database.Reader();
        Assert.True((await LedgerVerifier.VerifyAsync(reader, default)).IsIntact);
    }

    [Fact]
    public async Task Stores_the_payload_exactly_as_it_was_hashed()
    {
        var database = await server.CreateDatabaseAsync();

        var stored = await AppendAsync(database, "payload");

        Assert.Equal("""{"note":"payload","amount":7500.00}""", stored.Payload);
    }

    [Theory]
    [InlineData("UPDATE evidence_events SET payload = 'forged'")]
    [InlineData("DELETE FROM evidence_events")]
    [InlineData("TRUNCATE evidence_events")]
    public async Task The_gate_cannot_change_or_remove_events(string sql)
    {
        var database = await server.CreateDatabaseAsync();
        await AppendAsync(database, "kept");

        await using var writer = database.Writer();
        var error = await Assert.ThrowsAsync<PostgresException>(() => writer.Database.ExecuteSqlRawAsync(sql));

        Assert.Equal(InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task The_reader_cannot_add_events()
    {
        var database = await server.CreateDatabaseAsync();

        await using var reader = database.Reader();
        var ledger = new EvidenceLedger(reader, TimeProvider.System);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => ledger.AppendAsync(Event("sneaky"), default));

        Assert.Equal(InsufficientPrivilege, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    [Theory]
    [InlineData("UPDATE evidence_events SET payload = 'forged'")]
    [InlineData("DELETE FROM evidence_events")]
    [InlineData("TRUNCATE evidence_events")]
    public async Task Even_the_owner_is_stopped_by_the_trigger(string sql)
    {
        var database = await server.CreateDatabaseAsync();
        await AppendAsync(database, "kept");

        await using var owner = database.Owner();
        var error = await Assert.ThrowsAsync<PostgresException>(() => owner.Database.ExecuteSqlRawAsync(sql));

        Assert.Contains("append-only", error.MessageText);
    }

    // A superuser can remove the trigger. The chain is what still tells.
    [Fact]
    public async Task Verify_finds_a_changed_event()
    {
        var database = await server.CreateDatabaseAsync();
        await AppendAsync(database, "one");
        var second = await AppendAsync(database, "two");
        await AppendAsync(database, "three");

        await TamperAsync(database, $"UPDATE evidence_events SET payload = 'forged' WHERE id = {second.Id}");

        await using var reader = database.Reader();
        var check = await LedgerVerifier.VerifyAsync(reader, default);
        Assert.False(check.IsIntact);
        Assert.Equal(second.Id, check.BrokenAtId);
        Assert.Contains("content does not match", check.Message);
    }

    [Fact]
    public async Task Verify_finds_a_removed_event()
    {
        var database = await server.CreateDatabaseAsync();
        await AppendAsync(database, "one");
        var second = await AppendAsync(database, "two");
        var third = await AppendAsync(database, "three");

        await TamperAsync(database, $"DELETE FROM evidence_events WHERE id = {second.Id}");

        await using var reader = database.Reader();
        var check = await LedgerVerifier.VerifyAsync(reader, default);
        Assert.False(check.IsIntact);
        Assert.Equal(third.Id, check.BrokenAtId);
        Assert.Contains("previous hash does not match", check.Message);
    }

    // Without the lock, two writers could read the same last hash and fork the chain.
    [Fact]
    public async Task Parallel_writers_keep_one_chain()
    {
        var database = await server.CreateDatabaseAsync();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => AppendAsync(database, $"parallel {i}")));

        await using var reader = database.Reader();
        var check = await LedgerVerifier.VerifyAsync(reader, default);
        Assert.True(check.IsIntact, check.Message);
        Assert.Equal(20, check.EventCount);
    }

    [Fact]
    public async Task An_empty_ledger_is_intact()
    {
        var database = await server.CreateDatabaseAsync();

        await using var reader = database.Reader();
        var check = await LedgerVerifier.VerifyAsync(reader, default);

        Assert.True(check.IsIntact);
        Assert.Equal(0, check.EventCount);
    }

    private static async Task<EvidenceEvent> AppendAsync(LedgerDatabase database, string note, TimeProvider? clock = null)
    {
        await using var writer = database.Writer();
        return await new EvidenceLedger(writer, clock ?? TimeProvider.System).AppendAsync(Event(note), default);
    }

    private static NewEvidenceEvent Event(string note) =>
        new("test_event", "ap-agent-test", "test_tool", "sha256:test", new { note, amount = 7500.00m });

    private static async Task TamperAsync(LedgerDatabase database, FormattableString sql)
    {
        await using var owner = database.Owner();
        await owner.Database.ExecuteSqlRawAsync("ALTER TABLE evidence_events DISABLE TRIGGER USER");
        await owner.Database.ExecuteSqlAsync(sql);
        await owner.Database.ExecuteSqlRawAsync("ALTER TABLE evidence_events ENABLE TRIGGER USER");
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
