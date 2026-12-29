using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace OpenRA.Android;

// Native UI inventory reads only the directories mounted by the mod. It never
// loads a world or admits pending files, and is independent of the latest report.
internal static class AndroidInstalledMapCatalog
{
    internal sealed record Entry(string FileName, string Title, bool Campaign, bool Readable);
    internal const int MaximumMaps = 4096;
    const int MaximumMetadataBytes = 64 * 1024;

    internal static IReadOnlyList<Entry> Read(string supportPath, CancellationToken cancellation)
    {
        var entries = new List<Entry>();
        foreach (var folder in new[] { "nukehour-storage-v1", "nukehour-campaign-v1" })
        {
            var directory = Path.Combine(supportPath, "maps", "ra2", folder);
            if (!Directory.Exists(directory)) continue;
            foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                cancellation.ThrowIfCancellationRequested();
                if (entries.Count >= MaximumMaps) return entries;
                if (!Path.GetExtension(path).Equals(".oramap", StringComparison.OrdinalIgnoreCase) ||
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                var title = Path.GetFileNameWithoutExtension(path);
                var readable = false;
                try
                {
                    using var archive = ZipFile.OpenRead(path);
                    var metadata = archive.GetEntry("map.yaml");
                    if (metadata == null || metadata.Length > MaximumMetadataBytes) throw new InvalidDataException();
                    using var stream = metadata.Open();
                    using var bounded = new MemoryStream();
                    var buffer = new byte[4096];
                    int count;
                    while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (bounded.Length + count > MaximumMetadataBytes) throw new InvalidDataException();
                        bounded.Write(buffer, 0, count);
                    }
                    bounded.Position = 0;
                    var nodes = MiniYaml.FromStream(bounded, "map.yaml");
                    var label = nodes.FirstOrDefault(node => node.Key == "Title")?.Value.Value;
                    if (!string.IsNullOrWhiteSpace(label)) title = label;
                    readable = true;
                }
                catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException || error is YamlException)
                {
                    // Keep unreadable installed packages visible for diagnosis.
                }
                entries.Add(new Entry(Path.GetFileName(path), title, folder == "nukehour-campaign-v1", readable));
            }
        }
        return entries.OrderBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}
