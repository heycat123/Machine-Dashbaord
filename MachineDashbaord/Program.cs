using MachineDashbaord.Components;
using MachineDashbaord.Services;
using MachineDashbaord.Workers;
using MachineDashbaord.Data;
using MachineDashbaord.Models;
using MachineDashbaord.Services.Mtconnect;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Data.Common;
using Microsoft.Extensions.Hosting.WindowsServices;

// Host & roots (service-safe)
// Pick the correct content root up front
var isWindowsService = WindowsServiceHelpers.IsWindowsService();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = isWindowsService
        ? AppContext.BaseDirectory        // published/service: wwwroot lives next to exe
        : Directory.GetCurrentDirectory(),// IDE/debug: wwwroot lives in project folder
    WebRootPath = "wwwroot"
});

builder.WebHost
    .UseWebRoot("wwwroot")
    .ConfigureKestrel(o => o.ListenAnyIP(5057));

// Config
builder.Configuration.AddJsonFile("machines.json", optional: true, reloadOnChange: true);
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
builder.WebHost.UseStaticWebAssets();
// UI
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

// Logging
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.SetMinimumLevel(LogLevel.Information);

//Resources
if (builder.Environment.IsDevelopment())
{
    builder.WebHost.UseStaticWebAssets();
}

// ---------- DB CONFIG (provider-agnostic) ----------
var appRootPath = builder.Environment.ContentRootPath;
var dbFileName  = "MachineDashboard.db";
var dbPath      = Path.Join(appRootPath, dbFileName);

var dbSection = builder.Configuration.GetSection("Database");
var provider  = dbSection.GetValue("Provider", "Sqlite");

builder.Services.AddDbContextPool<ApplicationDbContext>(options =>
{
    if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
    {
        var sqlServerCs = dbSection.GetValue<string>("ConnectionString")
            ?? "Server=.;Database=MachineDashboard;Trusted_Connection=True;TrustServerCertificate=True;";

        options.UseSqlServer(sqlServerCs, sql =>
        {
            sql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null);
            sql.CommandTimeout(30);
            sql.MaxBatchSize(100);
        });
    }
    else
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 30
        };
        options.UseSqlite(csb.ConnectionString, sqlite => sqlite.CommandTimeout(30));
    }

    options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
});

// Repos/Services
builder.Services.AddScoped<ISubscriberRepository, SubscriberRepository>();
builder.Services.AddScoped<EmailSubscriptionService>();

// Workers
builder.Services.AddSingleton<IMtconnectProvider, MtconnectCombinedProvider>(); // dev
// builder.Services.AddSingleton<IMtconnectProvider, MtconnectLiveProvider>(); // prod
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<DataCollectorService>();
builder.Services.AddHostedService<ProbeProgramMonitor>();
builder.Services.AddHostedService<StartupEmailNotifier>();

var app = builder.Build();

// -------- Robust DB migrate with retries --------
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbStartup");
    var db     = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

    const int maxRetries = 5;
    var delay = TimeSpan.FromSeconds(1);

    for (var attempt = 1; attempt <= maxRetries; attempt++)
    {
        try
        {
            await db.Database.MigrateAsync();
            var applied = (await db.Database.GetAppliedMigrationsAsync()).Count();
            var pending = (await db.Database.GetPendingMigrationsAsync()).Count();
            logger.LogInformation("DB ready. Applied {Applied}, Pending {Pending}.", applied, pending);
            break;
        }
        catch (DbException ex) when (attempt < maxRetries)
        {
            logger.LogWarning(ex, "DB migrate failed ({Attempt}/{Max}). Retrying in {Delay}…",
                attempt, maxRetries, delay);
            await Task.Delay(delay);
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 15));
        }
        catch (Exception ex) when (attempt < maxRetries)
        {
            logger.LogWarning(ex, "DB migrate unexpected error ({Attempt}/{Max}). Retrying in {Delay}…",
                attempt, maxRetries, delay);
            await Task.Delay(delay);
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 15));
        }
    }
}
// -----------------------------------------------

// Helpful logs
app.Logger.LogInformation("Environment: {Env}", app.Environment.EnvironmentName);
if (!string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
    app.Logger.LogInformation("SQLite path: {Db}", dbPath);
else
    app.Logger.LogInformation("DB Provider: SQL Server");

// Pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.MapStaticAssets();
app.UseAntiforgery();

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
