using LegacyShop;
using LegacyShop.Contracts;
using LegacyShop.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace OrdersApi.Tests;

public class CreateOrderUnitTests
{
    private static FakeOrderRepository RepositoryWithCustomerAndProducts()
    {
        var repository = new FakeOrderRepository();
        repository.Customers[1] = new Customer { Id = 1, Name = "Test Customer", Email = "t@example.com", Tier = "GOLD", CreditLimit = 10000m };
        repository.Products[1] = new Product { Id = 1, Name = "Product One", Price = 10m, Stock = 50 };
        repository.Products[2] = new Product { Id = 2, Name = "Product Two", Price = 20m, Stock = 50 };
        return repository;
    }

    private static OrderService CreateService(FakeOrderRepository repository) =>
        new(repository, NullLogger<OrderService>.Instance);

    private static CreateOrderRequest RequestFor(int customerId, int firstProductId, int secondProductId) => new()
    {
        CustomerId = customerId,
        Items = new List<CreateOrderItemRequest>
        {
            new() { ProductId = firstProductId, Quantity = 1 },
            new() { ProductId = secondProductId, Quantity = 1 }
        }
    };

    [Fact]
    public async Task CreateOrder_ProcessesEveryRequestedItem()
    {
        var repository = RepositoryWithCustomerAndProducts();

        await CreateService(repository).CreateOrderAsync(RequestFor(1, 1, 2), CancellationToken.None);

        var order = Assert.Single(repository.SavedOrders);
        Assert.Equal(2, order.Items.Count);
        Assert.Contains(order.Items, i => i.ProductId == 1);
    }

    [Fact]
    public async Task CreateOrder_WithUnknownCustomer_ReturnsControlled404()
    {
        var repository = RepositoryWithCustomerAndProducts();

        var result = await CreateService(repository).CreateOrderAsync(RequestFor(999, 1, 2), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.Error.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_WithUnknownSecondProduct_ReturnsControlled404()
    {
        var repository = RepositoryWithCustomerAndProducts();

        var result = await CreateService(repository).CreateOrderAsync(RequestFor(1, 1, 999), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.Error.StatusCode);
    }
}
