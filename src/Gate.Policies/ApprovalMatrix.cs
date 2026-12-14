using System.Globalization;

namespace Gate.Policies;

/// <param name="From">The lowest amount in this band, inclusive.</param>
public sealed record ApprovalBand(decimal From, Outcome Outcome, string? Approver);

/// <summary>
/// Decides who must approve a vendor bill, based on its gross amount.
/// Build it with <see cref="ApprovalMatrixLoader"/>, which checks the bands.
/// </summary>
/// <param name="Version">A hash of the policy file, recorded with every decision.</param>
public sealed record ApprovalMatrix(string Currency, IReadOnlyList<ApprovalBand> Bands, string Version)
{
    public Decision Evaluate(decimal grossAmount, string currency)
    {
        if (!string.Equals(currency, Currency, StringComparison.OrdinalIgnoreCase))
        {
            return Deny($"Only {Currency} bills are accepted, not '{currency}'.");
        }

        if (grossAmount <= 0)
        {
            return Deny($"The amount must be greater than zero, not {Format(grossAmount)}.");
        }

        // A third decimal would let an amount sit between two band limits.
        if (decimal.Round(grossAmount, 2) != grossAmount)
        {
            return Deny($"The amount {grossAmount.ToString(CultureInfo.InvariantCulture)} has more than two decimals.");
        }

        // The loader guarantees the first band starts at 0.01, so one band always matches.
        var band = Bands.Last(b => grossAmount >= b.From);
        return band.Outcome == Outcome.Allow
            ? new Decision(Outcome.Allow, null,
                $"{Format(grossAmount)} is in the band from {Format(band.From)}: no approval needed.")
            : new Decision(Outcome.RequireApproval, band.Approver,
                $"{Format(grossAmount)} is in the band from {Format(band.From)}: {band.Approver} approval required.");
    }

    private string Format(decimal amount) =>
        amount.ToString("#,0.00", CultureInfo.InvariantCulture) + " " + Currency;

    private static Decision Deny(string reason) => new(Outcome.Deny, null, reason);
}
