using LegacyShop.Contracts;
using System.Threading;
using System.Threading.Tasks;

namespace LegacyShop.Services
{
    public sealed record OrderError(int StatusCode, string Title, string Detail);

    public sealed class OrderResult
    {
        public OrderResponse Order { get; private init; }
        public OrderError Error { get; private init; }
        public bool IsSuccess => Error == null;

        public static OrderResult Success(OrderResponse order) => new OrderResult { Order = order };

        public static OrderResult Failure(int statusCode, string title, string detail) =>
            new OrderResult { Error = new OrderError(statusCode, title, detail) };

        public static OrderResult Failure(OrderError error) => new OrderResult { Error = error };
    }

    public interface IOrderService
    {
        Task<OrderResult> CreateOrderAsync(CreateOrderRequest request, CancellationToken cancellationToken);
    }
}
