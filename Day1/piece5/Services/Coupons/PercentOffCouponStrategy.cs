using LegacyShop.Constants;
using System.Threading;
using System.Threading.Tasks;

namespace LegacyShop.Services.Coupons
{
    public sealed class PercentOffCouponStrategy : ICouponStrategy
    {
        public string Code => OrderRules.PercentOffCouponCode;

        public Task<(decimal Discount, OrderError Error)> CalculateAsync(decimal subtotal, CancellationToken cancellationToken) =>
            Task.FromResult<(decimal, OrderError)>((subtotal * OrderRules.PercentOffCouponRate, null));
    }
}
