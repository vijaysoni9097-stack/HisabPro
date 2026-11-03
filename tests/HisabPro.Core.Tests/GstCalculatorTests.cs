using HisabPro.Core.Sales;
using HisabPro.Core.Inventory;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class GstCalculatorTests
{
    [Fact]
    public void CalculatesIntrastateTaxAfterLineDiscount()
    {
        var result = GstCalculator.CalculateLine(
            quantity: 2,
            unitPrice: 100,
            discountPercent: 10,
            gstRatePercent: 18,
            pricesIncludeGst: false,
            isInterstate: false);

        Assert.Equal(200m, result.GrossAmount);
        Assert.Equal(20m, result.DiscountAmount);
        Assert.Equal(180m, result.TaxableAmount);
        Assert.Equal(16.20m, result.CgstAmount);
        Assert.Equal(16.20m, result.SgstAmount);
        Assert.Equal(0m, result.IgstAmount);
        Assert.Equal(212.40m, result.TotalAmount);
    }

    [Fact]
    public void CalculatesInterstateTaxAsIgst()
    {
        var result = GstCalculator.CalculateLine(1, 100, 0, 18, false, true);

        Assert.Equal(100m, result.TaxableAmount);
        Assert.Equal(0m, result.CgstAmount);
        Assert.Equal(0m, result.SgstAmount);
        Assert.Equal(18m, result.IgstAmount);
        Assert.Equal(118m, result.TotalAmount);
    }

    [Fact]
    public void ExtractsTaxFromGstInclusivePrice()
    {
        var result = GstCalculator.CalculateLine(1, 118, 0, 18, true, true);

        Assert.Equal(100m, result.TaxableAmount);
        Assert.Equal(18m, result.IgstAmount);
        Assert.Equal(118m, result.TotalAmount);
    }

    [Fact]
    public void RejectsInvalidQuantitiesAndDiscounts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GstCalculator.CalculateLine(0, 100, 0, 18, false, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => GstCalculator.CalculateLine(1, 100, 101, 18, false, false));
    }

    [Fact]
    public void CalculatesStockFromSignedMovements()
    {
        var balance = StockBalance.Calculate(
        [
            new StockMovement { Type = StockMovementType.Opening, QuantityInBaseUnit = 25, BaseUnitCode = "kg", Reference = "opening" },
            new StockMovement { Type = StockMovementType.Sale, QuantityInBaseUnit = -3, BaseUnitCode = "kg", Reference = "sale" },
            new StockMovement { Type = StockMovementType.SalesReturn, QuantityInBaseUnit = 1, BaseUnitCode = "kg", Reference = "return" },
            new StockMovement { Type = StockMovementType.Adjustment, QuantityInBaseUnit = -2, BaseUnitCode = "kg", Reference = "adjustment" }
        ]);

        Assert.Equal(21m, balance);
    }

    [Fact]
    public void PurchaseReceiptIncreasesStockBalance()
    {
        var balance = StockBalance.Calculate(
        [
            new StockMovement
            {
                Type = StockMovementType.Opening,
                QuantityInBaseUnit = 5,
                BaseUnitCode = "kg",
                Reference = "opening"
            },
            new StockMovement
            {
                Type = StockMovementType.Purchase,
                QuantityInBaseUnit = 12,
                BaseUnitCode = "kg",
                Reference = "purchase"
            }
        ]);

        Assert.Equal(17m, balance);
    }
}
