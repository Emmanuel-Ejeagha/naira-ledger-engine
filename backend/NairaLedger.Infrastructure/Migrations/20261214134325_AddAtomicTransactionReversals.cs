using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NairaLedger.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAtomicTransactionReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OriginalTransactionId",
                table: "Transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_Transactions_OriginalTransactionId",
                table: "Transactions",
                column: "OriginalTransactionId",
                unique: true,
                filter: "\"OriginalTransactionId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Transactions_OriginalTransactionId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "OriginalTransactionId",
                table: "Transactions");
        }
    }
}
