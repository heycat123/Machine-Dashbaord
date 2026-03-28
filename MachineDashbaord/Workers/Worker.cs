namespace MachineDashbaord.Workers;

/// <summary>
/// A generic background worker that runs for the duration of the application lifetime.
/// This worker can be used for general-purpose periodic tasks or as a template for other services.
/// </summary>
public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;

    public Worker(ILogger<Worker> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Executes the background operation.
    /// </summary>
    /// <param name="stoppingToken">Triggered when the application host is performing a graceful shutdown.</param>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (_logger.IsEnabled(LogLevel.Information))
            {
                //_logger.LogInformation("Worker running at: {time}", DateTimeOffset.Now);
            }

            await Task.Delay(1000, stoppingToken);
        }
    }
}