using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class ThirdPartyMapImporterTest
	{
		string root;
		const string Legacy = "[Basic]\nName=Test\nMultiplayerOnly=yes\n[Map]\nSize=0,0,32,32\nLocalSize=2,4,28,24\nTheater=TEMPERATE\n[IsoMapPack5]\n1=AAAA\n[Waypoints]\n0=10010\n1=20020\n";
		[SetUp] public void Setup() => Directory.CreateDirectory(root = Path.Combine(Path.GetTempPath(), "map-admission-" + Guid.NewGuid().ToString("N")));
		[TearDown] public void Cleanup() => Directory.Delete(root, true);
		string Source(string name, string content) { var path = Path.Combine(root, name); File.WriteAllText(path, content); return path; }
		[Test] public void IntakeStagesOutsideMapFoldersAndReportsEachFile()
		{
			var result = ThirdPartyMapImporter.Stage(new[] { Source("valid.map", Legacy), Source("bad.map", "not a map") }, root);
			Assert.That(result.Files.Select(f => f.Status), Is.EqualTo(new[] { ThirdPartyMapStatus.Pending, ThirdPartyMapStatus.Rejected }));
			Assert.That(Directory.Exists(Path.Combine(root, "maps")), Is.False);
			Assert.That(File.Exists(result.Files[0].StagedPath), Is.True);
			Assert.That(ThirdPartyMapImporter.ReadLatestReport(root).Files.Count, Is.EqualTo(2));
		}
		[Test] public void HashDeduplicationRetainsSameNameDifferentContents()
		{
			var path = Source("a.map", Legacy);
			Assert.That(ThirdPartyMapImporter.Stage(new[] { path, Source("same.mpr", Legacy) }, root).Files[1].Status, Is.EqualTo(ThirdPartyMapStatus.Duplicate));
			File.AppendAllText(path, ";different\n");
			Assert.That(ThirdPartyMapImporter.Stage(new[] { path }, root).Files.Single().Status, Is.EqualTo(ThirdPartyMapStatus.Pending));
		}

		[Test] public void EmptyStartupQueueSkipsLargeReportButStillCleansTerminalPayloads()
		{
			var mod = (ModData)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ModData));
			var report = ThirdPartyMapImporter.GetReportPath(root);
			var directory = Path.GetDirectoryName(report);
			var pending = Directory.CreateDirectory(Path.Combine(directory, "pending")).FullName;
			var accepted = Directory.CreateDirectory(Path.Combine(directory, "accepted")).FullName;
			ThirdPartyMapAdmission.ProcessPendingAtStartup(mod, root);
			var hash = new string('a', 64);
			var payload = Path.Combine(pending, hash + ".map");
			File.WriteAllText(payload, Legacy);
			File.WriteAllText(Path.Combine(accepted, hash + ".json"), "{}");
			File.WriteAllText(report, "{\"Summary\":\"" + new string('s', 1024 * 1024) + "\",\"Files\":[]}");

			var before = GC.GetAllocatedBytesForCurrentThread();
			ThirdPartyMapAdmission.ProcessPendingAtStartup(mod, root);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(allocated, Is.LessThan(256L * 1024), "Startup should not parse a previous import when no map is queued.");
			Assert.That(File.Exists(payload), Is.False);
			Assert.That(ThirdPartyMapImporter.ProcessPending(mod, root).Files, Is.Empty, "An explicit query still returns the last report.");
		}

		[Test] public void MapReportPreservesLongCompatibilityNotesAndRejectsTruncatedResults()
		{
			var path = ThirdPartyMapImporter.GetReportPath(root);
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			var note = new string('字', 70000);
			var json = "{\"Files\":[{\"SourceName\":\"a.map\",\"Size\":1,\"Format\":\".map\",\"Sha256\":\"\"," +
				"\"Status\":\"Accepted\",\"Stage\":\"admitted\",\"Reason\":\"\",\"StagedPath\":\"\"," +
				"\"CompatibilityChanges\":[\"" + note + "\",\"\\u5730\\u56fe\"]}]}";
			File.WriteAllText(path, json, System.Text.Encoding.UTF8);
			Assert.That(ThirdPartyMapImporter.ReadLatestReport(root).Files.Single().CompatibilityChanges, Is.EqualTo(new[] { note, "地图" }));
			File.WriteAllText(path, json[..^1]);
			Assert.That(ThirdPartyMapImporter.ReadLatestReport(root), Is.Null);
		}

		[Test] public void BundleExtractsNestedMapsAndRejectsTraversal()
		{
			var path = Path.Combine(root, "maps.zip");
			using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
			{
				using var first = new StreamWriter(zip.CreateEntry("folder/good.mpr").Open()); first.Write(Legacy);
			}
			Assert.That(ThirdPartyMapImporter.Stage(new[] { path }, root).Files.Single().Status, Is.EqualTo(ThirdPartyMapStatus.Pending));
			var bad = Path.Combine(root, "bad.zip");
			using (var zip = ZipFile.Open(bad, ZipArchiveMode.Create)) { using var writer = new StreamWriter(zip.CreateEntry("../bad.map").Open()); writer.Write(Legacy); }
			Assert.That(ThirdPartyMapImporter.Stage(new[] { bad }, root).Files.Single().Status, Is.EqualTo(ThirdPartyMapStatus.Rejected));
		}
		[Test] public void LegacyScriptsAndExtremeDimensionsAreRejectedBeforeEngineAllocation()
		{
			var scripts = Source("script.map", Legacy + "[Triggers]\n1=unsupported\n");
			var huge = Source("huge.map", Legacy.Replace("32,32", "2147483647,2147483647"));
			Assert.That(ThirdPartyMapImporter.Stage(new[] { scripts, huge }, root).Files.All(f => f.Status == ThirdPartyMapStatus.Rejected), Is.True);
		}		[Test] public void MissingResourcesLeaveCandidatesHiddenAndPending()
		{
			ThirdPartyMapImporter.Stage(new[] { Source("valid.map", Legacy) }, root);
			Assert.That(ThirdPartyMapImporter.HasPending(root), Is.True);
			Assert.That(ThirdPartyMapImporter.HasAccepted(root), Is.False);
		}
		[Test] public void ZipLinkAndCaseCollisionAreRejected()
		{
			var path = Path.Combine(root, "collision.zip");
			using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
			{
				using (var w = new StreamWriter(zip.CreateEntry("A.map").Open())) w.Write(Legacy);
				using (var w = new StreamWriter(zip.CreateEntry("a.map").Open())) w.Write(Legacy);
			}
			Assert.That(ThirdPartyMapImporter.Stage(new[] { path }, root).Files.Single().Status, Is.EqualTo(ThirdPartyMapStatus.Rejected));
		}
		[Test] public void UnsupportedOramapRulesAreRejectedWithoutPublishing()
		{
			var path = Path.Combine(root, "custom.oramap");
			using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
			{
				using (var w = new StreamWriter(zip.CreateEntry("map.yaml").Open())) w.Write("RequiresMod: ra2\nMapSize: 32,32\nBounds: 0,0,32,32\nRules:\n\tWorld:\n\t\tLuaScript:\n");
				using (var w = zip.CreateEntry("map.bin").Open()) w.Write(new byte[17]);
			}
			var result = ThirdPartyMapImporter.Stage(new[] { path }, root);
			Assert.That(result.Files.Single().Status, Is.EqualTo(ThirdPartyMapStatus.Rejected));
			Assert.That(result.Files.Single().Reason, Does.Contain("Custom Rules"));
			Assert.That(Directory.Exists(Path.Combine(root, "maps")), Is.False);
		}

		[Test] public void ManagedLzoDecodesLiteralBlockAndRejectsMalformedInput()
		{
			Assert.That(ThirdPartyMapCompression.DecodeLzoBlock(new byte[] { 21, 65, 66, 67, 68, 17, 0, 0 }, 4), Is.EqualTo(new byte[] { 65, 66, 67, 68 }));
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.DecodeLzoBlock(new byte[] { 0, 0, 0 }, 4));
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.DecodeLzoBlock(new byte[] { 21, 65, 66, 67, 68, 17, 0, 0 }, 3));
		}

		[Test] public void SpriteAdmissionRejectsMissingFilesAndOutOfRangeFramesWithoutAtlasAllocation()
		{
			var fs = new OpenRA.FileSystem.FileSystem("ra2", null, Array.Empty<OpenRA.FileSystem.IPackageLoader>());
			fs.Mount(new OpenRA.FileSystem.Folder(root));
			using var cache = new OpenRA.Graphics.SpriteCache(fs, new OpenRA.Graphics.ISpriteLoader[] { new OpenRA.Mods.Common.SpriteLoaders.PngSheetLoader() }, 256, 256);
			var missing = cache.ReserveSprites("missing.png", new[] { 0 }, default);
			Assert.Throws<InvalidDataException>(() => cache.ValidateReservationAssets(new[] { missing }));
			var png = new OpenRA.FileFormats.Png(new byte[16], OpenRA.Graphics.SpriteFrameType.Rgba32, 2, 2);
			File.WriteAllBytes(Path.Combine(root, "sprite.png"), png.Save());
			var invalid = cache.ReserveSprites("sprite.png", new[] { 2 }, default);
			Assert.Throws<InvalidDataException>(() => cache.ValidateReservationAssets(new[] { invalid }));
			var valid = cache.ReserveSprites("sprite.png", new[] { 0 }, default);
			Assert.DoesNotThrow(() => cache.ValidateReservationAssets(new[] { valid }));
		}

	}
}
