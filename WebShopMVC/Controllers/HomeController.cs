using System.Diagnostics;
using WebShopMVC.Services;
using WebShopMVC.Data;
using WebShopMVC.Extensions;
using WebShopMVC.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using static System.Runtime.InteropServices.JavaScript.JSType;

using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Authorization;

namespace WebShopMVC.Controllers
{
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        public const string SessionKeyName = "_cart";

        public HomeController(ILogger<HomeController> logger, ApplicationDbContext context, UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager)
        {
            _logger = logger;
            _context = context;
            _userManager = userManager;
            _signInManager = signInManager;
        }

        public IActionResult Index(string message)
        {
            ViewBag.Message = message;
            return View();
        }

        public IActionResult Privacy()
        {
            return View();
        }

        public async Task<IActionResult> Product(int? categoryId, decimal? priceFrom, decimal? priceTo, string? sort, int? per_page, int? page)
        {
            var query = _context.Product.AsNoTracking();
            if (categoryId.HasValue)
                query = query.Where(p => p.ProductCategories.Any(c => c.CategoryId == categoryId.Value));
            if (priceFrom.HasValue) query = query.Where(p => p.Price >= priceFrom.Value);
            if (priceTo.HasValue) query = query.Where(p => p.Price <= priceTo.Value);

            int size = per_page is > 0 ? Math.Min(per_page.Value, 100) : 20;
            int pages = (int)Math.Ceiling(await query.CountAsync() / (decimal)size);
            int current = Math.Clamp(page ?? 1, 1, Math.Max(1, pages));
            var ordered = sort switch
            {
                "Price High to Low" => query.OrderByDescending(p => p.Price).ThenBy(p => p.Id),
                "Price Low to High" => query.OrderBy(p => p.Price).ThenBy(p => p.Id),
                "Name A to Z" => query.OrderBy(p => p.Title).ThenBy(p => p.Id),
                "Name Z to A" => query.OrderByDescending(p => p.Title).ThenBy(p => p.Id),
                _ => query.OrderBy(p => p.Id)
            };

            ViewBag.NumberOfPages = pages;
            ViewBag.CurrentPage = current;
            ViewBag.Categories = await _context.Category.AsNoTracking().ToListAsync();
            return View(await ordered.Skip((current - 1) * size).Take(size).Include(p => p.Images).ToListAsync());
        }

        public IActionResult SingleProduct(int id)
        {
            var product = _context.Product.Find(id);
            if (product == null) return RedirectToAction(nameof(Product));

            product.Images = _context.Image.Where(i => i.ProductId == id).ToList();
            product.ProductCategories = _context.ProductCategory.Where(p => p.ProductId == id).ToList();
            foreach(var item in product.ProductCategories)
            {
                item.CategoryTitle = _context.Category.Find(item.CategoryId)?.Title ?? "Unavailable category";
            }

            return View(product);
        }

        private async Task<Checkout> PrepareCheckoutAsync()
        {
            var cart = HttpContext.Session.GetObjectFromJson<List<CartItem>>(SessionKeyName) ?? [];
            var checkout = await Checkout.PrepareAsync(_context, cart);
            if (checkout.Errors.Count > 0)
                HttpContext.Session.SetObjectAsJson(SessionKeyName, checkout.Items);
            return checkout;
        }

