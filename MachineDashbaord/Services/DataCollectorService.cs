// MachineDashbaord/Services/DataCollectorService.cs

using MachineDashbaord.Models;                 // MachineConfig
using MachineDashbaord.Data;                   // ApplicationDbContext
using MachineDashbaord.Services.Mtconnect;     // IMtconnectProvider + SimpleStreamSnapshot

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using System.Collections.Generic;
using System.Threading.Tasks;
using System.Threading;
using System;
using System.Xml.Linq;

namespace MachineDashbaord.Services
{
    /// <summary>
    /// Background service responsible for polling MTConnect agents and logging machine program runs.
    /// It maintains the state of active programs to detect transitions and calculate durations.
    /// </summary>
    public class DataCollectorService : BackgroundService
    {
        /// <summary>
        /// Tracks the current state of a machine's active program.
        /// </summary>
        private sealed class RunState
        {
            /// <summary>
            /// The name of the currently running program.
            /// </summary>
            public string Program { get; init; } = "UNKNOWN_PROGRAM";

            /// <summary>
            /// The timestamp (UTC) when the program was first detected as active.
            /// </summary>
            public DateTime StartUtc { get; init; }
        }

        private readonly Dictionary<string, RunState> _active =
            new(StringComparer.OrdinalIgnoreCase);

        private readonly ILogger<DataCollectorService> _logger;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IMtconnectProvider _mtc;     // provider seam
        private readonly List<MachineConfig> _machineConfigs;
        private readonly TimeSpan _pollingInterval;

        public DataCollectorService(
            ILogger<DataCollectorService> logger,
            IServiceScopeFactory scopeFactory,
            IConfiguration config,
            IMtconnectProvider mtc)
        {
            _logger = logger;
            _scopeFactory = scopeFactory;
            _mtc = mtc;

            _machineConfigs = config.GetSection("Machines").Get<List<MachineConfig>>() ?? new();

            int intervalSeconds = config.GetValue<int>("PollingIntervalSeconds", 10);
            _pollingInterval = TimeSpan.FromSeconds(intervalSeconds > 0 ? intervalSeconds : 10);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(_pollingInterval);

            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                _logger.LogInformation("Starting data collection at {time}", DateTimeOffset.Now);
                await CollectData(stoppingToken);
            }
        }

        private async Task CollectData(CancellationToken stoppingToken)
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            _logger.LogInformation("Collector init: {Count} machines, poll {Sec}s",
                _machineConfigs.Count, _pollingInterval.TotalSeconds);

            var toInsert = new List<MachineProgramRun>();

