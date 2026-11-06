using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HisabPro.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InlineSalesCustomers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CustomerId",
                table: "SalesInvoices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CustomerPhoneNumber",
                table: "SalesInvoices",
                type: "TEXT",
                maxLength: 30,
                nullable: true);

            // Credit records have a reliable historical link; names alone do not identify a customer.
            migrationBuilder.Sql("""
                UPDATE SalesInvoices
                SET CustomerId = (SELECT CustomerId FROM CustomerCreditNotes WHERE SalesInvoiceId = SalesInvoices.Id),
                    CustomerPhoneNumber = (SELECT PhoneNumber FROM CustomerCreditNotes WHERE SalesInvoiceId = SalesInvoices.Id)
                WHERE EXISTS (SELECT 1 FROM CustomerCreditNotes WHERE SalesInvoiceId = SalesInvoices.Id);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_SalesInvoices_CustomerId",
                table: "SalesInvoices",
                column: "CustomerId");

            migrationBuilder.AddForeignKey(
                name: "FK_SalesInvoices_Customers_CustomerId",
                table: "SalesInvoices",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SalesInvoices_Customers_CustomerId",
                table: "SalesInvoices");

            migrationBuilder.DropIndex(
                name: "IX_SalesInvoices_CustomerId",
                table: "SalesInvoices");

            migrationBuilder.DropColumn(
                name: "CustomerId",
                table: "SalesInvoices");

            migrationBuilder.DropColumn(
                name: "CustomerPhoneNumber",
                table: "SalesInvoices");
        }
    }
}
