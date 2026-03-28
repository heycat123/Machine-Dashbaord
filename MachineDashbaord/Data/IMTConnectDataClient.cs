namespace MachineDashbaord.Data;

// Define IMTConnectDataClient.cs (e.g., in a new project called MyApp.Core)
using MTConnect.Streams;

public interface IMTConnectDataClient
{
    // The contract: Get the current stream document asynchronously.
    Task<IStreamsResponseDocument> GetCurrentDocumentAsync();
}