            foreach (var m in _machineConfigs)
            {
                try
                {
                    _logger.LogInformation("Machine: {Id} [{Source}] -> {Key}",
                        m.Id, m.Source ?? "Live",
                        m.Source?.Equals("File", StringComparison.OrdinalIgnoreCase) == true ? m.FilePath : m.Url);

                    // Choose source: FilePath if Source=="File", otherwise Url
                    var key = (m.Source?.Equals("File", StringComparison.OrdinalIgnoreCase) ?? false)
                        ? m.FilePath
                        : m.Url;

                    if (string.IsNullOrWhiteSpace(key))
                    {
                        _logger.LogWarning("Skipping {Id}: missing {Which}", m.Id,
                            (m.Source?.Equals("File", StringComparison.OrdinalIgnoreCase) ?? false) ? "FilePath" : "Url");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(m.Id))
                    {
                        _logger.LogWarning("Skipping row with missing Id. Key={Key}", key);
                        continue;
                    }

                    if (m.Source?.Equals("File", StringComparison.OrdinalIgnoreCase) ?? false)
                    {
                        var ok = System.IO.File.Exists(key!);
                        _logger.LogWarning("File.Exists({Key}) = {Ok}", key, ok);
                        if (!ok) continue;
                    }

                    var snap = await _mtc.GetSnapshotAsync(key!, stoppingToken);
                    if (snap is null)
                    {
                        _logger.LogWarning("No snapshot for {Id} from {Key} (Source={Source})",
                            m.Id, key, m.Source ?? "Live");
                        continue;
                    }

                    // Optional override: extract Program specifically from Path/Program[dataItemId=program] if configured
                    try
                    {
                        var component = string.IsNullOrWhiteSpace(m.ProgramComponent) ? "Path" : m.ProgramComponent.Trim();
                        var dataItemId = string.IsNullOrWhiteSpace(m.ProgramDataItemId) ? "program" : m.ProgramDataItemId.Trim();
                        var overridden = TryExtractProgramFromRaw(snap.RawXml, component, dataItemId);
                        if (!string.IsNullOrWhiteSpace(overridden) && !IsBlankOrUnavailable(overridden))
                        {
                            if (!string.Equals(overridden, snap.Program, StringComparison.Ordinal))
                            {
                                _logger.LogInformation("Overriding Program from RawXml selectors component='{Comp}', dataItemId='{Did}'. Was='{Old}', Now='{New}'",
                                    component, dataItemId, snap.Program, overridden);
                            }
                            snap = snap with { Program = overridden! };
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Program override extraction failed for {Id}", m.Id);
                    }

                    _logger.LogInformation("Snapshot {Id}: Exec={Exec} Program={Prog} Ts={Ts:O}",
                        m.Id, snap.Execution, snap.Program, snap.TimestampUtc);

                    // May return 0, 1, or 2 rows (on program switch we close + start)
                    var rows = FromSnapshot(snap, m.Id, out var why);

                    // If we are about to persist any row with an empty/unknown program, dump the full agent response for diagnostics
                    if (rows.Exists(r => string.IsNullOrWhiteSpace(r.ProgramName) || string.Equals(r.ProgramName, "UNKNOWN_PROGRAM", StringComparison.OrdinalIgnoreCase)))
                    {
                        try
                        {
                            var baseDir = AppContext.BaseDirectory;
                            var logsDir = System.IO.Path.Combine(baseDir, "Logs", "Mtconnect");
                            System.IO.Directory.CreateDirectory(logsDir);

                            var fileName = $"{m.Id}_{DateTime.UtcNow:yyyyMMdd_HHmmssfff}.xml";
                            var filePath = System.IO.Path.Combine(logsDir, fileName);

                            var payload = snap.RawXml ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(payload))
                            {
                                // Fallback: best-effort serialize minimal info
                                payload = $"<!-- Raw XML not captured by provider. Source={snap.Source} -->";
                            }

                            System.IO.File.WriteAllText(filePath, payload);
                            _logger.LogWarning("Wrote MTConnect raw response to {Path} because ProgramName was empty/unknown for machine {Id}", filePath, m.Id);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Failed to write MTConnect raw response log for machine {Id}", m.Id);
                        }
                    }

                    if (rows.Count > 0)
                    {
                        foreach (var run in rows)
                        {
                            _logger.LogInformation("DB write: {Machine} Program='{Program}' Start={Start:O} Dur={Dur}",
                                run.MachineIdentifier, run.ProgramName ?? "(null)", run.RunStartTime, run.RunDuration);
                            toInsert.Add(run);
                        }
                    }
                    else
                    {
                        _logger.LogDebug("No insert for {Id}: {Why}", m.Id, why ?? "unknown reason");
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to collect data for {Id}", m.Id);
                }
            }

            if (toInsert.Count > 0)
            {
                dbContext.MachineProgramRuns.AddRange(toInsert);
                await dbContext.SaveChangesAsync(stoppingToken);
                _logger.LogInformation("DB save completed. Inserted {Count} rows.", toInsert.Count);
            }
        }

        private static readonly HashSet<string> ActiveStates = new(StringComparer.OrdinalIgnoreCase)
            { "ACTIVE", "EXECUTING", "RUNNING" };

        private static readonly HashSet<string> EndStates = new(StringComparer.OrdinalIgnoreCase)
            { "READY", "STOPPED", "COMPLETE", "COMPLETED", "IDLE" };

        private static bool IsBlankOrUnavailable(string? s) =>
            string.IsNullOrWhiteSpace(s) || s.Equals("UNAVAILABLE", StringComparison.OrdinalIgnoreCase);

        // Extract Program value from raw MTConnect XML using specific selectors
        private static string? TryExtractProgramFromRaw(string? rawXml, string componentName, string dataItemId)
        {
            if (string.IsNullOrWhiteSpace(rawXml)) return null;
            try
            {
                var x = XDocument.Parse(rawXml);
                var root = x.Root;
                if (root is null) return null;

                // Find all DeviceStream elements regardless of namespace
                static IEnumerable<XElement> ElementsByLocal(XElement parent, string local)
                    => parent.Elements().Where(e => e.Name.LocalName.Equals(local, StringComparison.OrdinalIgnoreCase));

                var streams = ElementsByLocal(root, "Streams").FirstOrDefault() ?? root;
                var deviceStreams = ElementsByLocal(streams, "DeviceStream");

                // Helper to get component streams, handling optional ComponentStreams wrapper
                static IEnumerable<XElement> GetComponentStreams(XElement device)
                {
                    var wrapper = ElementsByLocal(device, "ComponentStreams").FirstOrDefault();
                    var fromWrapper = wrapper != null ? ElementsByLocal(wrapper, "ComponentStream") : Enumerable.Empty<XElement>();
                    var direct = ElementsByLocal(device, "ComponentStream");
                    return fromWrapper.Concat(direct);
                }

                foreach (var ds in deviceStreams)
                {
                    var comps = GetComponentStreams(ds);
                    foreach (var cs in comps)
                    {
                        var compAttr = (string?)cs.Attribute("component") ?? (string?)cs.Attribute("Component") ?? string.Empty;
                        if (!compAttr.Equals(componentName, StringComparison.OrdinalIgnoreCase)) continue;

                        var eventsEl = ElementsByLocal(cs, "Events").FirstOrDefault();
                        if (eventsEl is null) continue;

                        var programs = eventsEl.Elements().Where(e => e.Name.LocalName.Equals("Program", StringComparison.OrdinalIgnoreCase));
                        var match = programs.FirstOrDefault(p => string.Equals((string?)p.Attribute("dataItemId"), dataItemId, StringComparison.OrdinalIgnoreCase))
                                   ?? programs.FirstOrDefault();
                        var val = match?.Value?.Trim();
                        if (!string.IsNullOrWhiteSpace(val)) return val;
                    }
                }
            }
            catch
            {
                // ignore parse errors
            }
            return null;
        }

