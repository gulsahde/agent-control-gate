using System.Globalization;

namespace Gate.Policies.Tests;

public class ApprovalMatrixTests
{
    private const string Matrix = """
        currency: EUR
        bands:
          - from: 0.01
            outcome: allow
          - from: 5000.00
            outcome: require_approval
            approver: manager
          - from: 50000.01
            outcome: require_approval
            approver: finance_director
        approval:
          expires_after_hours: 48
          roles: [manager, finance_director]
        """;

    private readonly ApprovalMatrix _matrix = ApprovalMatrixLoader.Parse(Matrix);

    // The limits are where mistakes happen, so each side of each limit is pinned.
    [Theory]
    [InlineData("0.01", Outcome.Allow, null)]
    [InlineData("4999.99", Outcome.Allow, null)]
    [InlineData("5000.00", Outcome.RequireApproval, "manager")]
    [InlineData("50000.00", Outcome.RequireApproval, "manager")]
    [InlineData("50000.01", Outcome.RequireApproval, "finance_director")]
    [InlineData("1000000", Outcome.RequireApproval, "finance_director")]
    public void Routes_each_amount_to_its_band(string amount, Outcome outcome, string? approver)
    {
        var decision = _matrix.Evaluate(decimal.Parse(amount, CultureInfo.InvariantCulture), "EUR");

        Assert.Equal(outcome, decision.Outcome);
        Assert.Equal(approver, decision.Approver);
    }

    [Fact]
    public void Explains_the_decision_in_a_sentence()
    {
        var decision = _matrix.Evaluate(7500m, "EUR");

        Assert.Equal("7,500.00 EUR is in the band from 5,000.00 EUR: manager approval required.", decision.Reason);
    }

    [Theory]
    [InlineData("0", "EUR")]
    [InlineData("-10", "EUR")]
    [InlineData("4999.999", "EUR")]
    [InlineData("100", "USD")]
    [InlineData("100", "")]
    public void Denies_what_it_cannot_judge(string amount, string currency)
    {
        var decision = _matrix.Evaluate(decimal.Parse(amount, CultureInfo.InvariantCulture), currency);

        Assert.Equal(Outcome.Deny, decision.Outcome);
        Assert.Null(decision.Approver);
    }

    [Fact]
    public void Accepts_the_currency_code_in_any_case()
    {
        Assert.Equal(Outcome.Allow, _matrix.Evaluate(100m, "eur").Outcome);
    }

    // In Turkish, "5000.00" would read as 500000. The file must mean the same everywhere.
    [Fact]
    public void Reads_amounts_the_same_way_in_any_culture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            var matrix = ApprovalMatrixLoader.Parse(Matrix);

            Assert.Equal([0.01m, 5000m, 50000.01m], matrix.Bands.Select(b => b.From));
            Assert.Equal("7,500.00 EUR is in the band from 5,000.00 EUR: manager approval required.",
                matrix.Evaluate(7500m, "EUR").Reason);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Version_is_the_same_with_Windows_and_Linux_line_endings()
    {
        // The source file itself may have either line ending, so start from LF.
        var lf = Matrix.Replace("\r\n", "\n");
        var windows = ApprovalMatrixLoader.Parse(lf.Replace("\n", "\r\n"));
        var linux = ApprovalMatrixLoader.Parse(lf);

        Assert.Equal(linux.Version, windows.Version);
        Assert.StartsWith("sha256:", linux.Version);
    }

    [Fact]
    public void Version_changes_when_a_limit_changes()
    {
        var changed = ApprovalMatrixLoader.Parse(Matrix.Replace("5000.00", "6000.00"));

        Assert.NotEqual(_matrix.Version, changed.Version);
    }

    [Theory]
    [InlineData("manager", "manager", true)]
    [InlineData("finance_director", "manager", true)]
    [InlineData("manager", "finance_director", false)]
    [InlineData("clerk", "manager", false)]
    [InlineData("finance_director", "unknown", false)]
    public void A_higher_role_may_approve_for_a_lower_one(string role, string required, bool allowed)
    {
        Assert.Equal(allowed, _matrix.Approval.CanApprove(role, required));
    }

    [Fact]
    public void Reads_the_approval_expiry()
    {
        Assert.Equal(TimeSpan.FromHours(48), _matrix.Approval.ExpiresAfter);
    }

    // The file in the repository is the one the gate runs with. It must load.
    [Fact]
    public void The_repository_policy_file_loads_with_the_agreed_limits()
    {
        var matrix = ApprovalMatrixLoader.Load(Path.Combine(AppContext.BaseDirectory, "policies", "approval-matrix.yaml"));

        Assert.Equal(Outcome.Allow, matrix.Evaluate(4999.99m, "EUR").Outcome);
        Assert.Equal("manager", matrix.Evaluate(5000m, "EUR").Approver);
        Assert.Equal("manager", matrix.Evaluate(50000m, "EUR").Approver);
        Assert.Equal("finance_director", matrix.Evaluate(50000.01m, "EUR").Approver);
    }
}
