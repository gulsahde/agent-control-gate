using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gate.Evidence.Migrations
{
    /// <inheritdoc />
    public partial class CreateEvidenceEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "evidence_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    event_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    agent_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    tool = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    policy_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    payload = table.Column<string>(type: "text", nullable: false),
                    prev_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    hash = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evidence_events", x => x.id);
                    table.CheckConstraint("ck_evidence_events_hash_length", "octet_length(hash) = 32");
                    table.CheckConstraint("ck_evidence_events_prev_hash_length", "octet_length(prev_hash) = 32");
                });

            migrationBuilder.CreateIndex(
                name: "IX_evidence_events_hash",
                table: "evidence_events",
                column: "hash",
                unique: true);

            // Roles exist once per server, so they may already be there from another database.
            // They get no login here: passwords are set at setup time, outside the repository.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'gate_writer') THEN
                        CREATE ROLE gate_writer NOLOGIN;
                    END IF;
                    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'ledger_reader') THEN
                        CREATE ROLE ledger_reader NOLOGIN;
                    END IF;
                END $$;

                REVOKE ALL ON evidence_events FROM PUBLIC;
                GRANT SELECT, INSERT ON evidence_events TO gate_writer;
                GRANT SELECT ON evidence_events TO ledger_reader;
                """);

            // The roles above keep the gate from changing rows. This also stops the owner,
            // unless the trigger is dropped on purpose, which the hash chain then reveals.
            migrationBuilder.Sql("""
                CREATE FUNCTION evidence_events_append_only() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'evidence_events is append-only: % is not allowed', TG_OP;
                END $$;

                CREATE TRIGGER evidence_events_no_update_or_delete
                    BEFORE UPDATE OR DELETE ON evidence_events
                    FOR EACH ROW EXECUTE FUNCTION evidence_events_append_only();

                CREATE TRIGGER evidence_events_no_truncate
                    BEFORE TRUNCATE ON evidence_events
                    FOR EACH STATEMENT EXECUTE FUNCTION evidence_events_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "evidence_events");

            migrationBuilder.Sql("DROP FUNCTION evidence_events_append_only();");
        }
    }
}
