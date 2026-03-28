// Services/Mtconnect/MtconnectCombinedProvider.cs
using System.Xml.Linq;


namespace MachineDashbaord.Services.Mtconnect
{
    public sealed class MtconnectCombinedProvider : IMtconnectProvider
    {
        private readonly ILogger<MtconnectCombinedProvider> _log;
        private readonly HttpClient _http;

        public MtconnectCombinedProvider(ILogger<MtconnectCombinedProvider> log)
        {
            _log = log;
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        }

        public async Task<SimpleStreamSnapshot?> GetSnapshotAsync(string urlOrPath, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(urlOrPath)) return null;

            // File: parse exactly like the working code
            if (LooksLikeFile(urlOrPath) && File.Exists(urlOrPath))
                return ParseFile(urlOrPath);

            // Live: GET xml -> parse with the same logic
            return await DownloadAndParseAsync(urlOrPath, ct);
        }

        private static bool LooksLikeFile(string s) =>
            s.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
            s.Contains(Path.DirectorySeparatorChar) ||
            s.Contains(Path.AltDirectorySeparatorChar) ||
            s.Contains(":\\");

        private async Task<SimpleStreamSnapshot?> DownloadAndParseAsync(string url, CancellationToken ct)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                // Be explicit (harmless if ignored)
                req.Headers.Accept.ParseAdd("application/xml");
                req.Headers.Accept.ParseAdd("text/xml");

                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

                /*var contentType = resp.Content.Headers.ContentType?.MediaType ?? "(none)";
                var contentLen  = resp.Content.Headers.ContentLength?.ToString() ?? "(unknown)";
                _log.LogInformation("MTConnect[{Url}] HTTP {Code} Content-Type={CT} Content-Length={Len}",
                    url, (int)resp.StatusCode, contentType, contentLen);*/

                if (!resp.IsSuccessStatusCode)
                {
                    var previewErr = await SafePreviewAsync(resp, ct, 200);
                    _log.LogWarning("MTConnect[{Url}] Non-success. Preview: {Preview}", url, previewErr);
                    return null;
                }

                // Read body to string so we can log a short head preview, then parse with the SAME LINQ-to-XML.
                var text = await resp.Content.ReadAsStringAsync(ct);
                //_log.LogInformation("MTConnect[{Url}] Body starts with: {Head}", url, Head(text, 200));

