using LegacyShop.Constants;
using System.Threading;
using System.Threading.Tasks;

namespace LegacyShop.Services.Coupons
{
    public sealed class FlatCouponStrategy : ICouponStrategy
    {
        public string Code => OrderRules.FlatCouponCode;

        public Task<(decimal Discount, OrderError Error)> CalculateAsync(decimal subtotal, CancellationToken cancellationToken) =>
            Task.FromResult<(decimal, OrderError)>((OrderRules.FlatCouponDiscount, null));
    }
}
