using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class DemoPackageTest
	{
		string root;
		string package;
		string Content => Path.Combine(root, "Content");

		[SetUp]
		public void SetUp()
		{
			root = Path.Combine(Path.GetTempPath(), "nukehour-demo-test-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(root);
			var repository = TestContext.CurrentContext.TestDirectory;
			while (repository != null && !File.Exists(Path.Combine(repository, "demo", "NukeHourDemo.zip")))
				repository = Path.GetDirectoryName(repository);
			Assert.That(repository, Is.Not.Null, "The generated original demo fixture must exist.");
			package = Path.Combine(repository, "demo", "NukeHourDemo.zip");
		}

		[TearDown]
		public void TearDown() { if (Directory.Exists(root)) Directory.Delete(root, true); }

		[Test]
		public async Task ProductionImporterPublishesOriginalDemoWithoutRetailResources()
		{
			var result = await new RetailContentImporter().ImportAsync(new RetailImportRequest(new[] { package }, Content), CancellationToken.None);
			Assert.That(result.Published, Is.True, result.Message);
			Assert.That(typeof(RetailImportResult).GetProperty("Profile"), Is.Not.Null);
			Assert.That(Directory.Exists(Path.Combine(Content, "ra2")), Is.False);
		}
		[Test]
		public async Task NamedMalformedCandidateFailsDemoValidationWithoutRetailFallback()
		{
			var invalid = Path.Combine(root, "NukeHourDemo.zip");
			File.WriteAllText(invalid, "invalid");
			var result = await new RetailContentImporter().ImportAsync(new RetailImportRequest(new[] { invalid }, Content), CancellationToken.None);
			Assert.That(result.Published, Is.False);
			Assert.That(result.Error, Is.EqualTo(RetailImportError.InvalidArchive));
			Assert.That(result.Message, Does.Contain("Demo"));
		}

		[Test]
		public async Task MixedDemoAndRetailSelectionIsRejectedBeforePublication()
		{
			var retail = Path.Combine(root, "ra2.mix");
			File.WriteAllText(retail, "data");
			var result = await new RetailContentImporter().ImportAsync(new RetailImportRequest(new[] { package, retail }, Content), CancellationToken.None);
			Assert.That(result.Published, Is.False);
			Assert.That(result.Message, Does.Contain("separately"));
		}

		async Task<RetailImportResult> Import(string path = null, CancellationToken token = default, long? available = null, Action<long, long> progress = null)
			=> await new RetailContentImporter().ImportAsync(new RetailImportRequest(new[] { path ?? package }, Content, available), token, progress);

		string ModifyPackage(string changedEntry, byte[] bytes = null, string extraEntry = null, int attributes = 0)
		{
			var path = Path.Combine(root, "NukeHourDemo.zip");
			using var input = ZipFile.OpenRead(package);
			using var output = ZipFile.Open(path, ZipArchiveMode.Create);
			foreach (var item in input.Entries)
			{
				if (item.FullName == changedEntry && bytes == null) continue;
				var entry = output.CreateEntry(item.FullName);
				using var stream = entry.Open();
				if (item.FullName == changedEntry) stream.Write(bytes, 0, bytes.Length);
				else { using var original = item.Open(); original.CopyTo(stream); }
			}
			if (extraEntry != null)
			{
				var entry = output.CreateEntry(extraEntry);
				entry.ExternalAttributes = attributes;
				using var stream = entry.Open(); stream.WriteByte(42);
			}
			return path;
		}

		[Test]
		public async Task ReimportAndRestartUseOneDeterministicProfile()
		{
			var first = await Import(); var second = await Import();
			Assert.That(first.Profile.ContentHash, Is.EqualTo(second.Profile.ContentHash));
			Assert.That(first.Profile.PackageId, Is.EqualTo("com.nukehour.demo"));
			Assert.That(DemoPackageInstaller.LoadInstalledProfile(Content).ContentHash, Is.EqualTo(first.Profile.ContentHash));
			Assert.That(Directory.GetDirectories(Path.Combine(Content, "first-party")).Length, Is.EqualTo(1));
		}

		[Test]
		public async Task RegistryCreatesFreshOfflineSessionsWithLifecycleAndCompletion()
		{
			var profile = (await Import()).Profile;
			using var runtime = RuntimeRegistry.Launch(profile);
			Assert.That(runtime.Width, Is.EqualTo(800)); Assert.That(runtime.Height, Is.EqualTo(480));
			runtime.MoveTo(runtime.TargetX, runtime.TargetY);
			runtime.Pause(); runtime.Background(); runtime.Foreground(); runtime.Tick(1);
			Assert.That(runtime.X, Is.EqualTo(140)); Assert.That(runtime.State, Is.EqualTo(DemoRuntimeState.Paused));
			runtime.Resume(); runtime.Background(); runtime.Tick(1); Assert.That(runtime.X, Is.EqualTo(140));
			runtime.Foreground(); for (var i = 0; i < 4; i++) runtime.Tick(0.25); Assert.That(runtime.X, Is.EqualTo(360));
			for (var i = 0; i < 8; i++) runtime.Tick(0.25); Assert.That(runtime.IsComplete, Is.True);
			runtime.Stop(); runtime.Resume(); runtime.Foreground(); Assert.That(runtime.State, Is.EqualTo(DemoRuntimeState.Stopped));
			using var again = RuntimeRegistry.Launch(profile); Assert.That(again.X, Is.EqualTo(140)); Assert.That(again.IsComplete, Is.False);
		}

		[Test]
		public async Task RuntimeRejectsNonfiniteAndBoundsTicksAndDestinations()
		{
			using var runtime = RuntimeRegistry.Launch((await Import()).Profile);
			runtime.MoveTo(double.NaN, 0); runtime.MoveTo(double.PositiveInfinity, 0); runtime.Tick(double.NaN); runtime.Tick(-1); runtime.Tick(100);
			Assert.That(runtime.X, Is.EqualTo(140));
			runtime.MoveTo(9999, -9999); runtime.Tick(1);
			Assert.That(runtime.X, Is.InRange(0, 800)); Assert.That(runtime.Y, Is.InRange(0, 480));
		}

		[TestCase("NukeHourDemo/textures/player.png", null)]
		[TestCase("NukeHourDemo/textures/player.png", "broken")]
		[TestCase("NukeHourDemo/manifest.json", "{}")]
		[TestCase("NukeHourDemo/data/demo.json", "{}")]
		[TestCase("NukeHourDemo/maps/demo_map.json", "{}")]
		public async Task InvalidReimportRetainsLastValidInstallation(string name, string value)
		{
			var previous = (await Import()).Profile;
			var invalid = ModifyPackage(name, value == null ? null : System.Text.Encoding.UTF8.GetBytes(value));
			var result = await Import(invalid);
			Assert.That(result.Published, Is.False); Assert.That(result.Error, Is.EqualTo(RetailImportError.InvalidArchive));
			Assert.That(DemoPackageInstaller.LoadInstalledProfile(Content).ContentHash, Is.EqualTo(previous.ContentHash));
		}

		[TestCase("NukeHourDemo/../escape.txt", 0)]
		[TestCase("/escape.txt", 0)]
		[TestCase("NukeHourDemo/scripts/run.lua", 0)]
		[TestCase("NukeHourDemo/Textures/player.png", 0)]
		[TestCase("NukeHourDemo/textures/player.png", 0)]
		[TestCase("NukeHourDemo/link",  unchecked((int)0xA1FF0000))]
		[TestCase("NukeHourDemo/dir/", 0)]
		public async Task UnsafeArchiveEntriesNeverPublish(string name, int attributes)
		{
			var result = await Import(ModifyPackage(null, null, name, attributes));
			Assert.That(result.Published, Is.False); Assert.That(result.Error, Is.EqualTo(RetailImportError.InvalidArchive));
			Assert.That(Directory.Exists(Path.Combine(Content, "first-party", "com.nukehour.demo")), Is.False);
		}

		[Test]
		public async Task LaunchRevalidatesDiskAndProfileRuntimeIdentity()
		{
			var profile = (await Import()).Profile;
			Assert.Throws<InvalidDataException>(() => RuntimeRegistry.Launch(new GameProfile(profile.RootPath, profile.PackageId, profile.Title, "unknown", profile.EntryPoint, profile.ContentHash)));
			File.WriteAllText(Path.Combine(profile.RootPath, "textures", "player.png"), "corrupt");
			Assert.Throws<InvalidDataException>(() => RuntimeRegistry.Launch(profile));
		}

		[Test]
		public async Task CancelledOrSpaceRejectedImportPreservesProfile()
		{
			var profile = (await Import()).Profile;
			Assert.That((await Import(token: new CancellationToken(true))).Error, Is.EqualTo(RetailImportError.Cancelled));
			Assert.That((await Import(available: 0)).Error, Is.EqualTo(RetailImportError.InsufficientSpace));
			using var cancellation = new CancellationTokenSource();
			var interrupted = await Import(token: cancellation.Token, progress: (done, total) => cancellation.Cancel());
			Assert.That(interrupted.Error, Is.EqualTo(RetailImportError.Cancelled));
			Assert.That(DemoPackageInstaller.LoadInstalledProfile(Content).ContentHash, Is.EqualTo(profile.ContentHash));
		}

		[Test]
		public async Task InterruptedPublicationRecoversAndBundledStagingUsesProductionImporter()
		{
			var profile = (await Import()).Profile;
			Directory.Move(profile.RootPath, Path.Combine(Content, "first-party", ".demo-previous"));
			Assert.That(DemoPackageInstaller.LoadInstalledProfile(Content).ContentHash, Is.EqualTo(profile.ContentHash));
			var incoming = await DemoPackageInstaller.StageBundledPackageAsync(package, Content, CancellationToken.None);
			Assert.That(incoming, Does.Contain(Path.Combine(Content, ".incoming")));
			Assert.That((await Import(incoming)).Published, Is.True);
			DemoPackageInstaller.CleanupIncoming(incoming); Assert.That(File.Exists(incoming), Is.False);
		}

		[Test]
		public async Task ProductionImportReportsOrderedDemoPhases()
		{
			var method = typeof(RetailContentImporter).GetMethod("ImportAsync");
			Assert.That(method.GetParameters().Length, Is.EqualTo(4), "Importer needs an optional phase callback.");
			var phases = new System.Collections.Generic.List<string>();
			var task = (Task<RetailImportResult>)method.Invoke(new RetailContentImporter(), new object[]
			{
				new RetailImportRequest(new[] { package }, Content), CancellationToken.None, null, (Action<string>)phases.Add,
			});
			Assert.That((await task).Published, Is.True);
			Assert.That(phases, Is.EqualTo(new[] { "Copying", "Extracting", "Detecting", "Validating", "Publishing", "Ready" }));
		}

		string Rebuild(Action<Dictionary<string, byte[]>> edit, bool rehash = true)
		{
			using var zip = ZipFile.OpenRead(package);
			var files = new Dictionary<string, byte[]>();
			foreach (var item in zip.Entries)
			{
				using var input = item.Open(); using var output = new MemoryStream(); input.CopyTo(output);
				files[item.FullName.Substring("NukeHourDemo/".Length)] = output.ToArray();
			}
			edit(files);
			if (rehash)
			{
				var manifest = JsonNode.Parse(files["manifest.json"]);
				foreach (var item in files.Where(item => item.Key != "manifest.json"))
					manifest["files"][item.Key] = Convert.ToHexString(SHA256.HashData(item.Value)).ToLowerInvariant();
				files["manifest.json"] = Encoding.UTF8.GetBytes(manifest.ToJsonString());
			}
			var path = Path.Combine(root, "arbitrary.zip");
			using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
			foreach (var item in files)
			{
				var entry = archive.CreateEntry("NukeHourDemo/" + item.Key);
				using var stream = entry.Open(); stream.Write(item.Value, 0, item.Value.Length);
			}
			return path;
		}

		[TestCase("png-crc")]
		[TestCase("png-signature")]
		[TestCase("png-truncated-zlib")]
		[TestCase("executable-readme")]
		[TestCase("wav-rate")]
		[TestCase("wav-format")]
		[TestCase("wav-length")]
		[TestCase("map-limit")]
		[TestCase("map-nonfinite")]
		[TestCase("map-duplicate")]
		[TestCase("data-duplicate")]
		[TestCase("data-reference")]
		[TestCase("unknown-runtime")]
		[TestCase("manifest-duplicate")]
		[TestCase("manifest-commercial")]
		[TestCase("oversized-json")]
		[TestCase("oversized-entry")]
		public async Task InvalidContentFailsEvenWhenManifestHashesMatch(string mutation)
		{
			var invalid = Rebuild(files =>
			{
				if (mutation == "png-crc") files["textures/player.png"][29] ^= 1;

				if (mutation == "png-truncated-zlib")
				{
					var png = files["textures/player.png"];
					var length = (int)((uint)png[33] << 24 | (uint)png[34] << 16 | (uint)png[35] << 8 | png[36]);
					using var buffer = new MemoryStream(); buffer.Write(png, 0, 33);
					var shorter = length - 4;
					buffer.WriteByte((byte)(shorter >> 24)); buffer.WriteByte((byte)(shorter >> 16)); buffer.WriteByte((byte)(shorter >> 8)); buffer.WriteByte((byte)shorter);
					buffer.Write(png, 37, shorter + 4);
					uint crc = uint.MaxValue;
					for (var i = 37; i < 41 + shorter; i++)
					{
						crc ^= png[i]; for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320 : crc >> 1;
					}
					crc = ~crc; buffer.WriteByte((byte)(crc >> 24)); buffer.WriteByte((byte)(crc >> 16)); buffer.WriteByte((byte)(crc >> 8)); buffer.WriteByte((byte)crc);
					buffer.Write(png, 45 + length, png.Length - 45 - length); files["textures/player.png"] = buffer.ToArray();
				}
				if (mutation == "executable-readme") files["README.txt"] = Encoding.UTF8.GetBytes("MZprogram");
				if (mutation == "png-signature") files["textures/player.png"][0] = 0;
				if (mutation == "wav-rate") files["audio/click.wav"][26] = 255;
				if (mutation == "wav-format") files["audio/click.wav"][20] = 3;
				if (mutation == "wav-length") files["audio/click.wav"][4] = 0;
				if (mutation.StartsWith("map-", StringComparison.Ordinal))
				{
					var value = Encoding.UTF8.GetString(files["maps/demo_map.json"]);
					value = mutation == "map-duplicate" ? value.TrimEnd() .TrimEnd('}') + ",\"width\":800}" :
						value.Replace("800", mutation == "map-limit" ? "999999" : "1e999");
					files["maps/demo_map.json"] = Encoding.UTF8.GetBytes(value);
				}
				if (mutation == "data-duplicate") files["data/demo.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(files["data/demo.json"]).TrimEnd().TrimEnd('}') + ",\"map\":\"maps/demo_map.json\"}");
				if (mutation == "data-reference") files["data/demo.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(files["data/demo.json"]).Replace("maps/demo_map.json", "../map.json"));
				if (mutation == "unknown-runtime" || mutation == "manifest-commercial")
				{
					var manifest = JsonNode.Parse(files["manifest.json"]);
					if (mutation == "unknown-runtime") manifest["runtime"] = "remote-plugin"; else manifest["commercialGameAssets"] = true;
					files["manifest.json"] = Encoding.UTF8.GetBytes(manifest.ToJsonString());
				}
				if (mutation == "manifest-duplicate") files["manifest.json"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(files["manifest.json"]).TrimEnd().TrimEnd('}') + ",\"runtime\":\"nukehour-demo\"}");
				if (mutation == "oversized-json") files["data/demo.json"] = new byte[65537];
				if (mutation == "oversized-entry") files["README.txt"] = new byte[2 * 1024 * 1024 + 1];
			}, mutation != "manifest-duplicate");
			var result = await Import(invalid);
			Assert.That(result.Published, Is.False, mutation); Assert.That(result.Error, Is.EqualTo(RetailImportError.InvalidArchive), result.Message);
		}

		[Test]
		public async Task RenamedManifestCandidateAndValidatedMapDriveRuntime()
		{
			var path = Rebuild(files =>
			{
				var map = JsonNode.Parse(files["maps/demo_map.json"]); map["width"] = 900; map["startX"] = 100; map["speed"] = 100;
				files["maps/demo_map.json"] = Encoding.UTF8.GetBytes(map.ToJsonString());
			});
			Assert.That(DemoDetector.IsCandidate(path), Is.True);
			var result = await Import(path); Assert.That(result.Published, Is.True, result.Message);
			using var runtime = RuntimeRegistry.Launch(result.Profile);
			Assert.That(runtime.Width, Is.EqualTo(900)); Assert.That(runtime.X, Is.EqualTo(100));
			runtime.MoveTo(runtime.TargetX, runtime.TargetY); runtime.Tick(100);
			Assert.That(runtime.X, Is.EqualTo(125), "Long frame intervals clamp to 0.25 seconds.");
		}

		[Test]
		public async Task EncryptedMetadataIsRejectedBeforeExtraction()
		{
			var bytes = File.ReadAllBytes(package);
			for (var i = 0; i < bytes.Length - 46; i++)
			{
				if (bytes[i] == 80 && bytes[i + 1] == 75 && bytes[i + 2] == 3 && bytes[i + 3] == 4) bytes[i + 6] |= 1;
				if (bytes[i] == 80 && bytes[i + 1] == 75 && bytes[i + 2] == 1 && bytes[i + 3] == 2) bytes[i + 8] |= 1;
			}
			var path = Path.Combine(root, "NukeHourDemo.zip"); File.WriteAllBytes(path, bytes);
			Assert.That((await Import(path)).Error, Is.EqualTo(RetailImportError.InvalidArchive));
		}

		[Test]
		public async Task InstalledAssetSymlinkCannotLaunch()
		{
			var profile = (await Import()).Profile;
			var asset = Path.Combine(profile.RootPath, "textures", "player.png"); var original = Path.Combine(root, "player.png");
			File.Move(asset, original); File.CreateSymbolicLink(asset, original);
			Assert.Throws<InvalidDataException>(() => RuntimeRegistry.Launch(profile));
		}

		[Test]
		public async Task RestartRejectsRehashedInstalledContentThatDiffersFromImportReceipt()
		{
			var profile = (await Import()).Profile;
			var mapPath = Path.Combine(profile.RootPath, "maps", "demo_map.json");
			var map = JsonNode.Parse(File.ReadAllBytes(mapPath)); map["startX"] = 150;
			File.WriteAllText(mapPath, map.ToJsonString());
			var manifestPath = Path.Combine(profile.RootPath, "manifest.json"); var manifest = JsonNode.Parse(File.ReadAllBytes(manifestPath));
			manifest["files"]["maps/demo_map.json"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(mapPath))).ToLowerInvariant();
			File.WriteAllText(manifestPath, manifest.ToJsonString());
			Assert.Throws<InvalidDataException>(() => DemoPackageInstaller.LoadInstalledProfile(Content));
		}

		[Test]
		public async Task LocalZipFilenameMismatchIsRejected()
		{
			var bytes = File.ReadAllBytes(package); bytes[30] = (byte)'x';
			var path = Path.Combine(root, "NukeHourDemo.zip"); File.WriteAllBytes(path, bytes);
			Assert.That((await Import(path)).Error, Is.EqualTo(RetailImportError.InvalidArchive));
		}

		[TestCase("width", 1025)]
		[TestCase("height", 1025)]
		[TestCase("width", 800.5)]
		[TestCase("height", 480.5)]
		[TestCase("width", 63)]
		[TestCase("height", 63)]
		[TestCase("targetRadius", 121)]
		[TestCase("startX", 650)]
		[TestCase("startX", 622)]
		public async Task MapPolicyRejectsInvalidDimensionsRadiusAndStartingPosition(string field, double value)
		{
			var path = Rebuild(files =>
			{
				var map = JsonNode.Parse(files["maps/demo_map.json"]); map[field] = value;
				files["maps/demo_map.json"] = Encoding.UTF8.GetBytes(map.ToJsonString());
			});
			var result = await Import(path);
			Assert.That(result.Published, Is.False, $"Map field {field}={value} must fail.");
			Assert.That(result.Error, Is.EqualTo(RetailImportError.InvalidArchive), result.Message);
		}

		[TestCase("width", 1024)]
		[TestCase("height", 1024)]
		[TestCase("targetRadius", 120)]
		[TestCase("startX", 621.99)]
		public async Task MapPolicyAcceptsDimensionsRadiusAndStartingPositionAtValidBoundary(string field, double value)
		{
			var path = Rebuild(files =>
			{
				var map = JsonNode.Parse(files["maps/demo_map.json"]); map[field] = value;
				files["maps/demo_map.json"] = Encoding.UTF8.GetBytes(map.ToJsonString());
			});
			var result = await Import(path); Assert.That(result.Published, Is.True, result.Message);
		}

		[TestCase("width", "800.0")]
		[TestCase("height", "480.0")]
		[TestCase("width", "8e2")]
		[TestCase("height", "4.8e2")]
		public async Task MapDimensionsRequireIntegerJsonTokens(string field, string token)
		{
			var path = Rebuild(files =>
			{
				var map = JsonNode.Parse(files["maps/demo_map.json"]).ToJsonString();
				var original = field == "width" ? "800" : "480";
				map = map.Replace("\"" + field + "\":" + original, "\"" + field + "\":" + token);
				Assert.That(map, Does.Contain("\"" + field + "\":" + token));
				files["maps/demo_map.json"] = Encoding.UTF8.GetBytes(map);
			});
			var result = await Import(path);
			Assert.That(result.Published, Is.False, $"Map dimension {field} must reject token {token}.");
			Assert.That(result.Error, Is.EqualTo(RetailImportError.InvalidArchive), result.Message);
		}

	}
}
