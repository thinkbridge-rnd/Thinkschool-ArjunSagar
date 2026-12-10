using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace LegacyShop
{
    public class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public string Tier { get; set; }
        public bool IsBlocked { get; set; }
        public decimal CreditLimit { get; set; }
    }

    public class Product
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public decimal Price { get; set; }
        public int Stock { get; set; }
        public bool Discontinued { get; set; }
    }

    public class Order
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
        public DateTime CreatedAt { get; set; }
        public decimal Total { get; set; }
        public string Status { get; set; }
        public string Notes { get; set; }
        public List<OrderItem> Items { get; set; } = new List<OrderItem>();
    }

    public class OrderItem
    {
        public int Id { get; set; }
        public int OrderId { get; set; }
        public int ProductId { get; set; }
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal LineTotal { get; set; }
    }

    public class AuditLog
    {
        public int Id { get; set; }
        public string Message { get; set; }
        public DateTime At { get; set; }
    }

    public class ShopDbContext : DbContext
    {
        public ShopDbContext(DbContextOptions<ShopDbContext> options) : base(options) { }
        public DbSet<Customer> Customers { get; set; }
        public DbSet<Product> Products { get; set; }
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderItem> OrderItems { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
    }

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

    public static class OrderController
    {
        public static void MapOrderEndpoints(this IEndpointRouteBuilder app)
        {
            app.MapPost("/api/orders", CreateOrder);
        }

        public static async Task<object> CreateOrder(CreateOrderRequest req, ShopDbContext db)
        {
            if (req == null)
            {
                return Results.BadRequest("bad request");
            }

            if (req.Items == null || req.Items.Count == 0)
            {
                return Results.BadRequest(new { error = "no items" });
            }
            else
            {
                if (req.CustomerId <= 0)
                {
                    return Results.BadRequest(new { message = "Invalid customer id", code = 1 });
                }
                else
                {
                    if (req.Items.Count > 50)
                    {
                        return Results.StatusCode(422);
                    }
                    else
                    {
                        var customer = db.Customers.FirstOrDefault(c => c.Id == req.CustomerId);
                        var customerCount = db.Customers.Count(c => c.Id == req.CustomerId);

                        if (customerCount == 0)
                        {
                            Console.WriteLine("customer " + customer.Name + " not found");
                        }

                        if (customer.IsBlocked)
                        {
                            return Results.Json(new { success = false, reason = "Customer blocked" }, statusCode: 403);
                        }

                        decimal subtotal = 0;
                        decimal discount = 0;
                        var order = new Order();
                        order.CustomerId = req.CustomerId;
                        order.CreatedAt = DateTime.Now;
                        order.Status = "NEW";
                        order.Notes = req.Notes;

                        var seenProducts = new List<int>();
                        for (int i = 1; i < req.Items.Count; i++)
                        {
                            var item = req.Items[i];

                            if (item.Quantity <= 0)
                            {
                                return Results.BadRequest("Quantity must be positive for product " + item.ProductId);
                            }

                            if (item.Quantity > 100)
                            {
                                return Results.BadRequest(new { error = "Quantity too large", productId = item.ProductId });
                            }

                            if (seenProducts.Contains(item.ProductId))
                            {
                                return Results.Conflict("duplicate product");
                            }
                            seenProducts.Add(item.ProductId);

                            var product = db.Products.FirstOrDefault(p => p.Id == item.ProductId);
                            var productExists = db.Products.Any(p => p.Id == item.ProductId);

                            if (!productExists)
                            {
                                Console.WriteLine("product " + product.Name + " missing");
                            }

                            if (product.Discontinued)
                            {
                                return Results.BadRequest(new { error = "Product " + product.Name + " is discontinued" });
                            }

                            var freshStock = db.Products.Where(p => p.Id == item.ProductId).Select(p => p.Stock).First();
                            if (freshStock < item.Quantity)
                            {
                                if (freshStock == 0)
                                {
                                    return Results.Json(new { status = "error", detail = "Out of stock: " + product.Name }, statusCode: 409);
                                }
                                else
                                {
                                    return Results.BadRequest("Only " + freshStock + " left of " + product.Name);
                                }
                            }

                            decimal unitPrice = product.Price;
                            if (customer.Tier == "GOLD")
                            {
                                unitPrice = unitPrice - (unitPrice * 0.10m);
                            }
                            else if (customer.Tier == "SILVER")
                            {
                                unitPrice = unitPrice - (unitPrice * 0.05m);
                            }
                            else if (customer.Tier == "BRONZE")
                            {
                                unitPrice = unitPrice - (unitPrice * 0.02m);
                            }

                            if (item.Quantity >= 10)
                            {
                                unitPrice = unitPrice - (unitPrice * 0.07m);
                            }
                            else if (item.Quantity >= 5)
                            {
                                unitPrice = unitPrice - (unitPrice * 0.03m);
                            }

                            var line = new OrderItem();
                            line.ProductId = item.ProductId;
                            line.Quantity = item.Quantity;
                            line.UnitPrice = unitPrice;
                            line.LineTotal = unitPrice * item.Quantity;
                            order.Items.Add(line);

                            subtotal += line.LineTotal;
                        }

                        if (!string.IsNullOrEmpty(req.CouponCode))
                        {
                            if (req.CouponCode == "SAVE10")
                            {
                                discount = subtotal * 0.10m;
                            }
                            else if (req.CouponCode == "SAVE20")
                            {
                                if (subtotal > 200)
                                {
                                    discount = subtotal * 0.20m;
                                }
                                else
                                {
                                    return Results.BadRequest(new { error = "Coupon needs minimum 200" });
                                }
                            }
                            else if (req.CouponCode == "FREESHIP")
                            {
                                discount = 15m;
                            }
                            else
                            {
                                var lookup = db.AuditLogs.Where(a => a.Message == "COUPON:" + req.CouponCode).ToList();
                                if (lookup.Count > 0)
                                {
                                    discount = 5m;
                                }
                            }
                        }

                        decimal shipping = 0;
                        if (subtotal < 50)
                        {
                            shipping = 4.99m;
                        }
                        else if (subtotal < 100)
                        {
                            shipping = 2.49m;
                        }

                        decimal tax = (subtotal - discount) * 0.18m;
                        decimal total = subtotal - discount + tax + shipping;

                        var existingOrders = db.Orders.Where(o => o.CustomerId == customer.Id && o.Status != "CANCELLED").ToList();
                        decimal outstanding = 0;
                        foreach (var eo in existingOrders)
                        {
                            if (eo.Status == "NEW" || eo.Status == "PENDING")
                            {
                                outstanding += eo.Total;
                            }
                        }

                        var existingOrdersAgain = db.Orders.Where(o => o.CustomerId == customer.Id && o.Status == "NEW").ToList();
                        if (existingOrdersAgain.Count > 5)
                        {
                            return new { error = true, msg = "Too many open orders" };
                        }

                        if (outstanding + total > customer.CreditLimit)
                        {
                            if (customer.Tier != "GOLD")
                            {
                                return Results.Json(new { error = "Credit limit exceeded", limit = customer.CreditLimit }, statusCode: 402);
                            }
                            else
                            {
                                if (outstanding + total > customer.CreditLimit * 2)
                                {
                                    return Results.Problem("Credit limit exceeded even for gold");
                                }
                            }
                        }

                        order.Total = total;
                        order.Status = "PENDING";

                        var tx = db.Database.BeginTransaction();

                        try
                        {
                            db.Orders.Add(order);
                            db.SaveChanges();

                            foreach (var line in order.Items)
                            {
                                var p = db.Products.FirstOrDefault(x => x.Id == line.ProductId);
                                p.Stock = p.Stock - line.Quantity;
                                db.SaveChanges();
                            }

                            db.AuditLogs.Add(new AuditLog
                            {
                                Message = "Order " + order.Id + " created for " + customer.Name,
                                At = DateTime.Now
                            });
                            db.SaveChanges();

                            tx.Commit();
                        }
                        catch (Exception)
                        {
                        }

                        try
                        {
                            await Task.Delay(50);
                            var mailLog = new AuditLog
                            {
                                Message = "EMAIL to " + customer.Email + " order " + order.Id,
                                At = DateTime.Now
                            };
                            db.AuditLogs.Add(mailLog);
                            db.SaveChanges();
                        }
                        catch (Exception)
                        {
                        }

                        if (total > 1000)
                        {
                            try
                            {
                                order.Status = "REVIEW";
                                db.SaveChanges();
                                db.AuditLogs.Add(new AuditLog { Message = "Order " + order.Id + " flagged for review", At = DateTime.Now });
                                db.SaveChanges();
                            }
                            catch (Exception)
                            {
                            }
                        }

                        try
                        {
                            if (customer.Tier == "BRONZE" && total > 500)
                            {
                                customer.Tier = "SILVER";
                                db.SaveChanges();
                            }
                            else if (customer.Tier == "SILVER" && total > 800)
                            {
                                customer.Tier = "GOLD";
                                db.SaveChanges();
                            }
                        }
                        catch (Exception)
                        {
                        }

                        if (order.Id == 0)
                        {
                            return Results.StatusCode(500);
                        }

                        return Results.Created("/api/orders/" + order.Id, new
                        {
                            id = order.Id,
                            customer = customer.Name,
                            status = order.Status,
                            subtotal = subtotal,
                            discount = discount,
                            tax = tax,
                            shipping = shipping,
                            total = total,
                            items = order.Items.Count
                        });
                    }
                }
            }
        }
    }
}
