using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class ThirdPartyMapEngineAdmissionTest
	{
		[Test]
		public void InstalledRetailAssetsExerciseRealMapAdmissionAndManagedCodec()
		{
			var root = Environment.GetEnvironmentVariable("RA2_MAP_ADMISSION_ROOT");
			if (string.IsNullOrEmpty(root)) Assert.Ignore("Set RA2_MAP_ADMISSION_ROOT to run against user-owned installed retail assets.");
			Platform.OverrideEngineDir(Path.Combine(root, "engine"));
			Game.InitializeSettings(Arguments.Empty);
			Log.AddChannel("debug", null); Log.AddChannel("perf", null);
			var mods = new InstalledMods(new[] { Path.Combine(root, "engine", "mods"), Path.Combine(root, "mods") }, Array.Empty<string>());
			// NUnit references mod assemblies directly; reuse those identities instead of loading duplicate contexts.
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			foreach (var assembly in new[] { typeof(OpenRA.Mods.Common.Traits.MobileInfo).Assembly, typeof(LZOCompression).Assembly, typeof(ThirdPartyMapImporter).Assembly })
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			using var mod = new ModData(mods["ra2"], mods);
			Game.ModData = mod;
			if (mod.ModFiles.Exists("rulesmd.ini"))
			{
				var retailRules = new IniFile(mod.ModFiles.Open("rulesmd.ini"));
				TestContext.Progress.WriteLine("Retail overlays: " + string.Join(", ", retailRules.GetSection("OverlayTypes", true).Take(4).Select(p => p.Key + "=" + p.Value)));
			}
			var temp = Path.Combine(Path.GetTempPath(), "map-engine-admission-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
			try
			{
				var package = Path.Combine(temp, "fixture.oramap");
				using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
				{
					var yaml = File.ReadAllText(Path.Combine(root, "mods/ra2/maps/south-pacific/map.yaml"));
					yaml = yaml[..yaml.IndexOf("\nRules:", StringComparison.Ordinal)];
					// BPLN has a valid voxel model and RenderSprites for optional decorations,
					// but deliberately has no same-named 2D sprite image.
					yaml = yaml.Replace("Actors:\n", "Actors:\n\tVoxelAircraftAdmissionProbe: bpln\n\t\tOwner: Neutral\n\t\tLocation: 62,46\n", StringComparison.Ordinal);
					using (var writer = new StreamWriter(zip.CreateEntry("map.yaml").Open())) writer.Write(yaml);
					zip.CreateEntryFromFile(Path.Combine(root, "mods/ra2/maps/south-pacific/map.bin"), "map.bin");
				}
				var retail = mod.ModFiles.MountedPackages.First(p => RetailMapInstaller.IsMultiplayerArchive(p.Name));
				var entry = retail.Contents.First(p => new[] { ".map", ".mpr", ".yrm" }.Contains(Path.GetExtension(p).ToLowerInvariant()));
				var ini = new IniFile(retail.GetStream(entry));
				var packed = Convert.FromBase64String(string.Concat(ini.GetSection("IsoMapPack5").Select(kv => kv.Value)));
				var offset = 0; var blocks = 0;
				while (offset + 4 <= packed.Length)
				{
					var size = BitConverter.ToUInt16(packed, offset); var decodedSize = BitConverter.ToUInt16(packed, offset + 2); offset += 4;
					if (size == 0 && decodedSize == 0) break;
					var block = packed.Skip(offset).Take(size).ToArray();
					var safe = ThirdPartyMapCompression.DecodeLzoBlock(block, decodedSize);
					var expected = new byte[decodedSize]; uint actual = decodedSize;
					LZOCompression.DecodeInto(block, 0, size, expected, 0, ref actual);
					Assert.That(safe, Is.EqualTo(expected)); offset += size; blocks++;
				}
				Assert.That(blocks, Is.GreaterThan(0));
				TestContext.Progress.WriteLine($"Validated {blocks} real retail LZO blocks against the trusted retail decoder.");
				ThirdPartyMapAdmission.ValidatePackageStructure(package);
				ThirdPartyMapAdmission.ValidateEngineMap(mod, package);
				Directory.CreateDirectory(Path.Combine(temp, "Content"));
				Directory.CreateSymbolicLink(Path.Combine(temp, "Content", "ra2"), Path.Combine(Platform.SupportDir, "Content", "ra2"));
				var staged = ThirdPartyMapImporter.Stage(new[] { package }, temp);
				Assert.That(staged.Files.Single().Status, Is.EqualTo(ThirdPartyMapStatus.Pending));
				var admitted = ThirdPartyMapImporter.ProcessPending(mod, temp);
				Assert.That(admitted.Files.Single().Status, Is.EqualTo(ThirdPartyMapStatus.Accepted), admitted.Files.Single().Reason);
				Assert.That(ThirdPartyMapImporter.HasAccepted(temp), Is.True);
				Assert.That(ThirdPartyMapImporter.HasPending(temp), Is.False);
				Assert.That(File.Exists(staged.Files.Single().StagedPath), Is.False);
				var badPackage = Path.Combine(temp, "layered.oramap");
				using (var original = ZipFile.OpenRead(package))
				using (var bad = ZipFile.Open(badPackage, ZipArchiveMode.Create))
				{
					using (var reader = new StreamReader(original.GetEntry("map.yaml").Open()))
					using (var writer = new StreamWriter(bad.CreateEntry("map.yaml").Open()))
						writer.Write(reader.ReadToEnd() + "\n\tBadLayer: e1\n\t\tOwner: Neutral\n\t\tLocation: 48,0,255\n");
					using (var input = original.GetEntry("map.bin").Open()) using (var output = bad.CreateEntry("map.bin").Open()) input.CopyTo(output);
				}
				var invalidLayer = Assert.Throws<InvalidDataException>(() => ThirdPartyMapAdmission.ValidateEngineMap(mod, badPackage));
				Assert.That(invalidLayer.Message, Does.Contain("layer"));
				var stagedBad = ThirdPartyMapImporter.Stage(new[] { badPackage }, temp).Files.Single();
				var admissionRoot = Path.GetDirectoryName(ThirdPartyMapImporter.GetReportPath(temp));
				// A file occupying the receipt directory simulates terminal persistence failing.
				File.WriteAllText(Path.Combine(admissionRoot, "rejected"), "block receipt directory");
				Assert.DoesNotThrow(() => ThirdPartyMapImporter.ProcessPending(mod, temp));
				Assert.That(File.Exists(stagedBad.StagedPath), Is.True, "Keep retry payload when durable receipt cannot be saved.");
				Assert.That(File.Exists(Path.ChangeExtension(stagedBad.StagedPath, ".json")), Is.True);
				Assert.That(File.Exists(Path.Combine(temp, "maps/ra2/nukehour-storage-v1/third-party-" + stagedBad.Sha256 + ".oramap")), Is.False);
				File.Delete(Path.Combine(admissionRoot, "rejected"));
				File.WriteAllText(Path.Combine(admissionRoot, "pending", "corrupt.json"), "{\"SourceName\":\"corrupt\",\"Size\":0,\"Format\":\".oramap\",\"Sha256\":null,\"Status\":\"Pending\",\"Stage\":\"engine-pending\",\"Reason\":\"\",\"StagedPath\":\"\"}");
				Assert.DoesNotThrow(() => ThirdPartyMapImporter.ProcessPending(mod, temp));
				Assert.That(File.Exists(stagedBad.StagedPath), Is.False);
				Assert.That(ThirdPartyMapImporter.ReadLatestReport(temp).Files.Any(f => f.SourceName == "corrupt" && f.Status == ThirdPartyMapStatus.Rejected), Is.True);
				File.WriteAllText(stagedBad.StagedPath, "orphaned terminal payload");
				Assert.DoesNotThrow(() => ThirdPartyMapImporter.ProcessPending(mod, temp));
				Assert.That(File.Exists(stagedBad.StagedPath), Is.False, "Retry terminal payload cleanup after metadata has been removed.");
				using (var outside = ZipFile.Open(badPackage, ZipArchiveMode.Update))
				{
					var yamlEntry = outside.GetEntry("map.yaml"); string text;
					using (var reader = new StreamReader(yamlEntry.Open())) text = reader.ReadToEnd();
					yamlEntry.Delete();
					using var writer = new StreamWriter(outside.CreateEntry("map.yaml").Open());
					writer.Write(text.Replace("48,0,255", "999,999,0"));
				}
				var invalidPosition = Assert.Throws<InvalidDataException>(() => ThirdPartyMapAdmission.ValidateEngineMap(mod, badPackage));
				Assert.That(invalidPosition.Message, Does.Contain("outside map cell bounds"));


				// Author a standard skirmish fixture from licensed terrain/overlay bytes.
				// The original campaign/custom-rule sections remain unsupported and are tested separately.
				var sections = new[] { "basic", "map", "isomappack5", "overlaypack", "overlaydatapack", "waypoints", "lighting" };
				var raw = Path.Combine(temp, "standard-fixture.map");
				File.WriteAllText(raw, string.Join("\n", ini.Sections.Where(section => sections.Contains(section.Name)).Select(section =>
					"[" + section.Name + "]\n" + string.Join("\n", section.Select(kv => kv.Key + "=" + kv.Value)))));
				var rawStaged = ThirdPartyMapImporter.Stage(new[] { raw }, temp);
				Assert.That(rawStaged.Files.Single().Status, Is.EqualTo(ThirdPartyMapStatus.Pending), rawStaged.Files.Single().Reason);
				var converted = ThirdPartyMapImporter.ProcessPending(mod, temp);
				Assert.That(converted.Files.Single().Status, Is.EqualTo(ThirdPartyMapStatus.Accepted), converted.Files.Single().Reason);
				var customSample = Environment.GetEnvironmentVariable("RA2_MAP_ADMISSION_CUSTOM_SAMPLE");
				if (!string.IsNullOrEmpty(customSample))
				{
					var stagedSample = ThirdPartyMapImporter.Stage(new[] { customSample }, temp).Files.Single();
					Assert.That(stagedSample.Status, Is.EqualTo(ThirdPartyMapStatus.Pending), stagedSample.Reason);
					var sample = ThirdPartyMapImporter.ProcessPending(mod, temp).Files.Single();
					Assert.That(sample.Status, Is.EqualTo(ThirdPartyMapStatus.Accepted), sample.Reason);
					Assert.That(sample.CompatibilityChanges.Count, Is.GreaterThan(100));
					Assert.That(ThirdPartyMapImporter.ReadLatestReport(temp).Files.Single().CompatibilityChanges, Is.EqualTo(sample.CompatibilityChanges), "Compatibility report must survive reopening the importer.");
					Assert.That(sample.CompatibilityChanges.Any(r => r.Contains("[Triggers]")), Is.True);
					Assert.That(sample.CompatibilityChanges.Any(r => r.Contains("[OverlayPack]") && r.Contains("原版未定义")), Is.True);
					var samplePackage = Path.Combine(temp, "maps", mod.Manifest.Id, "nukehour-storage-v1", "third-party-" + sample.Sha256 + ".oramap");
					ThirdPartyMapAdmission.ValidateEngineMap(mod, samplePackage);
					using var input = File.OpenRead(samplePackage);
					Assert.That(mod.ModFiles.TryParsePackage(input, samplePackage, out var loadedPackage), Is.True);
					using var sampleMap = new Map(mod, loadedPackage);
					Assert.That(sampleMap.Rules.Actors["amcv"].TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP, Is.EqualTo(1200));
					Assert.That(sampleMap.Rules.Actors["caoutp"].TraitInfos<OpenRA.Mods.Common.Traits.PowerInfo>().Single().Amount, Is.EqualTo(-60));
					var timer = sampleMap.Rules.Actors["world"].TraitInfos<OpenRA.Mods.RA2.Traits.LegacyMapTimedBuildingInfo>().Single();
					Assert.That(timer.Actor, Is.EqualTo("caoild")); Assert.That(timer.DelayTicks, Is.EqualTo(500)); Assert.That(timer.Repeat, Is.True);
					Assert.That(sampleMap.Rules.Weapons.ContainsKey("legacy-custom-ivanbomberd"), Is.True);
					TestContext.Progress.WriteLine($"Custom sample admitted with {sample.CompatibilityChanges.Count} explicit compatibility adaptations; timed oil derrick spawn and map-local rules loaded.");
				}

			}
			finally { Directory.Delete(temp, true); }
		}
	}
}
