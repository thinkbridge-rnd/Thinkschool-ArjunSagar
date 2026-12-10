using LegacyShop.Constants;
using LegacyShop.Contracts;
using LegacyShop.Repositories;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LegacyShop.Services
{
    public class OrderService : IOrderService
    {
        private readonly IOrderRepository _repository;
        private readonly ILogger<OrderService> _logger;

        public OrderService(IOrderRepository repository, ILogger<OrderService> logger)
        {
            _repository = repository;
            _logger = logger;
        }

        public async Task<OrderResult> CreateOrderAsync(CreateOrderRequest request, CancellationToken cancellationToken)
        {
            var requestError = ValidateRequest(request);
            if (requestError != null)
            {
                return OrderResult.Failure(requestError);
            }

            var customer = await _repository.GetCustomerAsync(request.CustomerId, cancellationToken);
            if (customer == null)
            {
                _logger.LogWarning("Order rejected: customer {CustomerId} not found", request.CustomerId);
                return OrderResult.Failure(StatusCodes.NotFound, "Customer not found", $"Customer {request.CustomerId} does not exist.");
            }

            if (customer.IsBlocked)
            {
                _logger.LogWarning("Order rejected: customer {CustomerId} is blocked", customer.Id);
                return OrderResult.Failure(StatusCodes.Forbidden, "Customer blocked", "This customer is not allowed to place orders.");
            }

            var products = await _repository.GetProductsAsync(request.Items.Select(i => i.ProductId), cancellationToken);
            var itemsResult = BuildOrderItems(request, customer, products, out var items);
            if (itemsResult != null)
            {
                return OrderResult.Failure(itemsResult);
            }

            var subtotal = items.Sum(i => i.LineTotal);
            var discountResult = await CalculateDiscountAsync(request.CouponCode, subtotal, cancellationToken);
            if (discountResult.Error != null)
            {
                return OrderResult.Failure(discountResult.Error);
            }

            var discount = discountResult.Discount;
            var shipping = CalculateShipping(subtotal);
            var tax = (subtotal - discount) * OrderRules.TaxRate;
            var total = subtotal - discount + tax + shipping;

            var creditError = await CheckCustomerLimitsAsync(customer, total, cancellationToken);
            if (creditError != null)
            {
                return OrderResult.Failure(creditError);
            }

            var order = new Order
            {
                CustomerId = customer.Id,
                CreatedAt = DateTime.Now,
                Notes = request.Notes,
                Total = total,
                Status = total > OrderRules.ReviewThreshold ? OrderStatuses.Review : OrderStatuses.Pending,
                Items = items
            };

            var placementError = await PlaceOrderAsync(order, customer, total, cancellationToken);
            if (placementError != null)
            {
                return OrderResult.Failure(placementError);
            }

            _logger.LogInformation("Order {OrderId} created for customer {CustomerId} with total {Total}", order.Id, customer.Id, total);

            return OrderResult.Success(new OrderResponse(
                order.Id, customer.Name, order.Status, subtotal, discount, tax, shipping, total, items.Count));
        }

        private static OrderError ValidateRequest(CreateOrderRequest request)
        {
            if (request == null)
            {
                return new OrderError(StatusCodes.BadRequest, "Invalid request", "Request body is required.");
            }

            if (request.Items == null || request.Items.Count == 0)
            {
                return new OrderError(StatusCodes.BadRequest, "Invalid request", "An order must contain at least one item.");
            }

            if (request.CustomerId <= 0)
            {
                return new OrderError(StatusCodes.BadRequest, "Invalid request", "Customer id must be positive.");
            }

            if (request.Items.Count > OrderRules.MaxItemsPerOrder)
            {
                return new OrderError(StatusCodes.UnprocessableEntity, "Too many items", $"An order can contain at most {OrderRules.MaxItemsPerOrder} items.");
            }

            return null;
        }

        private static OrderError BuildOrderItems(
            CreateOrderRequest request,
            Customer customer,
            IReadOnlyDictionary<int, Product> products,
            out List<OrderItem> items)
        {
            items = new List<OrderItem>();
            var seenProducts = new HashSet<int>();

            foreach (var item in request.Items)
            {
                if (item.Quantity <= 0)
                {
                    return new OrderError(StatusCodes.BadRequest, "Invalid quantity", $"Quantity must be positive for product {item.ProductId}.");
                }

                if (item.Quantity > OrderRules.MaxQuantityPerItem)
                {
                    return new OrderError(StatusCodes.BadRequest, "Invalid quantity", $"Quantity for product {item.ProductId} exceeds {OrderRules.MaxQuantityPerItem}.");
                }

                if (!seenProducts.Add(item.ProductId))
                {
                    return new OrderError(StatusCodes.Conflict, "Duplicate product", $"Product {item.ProductId} appears more than once.");
                }

                if (!products.TryGetValue(item.ProductId, out var product))
                {
                    return new OrderError(StatusCodes.NotFound, "Product not found", $"Product {item.ProductId} does not exist.");
                }

                if (product.Discontinued)
                {
                    return new OrderError(StatusCodes.BadRequest, "Product discontinued", $"Product {product.Name} is discontinued.");
                }

                if (product.Stock == 0)
                {
                    return new OrderError(StatusCodes.Conflict, "Out of stock", $"Out of stock: {product.Name}.");
                }

                if (product.Stock < item.Quantity)
                {
                    return new OrderError(StatusCodes.BadRequest, "Insufficient stock", $"Only {product.Stock} left of {product.Name}.");
                }

                var unitPrice = ApplyDiscounts(product.Price, customer.Tier, item.Quantity);
                items.Add(new OrderItem
                {
                    ProductId = item.ProductId,
                    Quantity = item.Quantity,
                    UnitPrice = unitPrice,
                    LineTotal = unitPrice * item.Quantity
                });
            }

            return null;
        }

        private static decimal ApplyDiscounts(decimal price, string tier, int quantity)
        {
            var tierDiscount = tier switch
            {
                CustomerTiers.Gold => OrderRules.GoldTierDiscount,
                CustomerTiers.Silver => OrderRules.SilverTierDiscount,
                CustomerTiers.Bronze => OrderRules.BronzeTierDiscount,
                _ => 0m
            };
            var unitPrice = price - (price * tierDiscount);

            var quantityDiscount = quantity >= OrderRules.LargeQuantityThreshold ? OrderRules.LargeQuantityDiscount
                : quantity >= OrderRules.MediumQuantityThreshold ? OrderRules.MediumQuantityDiscount
                : 0m;
            return unitPrice - (unitPrice * quantityDiscount);
        }

        private async Task<(decimal Discount, OrderError Error)> CalculateDiscountAsync(
            string couponCode, decimal subtotal, CancellationToken cancellationToken)
        {
            switch (couponCode)
            {
                case null:
                case "":
                    return (0m, null);
                case OrderRules.PercentOffCouponCode:
                    return (subtotal * OrderRules.PercentOffCouponRate, null);
                case OrderRules.MinimumSpendCouponCode:
                    return subtotal > OrderRules.MinimumSpendCouponThreshold
                        ? (subtotal * OrderRules.MinimumSpendCouponRate, null)
                        : (0m, new OrderError(StatusCodes.BadRequest, "Coupon not applicable", $"Coupon requires a minimum of {OrderRules.MinimumSpendCouponThreshold}."));
                case OrderRules.FlatCouponCode:
                    return (OrderRules.FlatCouponDiscount, null);
                default:
                    var stored = await _repository.StoredCouponExistsAsync(couponCode, cancellationToken);
                    return (stored ? OrderRules.StoredCouponDiscount : 0m, null);
            }
        }

        private static decimal CalculateShipping(decimal subtotal)
        {
            if (subtotal < OrderRules.LowShippingThreshold)
            {
                return OrderRules.LowShippingCharge;
            }

            return subtotal < OrderRules.MidShippingThreshold ? OrderRules.MidShippingCharge : 0m;
        }

        private async Task<OrderError> CheckCustomerLimitsAsync(Customer customer, decimal total, CancellationToken cancellationToken)
        {
            var activeOrders = await _repository.GetActiveOrdersAsync(customer.Id, cancellationToken);

            if (activeOrders.Count(o => o.Status == OrderStatuses.New) > OrderRules.MaxOpenOrders)
            {
                return new OrderError(StatusCodes.Conflict, "Too many open orders", "The customer has too many open orders.");
            }

            var outstanding = activeOrders
                .Where(o => o.Status == OrderStatuses.New || o.Status == OrderStatuses.Pending)
                .Sum(o => o.Total);
            var allowedCredit = customer.Tier == CustomerTiers.Gold
                ? customer.CreditLimit * OrderRules.GoldCreditLimitMultiplier
                : customer.CreditLimit;

            if (outstanding + total > allowedCredit)
            {
                return new OrderError(StatusCodes.PaymentRequired, "Credit limit exceeded", $"Credit limit of {customer.CreditLimit} exceeded.");
            }

            return null;
        }

        private async Task<OrderError> PlaceOrderAsync(Order order, Customer customer, decimal total, CancellationToken cancellationToken)
        {
            try
            {
                await using var transaction = await _repository.BeginTransactionAsync(cancellationToken);

                await _repository.AddOrderAsync(order, cancellationToken);

                foreach (var line in order.Items)
                {
                    if (!await _repository.TryDecrementStockAsync(line.ProductId, line.Quantity, cancellationToken))
                    {
                        _logger.LogWarning("Order rolled back: stock for product {ProductId} changed during checkout", line.ProductId);
                        return new OrderError(StatusCodes.Conflict, "Insufficient stock", $"Stock for product {line.ProductId} changed during checkout.");
                    }
                }

                await _repository.AddAuditLogAsync($"Order {order.Id} created for {customer.Name}", cancellationToken);
                await _repository.AddAuditLogAsync($"EMAIL to {customer.Email} order {order.Id}", cancellationToken);

                if (order.Status == OrderStatuses.Review)
                {
                    await _repository.AddAuditLogAsync($"Order {order.Id} flagged for review", cancellationToken);
                }

                var upgradedTier = GetUpgradedTier(customer.Tier, total);
                if (upgradedTier != null)
                {
                    await _repository.UpdateCustomerTierAsync(customer.Id, upgradedTier, cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Failed to place order for customer {CustomerId}", customer.Id);
                throw;
            }
        }

        private static string GetUpgradedTier(string tier, decimal total)
        {
            if (tier == CustomerTiers.Bronze && total > OrderRules.BronzeUpgradeThreshold)
            {
                return CustomerTiers.Silver;
            }

            if (tier == CustomerTiers.Silver && total > OrderRules.SilverUpgradeThreshold)
            {
                return CustomerTiers.Gold;
            }

            return null;
        }
    }
}
