using HisabPro.Core.Inventory;
using HisabPro.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace HisabPro.Infrastructure.Persistence.Migrations;

[DbContext(typeof(HisabProDbContext))]
[Migration("202611020001_InitialInventory")]
public sealed class InitialInventory : Migration
{
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.0");

        modelBuilder.Entity<ProductCategory>(entity =>
        {
            entity.Property(category => category.Id).ValueGeneratedOnAdd();
            entity.Property(category => category.Name).HasMaxLength(120).IsRequired();
            entity.Property(category => category.AttributeDefinitionsJson).IsRequired();
            entity.HasKey(category => category.Id);
            entity.ToTable("ProductCategories");
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.Property(product => product.Id).ValueGeneratedOnAdd();
            entity.Property(product => product.Name).HasMaxLength(200).IsRequired();
            entity.Property(product => product.Sku).HasMaxLength(80).IsRequired();
            entity.Property(product => product.BaseUnitCode).HasMaxLength(24).IsRequired();
            entity.Property(product => product.AttributesJson).IsRequired();
            entity.Property(product => product.GstRatePercent).HasPrecision(6, 3);
            entity.Property(product => product.PurchasePrice).HasPrecision(18, 4);
            entity.Property(product => product.SellingPrice).HasPrecision(18, 4);
            entity.Property(product => product.ReorderLevel).HasPrecision(18, 4);
            entity.HasKey(product => product.Id);
            entity.HasIndex(product => product.Barcode).IsUnique();
            entity.HasIndex(product => product.CategoryId);
            entity.HasIndex(product => product.Sku).IsUnique();
            entity.HasOne(product => product.Category)
                .WithMany(category => category.Products)
                .HasForeignKey(product => product.CategoryId)
                .OnDelete(DeleteBehavior.Restrict)
                .IsRequired();
            entity.ToTable("Products");
        });

        modelBuilder.Entity<StockMovement>(entity =>
        {
            entity.Property(movement => movement.Id).ValueGeneratedOnAdd();
            entity.Property(movement => movement.QuantityInBaseUnit).HasPrecision(18, 4);
            entity.Property(movement => movement.BaseUnitCode).HasMaxLength(24).IsRequired();
            entity.Property(movement => movement.Reference).HasMaxLength(120).IsRequired();
            entity.HasKey(movement => movement.Id);
            entity.HasIndex(movement => new { movement.ProductId, movement.OccurredAtUtc });
            entity.HasOne(movement => movement.Product)
                .WithMany(product => product.StockMovements)
                .HasForeignKey(movement => movement.ProductId)
                .OnDelete(DeleteBehavior.Restrict)
                .IsRequired();
            entity.ToTable("StockMovements");
        });
    }

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProductCategories",
            columns: table => new
            {
                Id = table.Column<int>(nullable: false).Annotation("Sqlite:Autoincrement", true),
                Name = table.Column<string>(maxLength: 120, nullable: false),
                Description = table.Column<string>(nullable: true),
                AttributeDefinitionsJson = table.Column<string>(nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_ProductCategories", x => x.Id));

        migrationBuilder.CreateTable(
            name: "Products",
            columns: table => new
            {
                Id = table.Column<int>(nullable: false).Annotation("Sqlite:Autoincrement", true),
                CategoryId = table.Column<int>(nullable: false),
                Name = table.Column<string>(maxLength: 200, nullable: false),
                Sku = table.Column<string>(maxLength: 80, nullable: false),
                Barcode = table.Column<string>(nullable: true),
                Description = table.Column<string>(nullable: true),
                BaseUnitCode = table.Column<string>(maxLength: 24, nullable: false),
                AttributesJson = table.Column<string>(nullable: false),
                HsnSac = table.Column<string>(nullable: true),
                GstRatePercent = table.Column<decimal>(type: "TEXT", nullable: false),
                PurchasePrice = table.Column<decimal>(type: "TEXT", nullable: false),
                SellingPrice = table.Column<decimal>(type: "TEXT", nullable: false),
                ReorderLevel = table.Column<decimal>(type: "TEXT", nullable: false),
                IsActive = table.Column<bool>(nullable: false),
                CreatedAtUtc = table.Column<DateTime>(nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Products", x => x.Id);
                table.ForeignKey(
                    name: "FK_Products_ProductCategories_CategoryId",
                    column: x => x.CategoryId,
                    principalTable: "ProductCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StockMovements",
            columns: table => new
            {
                Id = table.Column<int>(nullable: false).Annotation("Sqlite:Autoincrement", true),
                ProductId = table.Column<int>(nullable: false),
                Type = table.Column<int>(nullable: false),
                QuantityInBaseUnit = table.Column<decimal>(type: "TEXT", nullable: false),
                BaseUnitCode = table.Column<string>(maxLength: 24, nullable: false),
                Reference = table.Column<string>(maxLength: 120, nullable: false),
                Notes = table.Column<string>(nullable: true),
                OccurredAtUtc = table.Column<DateTime>(nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockMovements", x => x.Id);
                table.ForeignKey(
                    name: "FK_StockMovements_Products_ProductId",
                    column: x => x.ProductId,
                    principalTable: "Products",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(name: "IX_Products_CategoryId", table: "Products", column: "CategoryId");
        migrationBuilder.CreateIndex(name: "IX_Products_Sku", table: "Products", column: "Sku", unique: true);
        migrationBuilder.CreateIndex(name: "IX_Products_Barcode", table: "Products", column: "Barcode", unique: true);
        migrationBuilder.CreateIndex(name: "IX_StockMovements_ProductId_OccurredAtUtc", table: "StockMovements", columns: new[] { "ProductId", "OccurredAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "StockMovements");
        migrationBuilder.DropTable(name: "Products");
        migrationBuilder.DropTable(name: "ProductCategories");
    }
}
