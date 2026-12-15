namespace Gate.Policies.Tests;

// Every broken file must stop the gate. None may load with a guessed default.
public class ApprovalMatrixLoaderTests
{
    [Theory]
    [InlineData("missing currency", """
        bands:
          - from: 0.01
            outcome: allow
        """)]
    [InlineData("currency not a code", """
        currency: euro
        bands:
          - from: 0.01
            outcome: allow
        """)]
    [InlineData("no bands", """
        currency: EUR
        bands: []
        """)]
    [InlineData("gap below the first band", """
        currency: EUR
        bands:
          - from: 100.00
            outcome: allow
        """)]
    [InlineData("bands out of order", """
        currency: EUR
        bands:
          - from: 0.01
            outcome: allow
          - from: 50000.01
            outcome: require_approval
            approver: finance_director
          - from: 5000.00
            outcome: require_approval
            approver: manager
        """)]
    [InlineData("approval without approver", """
        currency: EUR
        bands:
          - from: 0.01
            outcome: require_approval
        """)]
    [InlineData("allow with approver", """
        currency: EUR
        bands:
          - from: 0.01
            outcome: allow
            approver: manager
        """)]
    [InlineData("unknown outcome", """
        currency: EUR
        bands:
          - from: 0.01
            outcome: approve
        """)]
    [InlineData("misspelled key", """
        currency: EUR
        bands:
          - form: 0.01
            outcome: allow
        """)]
    [InlineData("duplicate key", """
        currency: EUR
        currency: USD
        bands:
          - from: 0.01
            outcome: allow
        """)]
    [InlineData("three decimals", """
        currency: EUR
        bands:
          - from: 0.001
            outcome: allow
        """)]
    [InlineData("no approval section", """
        currency: EUR
        bands:
          - from: 0.01
            outcome: allow
        """)]
    [InlineData("expiry of zero hours", """
        currency: EUR
        bands:
          - from: 0.01
            outcome: allow
        approval:
          expires_after_hours: 0
          roles: [manager]
        """)]
    [InlineData("approver missing from roles", """
        currency: EUR
        bands:
          - from: 0.01
            outcome: require_approval
            approver: manager
        approval:
          expires_after_hours: 48
          roles: [finance_director]
        """)]
    [InlineData("role listed twice", """
        currency: EUR
        bands:
          - from: 0.01
            outcome: allow
        approval:
          expires_after_hours: 48
          roles: [manager, manager]
        """)]
    [InlineData("not YAML", "currency: [EUR")]
    [InlineData("empty file", "")]
    public void Rejects_a_broken_file(string problem, string yaml)
    {
        Assert.NotNull(problem);
        Assert.Throws<PolicyException>(() => ApprovalMatrixLoader.Parse(yaml));
    }

    [Fact]
    public void Rejects_a_missing_file()
    {
        Assert.Throws<PolicyException>(() => ApprovalMatrixLoader.Load("does-not-exist.yaml"));
    }
}
