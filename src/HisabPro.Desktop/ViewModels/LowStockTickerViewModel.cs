using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using HisabPro.Core.Inventory;
using HisabPro.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HisabPro.Desktop.ViewModels;

public sealed record LowStockTickerItem(int Id, string Name, string Sku, string UnitCode,
    decimal QuantityOnHand, decimal ReorderLevel)
{
    public string Label => $"{Name} ({Sku}): {QuantityOnHand:0.####} {UnitCode} left · reorder at {ReorderLevel:0.####}";
}

public partial class LowStockTickerViewModel : ObservableObject
{
    private readonly Func<HisabProDbContext> createDatabase;
    private bool refreshing;
    private bool refreshPending;
    public LowStockTickerViewModel() : this(() => new HisabProDbContext(LocalDatabase.CreateOptions())) { }
    public LowStockTickerViewModel(Func<HisabProDbContext> createDatabase) => this.createDatabase = createDatabase;

    [ObservableProperty] private string tickerText = string.Empty;
    [ObservableProperty] private string alertLabel = string.Empty;
    [ObservableProperty] private bool hasLowStockItems;
    public IReadOnlyList<LowStockTickerItem> Items { get; private set; } = [];
    public string? LastRefreshError { get; private set; }

    public async Task RefreshAsync()
    {
        refreshPending = true;
        if (refreshing) return;
        refreshing = true;
        try
        {
            do
            {
                refreshPending = false;
                // Keep SQLite work off the animation/UI thread. One query reads product and
                // ledger balances together, and returns totals rather than the entire ledger.
                var items = await Task.Run(async () =>
                {
                    await using var database = createDatabase();
                    var candidates = await database.Products.AsNoTracking()
                        .Where(product => product.IsActive && product.ReorderLevel > 0)
                        .Select(product => new LowStockTickerItem(product.Id, product.Name, product.Sku,
                            product.BaseUnitCode, product.StockMovements.Sum(movement =>
                                movement.Type == StockMovementType.Sale ||
                                movement.Type == StockMovementType.PurchaseReturn ||
                                movement.Type == StockMovementType.TransferOut ||
                                movement.Type == StockMovementType.Damage
                                    ? (movement.QuantityInBaseUnit < 0 ? movement.QuantityInBaseUnit : -movement.QuantityInBaseUnit)
                                    : movement.Type == StockMovementType.Adjustment
                                        ? movement.QuantityInBaseUnit
                                        : (movement.QuantityInBaseUnit < 0 ? -movement.QuantityInBaseUnit : movement.QuantityInBaseUnit)),
                            product.ReorderLevel)).ToListAsync();
                    return candidates.Where(item => item.QuantityOnHand <= item.ReorderLevel)
                        .OrderBy(item => item.QuantityOnHand - item.ReorderLevel)
                        .ThenBy(item => item.Name).ThenBy(item => item.Sku).ToList().AsReadOnly();
                });
                Items = items;
                LastRefreshError = null;
                OnPropertyChanged(nameof(Items));
                TickerText = string.Join("    •    ", items.Select(item => item.Label));
                AlertLabel = $"Low stock ({items.Count})";
                HasLowStockItems = items.Count > 0;
            } while (refreshPending);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // Preserve the last known alerts if storage is temporarily busy/unavailable.
            LastRefreshError = exception.Message;
            Debug.WriteLine($"Low-stock ticker refresh failed: {exception.Message}");
        }
        finally { refreshing = false; }
    }
}
