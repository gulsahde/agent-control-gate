using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gate.Approvals.Migrations
{
    /// <inheritdoc />
    public partial class CreateApprovalTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "approval_tasks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    tool = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    agent_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    request_json = table.Column<string>(type: "text", nullable: false),
                    request_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    gross_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    required_role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    policy_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    decision_event_id = table.Column<long>(type: "bigint", nullable: false),
                    decided_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    decided_role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_comment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    erp_id = table.Column<int>(type: "integer", nullable: true),
                    failure = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_approval_tasks", x => x.id);
                    table.CheckConstraint("ck_approval_tasks_request_hash_length", "octet_length(request_hash) = 32");
                });

            migrationBuilder.CreateIndex(
                name: "IX_approval_tasks_status_expires_at",
                table: "approval_tasks",
                columns: new[] { "status", "expires_at" });

            // The ledger migration normally creates these roles. Create them here too, so the
            // order of the two migrations does not matter.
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

                REVOKE ALL ON approval_tasks FROM PUBLIC;
                GRANT SELECT, INSERT ON approval_tasks TO gate_writer;
                GRANT SELECT ON approval_tasks TO ledger_reader;
                """);

            // The gate may record a decision and a result, but never change what was asked
            // for, by whom, or when it expires. No DELETE either.
            migrationBuilder.Sql("""
                GRANT UPDATE (status, decided_by, decided_role, decided_at, decision_comment,
                              erp_id, failure, completed_at)
                    ON approval_tasks TO gate_writer;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "approval_tasks");
        }
    }
}
