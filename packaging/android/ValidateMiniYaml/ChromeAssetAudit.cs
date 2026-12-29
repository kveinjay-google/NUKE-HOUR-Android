using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Security.Cryptography;
using OpenRA;

// No GPU or retail assets required. Reads final APK bytes and engine-merged inheritance.
static class ChromeAssetAudit
{
    public static bool Run(ZipArchive apk, string report, bool requireRuntimeFamilies, string apkPath = null)
    {
        var errors = new List<string>();
        var count = 0; var regions = 0; var textures = new HashSet<string>();
        try
        {
            using var source = apk.GetEntry("assets/runtime/mods/ra2/chrome.yaml")?.Open()
                ?? throw new InvalidDataException("Missing Chrome definitions");
            var merged = MiniYaml.Merge(new[] { MiniYaml.FromStream(source, "chrome.yaml") });
            var collections = merged.Where(n => !n.Key.StartsWith('^')).ToDictionary(n => n.Key, n => n.Value);
            if (requireRuntimeFamilies)
            {
                foreach (var faction in new[] { "allies", "soviets", "yuri" })
                {
                    foreach (var name in new[] { "generated-button-active-" + faction, "button-activation-light-" + faction,
                        "ios-quickbar-candidates-" + faction + "-v2", "commandbar-deselect-" + faction,
                        "mobile-quickbar-actions-" + faction + "-v6" })
                        if (!collections.ContainsKey(name)) errors.Add("Missing required runtime collection: " + name);
                    var active = "generated-button-active-" + faction;
                    if (collections.TryGetValue(active, out var value) &&
                        !value.Nodes.Any(n => n.Key == "Regions" && n.Value.Nodes.Any(r => r.Key == "auto-repair-normal")))
                        errors.Add("Missing required runtime region: " + active + "/auto-repair-normal");
                }
            }
            foreach (var (name, definition) in collections)
            {
                count++;
                foreach (var image in definition.Nodes.Where(n => n.Key is "Image" or "Image2x" or "Image3x"))
                {
                    var path = image.Value.Value;
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    var relative = path.Replace('\\', '/');
                    if (relative.StartsWith("ra2|", StringComparison.Ordinal)) relative = relative[4..];
                    else if (relative.Contains('|')) { errors.Add("Unsupported texture alias: " + path); continue; }
                    if (relative.Contains("..") || relative.StartsWith('/')) { errors.Add("Unsafe texture path: " + name); continue; }
                    var entry = new[] { "assets/runtime/mods/ra2/" + relative,
                        "assets/runtime/mods/ra2/uibits/" + relative,
                        "assets/runtime/engine/mods/common/" + relative,
                        "assets/runtime/engine/mods/common/uibits/" + relative }
                        .Select(apk.GetEntry).FirstOrDefault(e => e != null);
                    if (entry == null) { errors.Add("Missing texture: " + name + "/" + path); continue; }
                    textures.Add(entry.FullName);
                    using var stream = entry.Open();
                    var header = new byte[24]; stream.ReadExactly(header);
                    if (!header.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) ||
                        !header.AsSpan(12, 4).SequenceEqual("IHDR"u8)) { errors.Add("Invalid PNG header: " + path); continue; }
                    var width = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16,4));
                    var height = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20,4));
                    var density = image.Key == "Image3x" ? 3L : image.Key == "Image2x" ? 2L : 1L;
                    if (width <= 0 || height <= 0 || width > 32768 || height > 32768) { errors.Add("Invalid texture dimensions: " + path); continue; }
                    foreach (var region in definition.Nodes.Where(n => n.Key == "Regions").SelectMany(n => n.Value.Nodes))
                    {
                        regions++;
                        var v = region.Value.Value.Split(',').Select(s => long.Parse(s.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                        if (v.Length != 4) { errors.Add("Invalid region: " + name + "/" + region.Key); continue; }
                        // Negative width/height are legal sprite flips; the sampled rectangle still uses their absolute size.
                        if (v[0] < 0 || v[1] < 0 || (v[0] + Math.Abs(v[2])) * density > width || (v[1] + Math.Abs(v[3])) * density > height)
                            errors.Add("Out of bounds: " + name + "/" + region.Key + " in " + path);
                    }
                    var panel = definition.Nodes.FirstOrDefault(n => n.Key == "PanelRegion");
                    if (panel != null)
                    {
                        var v = panel.Value.Value.Split(',').Select(s => long.Parse(s.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                        if (v.Length != 8 || v.Any(x => x < 0) || (v[0]+v[2]+v[4]+v[6])*density > width || (v[1]+v[3]+v[5]+v[7])*density > height)
                            errors.Add("Out of bounds panel: " + name + " in " + path);
                    }
                }
            }
        }
        catch (Exception e) { errors.Add(e.GetType().Name + ": " + e.Message); }
        string apkSha256 = null;
        if (apkPath != null)
        {
            using var input = File.OpenRead(apkPath);
            apkSha256 = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        }
        var result = new { apkSha256, schemaVersion = 1, scope = "APK Chrome dependency and PNG metadata audit; not GPU or gameplay acceptance", passed = errors.Count == 0, collections = count, regionChecks = regions, textures = textures.Count, errors };
        File.WriteAllText(report, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(result));
        return errors.Count == 0;
    }
}
