using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LegacyShop.Repositories
{
    public interface IOrderTransaction : IAsyncDisposable
    {
        Task CommitAsync(CancellationToken cancellationToken);
    }

    public interface IOrderRepository
    {
        Task<Customer> GetCustomerAsync(int customerId, CancellationToken cancellationToken);

        Task<IReadOnlyDictionary<int, Product>> GetProductsAsync(IEnumerable<int> productIds, CancellationToken cancellationToken);

        Task<bool> StoredCouponExistsAsync(string couponCode, CancellationToken cancellationToken);

        Task<IReadOnlyList<Order>> GetActiveOrdersAsync(int customerId, CancellationToken cancellationToken);

        Task<IOrderTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

        Task AddOrderAsync(Order order, CancellationToken cancellationToken);

        Task<bool> TryDecrementStockAsync(int productId, int quantity, CancellationToken cancellationToken);

        Task AddAuditLogAsync(string message, CancellationToken cancellationToken);

        Task UpdateCustomerTierAsync(int customerId, string tier, CancellationToken cancellationToken);
    }
}
