using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Gate.Approvals;

/// <summary>Approval tasks live in the ledger's database, in their own table and with their own migrations.</summary>
public sealed class ApprovalDbContext(DbContextOptions<ApprovalDbContext> options) : DbContext(options)
{
    public DbSet<ApprovalTask> Tasks => Set<ApprovalTask>();

    /// <summary>Keeps this context's migration history apart from the ledger's.</summary>
    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable("__approvals_migrations_history");

    public static DbContextOptions<ApprovalDbContext> Options(string connectionString) =>
        new DbContextOptionsBuilder<ApprovalDbContext>().UseNpgsql(connectionString, ConfigureNpgsql).Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var tasks = modelBuilder.Entity<ApprovalTask>();
        tasks.ToTable("approval_tasks", table =>
            table.HasCheckConstraint("ck_approval_tasks_request_hash_length", "octet_length(request_hash) = 32"));
        tasks.HasKey(t => t.Id);
        tasks.Property(t => t.Id).HasColumnName("id");
        tasks.Property(t => t.CreatedAt).HasColumnName("created_at");
        tasks.Property(t => t.ExpiresAt).HasColumnName("expires_at");
        tasks.Property(t => t.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32);
        tasks.Property(t => t.Tool).HasColumnName("tool").HasMaxLength(128);
        tasks.Property(t => t.AgentId).HasColumnName("agent_id").HasMaxLength(128);
        tasks.Property(t => t.RequestJson).HasColumnName("request_json");
        tasks.Property(t => t.RequestHash).HasColumnName("request_hash");
        tasks.Property(t => t.GrossAmount).HasColumnName("gross_amount").HasPrecision(18, 2);
        tasks.Property(t => t.Currency).HasColumnName("currency").HasMaxLength(3);
        tasks.Property(t => t.RequiredRole).HasColumnName("required_role").HasMaxLength(64);
        tasks.Property(t => t.Reason).HasColumnName("reason");
        tasks.Property(t => t.PolicyVersion).HasColumnName("policy_version").HasMaxLength(80);
        tasks.Property(t => t.DecisionEventId).HasColumnName("decision_event_id");
        tasks.Property(t => t.DecidedBy).HasColumnName("decided_by").HasMaxLength(128);
        tasks.Property(t => t.DecidedRole).HasColumnName("decided_role").HasMaxLength(64);
        tasks.Property(t => t.DecidedAt).HasColumnName("decided_at");
        tasks.Property(t => t.DecisionComment).HasColumnName("decision_comment").HasMaxLength(500);
        tasks.Property(t => t.ErpId).HasColumnName("erp_id");
        tasks.Property(t => t.Failure).HasColumnName("failure").HasMaxLength(500);
        tasks.Property(t => t.CompletedAt).HasColumnName("completed_at");
        tasks.HasIndex(t => new { t.Status, t.ExpiresAt });
    }
}

/// <summary>Used only by the dotnet-ef tool to create migrations. It does not connect.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ApprovalDbContext>
{
    public ApprovalDbContext CreateDbContext(string[] args) =>
        new(ApprovalDbContext.Options("Host=localhost;Database=evidence"));
}
