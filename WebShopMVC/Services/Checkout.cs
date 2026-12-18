using Microsoft.EntityFrameworkCore;
using WebShopMVC.Data;
using WebShopMVC.Extensions;
using WebShopMVC.Models;

namespace WebShopMVC.Services;

public sealed class Checkout
{
    private readonly ApplicationDbContext db;
    private readonly List<CartItem> items = [];
    public IReadOnlyList<CartItem> Items => items;
    public List<string> Errors { get; } = [];
    public decimal Total => decimal.Round(items.Sum(i => i.getTotal()), 2, MidpointRounding.AwayFromZero);

    private Checkout(ApplicationDbContext db) => this.db = db;

    public static async Task<Checkout> PrepareAsync(ApplicationDbContext db, List<CartItem> cart)
    {
        var checkout = new Checkout(db);
        var ids = cart.Select(i => i.Product.Id).Distinct().ToArray();
        var products = await db.Product.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

        foreach (var item in cart)
        {
            // Each product may appear only once. The database stores two decimal places.
            if (!products.Remove(item.Product.Id, out var product) || product.Quantity <= 0 ||
                item.Quantity <= 0 || decimal.Round(item.Quantity, 2) != item.Quantity ||
                product.Price < 0 || product.Discount is < 0 or > 100)
            {
                checkout.Errors.Add("An unavailable or invalid item was removed. Please review your cart.");
                continue;
            }

            if (product.Price != item.Product.Price || product.Discount != item.Product.Discount)
                checkout.Errors.Add($"Pricing changed for {product.Title}. Please review the total.");

            if (item.Quantity > product.Quantity)
                checkout.Errors.Add($"{product.Title} quantity was reduced to available stock.");

            checkout.items.Add(new CartItem { Product = product, Quantity = Math.Min(item.Quantity, product.Quantity) });
        }

        if (checkout.items.Count == 0) checkout.Errors.Add("Your cart is empty.");
        if (checkout.Total > 9999999.99m) checkout.Errors.Add("Order total exceeds the limit. Reduce the quantity.");
        return checkout;
    }

    public async Task SaveAsync(Order order)
    {
        if (Errors.Count != 0) throw new InvalidOperationException("The cart requires review.");

        order.Total = Total;
        order.OrderItems = items.Select(i => new OrderItem
        {
            ProductId = i.Product.Id,
            Quantity = i.Quantity,
            Price = i.Product.Price,
            Discount = i.Product.Discount
        }).ToList();

        foreach (var item in items) item.Product.Quantity -= item.Quantity;

        db.Order.Add(order);
        // EF saves the graph and tracked inventory changes in one transaction.
        await db.SaveChangesAsync();
    }
}
