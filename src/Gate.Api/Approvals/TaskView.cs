using System.Globalization;
using System.Text.Json;
using Gate.Api.Bills;
using Gate.Approvals;

namespace Gate.Api.Approvals;

/// <summary>Formatting for the approval screen. Times are shown in UTC, amounts with two decimals.</summary>
public static class TaskView
{
    /// <summary>The stored bill, or null if the stored request cannot be read.</summary>
    public static BillRequest? Bill(ApprovalTask task)
    {
        try
        {
            return JsonSerializer.Deserialize<BillRequest>(task.RequestJson, VendorBillExecutor.Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Status(ApprovalStatus status) => status switch
    {
        ApprovalStatus.ExecutionFailed => "execution_failed",
        _ => status.ToString().ToLowerInvariant(),
    };

    public static string Money(decimal amount, string currency) =>
        amount.ToString("N2", CultureInfo.InvariantCulture) + " " + currency;

    public static string Time(DateTimeOffset? time) =>
        time?.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) ?? "—";
}
