using System;
using System.Linq;
using LegacyShop;
using LegacyShop.Controllers;
using LegacyShop.Repositories;
using LegacyShop.Services;
using LegacyShop.Services.Coupons;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<ShopDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("ShopDb")));
builder.Services.AddProblemDetails();
builder.Services.AddScoped<IOrderRepository, OrderRepository>();
builder.Services.AddSingleton<ICouponStrategy, PercentOffCouponStrategy>();
builder.Services.AddSingleton<ICouponStrategy, MinimumSpendCouponStrategy>();
builder.Services.AddSingleton<ICouponStrategy, FlatCouponStrategy>();
builder.Services.AddScoped<IOrderService, OrderService>();

var app = builder.Build();

app.UseExceptionHandler();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
    db.Database.Migrate();

    if (!db.Customers.Any())
    {
        db.Customers.AddRange(
            new Customer { Name = "Alice Anderson", Email = "alice@example.com", Tier = "GOLD", IsBlocked = false, CreditLimit = 5000m },
            new Customer { Name = "Bob Brown", Email = "bob@example.com", Tier = "SILVER", IsBlocked = false, CreditLimit = 1500m },
            new Customer { Name = "Carol Clark", Email = "carol@example.com", Tier = "BRONZE", IsBlocked = false, CreditLimit = 500m },
            new Customer { Name = "Dave Blocked", Email = "dave@example.com", Tier = "BRONZE", IsBlocked = true, CreditLimit = 100m });
        db.SaveChanges();
    }

    if (!db.Products.Any())
    {
        db.Products.AddRange(
            new Product { Name = "Mechanical Keyboard", Price = 89.99m, Stock = 25, Discontinued = false },
            new Product { Name = "Wireless Mouse", Price = 24.50m, Stock = 100, Discontinued = false },
            new Product { Name = "4K Monitor", Price = 399.00m, Stock = 8, Discontinued = false },
            new Product { Name = "USB-C Cable", Price = 9.99m, Stock = 0, Discontinued = false },
            new Product { Name = "Legacy VGA Adapter", Price = 14.00m, Stock = 40, Discontinued = true });
        db.SaveChanges();
    }
}

app.MapOrderEndpoints();

app.Run();

public partial class Program { }
