using Gate.Policies;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static Gate.Approvals.Tests.ApprovalHarness;

namespace Gate.Approvals.Tests;

[Collection(nameof(DatabaseServer))]
public sealed class ApprovalServiceTests(DatabaseServer server)
{
    private const string InsufficientPrivilege = "42501";

    [Fact]
    public async Task Opens_a_pending_task_that_expires_after_48_hours()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());

        var task = await gate.CreateAsync();

        var stored = await gate.ReloadAsync(task.Id);
        Assert.Equal(ApprovalStatus.Pending, stored.Status);
        Assert.Equal(gate.Clock.Now.AddHours(48), stored.ExpiresAt);
        Assert.Equal(["approval_requested"], await gate.EventTypesAsync());
    }

    // The agent is told the expiry time. It must be the time the database keeps, to the microsecond.
    [Fact]
    public async Task Returns_the_expiry_time_that_is_stored()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        gate.Clock.Now = gate.Clock.Now.AddTicks(2_358_741);

        var task = await gate.CreateAsync();

        Assert.Equal((await gate.ReloadAsync(task.Id)).ExpiresAt, task.ExpiresAt);
    }

    [Fact]
    public async Task Opens_no_task_when_the_request_cannot_be_recorded()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        gate.Ledger.FailOn = "approval_requested";

        await Assert.ThrowsAsync<TimeoutException>(() => gate.CreateAsync());

        Assert.Empty(await gate.Service.ListAsync(10, default));
    }

    [Fact]
    public async Task The_gate_executes_an_approved_task_once()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();

        var outcome = await gate.Service.ApproveAsync(task.Id, Manager, "Checked against PO", default);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal(1, gate.Executor.Calls);
        var stored = await gate.ReloadAsync(task.Id);
        Assert.Equal(ApprovalStatus.Executed, stored.Status);
        Assert.Equal("anna.manager", stored.DecidedBy);
        Assert.Equal(11, stored.ErpId);
        Assert.Equal(["approval_requested", "approval_granted"], await gate.EventTypesAsync());
    }

    [Fact]
    public async Task A_finance_director_may_approve_a_manager_task()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();

        var outcome = await gate.Service.ApproveAsync(task.Id, Director, null, default);

        Assert.True(outcome.Succeeded, outcome.Message);
    }

    [Fact]
    public async Task A_manager_may_not_approve_a_finance_director_task()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync(grossAmount: 60000.00m, requiredRole: "finance_director");

        var outcome = await gate.Service.ApproveAsync(task.Id, Manager, null, default);

        Assert.False(outcome.Succeeded);
        Assert.Equal(0, gate.Executor.Calls);
        Assert.Equal(ApprovalStatus.Pending, (await gate.ReloadAsync(task.Id)).Status);
    }

    // Fail closed: nobody decided in time, so nothing happens, even if the job has not run.
    [Fact]
    public async Task An_expired_task_cannot_be_approved()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();
        gate.Clock.Now = gate.Clock.Now.AddHours(48);

        var outcome = await gate.Service.ApproveAsync(task.Id, Manager, null, default);

        Assert.False(outcome.Succeeded);
        Assert.Equal(ApprovalStatus.Expired, outcome.Status);
        Assert.Equal(0, gate.Executor.Calls);
        Assert.Equal(["approval_requested", "approval_expired"], await gate.EventTypesAsync());
    }

    [Fact]
    public async Task The_expiry_job_expires_only_tasks_that_are_due()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var old = await gate.CreateAsync();
        gate.Clock.Now = gate.Clock.Now.AddHours(24);
        var recent = await gate.CreateAsync();
        gate.Clock.Now = gate.Clock.Now.AddHours(25);

        var expired = await gate.Service.ExpireDueAsync(default);

        Assert.Equal(1, expired);
        Assert.Equal(ApprovalStatus.Expired, (await gate.ReloadAsync(old.Id)).Status);
        Assert.Equal(ApprovalStatus.Pending, (await gate.ReloadAsync(recent.Id)).Status);
    }

    // Two approvers click at the same moment. One UPDATE wins; the bill is created once.
    [Fact]
    public async Task Parallel_approvals_execute_once()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();
        var second = gate.NewService(ApprovalMatrixLoader.Parse(Policy));

        var outcomes = await Task.WhenAll(
            gate.Service.ApproveAsync(task.Id, Manager, null, default),
            second.ApproveAsync(task.Id, Director, null, default));

        Assert.Single(outcomes, o => o.Succeeded);
        Assert.Equal(1, gate.Executor.Calls);
    }

    [Fact]
    public async Task A_rejected_task_cannot_be_approved_later()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();

        var rejected = await gate.Service.RejectAsync(task.Id, Manager, "Price differs from the PO", default);
        var approved = await gate.Service.ApproveAsync(task.Id, Director, null, default);

        Assert.True(rejected.Succeeded);
        Assert.False(approved.Succeeded);
        Assert.Equal(0, gate.Executor.Calls);
        Assert.Equal(["approval_requested", "approval_rejected"], await gate.EventTypesAsync());
    }

    [Fact]
    public async Task A_rejection_needs_a_reason()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();

        var outcome = await gate.Service.RejectAsync(task.Id, Manager, "   ", default);

        Assert.False(outcome.Succeeded);
        Assert.Equal(ApprovalStatus.Pending, (await gate.ReloadAsync(task.Id)).Status);
    }

    // The limit was raised after the request: the approval no longer fits the rules.
    [Fact]
    public async Task Refuses_an_approval_when_the_rules_have_changed()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();
        var newRules = gate.NewService(ApprovalMatrixLoader.Parse(Policy.Replace("5000.00", "10000.00")));

        var outcome = await newRules.ApproveAsync(task.Id, Manager, null, default);

        Assert.False(outcome.Succeeded);
        Assert.Contains("changed", outcome.Message);
        Assert.Equal(0, gate.Executor.Calls);
        Assert.Equal(ApprovalStatus.Rejected, (await gate.ReloadAsync(task.Id)).Status);
    }

    // Someone with owner rights edits the stored request. The hash no longer matches.
    [Fact]
    public async Task Refuses_a_request_that_was_changed_in_the_database()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();
        await using (var owner = new ApprovalDbContext(ApprovalDbContext.Options(gate.Database.Owner)))
        {
            await owner.Database.ExecuteSqlAsync(
                $"UPDATE approval_tasks SET request_json = '{{\"netAmount\":1}}' WHERE id = {task.Id}");
        }

        var outcome = await gate.Service.ApproveAsync(task.Id, Manager, null, default);

        Assert.False(outcome.Succeeded);
        Assert.Contains("hash", outcome.Message);
        Assert.Equal(0, gate.Executor.Calls);
    }

    [Fact]
    public async Task Does_not_execute_when_the_approval_cannot_be_recorded()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();
        gate.Ledger.FailOn = "approval_granted";

        var outcome = await gate.Service.ApproveAsync(task.Id, Manager, null, default);

        Assert.False(outcome.Succeeded);
        Assert.Equal(0, gate.Executor.Calls);
        Assert.Equal(ApprovalStatus.ExecutionFailed, (await gate.ReloadAsync(task.Id)).Status);
    }

    [Fact]
    public async Task Marks_a_failed_execution()
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        var task = await gate.CreateAsync();
        gate.Executor.Result = new ExecutionResult(false, null, "The ERP has no vendor with the reference 'AGC-V001'.");

        var outcome = await gate.Service.ApproveAsync(task.Id, Manager, null, default);

        Assert.False(outcome.Succeeded);
        var stored = await gate.ReloadAsync(task.Id);
        Assert.Equal(ApprovalStatus.ExecutionFailed, stored.Status);
        Assert.Contains("no vendor", stored.Failure);
    }

    // The gate's role may write a decision, but never the request itself.
    [Theory]
    [InlineData("UPDATE approval_tasks SET request_json = '1'")]
    [InlineData("UPDATE approval_tasks SET gross_amount = 1")]
    [InlineData("UPDATE approval_tasks SET expires_at = now() + interval '1 year'")]
    [InlineData("UPDATE approval_tasks SET required_role = 'manager'")]
    [InlineData("DELETE FROM approval_tasks")]
    public async Task The_gate_cannot_change_a_stored_request(string sql)
    {
        await using var gate = new ApprovalHarness(await server.CreateDatabaseAsync());
        await gate.CreateAsync();

        await using var writer = new ApprovalDbContext(ApprovalDbContext.Options(gate.Database.Writer));
        var error = await Assert.ThrowsAsync<PostgresException>(() => writer.Database.ExecuteSqlRawAsync(sql));

        Assert.Equal(InsufficientPrivilege, error.SqlState);
    }
}
