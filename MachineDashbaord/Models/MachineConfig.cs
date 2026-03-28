namespace MachineDashbaord.Models;

/// <summary>
/// Configuration model for a machine monitored via MTConnect.
/// Defines the connection details and expectations for monitoring.
/// </summary>
public class MachineConfig
{
    /// <summary>
    /// Unique identifier for the machine (e.g., "CNC_01").
    /// </summary>
    public string Id { get; set; } = "";

    /// <summary>
    /// The MTConnect Agent URL for live data (e.g., "http://192.168.1.10:5000/current").
    /// Used when <see cref="Source"/> is "Live".
    /// </summary>
    public string Url { get; set; } = "";

    /// <summary>
    /// The data source type. Possible values: "Live" or "File".
    /// </summary>
    public string? Source { get; set; }

    /// <summary>
    /// Local file path to an MTConnect XML snapshot.
    /// Used when <see cref="Source"/> is "File".
    /// </summary>
    public string? FilePath { get; set; }

    /// <summary>
    /// The name of the program that performs machine probing (e.g., "1011_1").
    /// The <see cref="MachineDashbaord.Services.ProbeProgramMonitor"/> uses this to verify periodic probing.
    /// </summary>
    public string? ProbeProgram { get; set; }

    /// <summary>
    /// The name of the MTConnect component containing the program name (e.g., "Path").
    /// </summary>
    public string? ProgramComponent { get; set; }

    /// <summary>
    /// The MTConnect DataItemId for the program (e.g., "program").
    /// </summary>
    public string? ProgramDataItemId { get; set; }

    /// <summary>
    /// Helper to determine if the source is a local file.
    /// </summary>
    public bool IsFile => string.Equals(Source, "File", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Id} [{(IsFile ? "File" : "Live")}]";
}
