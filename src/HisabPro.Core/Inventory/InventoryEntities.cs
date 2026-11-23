namespace HisabPro.Core.Inventory;

public sealed class ProductCategory
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public string AttributeDefinitionsJson { get; set; } = "[]";
    public ICollection<Product> Products { get; } = new List<Product>();
}

public sealed class Product
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public required string Name { get; set; }
    public required string Sku { get; set; }
    public string? Barcode { get; set; }
    public string? Description { get; set; }
    public required string BaseUnitCode { get; set; }
    public string AttributesJson { get; set; } = "{}";
    public string? HsnSac { get; set; }
    public decimal GstRatePercent { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal SellingPrice { get; set; }
    public decimal ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public ProductCategory? Category { get; set; }
    public ICollection<StockMovement> StockMovements { get; } = new List<StockMovement>();
}

// Kept separate so catalog queries do not download every product's image.
public sealed class ProductImage
{
    public int ProductId { get; set; }
    public required byte[] Data { get; set; }
    public Product? Product { get; set; }
}

public sealed class StockMovement
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public StockMovementType Type { get; set; }
    public decimal QuantityInBaseUnit { get; set; }
    public required string BaseUnitCode { get; set; }
    public required string Reference { get; set; }
    public string? Notes { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public Product? Product { get; set; }
}

public enum StockMovementType
{
    Opening = 1,
    Purchase = 2,
    Sale = 3,
    SalesReturn = 4,
    PurchaseReturn = 5,
    Adjustment = 6,
    TransferIn = 7,
    TransferOut = 8,
    Damage = 9
}

public sealed record ProductAttributeDefinition(
    string Name,
    string DataType,
    bool IsRequired,
    IReadOnlyList<string>? Options = null);

public static class StockBalance
{
    public static decimal Calculate(IEnumerable<StockMovement> movements) =>
        movements.Sum(movement => movement.Type switch
        {
            StockMovementType.Sale or
            StockMovementType.PurchaseReturn or
            StockMovementType.TransferOut or
            StockMovementType.Damage => -Math.Abs(movement.QuantityInBaseUnit),
            StockMovementType.Adjustment => movement.QuantityInBaseUnit,
            _ => Math.Abs(movement.QuantityInBaseUnit)
        });
}
