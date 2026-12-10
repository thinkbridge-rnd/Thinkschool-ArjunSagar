using LegacyShop;
using LegacyShop.Repositories;

namespace OrdersApi.Tests;

public class FakeOrderRepository : IOrderRepository
{
    private sealed class NoOpTransaction : IOrderTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private int _nextOrderId = 1;

    public Dictionary<int, Customer> Customers { get; } = new();
    public Dictionary<int, Product> Products { get; } = new();
    public List<Order> SavedOrders { get; } = new();
    public List<string> AuditMessages { get; } = new();

    public Task<Customer> GetCustomerAsync(int customerId, CancellationToken cancellationToken) =>
        Task.FromResult(Customers.GetValueOrDefault(customerId)!);

    public Task<IReadOnlyDictionary<int, Product>> GetProductsAsync(IEnumerable<int> productIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<int, Product>>(
            productIds.Distinct().Where(Products.ContainsKey).ToDictionary(id => id, id => Products[id]));

    public Task<bool> StoredCouponExistsAsync(string couponCode, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task<IReadOnlyList<Order>> GetActiveOrdersAsync(int customerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Order>>(
            SavedOrders.Where(o => o.CustomerId == customerId && o.Status != "CANCELLED").ToList());

    public Task<IOrderTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IOrderTransaction>(new NoOpTransaction());

    public Task AddOrderAsync(Order order, CancellationToken cancellationToken)
    {
        order.Id = _nextOrderId++;
        SavedOrders.Add(order);
        return Task.CompletedTask;
    }

    public Task<bool> TryDecrementStockAsync(int productId, int quantity, CancellationToken cancellationToken)
    {
        var product = Products[productId];
        if (product.Stock < quantity) return Task.FromResult(false);
        product.Stock -= quantity;
        return Task.FromResult(true);
    }

    public Task AddAuditLogAsync(string message, CancellationToken cancellationToken)
    {
        AuditMessages.Add(message);
        return Task.CompletedTask;
    }

    public Task UpdateCustomerTierAsync(int customerId, string tier, CancellationToken cancellationToken)
    {
        Customers[customerId].Tier = tier;
        return Task.CompletedTask;
    }
}
