using LegacyShop.Contracts;
using LegacyShop.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using System.Threading;
using System.Threading.Tasks;

namespace LegacyShop.Controllers
{
    public static class OrdersController
    {
        public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
        {
            app.MapPost("/api/orders", CreateOrderAsync);
            return app;
        }

        private static async Task<Results<Created<OrderResponse>, ProblemHttpResult>> CreateOrderAsync(
            CreateOrderRequest request,
            IOrderService orderService,
            CancellationToken cancellationToken)
        {
            var result = await orderService.CreateOrderAsync(request, cancellationToken);

            if (!result.IsSuccess)
            {
                return TypedResults.Problem(
                    title: result.Error.Title,
                    detail: result.Error.Detail,
                    statusCode: result.Error.StatusCode);
            }

            return TypedResults.Created($"/api/orders/{result.Order.Id}", result.Order);
        }
    }
}