        public async Task<IActionResult> Order(List<string> errors)
        {
            var checkout = await PrepareCheckoutAsync();
            var cart = checkout.Items.ToList();
            var ids = cart.Select(i => i.Product.Id).ToArray();
            var images = await _context.Image.AsNoTracking().Where(i => ids.Contains(i.ProductId)).ToListAsync();
            foreach (var item in cart)
                item.Product.Images = images.Where(i => i.ProductId == item.Product.Id).ToList();

            if (cart.Count == 0) ViewBag.OrderButton = "disabled";
            ViewBag.TotalPrice = checkout.Total;
            ViewBag.Errors = errors.Concat(checkout.Errors).Distinct().ToList();
            ViewBag.Order = HttpContext.Session.GetObjectFromJson<Order>("OrderDetails") ?? new Order();
            return View(cart);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateOrder([Bind("BillingFirstName,BillingLastName,BillingEmail,BillingPhone,BillingAddress,BillingCity,BillingZIP,BillingCountry," +
            "ShippingFirstName,ShippingLastName,ShippingEmail,ShippingPhone,ShippingAddress,ShippingCity,ShippingZIP,ShippingCountry,Message")] Order order, string ShippingSameAsBilling)
        {
            HttpContext.Session.SetObjectAsJson("OrderDetails", order);
            var modelErrors = new List<string>();

            var checkout = await PrepareCheckoutAsync();
            if (checkout.Errors.Count > 0)
                return RedirectToAction(nameof(Order), new { errors = checkout.Errors });

            ModelState.Remove(nameof(order.Total));
            ModelState.Remove("ShippingSameAsBilling");
            ModelState.Remove("OrderItems");

            if (order.Message.IsNullOrEmpty()) order.Message = "";
            ModelState.Remove("Message");

            if (_signInManager.IsSignedIn(User))
            {
                var userid = _userManager.GetUserId(User);
                if (string.IsNullOrEmpty(userid))
                    return Challenge();

                order.UserId = userid;
                ModelState.Remove("UserId");
            }
            else 
            {
                modelErrors.Add("User : You have to be logged in to make an order!");
                return RedirectToAction(nameof(Order), new { errors = modelErrors });
            }

            if (ShippingSameAsBilling=="on")
            { 
                order.ShippingFirstName = order.BillingFirstName;
                ModelState.Remove("ShippingFirstName");
                order.ShippingLastName = order.BillingLastName;
                ModelState.Remove("ShippingLastName");
                order.ShippingEmail = order.BillingEmail;
                ModelState.Remove("ShippingEmail");
                order.ShippingPhone = order.BillingPhone;
                ModelState.Remove("ShippingPhone");
                order.ShippingAddress = order.BillingAddress;
                ModelState.Remove("ShippingAddress");
                order.ShippingCity = order.BillingCity;
                ModelState.Remove("ShippingCity");
                order.ShippingCountry = order.BillingCountry;
                ModelState.Remove("ShippingCountry");
                order.ShippingZIP = order.BillingZIP;
                ModelState.Remove("ShippingZIP");
            }

            if (ModelState.IsValid && modelErrors.Count==0)
            {
                try
                {
                    await checkout.SaveAsync(order);
                }
                catch (DbUpdateConcurrencyException)
                {
                    modelErrors.Add("Stock or pricing changed. Please review your cart and try again.");
                    return RedirectToAction(nameof(Order), new { errors = modelErrors });
                }

                HttpContext.Session.Remove(SessionKeyName);
                HttpContext.Session.Remove("OrderDetails");
                return RedirectToAction(nameof(Index), new { message = "Thank you for your order :)" });
            }
            else
            {
                foreach (var modelState in ModelState.Values)
                {
                    foreach (var modelError in modelState.Errors)
                    {
                        modelErrors.Add(modelError.ErrorMessage);
                    }
                }
            }

            return RedirectToAction(nameof(Order), new { errors = modelErrors });
        }

        [Authorize]
        public IActionResult MyOrder()
        {
            var userid = _userManager.GetUserId(User);
            var orders = _context.Order.Where(o => o.UserId == userid);
            return View(orders);
        }

        [Authorize]
        public IActionResult MyOrderDetails(int id)
        {
            var order = _context.Order.Where(o => o.Id == id).FirstOrDefault();
            if (order == null)
            {
                return NotFound();
            }

            var userid = _userManager.GetUserId(User);

            if (order.UserId != userid)
            {
                return RedirectToAction(nameof(Index), new { message = "Not allowed to view orders that you did not make!" });
            }

            order.OrderItems = _context.OrderItem.Where(o => o.OrderId == order.Id).ToList();
            foreach (var item in order.OrderItems)
            { 
                item.ProductTitle = _context.Product.Find(item.ProductId)?.Title ?? "Unavailable product";
            }

            return View(order);
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
