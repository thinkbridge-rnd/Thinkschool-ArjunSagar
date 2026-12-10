using LegacyShop.Constants;
using System.Threading;
using System.Threading.Tasks;

namespace LegacyShop.Services.Coupons
{
    public sealed class MinimumSpendCouponStrategy : ICouponStrategy
    {
        public string Code => OrderRules.MinimumSpendCouponCode;

        public Task<(decimal Discount, OrderError Error)> CalculateAsync(decimal subtotal, CancellationToken cancellationToken) =>
            Task.FromResult<(decimal, OrderError)>(subtotal > OrderRules.MinimumSpendCouponThreshold
                ? (subtotal * OrderRules.MinimumSpendCouponRate, null)
                : (0m, new OrderError(StatusCodes.BadRequest, "Coupon not applicable", $"Coupon requires a minimum of {OrderRules.MinimumSpendCouponThreshold}.")));
    }
}
