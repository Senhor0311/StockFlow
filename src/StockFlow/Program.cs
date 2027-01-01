using System.Net;
using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StockFlow;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
if (builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
    throw new InvalidOperationException("This demo uses its built-in loopback endpoint only.");
builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 5186));
var root = builder.Environment.ContentRootPath;
var testing = Guid.TryParse(builder.Configuration["StockFlow:TestId"], out var testId);
var folder = testing ? Path.Combine(Path.GetTempPath(), $"stockflow-test-{testId:N}") : Path.Combine(root, ".demo");
var dbPath = Path.Combine(folder, "stockflow.db");
var sample = Path.Combine(testing ? folder : Path.Combine(root, "Samples"), "catalogue.csv");
var demo = new DemoAccounts();
builder.Services.AddSingleton(demo);
builder.Services.AddSingleton(new SampleCatalogue(sample));
Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
var dbConnection = new SqliteConnectionStringBuilder { DataSource = dbPath, DefaultTimeout = 15, ForeignKeys = true };
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<CatalogueService>();
builder.Services.AddScoped<ItemService>();
builder.Services.AddScoped<InitialLoadService>();
builder.Services.AddScoped<StockQueries>();
builder.Services.AddScoped<StockLedger>();
builder.Services.AddScoped<LocationService>();
builder.Services.AddDbContext<StockDb>(options => options.UseSqlite(dbConnection.ToString()));
builder.Services.AddRazorPages();
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
builder.Services.AddServerSideBlazor(o => {
    o.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(2);
    o.JSInteropDefaultCallTimeout = TimeSpan.FromSeconds(35);
});
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Services.AddRateLimiter(limits =>
{
    limits.RejectionStatusCode = 429;
    limits.AddPolicy("sign-in", context =>
    {
        // Page loads and account switching must not use up the sign-in attempt budget.
        if (!HttpMethods.IsPost(context.Request.Method) ||
            context.Request.Query["handler"].ToString().Equals("Logout", StringComparison.OrdinalIgnoreCase))
            return RateLimitPartition.GetNoLimiter("sign-in-navigation");
        return RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 40, Window = TimeSpan.FromMinutes(1) });
    });
    limits.OnRejected = async (rejection, cancellation) =>
        await rejection.HttpContext.Response.WriteAsync("Too many sign-in attempts. Wait a minute and open Sign in again.", cancellation);
});
builder.Services.AddDataProtection().SetApplicationName("StockFlow.Demo");
builder.Services.Configure<KeyManagementOptions>(options => options.XmlRepository = new LocalKeyRepository());
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-Stock-CSRF";
    options.Cookie.Name = ".StockFlow.Csrf.Demo";
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = ".StockFlow.Demo";
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.LoginPath = "/SignIn";
    options.AccessDeniedPath = "/SignIn";
    options.SlidingExpiration = false;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.Events.OnValidatePrincipal = AccountService.ValidateSession;
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api")) context.Response.StatusCode = 401;
        else context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api")) context.Response.StatusCode = 403;
        else context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Permissions.Named, policy => policy.RequireRole(nameof(StaffRole.Manager), nameof(StaffRole.Staff)))
    .AddPolicy(Permissions.Review, policy => policy.RequireRole(nameof(StaffRole.Manager)))
    .AddPolicy(Permissions.Admin, policy => policy.RequireRole(nameof(StaffRole.Director)));

var app = builder.Build();
app.Use(async (context, next) =>
{
    if (!context.Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
        !(IPAddress.TryParse(context.Request.Host.Host.Trim('[', ']'), out var host) && IPAddress.IsLoopback(host)))
    {
        context.Response.StatusCode = 403;
        return;
    }
    var remote = context.Connection.RemoteIpAddress;
    if (remote is not null && !IPAddress.IsLoopback(remote))
    {
        context.Response.StatusCode = 403;
        return;
    }
    await next(context);
});

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = 500;
    await context.Response.WriteAsJsonAsync(new { error = "The request failed. Retry the same submission or check the movement log." });
}));
app.Use(async (ctx,next) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    await next();
});
app.MapStaticAssets();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
app.MapBlazorHub(options => options.CloseOnAuthenticationExpiration = true).RequireAuthorization();
StockApi.Map(app);
await using (var scope = app.Services.CreateAsyncScope())
{
    var services = scope.ServiceProvider;
    await StoreSetup.Initialize(services.GetRequiredService<StockDb>(),
        services.GetRequiredService<AccountService>(), demo,
        !testing || builder.Configuration["StockFlow:Examples"] == "true");
}
await app.RunAsync();

public partial class Program;

internal sealed class LocalKeyRepository : IXmlRepository
{
    private readonly ConcurrentBag<XElement> elements = [];

    public IReadOnlyCollection<XElement> GetAllElements() => elements.Select(element => new XElement(element)).ToArray();

    public void StoreElement(XElement element, string friendlyName) => elements.Add(new XElement(element));
}
