using System.IO.Compression;
using OpenRA;

if (args.Length == 3 && (args[0] is "--chrome-only" or "--chrome-runtime"))
{
    using var fixture = ZipFile.OpenRead(args[1]);
    Environment.ExitCode = ChromeAssetAudit.Run(fixture, args[2], args[0] == "--chrome-runtime") ? 0 : 1;
    return;
}

// Read the shipped bytes with the engine parser, without requiring retail assets.
using var apk = ZipFile.OpenRead(args.Single());
var files = new Dictionary<string, List<MiniYamlNode>>();
foreach (var entry in apk.Entries.Where(e => e.FullName.StartsWith("assets/runtime/", StringComparison.Ordinal) && e.FullName.EndsWith(".yaml", StringComparison.Ordinal)))
{
    using var stream = entry.Open();
    var nodes = MiniYaml.FromStream(stream, entry.FullName);
    files.Add(entry.FullName, nodes);
}
if (!files.TryGetValue("assets/runtime/mods/ra2/mod.yaml", out var gameManifest)
    || !gameManifest.Any(n => n.Key == "Rules" && n.Value.Nodes.Length > 0)
    || !gameManifest.Any(n => n.Key == "Weapons" && n.Value.Nodes.Length > 0))
    throw new InvalidDataException("APK is missing the game manifest, Rules or Weapons.");
foreach (var manifest in files.Where(f => f.Key.EndsWith("/mod.yaml", StringComparison.Ordinal)))
{
    var aliases = new Dictionary<string, string>();
    foreach (var packages in manifest.Value.Where(n => n.Key == "FileSystem").SelectMany(n => n.Value.Nodes)
        .Where(n => n.Key is "Packages" or "SystemPackages"))
        foreach (var package in packages.Value.Nodes.Where(n => !string.IsNullOrEmpty(n.Value.Value)))
        {
            if (package.Key.StartsWith("^EngineDir|", StringComparison.Ordinal))
                aliases[package.Value.Value] = "assets/runtime/engine/" + package.Key[11..];
            else if (package.Key.StartsWith('$'))
                aliases[package.Value.Value] = "assets/runtime/mods/" + package.Key[1..];
        }
    foreach (var section in manifest.Value.Where(n => n.Key is "Rules" or "Weapons" or "Sequences" or "Voices" or "Notifications" or "Music" or "Chrome"))
    {
        var sources = section.Value.Nodes.Select(n => {
            var parts = n.Key.Split('|', 2);
            if (parts.Length != 2)
                throw new InvalidDataException($"Unsupported reference: {n.Key}");
            return (IReadOnlyCollection<MiniYamlNode>)files[aliases[parts[0]] + "/" + parts[1]];
        });
        var merged = MiniYaml.Merge(sources);
        if (manifest.Key == "assets/runtime/mods/ra2/mod.yaml" && section.Key == "Rules")
        {
            // Validate effective inheritance in the shipped APK, not merely source text.
            foreach (var actor in new[] { "cleg", "civan", "ccomand", "e1", "ivan", "ghost", "ptroop" })
            {
                var panel = merged.Single(n => n.Key == actor).Value.NodeWithKey("ChronoshiftableWithSpriteEffect").Value;
                var chrono = actor is "cleg" or "civan" or "ccomand";
                if (bool.Parse(panel.NodeWithKey("ExplodeInstead").Value.Value) == chrono)
                    throw new InvalidDataException($"Invalid Chronosphere survival rule for {actor}");
                if (chrono && bool.Parse(panel.NodeWithKey("ReturnToOrigin").Value.Value))
                    throw new InvalidDataException($"Unexpected Chronosphere return for {actor}");
            }
        }
        Console.WriteLine($"Merged {manifest.Key}: {section.Key}");
    }
}
Console.WriteLine($"Validated {files.Count} packaged MiniYaml files.");
if (!ChromeAssetAudit.Run(apk, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args.Single()))!, "chrome-resource-audit.json"), true, args.Single()))
{
    Console.Error.WriteLine("Final APK Chrome resource gate failed; see chrome-resource-audit.json");
    Environment.ExitCode = 1;
}
