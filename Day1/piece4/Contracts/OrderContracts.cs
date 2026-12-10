using System.Collections.Generic;

namespace LegacyShop.Contracts
{
    public class CreateOrderItemRequest
    {
        public int ProductId { get; set; }
        public int Quantity { get; set; }
    }

    public class CreateOrderRequest
    {
        public int CustomerId { get; set; }
        public string CouponCode { get; set; }
        public string Notes { get; set; }
        public List<CreateOrderItemRequest> Items { get; set; }
    }

    public record OrderResponse(
        int Id,
        string Customer,
        string Status,
        decimal Subtotal,
        decimal Discount,
        decimal Tax,
        decimal Shipping,
        decimal Total,
        int Items);
}
