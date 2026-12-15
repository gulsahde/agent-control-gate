using System.Net;
using System.Text.RegularExpressions;
using Gate.Api.Approvals;
using Gate.Api.Components.Pages;
using Gate.Approvals;
using Gate.Erp;
using Gate.Policies;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Gate.Api.Tests;

// The approval screen through real HTTP: sign-in cookie, antiforgery token and form posts.
public sealed partial class ApprovalScreenTests : IDisposable
{
    private readonly TestGate _gate = new(new NoReads());

    [Fact]
    public async Task Sends_a_visitor_without_a_cookie_to_the_sign_in_page()
    {
        var response = await NewClient().GetAsync("/approvals");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("http://localhost/approvals/login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Refuses_a_wrong_password()
    {
        var client = NewClient();

        var response = await SignInAsync(client, "anna.manager", "wrong-password-123");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Wrong user name or password.", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/approvals")).StatusCode);
    }

    [Fact]
    public async Task Lists_tasks_after_sign_in()
    {
        var task = TestTasks.New();
        _gate.Approvals.Add(task);
        var client = NewClient();

        var signIn = await SignInAsync(client, "anna.manager", TestGate.AnnaPassword);
        var page = await client.GetStringAsync("/approvals");

        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
        Assert.Contains("NB-2026-118", page);
        Assert.Contains("5,000.00 EUR", page);
        Assert.Contains("Anna Berger (manager)", page);
    }

    // The role comes from the settings, not from the form or the cookie.
    [Fact]
    public async Task Approves_with_the_role_of_the_signed_in_person()
    {
        var task = TestTasks.New();
        _gate.Approvals.Add(task);
        var client = await SignedInAsync("felix.director", TestGate.FelixPassword);

        var page = await PostFormAsync(client, $"/approvals/{task.Id}", "approve",
            new() { ["ApproveInput.Comment"] = "Checked against the order." });

        var decision = Assert.Single(_gate.Approvals.Decisions);
        Assert.Equal(("approve", task.Id), (decision.Action, decision.Id));
        Assert.Equal(new Approver("felix.director", "finance_director"), decision.Approver);
        Assert.Equal("Checked against the order.", decision.Comment);
        Assert.Contains("Draft bill 42 was created.", page);
    }

    [Fact]
    public async Task Rejects_with_the_reason()
    {
        var task = TestTasks.New();
        _gate.Approvals.Add(task);
        var client = await SignedInAsync("anna.manager", TestGate.AnnaPassword);

        await PostFormAsync(client, $"/approvals/{task.Id}", "reject", new() { ["RejectInput.Comment"] = "  Wrong vendor.  " });

        var decision = Assert.Single(_gate.Approvals.Decisions);
        Assert.Equal("reject", decision.Action);
        Assert.Equal("Wrong vendor.", decision.Comment);
    }

    // A manager may not decide a finance director task, so the screen does not offer it.
    [Fact]
    public async Task Shows_no_forms_to_a_role_that_is_too_low()
    {
        var task = TestTasks.New(gross: 50000m, requiredRole: "finance_director");
        _gate.Approvals.Add(task);
        var client = await SignedInAsync("anna.manager", TestGate.AnnaPassword);

        var page = await client.GetStringAsync($"/approvals/{task.Id}");

        Assert.Contains("cannot decide this task", page);
        Assert.DoesNotContain("Approve and create the draft", page);
    }

    // Without the token, another site could make the browser of a signed-in approver post a form.
    [Fact]
    public async Task Refuses_a_form_post_without_the_antiforgery_token()
    {
        var task = TestTasks.New();
        _gate.Approvals.Add(task);
        var client = await SignedInAsync("anna.manager", TestGate.AnnaPassword);

        var response = await client.PostAsync($"/approvals/{task.Id}", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["_handler"] = "approve", ["ApproveInput.Comment"] = "ok" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_gate.Approvals.Decisions);
    }

    [Fact]
    public async Task Signs_out()
    {
        var client = await SignedInAsync("anna.manager", TestGate.AnnaPassword);
        var page = await client.GetStringAsync("/approvals");

        var response = await client.PostAsync("/approvals/logout", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(page) }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/approvals")).StatusCode);
    }

    // The agent's endpoint and the people's screen are separate doors.
    [Fact]
    public async Task Gives_the_agent_no_approval_tool()
    {
        await using var client = await _gate.ConnectAsync();

        var tools = await client.ListToolsAsync();

        Assert.DoesNotContain(tools, t => t.Name.Contains("approve") || t.Name.Contains("reject"));
    }

    [Theory]
    [InlineData(null, "/approvals")]
    [InlineData("/approvals/2b1f", "/approvals/2b1f")]
    [InlineData("https://evil.example/approvals", "/approvals")]
    [InlineData("//evil.example/approvals", "/approvals")]
    [InlineData("/approvals//evil.example", "/approvals")]
    [InlineData("/approvals/\\evil.example", "/approvals")]
    public void Returns_only_to_a_page_of_the_screen_after_sign_in(string? url, string expected) =>
        Assert.Equal(expected, Login.SafeReturnUrl(url));

    [Fact]
    public void Accepts_only_the_right_password()
    {
        var directory = Directory();

        Assert.Equal(new Approver("anna.manager", "manager"), directory.Verify("anna.manager", "a-long-password-1"));
        Assert.Null(directory.Verify("anna.manager", "a-long-password-2"));
        Assert.Null(directory.Verify("nobody", "a-long-password-1"));
        Assert.Null(directory.Verify("Anna.Manager", "a-long-password-1"));
    }

    [Theory]
    [InlineData("anna.manager", "auditor", "a-long-password-1", "does not know")]
    [InlineData("anna.manager", "manager", "short", "at least 12")]
    public void Refuses_a_bad_approver_list(string user, string role, string password, string error)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => new ApproverDirectory(
            [new ApproverAccount(user, "Anna", role, password)], Settings()));

        Assert.Contains(error, failure.Message);
    }

    public void Dispose() => _gate.Dispose();

    private static ApproverDirectory Directory() =>
        new([new ApproverAccount("anna.manager", "Anna", "manager", "a-long-password-1")], Settings());

    private static ApprovalSettings Settings() => new(TimeSpan.FromHours(48), ["manager", "finance_director"]);

    private HttpClient NewClient() =>
        _gate.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private async Task<HttpClient> SignedInAsync(string user, string password)
    {
        var client = NewClient();
        var response = await SignInAsync(client, user, password);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }

    private static async Task<HttpResponseMessage> SignInAsync(HttpClient client, string user, string password)
    {
        var page = await client.GetStringAsync("/approvals/login");
        return await client.PostAsync("/approvals/login", Form(page, "login",
            new() { ["Input.UserName"] = user, ["Input.Password"] = password }));
    }

    private static async Task<string> PostFormAsync(
        HttpClient client, string path, string formName, Dictionary<string, string> fields)
    {
        var page = await client.GetStringAsync(path);
        var response = await client.PostAsync(path, Form(page, formName, fields));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static FormUrlEncodedContent Form(string page, string formName, Dictionary<string, string> fields)
    {
        fields["_handler"] = formName;
        fields["__RequestVerificationToken"] = Token(page);
        return new FormUrlEncodedContent(fields);
    }

    private static string Token(string page) =>
        TokenPattern().Match(page) is { Success: true } match
            ? WebUtility.HtmlDecode(match.Groups[1].Value)
            : throw new InvalidOperationException("The page has no antiforgery token.");

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();

    private sealed class NoReads : IErpReader
    {
        public Task<Vendor?> FindVendorAsync(string reference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Page<VendorBill>> ListOpenBillsAsync(DateOnly? dueOnOrBefore, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Page<PurchaseOrder>> ListPurchaseOrdersAsync(string? vendorReference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
