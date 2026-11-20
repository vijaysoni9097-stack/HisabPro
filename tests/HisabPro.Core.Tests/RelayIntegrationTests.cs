using HisabPro.Core.Inventory;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Persistence;
using HisabPro.Infrastructure.Sync;
using HisabPro.Relay;
using HisabPro.Sync;
using HisabPro.Core.Sales;
using HisabPro.Infrastructure.Sales;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
namespace HisabPro.Core.Tests;
public sealed class RelayIntegrationTests
{
    [Fact]
    public async Task PairingPurchaseStockAndHistoryWorkThroughEncryptedRelay()
    {
        var path=Path.Combine(Path.GetTempPath(),"hisabpro-relay-test-"+Guid.NewGuid()+".db");
        var options=new DbContextOptionsBuilder<HisabProDbContext>().UseSqlite($"Data Source={path};Pooling=False;Foreign Keys=True").Options;
        HisabProDbContext Local()=>new(options);
        var builder=WebApplication.CreateBuilder();builder.WebHost.UseUrls("http://127.0.0.1:0");builder.Logging.ClearProviders();
        await using var app=builder.Build();app.UseWebSockets();var rooms=new RelayRooms();app.Map("/relay/{room}/{device:guid}",rooms.AcceptAsync);
        try
        {
            await using(var setup=Local())await setup.Database.MigrateAsync();
            await app.StartAsync();
            var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single().Replace("http://","ws://")+"/relay";
            var invitation=PairingInvitation.Create(address);
            await using var hostDatabase=new HostedDatabase(Local);
            await using var host=new RelayConnection(invitation){IsHost=true,HandleRequest=hostDatabase.HandleAsync};
            await host.ConnectAsync();
            await using var client=new RelayConnection(PairingInvitation.Parse(invitation.Encode()));
            await client.ConnectAsync();await client.WaitForHostAsync();
            HisabProDbContext Remote()=>new(new DbContextOptionsBuilder<HisabProDbContext>()
                .UseSqlite(new RemoteDatabaseConnection(new RelayDatabase(client), hostDatabase.SchemaId),contextOwnsConnection:true).Options);
            var purchase=new PurchasesViewModel(Remote,()=>true);
            await purchase.LoadAsync();purchase.SupplierName="Test supplier";purchase.SellerStateCode="27";purchase.SupplierStateCode="27";
            purchase.AddNewItemCommand.Execute(null);
            var line=Assert.Single(purchase.Lines);line.ItemName="Test synced item";line.Quantity=4;line.UnitPrice=25;line.SellingPrice=35;
            await purchase.SavePurchaseCommand.ExecuteAsync(null);
            Assert.False(purchase.HasError,purchase.ErrorMessage);
            await using(var check=Local())
            {
                Assert.Equal(4,(await check.StockMovements.SingleAsync()).QuantityInBaseUnit);
                Assert.Equal("Test synced item",(await check.Products.SingleAsync()).Name);
                Assert.Equal(100,(await check.PurchaseInvoices.SingleAsync()).GrandTotal);
            }
            var stock=new ProductStockViewModel(Remote,()=>true);await stock.LoadAsync();
            Assert.Equal(4,Assert.Single(stock.Products).StockOnHand);
            await purchase.ShowHistoryCommand.ExecuteAsync(null);Assert.Single(purchase.RecentPurchases);
            // The same existing customer-credit logic must preserve its audit allocations remotely.
            await using (var seed = Local())
            {
                seed.Customers.Add(new Customer { Name = "Returning customer", PhoneNumber = "+919876543210" });
                await seed.SaveChangesAsync();
            }
            var sales = new SalesViewModel(Remote, () => true, _ => Task.CompletedTask);
            await sales.LoadAsync(); sales.CustomerPhoneNumber = "9876543210"; sales.ApplyGst = false;
            sales.AccountAmountReceived = 150;
            await sales.RecordCustomerPaymentCommand.ExecuteAsync(null);
            Assert.False(sales.HasError, sales.ErrorMessage);
            sales.AddManualLineCommand.Execute(null); sales.Lines.Last().UnitPrice = 100;
            await sales.SaveInvoiceCommand.ExecuteAsync(null);
            Assert.False(sales.HasError, sales.ErrorMessage);
            await using (var check = Local())
            {
                var invoice = await check.SalesInvoices.SingleAsync();
                Assert.Equal(100, invoice.AmountPaid);
                var balances = await CustomerAccountsService.LoadBalancesAsync(check);
                Assert.Equal(50, Assert.Single(balances).Value.Advance);
                Assert.Single(await check.CustomerPaymentAllocations.ToListAsync());
            }
            await host.DisposeAsync();
            // Loss of the host cannot fall back to a separate device database.
            await Task.Delay(100);
            await using var unavailable=Remote();
            await Assert.ThrowsAsync<InvalidOperationException>(()=>unavailable.Products.ToListAsync());
        }
        finally {await app.StopAsync();File.Delete(path);}
    }
}
