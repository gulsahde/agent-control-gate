using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Gate.Evidence;

public sealed class EvidenceDbContext(DbContextOptions<EvidenceDbContext> options) : DbContext(options)
{
    public DbSet<EvidenceEvent> Events => Set<EvidenceEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var events = modelBuilder.Entity<EvidenceEvent>();
        events.ToTable("evidence_events", table =>
        {
            table.HasCheckConstraint("ck_evidence_events_hash_length", "octet_length(hash) = 32");
            table.HasCheckConstraint("ck_evidence_events_prev_hash_length", "octet_length(prev_hash) = 32");
        });
        events.HasKey(e => e.Id);
        events.Property(e => e.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        events.Property(e => e.OccurredAt).HasColumnName("occurred_at");
        events.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(64);
        events.Property(e => e.AgentId).HasColumnName("agent_id").HasMaxLength(128);
        events.Property(e => e.Tool).HasColumnName("tool").HasMaxLength(128);
        events.Property(e => e.PolicyVersion).HasColumnName("policy_version").HasMaxLength(80);
        events.Property(e => e.Payload).HasColumnName("payload");
        events.Property(e => e.PrevHash).HasColumnName("prev_hash");
        events.Property(e => e.Hash).HasColumnName("hash");
        events.HasIndex(e => e.Hash).IsUnique();
    }

    public static DbContextOptions<EvidenceDbContext> Options(string connectionString) =>
        new DbContextOptionsBuilder<EvidenceDbContext>().UseNpgsql(connectionString).Options;
}

/// <summary>Used only by the dotnet-ef tool to create migrations. It does not connect.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<EvidenceDbContext>
{
    public EvidenceDbContext CreateDbContext(string[] args) =>
        new(EvidenceDbContext.Options("Host=localhost;Database=evidence"));
}
