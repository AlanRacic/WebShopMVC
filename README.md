# WebShopMVC

WebShopMVC is a .NET 10 e-commerce application built with ASP.NET Core MVC, EF Core and SQL Server. Customers can browse products, manage a cart and place orders. Administrators manage products, inventory and orders.

At checkout, the server recalculates the total using current prices and discounts. If two customers try to buy the last unit, only one order can succeed. The other customer can review the updated cart without leaving a partial order in the database.

[Checkout implementation](WebShopMVC/Services/Checkout.cs) · [Automated tests](WebShopMVC.Tests/CheckoutTests.cs) · [Run with Docker Compose](#running-with-docker-compose)

---

## Engineering Highlights

| Area | Implementation |
|---|---|
| Authentication | ASP.NET Core Identity with confirmed-account sign-in |
| Authorization | Role-based administration and customer order ownership checks |
| Product catalog | SQL-side filtering, sorting and pagination with deterministic ordering |
| Shopping cart | Session-backed cart with quantity validation and discount calculations |
| Order processing | A single EF Core transaction saves the order, line items and stock updates |
| Inventory management | Optimistic concurrency checks on stock, prices and discounts |
| Data modeling | One-to-many and many-to-many relationships with EF Core |
| Database management | Code-First migrations applied automatically at startup |
| Containerization | Docker Compose with a SQL Server readiness check and persistent storage |
| Automated tests | xUnit and SQLite in memory for checkout, rollback, concurrency and catalog queries |
| Development configuration | User Secrets, environment variables and development-only Admin initialization |

---

## Application Architecture

The application follows the ASP.NET Core MVC pattern and separates storefront, cart, administration and identity workflows.

| Component | Responsibility |
|---|---|
| [HomeController](WebShopMVC/Controllers/HomeController.cs) | Product catalog, checkout, order creation and customer order history |
| [CartController](WebShopMVC/Controllers/CartController.cs) | Shopping cart operations and quantity management |
| [Admin Area](WebShopMVC/Areas/Admin/Controllers) | Product, category, image, order and role administration |
| [ApplicationDbContext](WebShopMVC/Data/ApplicationDbContext.cs) | Entity Framework Core persistence and Identity integration |
| [ApplicationUser](WebShopMVC/Data/ApplicationUser.cs) | Extended Identity user model |
| [Session Extensions](WebShopMVC/Extensions/SessionExtensions.cs) | Session serialization and retrieval |
| [DevelopmentDataInitializer](WebShopMVC/Data/DevelopmentDataInitializer.cs) | Development Admin account and role initialization |

Controllers receive database and Identity services through ASP.NET Core dependency injection.

Administrative functionality is organized through ASP.NET Core Areas.

[View application configuration](WebShopMVC/Program.cs)

---

## Product Catalog

The storefront provides product browsing and discovery through Razor views.

### Features

- Product listings with images and category associations
- Individual product detail pages
- Category-based filtering
- Minimum and maximum price filtering
- Sorting by price or product name
- Pagination
- Product availability and discount information

Products are loaded together with their associated images and category relationships.

EF Core applies category and price filters, sorting and pagination in SQL before loading the requested page and its images. Product ID breaks ties so equally priced or named products have a consistent order. The default page size is 20 and the maximum is 100.

[View catalog implementation](WebShopMVC/Controllers/HomeController.cs) · [View product catalog](WebShopMVC/Views/Home/Product.cshtml)

---

## Shopping Cart

The shopping cart uses ASP.NET Core session storage to maintain cart state across browser requests.

Supported operations include:

- Adding products to the cart
- Removing products
- Updating quantities
- Checking available stock
- Calculating discounted line totals
- Validating cart contents before checkout

### Quantity validation

Requested quantities are compared with available product inventory.

When a requested quantity exceeds the available stock, the application adjusts it to the available quantity. Products without remaining stock are removed during cart validation.

Negative quantities are rejected during quantity updates.

### Discount calculation

The `CartItem` class calculates the discounted line total using decimal arithmetic.

```csharp
public decimal getTotal()
{
    return Quantity * Product.Price * (1.0m - Product.Discount / 100);
}
```

### Calculation example

| Product | Quantity | Unit price | Discount | Line total |
|---|---:|---:|---:|---:|
| Product A | 2 | €100.00 | 10% | €180.00 |
| Product B | 1 | €150.00 | 20% | €120.00 |
| Product C | 3 | €20.00 | 0% | €60.00 |
| **Cart total** | | | | **€360.00** |

[View cart controller](WebShopMVC/Controllers/CartController.cs) · [View calculation logic](WebShopMVC/Extensions/CartItem.cs)

---

## Checkout and Order Processing

Order submission requires an authenticated user and captures billing and shipping information.

Customers can provide separate shipping details or use the same address for billing and shipping.

### Order creation workflow

1. Load current prices, discounts and available quantities for the cart in one query.
2. Ask the customer to review the cart if pricing or requested quantities have changed.
3. Resolve the authenticated customer and validate billing and shipping details.
4. Calculate the discounted total on the server and round the sum to two decimal places.
5. Save the order, line items and stock adjustments in one EF Core transaction.
6. Clear the session cart and checkout details only after the save succeeds.

Price, discount and stock are optimistic concurrency tokens. If another request changes one of these values after validation, EF Core rolls back the checkout and the customer can review the cart again.

[View checkout logic](WebShopMVC/Services/Checkout.cs)

Order items retain the product identifier, quantity, unit price and discount recorded during checkout.

The checkout workflow covers local order placement without integration with an external payment provider.

### Order history

Authenticated customers can:

- View their own orders
- Inspect individual order details
- Review associated order items

The application filters order history by the authenticated user's identifier and checks ownership before displaying individual order details.

[View checkout implementation](WebShopMVC/Controllers/HomeController.cs) · [View checkout form](WebShopMVC/Views/Home/Order.cshtml)

---

## Inventory Management

Product inventory is connected to the order lifecycle.

### Order creation

When an order item is created, the ordered quantity is deducted from the corresponding product's available stock.

```csharp
prod.Quantity -= oi.Quantity;
```

### Order deletion

When an administrator deletes an order, the associated quantities are restored to product inventory.

```csharp
prod.Quantity += item.Quantity;
```

This connects customer purchasing workflows with administrative inventory management.

[View order administration](WebShopMVC/Areas/Admin/Controllers/OrderController.cs)

---

## Administration

Administrative functionality is implemented through a dedicated ASP.NET Core MVC Area.

Access is restricted through role-based authorization.

```csharp
[Area("Admin")]
[Authorize(Roles = "Admin")]
```

### Administrative modules

| Module | Responsibility |
|---|---|
| [Products](WebShopMVC/Areas/Admin/Controllers/ProductController.cs) | Product information, pricing, discounts and inventory |
| [Categories](WebShopMVC/Areas/Admin/Controllers/CategoryController.cs) | Product category management |
| [Product Categories](WebShopMVC/Areas/Admin/Controllers/ProductCategoryController.cs) | Product-to-category associations |
| [Images](WebShopMVC/Areas/Admin/Controllers/ImageController.cs) | Product image management |
| [Orders](WebShopMVC/Areas/Admin/Controllers/OrderController.cs) | Order administration and inventory restoration |
| [Order Items](WebShopMVC/Areas/Admin/Controllers/OrderItemController.cs) | Individual order item management |
| [Identity Roles](WebShopMVC/Areas/Admin/Controllers/UserAdministrationController.cs) | Identity role management |

---

## Authentication and Authorization

ASP.NET Core Identity provides account management and authentication backed by Entity Framework Core.

The application uses:

- An extended `ApplicationUser` model
- Confirmed-account sign-in
- Identity roles
- Role-based authorization for administrative controllers
- Authentication checks during order submission
- Customer-specific order history
- Ownership validation for individual order details

### Development Admin account

The application initializes an Admin account and role in the Development environment.

The initializer reads credentials through application configuration and ensures that the configured development account belongs to the Admin role.

Use dedicated local development credentials. When the configured password changes, the initializer can reset the corresponding development account password during startup.

[View Identity configuration](WebShopMVC/Program.cs) · [View development initializer](WebShopMVC/Data/DevelopmentDataInitializer.cs)

---

## Relational Data Model

The application uses Entity Framework Core Code-First with SQL Server.

| Entity | Responsibility |
|---|---|
| [Product](WebShopMVC/Models/Product.cs) | Product information, price, quantity and discount |
| [Category](WebShopMVC/Models/Category.cs) | Product classification |
| [ProductCategory](WebShopMVC/Models/ProductCategory.cs) | Many-to-many product and category associations |
| [Image](WebShopMVC/Models/Image.cs) | Product image information |
| [Order](WebShopMVC/Models/Order.cs) | Customer, billing, shipping and order information |
| [OrderItem](WebShopMVC/Models/OrderItem.cs) | Product, quantity, price and discount associated with an order |
| [ApplicationUser](WebShopMVC/Data/ApplicationUser.cs) | Customer identity and account information |

### Key relationships

- A product can belong to multiple categories.
- A category can contain multiple products.
- A product can have multiple images.
- A customer can place multiple orders.
- An order can contain multiple order items.
- Each order item references a product.

[View database context](WebShopMVC/Data/ApplicationDbContext.cs) · [View EF Core migrations](WebShopMVC/Data/Migrations)

---

## Database Initialization

The application applies EF Core migrations automatically during startup.

```csharp
await context.Database.MigrateAsync();
```

SQL Server connection resiliency is configured through `EnableRetryOnFailure()`.

After migrations complete, the development initializer runs when the application is operating in the Development environment.

Initialization failures are logged and cause application startup to fail, making configuration and database initialization problems visible during development.

---

## Running with Docker Compose

Docker Compose provides the web application and SQL Server environment without requiring a separate local SQL Server installation.

### Prerequisites

- Docker Desktop or Docker Engine with Docker Compose
- Linux container support
- Git

### 1. Clone the repository

```bash
git clone https://github.com/AlanRacic/WebShopMVC.git
cd WebShopMVC
```

### 2. Configure environment variables

Copy `.env.example` to `.env` in the repository root.

PowerShell:

```powershell
Copy-Item .env.example .env
```

Bash:

```bash
cp .env.example .env
```

Replace the placeholder values in `.env` with dedicated local development credentials.

| Variable | Purpose |
|---|---|
| `SQL_SA_PASSWORD` | SQL Server administrator password |
| `DEVELOPMENT_ADMIN_EMAIL` | Development application Admin email |
| `DEVELOPMENT_ADMIN_PASSWORD` | Development application Admin password |

Use distinct passwords that satisfy the respective SQL Server and ASP.NET Core Identity password requirements.

The `.env` file is excluded from Git and the Docker build context.

### 3. Start the application

```bash
docker compose up --build
```

Docker Compose waits for SQL Server to pass a `SELECT 1` health check before starting the web application. The application then applies EF Core migrations and initializes the development Admin account. Open the storefront once the application logs show `Now listening on`.

### 4. Access the services

| Service | Address |
|---|---|
| Web application | `http://localhost:8080` |
| Product catalog | `http://localhost:8080/Home/Product` |
| Shopping cart | `http://localhost:8080/Cart` |
| SQL Server host connection | `localhost,14333` |

### 5. Explore the application

1. Sign in using the configured development Admin account.
2. Create a product category.
3. Create a product with a price, available quantity and discount.
4. Associate the product with the category.
5. Open the storefront and add the product to the cart.
6. Update the requested quantity and review the calculated total.
7. Complete the checkout form and submit an order.
8. Review the order and inspect the resulting inventory changes.

### 6. Stop the environment

```bash
docker compose down
```

The SQL Server data is retained in a named Docker volume across normal container restarts and recreation.

[View Docker Compose configuration](docker-compose.yml) · [View Dockerfile](WebShopMVC/Dockerfile) · [View environment template](.env.example)

---

## Running with Visual Studio or the .NET CLI

### Prerequisites

- .NET 10 SDK
- SQL Server or SQL Server Express
- Trusted ASP.NET Core HTTPS development certificate
- Visual Studio 2026 or another compatible development environment (optional)

### 1. Configure SQL Server

Review `ConnectionStrings:DefaultConnection` in `WebShopMVC/appsettings.json`.

The default local configuration targets SQL Server Express. Adjust the connection string if using another SQL Server instance.

### 2. Configure development credentials

In Visual Studio, right-click the `WebShopMVC` project and select **Manage User Secrets**.

Add the following configuration using your own local credentials.

```json
{
  "DevelopmentAdmin": {
    "Email": "admin@example.com",
    "Password": "REPLACE_WITH_A_STRONG_LOCAL_PASSWORD"
  }
}
```

Replace the password placeholder before starting the application.

### 3. Restore dependencies

From the repository root, run:

```bash
dotnet restore
```

### 4. Start the application

```bash
dotnet run --project WebShopMVC/WebShopMVC.csproj --launch-profile https
```

Default development addresses:

| Protocol | Address |
|---|---|
| HTTPS | `https://localhost:7002` |
| HTTP | `http://localhost:5036` |

Database migrations are applied automatically during startup.

---

## Automated Tests

Run the tests from the repository root with the .NET 10 SDK.

```bash
dotnet test WebShopMVC.Tests/WebShopMVC.Tests.csproj
```

The xUnit suite uses a fresh in-memory SQLite database per test. It covers discounted totals, stock conflicts between two checkouts, rollback of multi-item orders, invalid carts, admin edits and catalog pagination. A separate check compares the SQL Server model with the EF Core migration snapshot without connecting to a server.

For SQL Server and browser verification, use the Docker Compose workflow above.

## Technology Stack

| Area | Technologies |
|---|---|
| Language | C# |
| Framework | .NET 10, ASP.NET Core MVC |
| Authentication | ASP.NET Core Identity |
| Authorization | Identity roles, role-based authorization, resource ownership checks |
| Data access | Entity Framework Core, LINQ |
| Database | SQL Server, Code-First migrations |
| State management | ASP.NET Core Session, JSON serialization |
| Presentation | Razor, Bootstrap |
| Testing | xUnit, EF Core SQLite (in memory) |
| Containerization | Docker, Docker Compose, SQL Server 2022 |
| Configuration | User Secrets, environment variables, ASP.NET Core configuration |

---

## Design Scope

WebShopMVC demonstrates how product management, shopping cart state, customer authentication, order processing and inventory management interact within a single ASP.NET Core MVC application.

MVC controllers handle requests and query EF Core directly. The `Checkout` class validates the session cart and saves the order and inventory changes together.

Docker Compose supports reproducible local development with automatic database initialization and configurable development credentials.

---

## License

This project is licensed under the [MIT License](LICENSE).
