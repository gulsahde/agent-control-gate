using System.Net.Http.Headers;
using Gate.Api;
using Gate.Api.Tools;
using Gate.Erp;
using Gate.Erp.Odoo;

var builder = WebApplication.CreateBuilder(args);

var odoo = builder.Configuration.GetSection("Odoo");
var apiKey = builder.Configuration["ODOO_API_KEY"];
if (string.IsNullOrEmpty(apiKey) && odoo["EnvFile"] is { } envFile)
{
    apiKey = DotEnv.Read(Path.Combine(builder.Environment.ContentRootPath, envFile), "ODOO_API_KEY");
}

// Fail closed: a gate that cannot reach the ERP with its own identity must not start.
if (string.IsNullOrEmpty(apiKey))
{
    throw new InvalidOperationException("ODOO_API_KEY is not set. See deploy/README.md.");
}

builder.Services.AddHttpClient<IErpReader, OdooErpReader>(client =>
{
    client.BaseAddress = new Uri(new Uri(odoo["BaseUrl"]!), "json/2/");
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("bearer", apiKey);
    client.DefaultRequestHeaders.Add("X-Odoo-Database", odoo["Database"]);
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton(TimeProvider.System);

builder.Services
    .AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<ErpReadTools>();

var app = builder.Build();

app.MapMcp("/mcp");

app.Run();

public partial class Program;
