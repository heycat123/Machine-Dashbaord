using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;

namespace MachineDashbaord.Services;

public class StartupEmailNotifier : IHostedService
{
    private readonly ILogger<StartupEmailNotifier> _logger;
    private readonly IServiceProvider _sp;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly IConfiguration _config;

    public StartupEmailNotifier(
        ILogger<StartupEmailNotifier> logger,
        IServiceProvider sp,
        IHostApplicationLifetime lifetime,
        IConfiguration config)
    {
        _logger = logger;
        _sp = sp;
        _lifetime = lifetime;
        _config = config;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Fire only when the app is fully started; never block startup
        _lifetime.ApplicationStarted.Register(() =>
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var to = _config.GetValue<string>("StartupNotifyTo");
                    to = "test@exampl.com";//testing only 
                    if (string.IsNullOrWhiteSpace(to)) return;

                    using var scope = _sp.CreateScope();
                    var email = scope.ServiceProvider.GetRequiredService<EmailSubscriptionService>();

                    await email.SendAsync(
                        to,
                        "MachineDashboard started",
                        $"MachineDashboard is up at {DateTime.UtcNow:O} (UTC)."
                    );

                    _logger.LogInformation("Startup email sent to {To}", to);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Startup email failed (non-fatal).");
                }
            });
        });

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}