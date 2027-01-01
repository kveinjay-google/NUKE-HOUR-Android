using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.RA2.Content;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class ImportedRoomMapTest
	{
		static bool platformInitialized;
		[Test]
		public void RescueMapWithLocalLightingTransfersWithoutChangingIdentity() => VerifyTransfer(true);

		[Test]
		public void ImportedRetailMapTransfersWithoutChangingIdentity() => VerifyTransfer(false);

		[Test]
		public void ImportedRetailMapRejectsInvalidRules() => VerifyTransfer(false, true);

		[Test]
		public void ImportedMapBatchTransfersWithoutChangingIdentity()
		{
			var manifest = Environment.GetEnvironmentVariable("NUKEHOUR_ROOM_MAP_BATCH");
			if (string.IsNullOrEmpty(manifest))
				Assert.Ignore("Requires a private map batch manifest.");
			var results = new List<object>();
			var failures = 0;
			foreach (var path in JsonSerializer.Deserialize<string[]>(File.ReadAllText(manifest)))
			{
				try
				{
					VerifyTransfer(false, pathOverride: path, legacyGraphics: Environment.GetEnvironmentVariable("NUKEHOUR_ROOM_MAP_BASELINE") == "1");
					results.Add(new { path, passed = true, error = (string)null });
				}
				catch (Exception exception)
				{
					failures++;
					results.Add(new { path, passed = false, error = exception.ToString() });
				}
				File.WriteAllText(manifest + ".results.json", JsonSerializer.Serialize(results));
				TestContext.Progress.WriteLine($"Map batch {results.Count}: {path}");
			}
			Assert.That(failures, Is.Zero, "See the per-map batch results.");
		}

		static void VerifyTransfer(bool requiresExtendedCodec, bool invalidRules = false, string pathOverride = null, bool legacyGraphics = false)
		{
			var root = Environment.GetEnvironmentVariable("RA2_MAP_ADMISSION_ROOT");
			var path = pathOverride ?? Environment.GetEnvironmentVariable("NUKEHOUR_TEST_ROOM_MAP");
			if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(path))
				Assert.Ignore("Requires private imported map and runtime root.");
			var support = Path.Combine(Path.GetTempPath(), "room-map-test-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(support);
			if (!platformInitialized)
			{
				Platform.OverrideEngineDir(Path.Combine(root, "engine"));
				Platform.OverrideSupportDir(support);
				Game.InitializeSettings(Arguments.Empty);
				Log.AddChannel("debug", null);
				Log.AddChannel("perf", null);
				platformInitialized = true;
			}
			var installed = new InstalledMods(new[] { Path.Combine(root, "engine", "mods"), Path.Combine(root, "mods") }, Array.Empty<string>());
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			foreach (var assembly in new[] { typeof(MobileInfo).Assembly, typeof(LZOCompression).Assembly, typeof(ModManagement).Assembly })
			{
				using var stream = File.OpenRead(assembly.Location);
				loaded[CryptoUtil.SHA1Hash(stream)] = assembly;
			}
			using var mod = new ModData(installed["ra2"], installed);
			Game.ModData = mod;
			var bytes = File.ReadAllBytes(path);
			if (invalidRules)
			{
				using var output = new MemoryStream();
				using (var source = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
				using (var target = new ZipArchive(output, ZipArchiveMode.Create, true))
					foreach (var entry in source.Entries)
					{
						using var destination = target.CreateEntry(entry.FullName).Open();
						using var original = entry.Open();
						if (entry.FullName == "map.yaml")
						{
							using var reader = new StreamReader(original);
							using var writer = new StreamWriter(destination);
							writer.Write(reader.ReadToEnd().Replace("TerrainLighting:", "MissingRoomMapTrait:"));
						}
						else
							original.CopyTo(destination);
					}
				Assert.Throws<InvalidDataException>(() => RoomMapArchive.Validate(output.ToArray(), modData: mod));
				return;
			}
			if (requiresExtendedCodec)
				Assert.Throws<InvalidDataException>(() => RoomMapArchive.Validate(bytes), "The legacy terrain-only codec rejects this map's lighting.");
			if (legacyGraphics)
			{
				using var baselineInput = File.OpenRead(path);
				Assert.That(mod.ModFiles.TryParsePackage(baselineInput, path, out var baselinePackage), Is.True);
				using (baselinePackage)
				using (var baselineMap = new Map(mod, baselinePackage))
					return;
			}
			var uid = RoomMapArchive.Validate(bytes, modData: mod);
			using var input = File.OpenRead(path);
			Assert.That(mod.ModFiles.TryParsePackage(input, path, out var package), Is.True);
			using (package)
			{
				var exported = RoomMapArchive.Export(package, mod);
				Assert.That(RoomMapArchive.Validate(exported, modData: mod), Is.EqualTo(uid));
				var buffer = new RoomMapTransferBuffer(uid, RoomMapArchive.Hash(exported), exported.Length);
				for (var offset = 0; offset < exported.Length; offset += RoomMapArchive.ChunkBytes)
					buffer.Append(offset, exported.AsSpan(offset, Math.Min(RoomMapArchive.ChunkBytes, exported.Length - offset)).ToArray());
				var received = buffer.Finish();
				Assert.That(RoomMapArchive.Validate(received, uid, buffer.Sha256, mod), Is.EqualTo(uid));
				try
				{
					RoomMapArchive.Install(mod, received, uid, buffer.Sha256);
					Assert.That(mod.MapCache[uid].Status, Is.EqualTo(MapStatus.Available));
				}
				finally
				{
					// Each fixture owns its downloaded copy in the isolated test support directory.
					var cache = Path.Combine(Platform.SupportDir, "maps", mod.Manifest.Id, "nukehour-storage-v1");
					if (Directory.Exists(cache))
						foreach (var file in Directory.GetFiles(cache, "room-" + uid + "-*.oramap"))
							File.Delete(file);
				}
			}
		}
	}
}
