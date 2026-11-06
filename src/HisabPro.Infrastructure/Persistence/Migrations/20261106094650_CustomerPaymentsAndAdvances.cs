using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HisabPro.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerPaymentsAndAdvances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SettledAtUtc",
                table: "SalesInvoices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalAmountDue",
                table: "CustomerCreditNotes",
                type: "TEXT",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "SettledAtUtc",
                table: "CustomerCreditNotes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE SalesInvoices SET SettledAtUtc = IssuedAtUtc WHERE CAST(AmountPaid AS NUMERIC) >= CAST(GrandTotal AS NUMERIC);
                UPDATE CustomerCreditNotes SET OriginalAmountDue = AmountDue;
                UPDATE CustomerCreditNotes
                SET AmountDue = (SELECT MAX(0, CAST(GrandTotal AS NUMERIC) - CAST(AmountPaid AS NUMERIC)) FROM SalesInvoices WHERE Id = SalesInvoiceId),
                    SettledAtUtc = (SELECT SettledAtUtc FROM SalesInvoices WHERE Id = SalesInvoiceId);
                """);

            migrationBuilder.CreateTable(
                name: "CustomerPayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OperationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PaymentNumber = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    CustomerId = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomerName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    PhoneNumber = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    ReceivedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    AmountReceived = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    ChangeGiven = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    PaymentMode = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    SourceSalesInvoiceId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerPayments_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerPayments_SalesInvoices_SourceSalesInvoiceId",
                        column: x => x.SourceSalesInvoiceId,
                        principalTable: "SalesInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerPaymentAllocations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FundingPaymentId = table.Column<int>(type: "INTEGER", nullable: false),
                    SettlementPaymentId = table.Column<int>(type: "INTEGER", nullable: false),
                    SalesInvoiceId = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    AppliedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerPaymentAllocations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerPaymentAllocations_CustomerPayments_FundingPaymentId",
                        column: x => x.FundingPaymentId,
                        principalTable: "CustomerPayments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerPaymentAllocations_CustomerPayments_SettlementPaymentId",
                        column: x => x.SettlementPaymentId,
                        principalTable: "CustomerPayments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomerPaymentAllocations_SalesInvoices_SalesInvoiceId",
                        column: x => x.SalesInvoiceId,
                        principalTable: "SalesInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPaymentAllocations_FundingPaymentId",
                table: "CustomerPaymentAllocations",
                column: "FundingPaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPaymentAllocations_SalesInvoiceId",
                table: "CustomerPaymentAllocations",
                column: "SalesInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPaymentAllocations_SettlementPaymentId_SalesInvoiceId_FundingPaymentId",
                table: "CustomerPaymentAllocations",
                columns: new[] { "SettlementPaymentId", "SalesInvoiceId", "FundingPaymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayments_CustomerId_ReceivedAtUtc",
                table: "CustomerPayments",
                columns: new[] { "CustomerId", "ReceivedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayments_OperationId",
                table: "CustomerPayments",
                column: "OperationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayments_PaymentNumber",
                table: "CustomerPayments",
                column: "PaymentNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerPayments_SourceSalesInvoiceId",
                table: "CustomerPayments",
                column: "SourceSalesInvoiceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerPaymentAllocations");

            migrationBuilder.DropTable(
                name: "CustomerPayments");

            migrationBuilder.DropColumn(
                name: "SettledAtUtc",
                table: "SalesInvoices");

            migrationBuilder.DropColumn(
                name: "OriginalAmountDue",
                table: "CustomerCreditNotes");

            migrationBuilder.DropColumn(
                name: "SettledAtUtc",
                table: "CustomerCreditNotes");
        }
    }
}
