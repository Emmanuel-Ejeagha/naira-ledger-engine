using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NairaLedger.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PhaseThreeConcurrencyIdempotencyAndOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                table: "OutboxMessages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Error",
                table: "OutboxMessages",
                type: "text",
                nullable: true);

            // Idempotency responses are now stored as typed JSON rather than the
            // legacy {"Result": ...} envelope. Old rows cannot be replayed safely,
            // so clear them. They contain no financial data.
            migrationBuilder.Sql("DELETE FROM \"IdempotencyRecords\";");

            // Repair wallets created before the concurrency token was initialized;
            // an all-zero token makes optimistic concurrency ineffective.
            migrationBuilder.Sql(
                "UPDATE \"Wallets\" SET \"Version\" = gen_random_uuid() " +
                "WHERE \"Version\" = '00000000-0000-0000-0000-000000000000';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Attempts",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "Error",
                table: "OutboxMessages");
        }
    }
}
