using Gate.Approvals;

namespace Gate.Api;

/// <summary>
/// Marks pending approval tasks as expired when their time is up. Safety does not depend on
/// this job: an expired task is refused at approval time even if the job has not run.
/// </summary>
public sealed class ApprovalExpiryWorker(
    IServiceScopeFactory scopes, IConfiguration config, ILogger<ApprovalExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = config.GetValue("Approvals:ExpiryCheckSeconds", 60);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var expired = await scope.ServiceProvider.GetRequiredService<IApprovalService>()
                    .ExpireDueAsync(stoppingToken);
                if (expired > 0)
                {
                    logger.LogInformation("{Count} approval task(s) expired", expired);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // Keep running: a database outage now must not stop expiry later.
                logger.LogError(error, "Expiring approval tasks failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
