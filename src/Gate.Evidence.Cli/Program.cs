// Ledger administration, run from the repository root:
//   dotnet run --project src/Gate.Evidence.Cli -- migrate        (as the database owner; ledger and approval tasks)
//   dotnet run --project src/Gate.Evidence.Cli -- verify-ledger  (as ledger_reader, read-only)
// Settings come from environment variables, then from deploy/.env (or --env-file <path>).
// Exit codes: 0 = done / chain intact, 1 = chain broken, 2 = error.
using Gate.Approvals;
using Gate.Evidence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var command = args.FirstOrDefault();
var envFileIndex = Array.IndexOf(args, "--env-file");
var envFile = envFileIndex >= 0 && envFileIndex + 1 < args.Length ? args[envFileIndex + 1] : "deploy/.env";

try
{
    return command switch
    {
        "migrate" => await MigrateAsync(),
        "verify-ledger" => await VerifyAsync(),
        _ => Usage(),
    };
}
catch (Exception error) when (error is NpgsqlException or InvalidOperationException or ArgumentException)
{
    Console.Error.WriteLine($"ERROR: {error.Message}");
    return 2;
}

async Task<int> MigrateAsync()
{
    var owner = ConnectionString(Setting("EVIDENCE_DB_USER"), Setting("EVIDENCE_DB_PASSWORD"));
    await using var db = new EvidenceDbContext(EvidenceDbContext.Options(owner));
    await db.Database.MigrateAsync();
    await using (var approvals = new ApprovalDbContext(ApprovalDbContext.Options(owner)))
    {
        await approvals.Database.MigrateAsync();
    }

    await LedgerRoles.EnableLoginAsync(db, LedgerRoles.Writer, Setting("GATE_WRITER_PASSWORD"), default);
    await LedgerRoles.EnableLoginAsync(db, LedgerRoles.Reader, Setting("LEDGER_READER_PASSWORD"), default);
    Console.WriteLine("Ledger and approval schemas are up to date. Logins enabled for gate_writer and ledger_reader.");
    return 0;
}

// Runs as the read-only role: checking the ledger must not need the right to change it.
async Task<int> VerifyAsync()
{
    await using var db = new EvidenceDbContext(EvidenceDbContext.Options(
        ConnectionString(LedgerRoles.Reader, Setting("LEDGER_READER_PASSWORD"))));
    var check = await LedgerVerifier.VerifyAsync(db, default);
    Console.WriteLine(check.Message);
    return check.IsIntact ? 0 : 1;
}

int Usage()
{
    Console.Error.WriteLine("Usage: Gate.Evidence.Cli migrate | verify-ledger [--env-file <path>]");
    return 2;
}

string ConnectionString(string user, string password) => new NpgsqlConnectionStringBuilder
{
    Host = Optional("EVIDENCE_DB_HOST") ?? "localhost",
    Port = int.Parse(Optional("EVIDENCE_DB_PORT") ?? "5433"),
    Database = Setting("EVIDENCE_DB_NAME"),
    Username = user,
    Password = password,
}.ConnectionString;

string Setting(string name) =>
    Optional(name) ?? throw new InvalidOperationException($"{name} is not set (environment or {envFile}).");

string? Optional(string name)
{
    var value = Environment.GetEnvironmentVariable(name);
    if (string.IsNullOrEmpty(value) && File.Exists(envFile))
    {
        var line = File.ReadLines(envFile).FirstOrDefault(l => l.StartsWith(name + "=", StringComparison.Ordinal));
        value = line?[(name.Length + 1)..].Trim();
    }

    return string.IsNullOrEmpty(value) ? null : value;
}
