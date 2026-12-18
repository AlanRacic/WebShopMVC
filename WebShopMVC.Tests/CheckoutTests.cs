using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using WebShopMVC.Controllers;
using WebShopMVC.Data;
using WebShopMVC.Extensions;
using WebShopMVC.Models;
using WebShopMVC.Services;
using Xunit;

namespace WebShopMVC.Tests;

public sealed class CheckoutTests : IDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");

    public CheckoutTests()
    {
        connection.Open();
        using var db = Open();
        db.Database.EnsureCreated();
        db.Users.Add(new ApplicationUser { Id = "test", UserName = "customer" });
        db.Product.AddRange(Product(1, 10, 4), Product(2, 20, 1));
        db.SaveChanges();
    }

    private ApplicationDbContext Open() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseSqlite(connection).Options);

    private static Product Product(int id, decimal price, decimal stock) => new()
    {
        Id = id, Title = $"Item {id}", Description = "Test", Quantity = stock, Price = price, Discount = 10
    };

    private static CartItem Line(int id, decimal quantity, decimal price = 10) =>
        new() { Product = Product(id, price, 99), Quantity = quantity };

    private static Order NewOrder() => new()
    {
        Total = 1, Message = "", UserId = "test",
        BillingFirstName = "Test", BillingLastName = "Customer", BillingPhone = "123",
        BillingAddress = "Street", BillingCity = "Zagreb", BillingZIP = "10000",
        BillingEmail = "test@example.com", BillingCountry = "HR",
        ShippingFirstName = "Test", ShippingLastName = "Customer", ShippingPhone = "123",
        ShippingAddress = "Street", ShippingCity = "Zagreb", ShippingZIP = "10000",
        ShippingEmail = "test@example.com", ShippingCountry = "HR"
    };

    [Fact]
    public async Task RecalculatesTotalAndSavesBothLinesWithStock()
    {
        using var db = Open();
        var checkout = await Checkout.PrepareAsync(db, [Line(1, 2), Line(2, 1, 20)]);
        await checkout.SaveAsync(NewOrder());
        using var check = Open();
        var order = await check.Order.Include(o => o.OrderItems).SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(36m, order.Total);
        Assert.Equal(2, order.OrderItems.Count);
        Assert.Equal(2m, check.Product.Find(1)!.Quantity);
        Assert.Equal(0m, check.Product.Find(2)!.Quantity);
    }

    [Fact]
    public async Task ChangedPriceRequiresReview()
    {
        using var db = Open();
        var checkout = await Checkout.PrepareAsync(db, [Line(1, 1, 2)]);
        Assert.Equal(9m, checkout.Total);
        await Assert.ThrowsAsync<InvalidOperationException>(() => checkout.SaveAsync(NewOrder()));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("negative")]
    [InlineData("precision")]
    [InlineData("shortage")]
    public async Task InvalidCartCannotBeSubmitted(string reason)
    {
        using var db = Open();
        List<CartItem> cart = reason switch
        {
            "empty" => [],
            "missing" => [Line(3, 1)],
            "duplicate" => [Line(1, 3), Line(1, 3)],
            "negative" => [Line(1, -1)],
            "precision" => [Line(1, 0.001m)],
            "shortage" => [Line(1, 5)],
            _ => throw new ArgumentException(reason)
        };
        var checkout = await Checkout.PrepareAsync(db, cart);
        Assert.NotEmpty(checkout.Errors);
        if (reason == "shortage") Assert.Equal(4m, Assert.Single(checkout.Items).Quantity);
        await Assert.ThrowsAsync<InvalidOperationException>(() => checkout.SaveAsync(NewOrder()));
        Assert.Empty(db.Order);
    }

    [Fact]
    public async Task LosingCheckoutRollsBackEntireOrderIncludingOtherProduct()
    {
        using var first = Open();
        using var second = Open();
        var winner = await Checkout.PrepareAsync(first, [Line(2, 1, 20)]);
        var loser = await Checkout.PrepareAsync(second, [Line(1, 3), Line(2, 1, 20)]);
        await winner.SaveAsync(NewOrder());
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => loser.SaveAsync(NewOrder()));
        using var check = Open();
        Assert.Single(check.Order);
        Assert.Single(check.OrderItem);
        Assert.Equal(4m, check.Product.Find(1)!.Quantity);
        Assert.Equal(0m, check.Product.Find(2)!.Quantity);
    }

    [Fact]
    public async Task DiscountChangeDuringCheckoutStopsSave()
    {
        using var db = Open();
        var checkout = await Checkout.PrepareAsync(db, [Line(1, 1)]);
        using var admin = Open();
        admin.Product.Find(1)!.Discount = 20;
        await admin.SaveChangesAsync(TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => checkout.SaveAsync(NewOrder()));
        Assert.Empty(admin.Order);
    }

    [Fact]
    public async Task CatalogFiltersBeforePagingAndBreaksPriceTiesById()
    {
        using var db = Open();
        db.Product.Add(Product(3, 20, 5));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var controller = new HomeController(NullLogger<HomeController>.Instance, db, null!, null!);
        var result = await controller.Product(null, 15, 20, "Price High to Low", 1, 2);
        var rows = Assert.IsType<List<Product>>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(3, Assert.Single(rows).Id);
        Assert.Equal(2, controller.ViewData["NumberOfPages"]);
    }

    [Fact]
    public void SqlServerModelMatchesMigrationSnapshot()
    {
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer("Server=localhost;Database=ModelOnly;Integrated Security=true"));
        services.AddDefaultIdentity<ApplicationUser>(options => options.SignIn.RequireConfirmedAccount = true)
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdminEditChecksOriginalStock(bool stale)
    {
        using var db = Open();
        var controller = new WebShopMVC.Areas.Admin.Controllers.ProductController(db);
        var result = await controller.Edit(1, Product(1, 15, 8), stale ? 5 : 4, 10, 10);
        using var check = Open();
        var saved = check.Product.Find(1)!;
        if (stale)
        {
            Assert.IsType<ViewResult>(result);
            Assert.False(controller.ModelState.IsValid);
            Assert.Equal(4m, saved.Quantity);
            Assert.Equal(10m, saved.Price);
        }
        else
        {
            Assert.IsType<RedirectToActionResult>(result);
            Assert.Equal(8m, saved.Quantity);
            Assert.Equal(15m, saved.Price);
        }
    }

    public void Dispose() => connection.Dispose();
}
