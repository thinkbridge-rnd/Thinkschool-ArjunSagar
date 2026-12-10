using LegacyShop;
using LegacyShop.Contracts;
using LegacyShop.Services;
using LegacyShop.Services.Coupons;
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
        new(repository, NullLogger<OrderService>.Instance, new ICouponStrategy[]
        {
            new PercentOffCouponStrategy(),
            new MinimumSpendCouponStrategy(),
            new FlatCouponStrategy()
        });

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

    //Test: validation rejects orders with negative quantities
    [Fact]
    public async Task CreateOrder_WithNegativeQuantity_ReturnsControlled400()
    {
        var repository = RepositoryWithCustomerAndProducts();

        var request = RequestFor(1, 1, 2);
        request.Items[0].Quantity = -1;

        var result = await CreateService(repository).CreateOrderAsync(request, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.Error.StatusCode);
        Assert.Empty(repository.SavedOrders);
        Assert.Equal(50, repository.Products[1].Stock);
        Assert.Equal(50, repository.Products[2].Stock);
    }

    //Test: SAVE20 rejects an order when the subtotal after customer and quantity discounts is exactly 200
    [Fact]
    public async Task CreateOrder_WithSave20AndSubtotalExactly200_ReturnsControlled400()
    {
        var repository = RepositoryWithCustomerAndProducts();

        repository.Customers[1].Tier = "STANDARD";
        repository.Products[1].Price = 100m;
        repository.Products[2].Price = 100m;

        var request = RequestFor(1, 1, 2);
        request.CouponCode = "SAVE20";

        var result = await CreateService(repository)
            .CreateOrderAsync(request, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.Error.StatusCode);
        Assert.Equal("Coupon not applicable", result.Error.Title);
        Assert.Empty(repository.SavedOrders);
    }

    // Test: a GOLD customer buying 10 units priced at 100 with SAVE10 receives the correct tier, quantity and coupon discounts and final order total
    [Fact]
    public async Task CreateOrder_WithGoldCustomerAndSave10_ReturnsCorrectDiscountsAndTotal()
    {
        var repository = RepositoryWithCustomerAndProducts();

        repository.Products[1].Price = 100m;

        var request = new CreateOrderRequest
        {
            CustomerId = 1,
            CouponCode = "SAVE10",
            Items = new List<CreateOrderItemRequest>
            {
                new() { ProductId = 1, Quantity = 10 }
            }
        };

        var result = await CreateService(repository)
            .CreateOrderAsync(request, CancellationToken.None);

        Assert.True(result.IsSuccess);

        var order = Assert.Single(repository.SavedOrders);
        var item = Assert.Single(order.Items);

        Assert.Equal(10, item.Quantity);
        Assert.Equal(83.70m, item.UnitPrice);
        Assert.Equal(837m, item.LineTotal);
        Assert.Equal(888.894m, order.Total);
        Assert.Equal(40, repository.Products[1].Stock);
    }
}
