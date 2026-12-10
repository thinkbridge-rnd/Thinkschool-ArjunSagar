using LegacyShop.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LegacyShop.Repositories
{
    public class OrderRepository : IOrderRepository
    {
        private readonly ShopDbContext _db;

        public OrderRepository(ShopDbContext db)
        {
            _db = db;
        }

        private sealed class EfOrderTransaction : IOrderTransaction
        {
            private readonly IDbContextTransaction _transaction;

            public EfOrderTransaction(IDbContextTransaction transaction)
            {
                _transaction = transaction;
            }

            public Task CommitAsync(CancellationToken cancellationToken) => _transaction.CommitAsync(cancellationToken);

            public ValueTask DisposeAsync() => _transaction.DisposeAsync();
        }

        public Task<Customer> GetCustomerAsync(int customerId, CancellationToken cancellationToken) =>
            _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);

        public async Task<IReadOnlyDictionary<int, Product>> GetProductsAsync(IEnumerable<int> productIds, CancellationToken cancellationToken)
        {
            var ids = productIds.Distinct().ToList();
            return await _db.Products.AsNoTracking()
                .Where(p => ids.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, cancellationToken);
        }

        public Task<bool> StoredCouponExistsAsync(string couponCode, CancellationToken cancellationToken)
        {
            var message = OrderRules.StoredCouponAuditPrefix + couponCode;
            return _db.AuditLogs.AnyAsync(a => a.Message == message, cancellationToken);
        }

        public async Task<IReadOnlyList<Order>> GetActiveOrdersAsync(int customerId, CancellationToken cancellationToken) =>
            await _db.Orders.AsNoTracking()
                .Where(o => o.CustomerId == customerId && o.Status != OrderStatuses.Cancelled)
                .ToListAsync(cancellationToken);

        public async Task<IOrderTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
            new EfOrderTransaction(await _db.Database.BeginTransactionAsync(cancellationToken));

        public async Task AddOrderAsync(Order order, CancellationToken cancellationToken)
        {
            _db.Orders.Add(order);
            await _db.SaveChangesAsync(cancellationToken);
        }

        public async Task<bool> TryDecrementStockAsync(int productId, int quantity, CancellationToken cancellationToken)
        {
            var updated = await _db.Products
                .Where(p => p.Id == productId && p.Stock >= quantity)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock - quantity), cancellationToken);
            return updated == 1;
        }

        public async Task AddAuditLogAsync(string message, CancellationToken cancellationToken)
        {
            _db.AuditLogs.Add(new AuditLog { Message = message, At = DateTime.Now });
            await _db.SaveChangesAsync(cancellationToken);
        }

        public Task UpdateCustomerTierAsync(int customerId, string tier, CancellationToken cancellationToken) =>
            _db.Customers
                .Where(c => c.Id == customerId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Tier, tier), cancellationToken);
    }
}
