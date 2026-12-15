using System.Net.Http.Headers;
using Gate.Api;
using Gate.Api.Bills;
using Gate.Api.Tools;
using Gate.Approvals;
using Gate.Erp;
using Gate.Erp.Odoo;
using Gate.Evidence;
using Gate.Policies;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var odoo = config.GetSection("Odoo");

// Fail closed: a gate without its own credentials, its ledger or its rules must not start.
string Secret(string name)
{
    var value = config[name];
    if (string.IsNullOrEmpty(value) && odoo["EnvFile"] is { } envFile)
    {
        value = DotEnv.Read(Path.Combine(builder.Environment.ContentRootPath, envFile), name);
    }

    return string.IsNullOrEmpty(value)
        ? throw new InvalidOperationException($"{name} is not set. See deploy/README.md.")
        : value;
}

var readKey = Secret("ODOO_API_KEY");
var writeKey = Secret("ODOO_WRITE_API_KEY");
var ledgerPassword = Secret("GATE_WRITER_PASSWORD");

// Read and write use different Odoo accounts: a bug in a read tool cannot write.
void ConfigureOdoo(HttpClient client, string apiKey)
{
    client.BaseAddress = new Uri(new Uri(odoo["BaseUrl"]!), "json/2/");
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("bearer", apiKey);
    client.DefaultRequestHeaders.Add("X-Odoo-Database", odoo["Database"]);
    client.Timeout = TimeSpan.FromSeconds(10);
}

builder.Services.AddHttpClient<IErpReader, OdooErpReader>(client => ConfigureOdoo(client, readKey));
builder.Services.AddHttpClient<IErpWriter, OdooErpWriter>(client => ConfigureOdoo(client, writeKey));
builder.Services.AddSingleton(new OdooWriterOptions(
    odoo.GetSection("PurchaseTaxes").GetChildren().ToDictionary(tax => int.Parse(tax.Key), tax => tax.Value!)));

var policyPath = Path.Combine(builder.Environment.ContentRootPath, config["Policies:ApprovalMatrix"]!);
builder.Services.AddSingleton(ApprovalMatrixLoader.Load(policyPath));

var evidence = config.GetSection("Evidence");
var ledgerConnection = new NpgsqlConnectionStringBuilder
{
    Host = evidence["Host"],
    Port = evidence.GetValue<int>("Port"),
    Database = evidence["Database"],
    Username = LedgerRoles.Writer,
    Password = ledgerPassword,
    // A slow ledger must fail fast, and a failed write means no action.
    Timeout = 5,
    CommandTimeout = 5,
}.ConnectionString;
builder.Services.AddDbContext<EvidenceDbContext>(options => options.UseNpgsql(ledgerConnection));
builder.Services.AddScoped<IEvidenceLedger, EvidenceLedger>();
builder.Services.AddDbContext<ApprovalDbContext>(
    options => options.UseNpgsql(ledgerConnection, ApprovalDbContext.ConfigureNpgsql));
builder.Services.AddScoped<IApprovalService, ApprovalService>();
builder.Services.AddScoped<IApprovedActionExecutor, VendorBillExecutor>();
builder.Services.AddScoped<DraftBillCreator>();
builder.Services.AddHostedService<ApprovalExpiryWorker>();

builder.Services.AddSingleton(new AgentIdentity(config["Gate:AgentId"]!));
builder.Services.AddSingleton(TimeProvider.System);

builder.Services
    .AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<ErpReadTools>()
    .WithTools<ErpWriteTools>()
    .WithTools<ApprovalTools>();

var app = builder.Build();

app.MapMcp("/mcp");

app.Run();

public partial class Program;
