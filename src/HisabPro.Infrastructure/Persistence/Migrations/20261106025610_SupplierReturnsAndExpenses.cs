using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HisabPro.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SupplierReturnsAndExpenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BusinessExpenses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OperationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExpenseNumber = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    PaidAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Payee = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    PaymentMode = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    PaymentReference = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    IsVoided = table.Column<bool>(type: "INTEGER", nullable: false),
                    VoidReason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    VoidedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BusinessExpenses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupplierNotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OperationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    NoteNumber = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    PurchaseInvoiceId = table.Column<int>(type: "INTEGER", nullable: false),
                    RelatedReturnNoteId = table.Column<int>(type: "INTEGER", nullable: true),
                    SupplierDocumentNumber = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    DocumentDateUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    TaxableAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    CgstAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    SgstAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    IgstAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierNotes_PurchaseInvoices_PurchaseInvoiceId",
                        column: x => x.PurchaseInvoiceId,
                        principalTable: "PurchaseInvoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierNotes_SupplierNotes_RelatedReturnNoteId",
                        column: x => x.RelatedReturnNoteId,
                        principalTable: "SupplierNotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupplierNoteLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SupplierNoteId = table.Column<int>(type: "INTEGER", nullable: false),
                    PurchaseInvoiceLineId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProductId = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    UnitCode = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    HsnSac = table.Column<string>(type: "TEXT", maxLength: 12, nullable: true),
                    Quantity = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    TaxableAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    CgstAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    SgstAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    IgstAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierNoteLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierNoteLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierNoteLines_PurchaseInvoiceLines_PurchaseInvoiceLineId",
                        column: x => x.PurchaseInvoiceLineId,
                        principalTable: "PurchaseInvoiceLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierNoteLines_SupplierNotes_SupplierNoteId",
                        column: x => x.SupplierNoteId,
                        principalTable: "SupplierNotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessExpenses_ExpenseNumber",
                table: "BusinessExpenses",
                column: "ExpenseNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BusinessExpenses_OperationId",
                table: "BusinessExpenses",
                column: "OperationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BusinessExpenses_PaidAtUtc_Category",
                table: "BusinessExpenses",
                columns: new[] { "PaidAtUtc", "Category" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierNoteLines_ProductId",
                table: "SupplierNoteLines",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierNoteLines_PurchaseInvoiceLineId",
                table: "SupplierNoteLines",
                column: "PurchaseInvoiceLineId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierNoteLines_SupplierNoteId",
                table: "SupplierNoteLines",
                column: "SupplierNoteId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierNotes_NoteNumber",
                table: "SupplierNotes",
                column: "NoteNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierNotes_OperationId",
                table: "SupplierNotes",
                column: "OperationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierNotes_PurchaseInvoiceId_DocumentDateUtc",
                table: "SupplierNotes",
                columns: new[] { "PurchaseInvoiceId", "DocumentDateUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierNotes_RelatedReturnNoteId",
                table: "SupplierNotes",
                column: "RelatedReturnNoteId",
                unique: true,
                filter: "\"RelatedReturnNoteId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BusinessExpenses");

            migrationBuilder.DropTable(
                name: "SupplierNoteLines");

            migrationBuilder.DropTable(
                name: "SupplierNotes");
        }
    }
}
