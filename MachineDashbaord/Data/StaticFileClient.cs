namespace MachineDashbaord.Data;

using MTConnect.Streams;
using MTConnect.Http;
using MTConnect.Formatters;
using System.IO;
using System.Threading.Tasks;

public class StaticFileClient : IMTConnectDataClient
{
    private readonly string _filePath;

    public StaticFileClient(string filePath)
    {
        _filePath = filePath;
    }

    public async Task<IStreamsResponseDocument> GetCurrentDocumentAsync()
    {
        // 1. Read the XML content from the file system (async)
        string xmlContent = await File.ReadAllTextAsync(_filePath);

        // 2. Parse synchronously (no await needed)
        var result = ResponseDocumentFormatter.CreateStreamsResponseDocument(
            xmlContent, 
            null  // Auto-detect Mtconnect version
        );

        // 3. Check if parsing was successful and return the document
        if (result.Success && result.Content != null)
        {
            return result.Content;
        }

        // 4. Handle parsing failure
        throw new InvalidOperationException(
            $"Failed to parse Mtconnect XML from {_filePath}. Errors: {string.Join(", ", result.Errors ?? new List<string>())}"
        );
    }
}