        /// <summary>
        /// Given the latest snapshot, returns 0..2 rows:
        /// - Program switch while ACTIVE: close old at Ts, start new at Ts (2 rows)
        /// - First ACTIVE seen: start row (1)
        /// - End state: close current (1)
        /// - Otherwise: none (0)
        /// </summary>
        private List<MachineProgramRun> FromSnapshot(SimpleStreamSnapshot snap, string machineId, out string? reason)
        {
            reason = null;

            var rows = new List<MachineProgramRun>();
            var id = string.IsNullOrWhiteSpace(machineId) ? "UNKNOWN_MACHINE" : machineId;

            var exec = (snap.Execution ?? "UNAVAILABLE").ToUpperInvariant();
            var execTs = snap.TimestampUtc == default ? DateTime.UtcNow : snap.TimestampUtc;

            // Never let program be blank
            var program = IsBlankOrUnavailable(snap.Program) ? null : snap.Program!.Trim();
            if (program is null)
                _logger.LogWarning("Program missing/UNAVAILABLE from agent for {Machine} at {Ts:O}. Exec={Exec}.",
                    id, execTs, exec);

            // === ACTIVE path ===
            if (ActiveStates.Contains(exec))
            {
                if (_active.TryGetValue(id, out var state))
                {
                    var effective = program ?? state.Program; // keep last known if blank this tick

                    // Program switch while still ACTIVE → close old, start new at execTs
                    if (!string.Equals(effective, state.Program, StringComparison.OrdinalIgnoreCase))
                    {
                        var endTs = execTs;
                        var dur = endTs - state.StartUtc;
                        if (dur < TimeSpan.Zero) dur = TimeSpan.Zero;

                        // end old
                        rows.Add(new MachineProgramRun
                        {
                            MachineIdentifier = id,
                            ProgramName = string.IsNullOrWhiteSpace(state.Program) ? "UNKNOWN_PROGRAM" : state.Program,
                            RunStartTime = state.StartUtc,
                            RunDuration = dur,
                            LogTime = DateTime.UtcNow
                        });

                        // start new
                        var newProg = string.IsNullOrWhiteSpace(effective) ? "UNKNOWN_PROGRAM" : effective;
                        _active[id] = new RunState { Program = newProg, StartUtc = endTs };

                        rows.Add(new MachineProgramRun
                        {
                            MachineIdentifier = id,
                            ProgramName = newProg,
                            RunStartTime = endTs,
                            RunDuration = TimeSpan.Zero,
                            LogTime = DateTime.UtcNow
                        });

                        return rows;
                    }

                    reason = "Already tracking ACTIVE run (same program)";
                    return rows; // none
                }
                else
                {
                    // first ACTIVE for this machine
                    var startProg = string.IsNullOrWhiteSpace(program) ? "UNKNOWN_PROGRAM" : program;
                    _active[id] = new RunState { Program = startProg, StartUtc = execTs };

                    rows.Add(new MachineProgramRun
                    {
                        MachineIdentifier = id,
                        ProgramName = startProg,
                        RunStartTime = execTs,
                        RunDuration = TimeSpan.Zero,
                        LogTime = DateTime.UtcNow
                    });
                    return rows;
                }
            }

            // === END path ===
            if (EndStates.Contains(exec))
            {
                if (_active.TryGetValue(id, out var state))
                {
                    _active.Remove(id);

                    var endTs = execTs;
                    var dur = endTs - state.StartUtc;
                    if (dur < TimeSpan.Zero) dur = TimeSpan.Zero;

                    rows.Add(new MachineProgramRun
                    {
                        MachineIdentifier = id,
                        ProgramName = string.IsNullOrWhiteSpace(state.Program) ? "UNKNOWN_PROGRAM" : state.Program,
                        RunStartTime = state.StartUtc,
                        RunDuration = dur,
                        LogTime = DateTime.UtcNow
                    });
                    return rows;
                }
                reason = "End state seen but no active start in memory";
                return rows; // none
            }

            reason = $"Ignored state '{exec}'";
            return rows; // none
        }
    }
}
