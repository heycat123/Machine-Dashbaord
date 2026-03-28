// Services/ProbeProgramMonitor.cs
using MachineDashbaord.Data;
using MachineDashbaord.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MachineDashbaord.Services;

/// <summary>
/// Background service that monitors machines to ensure a specific 'probe' program 
/// has been executed within a required time window.
/// If a machine is running but the probe program is overdue, it sends an email alert.
/// </summary>
public class ProbeProgramMonitor : BackgroundService
{
    private readonly ILogger<ProbeProgramMonitor> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly List<MachineConfig> _machines;
    private readonly TimeSpan _window;    // how far back the probe must be seen
    private readonly TimeSpan _checkEvery; // how often we check

    public ProbeProgramMonitor(
        ILogger<ProbeProgramMonitor> logger,
        IServiceScopeFactory scopeFactory,
        IConfiguration cfg)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;

        _machines = cfg.GetSection("Machines").Get<List<MachineConfig>>() ?? new();

        // Check every 12h by default, and require a run within 12h
        var hours = Math.Max(1, cfg.GetValue<int>("ProbeCheckIntervalMinutes", 720));
        _checkEvery = TimeSpan.FromMinutes(hours);
        _window = TimeSpan.FromMinutes(hours);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Run once immediately, then on the cadence
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await CheckAsync(stoppingToken); }
            catch (Exception ex) { _logger.LogError(ex, "ProbeProgramMonitor failed"); }

            try { await Task.Delay(_checkEvery, stoppingToken); }
            catch (TaskCanceledException) { }
        }
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var email = scope.ServiceProvider.GetRequiredService<EmailSubscriptionService>();

        var cutoff = DateTime.UtcNow - _window;
        _logger.LogInformation("Probe monitor: require run since {Cutoff:O}", cutoff);

        foreach (var m in _machines)
        {
            if (string.IsNullOrWhiteSpace(m.ProbeProgram)) continue;

            var target = m.ProbeProgram!;
            var lastProbe = await db.MachineProgramRuns
                .Where(r => r.MachineIdentifier == m.Id && r.ProgramName == target)
                .OrderByDescending(r => r.RunStartTime)
                .FirstOrDefaultAsync(ct);
            var lastProgram = await db.MachineProgramRuns
                .Where(r => r.MachineIdentifier == m.Id)
                .OrderByDescending(r => r.RunStartTime)
                .FirstOrDefaultAsync(ct);
            
            var wasMachineRunning = (lastProgram != null && lastProgram.RunStartTime  >= cutoff);
            var wasProbeSkipped = (lastProbe == null || lastProbe.RunStartTime < cutoff);
            var needsAlert = wasProbeSkipped && wasMachineRunning;

            _logger.LogInformation("Probe check: {Id} needs {Prog}. Last Probe={Last}, Last Program={Last program} Was machine running={machineRun}, was probe skipped={probe} -> Alert={Alert}",
                m.Id, target, lastProbe?.RunStartTime.ToString("O") ?? "(never)", lastProgram?.RunStartTime.ToString("O") ?? "(never)",wasMachineRunning ,wasProbeSkipped, needsAlert);

            if (!needsAlert) continue;

            var subject = $"Probe overdue: {m.Id} missing {target} in last {_window.TotalHours:0}h";
            var body =
                $@"Machine: {m.Id}
                Required probe program: {target}
                Last run: {(lastProbe == null ? "NEVER" : lastProbe.RunStartTime.ToString("O"))}
                Checked: {DateTime.UtcNow:O}";

            await email.NotifySubscribersAsync(subject, body, ct);
        }
    }
}
