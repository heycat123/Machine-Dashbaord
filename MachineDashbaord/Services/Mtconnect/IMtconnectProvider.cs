namespace MachineDashbaord.Services.Mtconnect;

// MachineDashbaord/Services/Mtconnect/IMtconnectProvider.cs
public record SimpleStreamSnapshot(string DeviceName, string Execution, string Program, DateTime TimestampUtc, string Source, string RawXml);

public interface IMtconnectProvider
{
    Task<SimpleStreamSnapshot?> GetSnapshotAsync(string urlOrPath, CancellationToken ct);
}