                using var sr = new StringReader(text);
                return ParseXmlTextReader(sr, url, text);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "MTConnect[{Url}] HTTP download failed.", url);
                return null;
            }
        }

        private static string Head(string s, int max)
        {
            var take = Math.Min(max, s.Length);
            // keep it one line
            return new string(s.AsSpan(0, take))
                .Replace("\r", " ")
                .Replace("\n", " ");
        }

        private static async Task<string> SafePreviewAsync(HttpResponseMessage resp, CancellationToken ct, int maxChars)
        {
            try
            {
                var t = await resp.Content.ReadAsStringAsync(ct);
                return Head(t, maxChars);
            }
            catch
            {
                return "(no preview)";
            }
        }

        // === Your parser logic, reused for both file + live ===

        private SimpleStreamSnapshot? ParseFile(string xmlPath)
        {
            try
            {
                var text = File.ReadAllText(xmlPath);
                using var sr = new StringReader(text);
                return ParseXmlTextReader(sr, xmlPath, text);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "MTConnect file parse failed: {Path}", xmlPath);
                return null;
            }
        }

        // Parse from a TextReader (used by live string body)
        private SimpleStreamSnapshot? ParseXmlTextReader(TextReader reader, string sourceLabel, string rawXml)
        {
            try
            {
                var x = XDocument.Load(reader);
                return ParseLoadedXDoc(x, sourceLabel, rawXml);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "MTConnect[{Src}] XML parse failed (TextReader).", sourceLabel);
                return null;
            }
        }

        // Parse from a Stream (used by file path)
        private SimpleStreamSnapshot? ParseXmlStream(Stream xml, string sourceLabel)
        {
            try
            {
                var x = XDocument.Load(xml);
                return ParseLoadedXDoc(x, sourceLabel, string.Empty);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "MTConnect[{Src}] XML parse failed (Stream).", sourceLabel);
                return null;
            }
        }

        // Single place that contains the exact LINQ-to-XML you already use
        private SimpleStreamSnapshot? ParseLoadedXDoc(XDocument x, string sourceLabel, string rawXml)
        {
            var root = x.Root;
            if (root is null) return null;

            XNamespace ns = root.Name.Namespace;

            // Streams root (or root if agent omits wrapper)
            var streams = root.Element(ns + "Streams") ?? root;

            var deviceStreams = streams.Elements(ns + "DeviceStream").ToList();

            // helper to enumerate component streams regardless of wrapper shape
            static IEnumerable<XElement> GetComponentStreams(XElement device, XNamespace nsLocal)
            {
                var withWrapper = device.Element(nsLocal + "ComponentStreams")?.Elements(nsLocal + "ComponentStream")
                                  ?? Enumerable.Empty<XElement>();
                var direct = device.Elements(nsLocal + "ComponentStream");
                return withWrapper.Concat(direct);
            }

            // Debug: list streams and whether each has Path/Execution
            foreach (var ds in deviceStreams)
            {
                var name = (string?)ds.Attribute("name") ?? "(null)";
                var comps = GetComponentStreams(ds, ns);
                var hasPath = comps.Any(cs => string.Equals((string?)cs.Attribute("component"), "Path", StringComparison.OrdinalIgnoreCase));
                var hasExec = comps.Any(cs =>
                    string.Equals((string?)cs.Attribute("component"), "Path", StringComparison.OrdinalIgnoreCase) &&
                    cs.Element(ns + "Events")?.Elements()
                      .Any(e => e.Name.LocalName.Equals("Execution", StringComparison.OrdinalIgnoreCase)) == true);
                _log.LogInformation("MTConnect[{Src}] Stream='{Name}' HasPath={HasPath} HasExec={HasExec}",
                    sourceLabel, name, hasPath, hasExec);
            }

            XElement? pickDevice(XElement d) =>
                GetComponentStreams(d, ns).FirstOrDefault(cs =>
                    string.Equals((string?)cs.Attribute("component"), "Path", StringComparison.OrdinalIgnoreCase) &&
                    cs.Element(ns + "Events")?.Elements()
                      .Any(e => e.Name.LocalName.Equals("Execution", StringComparison.OrdinalIgnoreCase)) == true
                ) is not null ? d : null;

            var device =
                deviceStreams.FirstOrDefault(d => string.Equals((string?)d.Attribute("name"), "Mazak", StringComparison.OrdinalIgnoreCase) && pickDevice(d) != null) ??
                deviceStreams.Select(pickDevice).FirstOrDefault(d => d is not null);

            var pickedName = (string?)device?.Attribute("name") ?? "(none)";
            _log.LogInformation("MTConnect[{Src}] Picked='{Picked}'", sourceLabel, pickedName);

            if (device is null) return null;

            var path = GetComponentStreams(device, ns).FirstOrDefault(cs =>
                string.Equals((string?)cs.Attribute("component"), "Path", StringComparison.OrdinalIgnoreCase));
            if (path is null) return null;

            var eventsEl = path.Element(ns + "Events");
            if (eventsEl is null) return null;

            var execEl = eventsEl.Elements()
                .FirstOrDefault(e => e.Name.LocalName.Equals("Execution", StringComparison.OrdinalIgnoreCase));
            if (execEl is null) return null;

            var progEl =
                eventsEl.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("Program", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string?)e.Attribute("subType"), "MAIN", StringComparison.OrdinalIgnoreCase))
                ?? eventsEl.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("Program", StringComparison.OrdinalIgnoreCase));

            string execVal = (execEl.Value ?? "UNAVAILABLE").Trim().ToUpperInvariant();
            string progVal = (progEl?.Value ?? "UNKNOWN_PROGRAM").Trim();

            DateTime ts = DateTime.UtcNow;
            var tsAttr = (string?)execEl.Attribute("timestamp");
            if (!string.IsNullOrWhiteSpace(tsAttr) && DateTime.TryParse(tsAttr, out var parsed))
                ts = parsed.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc) : parsed.ToUniversalTime();

            var deviceName = (string?)device.Attribute("name") ?? "UNKNOWN";
            return new SimpleStreamSnapshot(deviceName, execVal, progVal, ts, sourceLabel, rawXml);
        }
    }
}
