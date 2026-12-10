using System.Net;
using System.Net.Http.Json;
using LegacyShop;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace OrdersApi.Tests;

public class CreateOrderIntegrationTests : IClassFixture<OrdersApiFactory>
{
    private readonly OrdersApiFactory _factory;

    public CreateOrderIntegrationTests(OrdersApiFactory factory) => _factory = factory;

    [Fact]
    public async Task PostOrder_WithThreeValidProducts_PersistsAllItemsAndUpdatesStock()
    {
        var client = _factory.CreateClient();
        int[] productIds = { 1, 2, 3 };

        Dictionary<int, int> stockBefore;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
            stockBefore = db.Products.Where(p => productIds.Contains(p.Id)).ToDictionary(p => p.Id, p => p.Stock);
        }

        var request = new CreateOrderRequest
        {
            CustomerId = 1,
            Items = productIds.Select(id => new CreateOrderItemRequest { ProductId = id, Quantity = 2 }).ToList()
        };

        var response = await client.PostAsJsonAsync("/api/orders", request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ShopDbContext>();

        var order = verifyDb.Orders.Include(o => o.Items).Single();
        Assert.Equal(3, order.Items.Count);

        foreach (var id in productIds)
        {
            var stockAfter = verifyDb.Products.Single(p => p.Id == id).Stock;
            Assert.Equal(stockBefore[id] - 2, stockAfter);
        }
    }
}
