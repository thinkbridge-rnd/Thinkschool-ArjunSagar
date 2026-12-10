using System.Threading;
using System.Threading.Tasks;

namespace LegacyShop.Services.Coupons
{
    public interface ICouponStrategy
    {
        string Code { get; }

        Task<(decimal Discount, OrderError Error)> CalculateAsync(decimal subtotal, CancellationToken cancellationToken);
    }
}
