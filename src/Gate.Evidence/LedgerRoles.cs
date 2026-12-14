using Microsoft.EntityFrameworkCore;

namespace Gate.Evidence;

/// <summary>
/// The database roles of the ledger. The migration creates them without login and grants
/// their rights; passwords stay out of the repository and are set here at setup time.
/// </summary>
public static class LedgerRoles
{
    /// <summary>The gate: INSERT and SELECT only.</summary>
    public const string Writer = "gate_writer";

    /// <summary>verify-ledger and auditors: SELECT only.</summary>
    public const string Reader = "ledger_reader";

    public static async Task EnableLoginAsync(
        EvidenceDbContext ownerDb, string role, string password, CancellationToken cancellationToken)
    {
        if (role is not (Writer or Reader))
        {
            throw new ArgumentException($"Unknown ledger role '{role}'.", nameof(role));
        }

        if (password.Length < 16)
        {
            throw new ArgumentException("The password must have at least 16 characters.", nameof(password));
        }

        // ALTER ROLE takes no parameters. format('%L') quotes the password safely inside PostgreSQL.
        var statement = await ownerDb.Database
            .SqlQuery<string>($"SELECT format('ALTER ROLE %I LOGIN PASSWORD %L', {role}, {password}) AS \"Value\"")
            .SingleAsync(cancellationToken);
        await ownerDb.Database.ExecuteSqlRawAsync(statement, cancellationToken);
    }
}
