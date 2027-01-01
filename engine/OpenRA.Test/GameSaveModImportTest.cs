using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class GameSaveModImportTest
	{
		const string Standard = "nukehour-storage-v1";
		string root;
		string mapUid;
		bool previousClassic;
		ModData previousData;
		string Mods => Path.Combine(root, "Mods");
		string Maps => Path.Combine(root, "maps", "ra2");
		string Saves => Path.Combine(root, "Saves", "ra2");
		string Original => Path.Combine(root, "original.orasav");

		[SetUp]
		public void SetUp()
		{
			previousClassic = Game.UseClassicYuri;
			previousData = Game.ModData;
			Game.UseClassicYuri = false;
			Game.ModData = null;
			root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "save-mod-import-" + Guid.NewGuid())).FullName;
		}

		[TearDown]
		public void TearDown()
		{
			Game.ModData = previousData;
			Game.UseClassicYuri = previousClassic;
			Directory.Delete(root, true);
		}

		string Activate()
		{
			var source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
			File.WriteAllText(Path.Combine(source, "rules.ini"), "[E1]\nStrength=222");
			var manager = new ModManagement(Mods);
			var active = manager.Import(source, "Test");
			manager.Activate(active.Id);
			var overlay = new LegacyModRuntimeOverlay();
			overlay.Initialize(null, Mods);
			Assert.That(overlay.SelectedModId, Is.EqualTo(active.Id));
			Assert.That(overlay.Fingerprint, Is.Not.Null.And.Not.EqualTo(active.Id));
			return RuntimeMapOverlayIdentity.StorageVersion(Standard, overlay.Fingerprint);
		}

		string Export(string storage)
		{
			using var map = new FileSystem.Folder(Path.Combine(root, "source-map"));
			map.Update("map.yaml", Encoding.UTF8.GetBytes("MapFormat: 12\nRequiresMod: ra2\n"));
			map.Update("map.bin", new byte[] { 1 });
			var lobby = new Session();
			mapUid = Map.ComputeUID(map);
			lobby.GlobalSettings.Map = mapUid;
			var snapshot = new GameSaveSnapshot(120, 91, 2, 120, 41, 40, 43, 3, 3, 400, 500, 1.5f,
				new Dictionary<string, int> { ["Multi0"] = 3 },
				Enumerable.Range(41, 3).Select(frame => new OrderPacket(Array.Empty<Order>()).Serialize(frame)),
				new OrderPacket(Array.Empty<Order>()).Serialize(0), new byte[] { 1, 2, 3 },
				SavedWorldRulesTest.Create(SavedWorldRulesTest.Sections()));
			GameSave.CreateSnapshot(lobby, null, snapshot).Save(Original);
			var archive = Original + ".zip";
			GameSavePackage.Export(Original, map, archive, "ra2", storage);
			return archive;
		}

		Task<RetailImportResult> Import(params string[] paths) =>
			new RetailContentImporter().ImportAsync(new RetailImportRequest(paths,
				Path.Combine(root, "Content") + Path.DirectorySeparatorChar), default);

		void AssertUnpublished(RetailImportResult result)
		{
			Assert.That(result.Published, Is.False);
			Assert.That(Directory.Exists(Saves), Is.False);
			Assert.That(Directory.Exists(Maps), Is.False);
			Assert.That(Directory.EnumerateDirectories(root, ".save-import-*"), Is.Empty);
		}

		[Test]
		public async Task LauncherImportsIntoRuntimeStorageAndReusesMountedMap()
		{
			var storage = Activate();
			var archive = Export(storage);
			var result = await Import(archive, Original);
			Assert.That(result.Published, Is.True, result.Message);
			Assert.That(result.Files.Select(file => file.State), Is.EqualTo(new[] { RetailImportFileState.Imported, RetailImportFileState.Failed }));
			Assert.That(result.Files[1].Message, Does.Contain(".orasav.zip"));
			var directory = Path.Combine(Saves, storage);
			Assert.That(File.ReadAllBytes(Path.Combine(directory, Path.GetFileName(Original))), Is.EqualTo(File.ReadAllBytes(Original)));
			Assert.That((await Import(archive)).Published, Is.True);
			Assert.That(Directory.GetFiles(directory, "*.orasav"), Has.Length.EqualTo(2));
			Assert.That(Directory.Exists(Path.Combine(Saves, Standard)), Is.False);
			Assert.That(Directory.Exists(Path.Combine(Maps, storage)), Is.False);
			var installed = Directory.GetFiles(Path.Combine(Maps, Standard), "*.oramap").Single();
			using var map = new FileSystem.ZipFileLoader.ReadOnlyZipFile(File.OpenRead(installed), installed);
			Assert.That(Map.ComputeUID(map), Is.EqualTo(mapUid));
		}

		[Test]
		public async Task ChangedRulesWithSameManagedIdRejectPreviousPackage()
		{
			var archive = Export(Activate());
			var manager = new ModManagement(Mods);
			var id = manager.Active.Id;
			File.WriteAllText(Path.Combine(manager.ContentDirectory(id), "rules.ini"), "[E1]\nStrength=333");
			AssertUnpublished(await Import(archive));
			Assert.That(manager.Active.Id, Is.EqualTo(id));
		}

		[TestCase(false)]
		[TestCase(true)]
		public async Task ModPackageCannotCrossIntoBuiltInStorage(bool classic)
		{
			var archive = Export(Activate());
			var manager = new ModManagement(Mods);
			var id = manager.Active.Id;
			if (!classic)
				manager.Deactivate();

			Game.UseClassicYuri = classic;
			AssertUnpublished(await Import(archive));
			Assert.That(manager.Active?.Id, Is.EqualTo(classic ? id : null));
		}

		[Test]
		public async Task StandardPackageAndStandaloneSaveRemainImportableAfterDeactivation()
		{
			Activate();
			var archive = Export(Standard);
			AssertUnpublished(await Import(archive, Original));
			new ModManagement(Mods).Deactivate();
			var result = await Import(archive, Original);
			Assert.That(result.Published, Is.True, result.Message);
			Assert.That(Directory.GetFiles(Path.Combine(Saves, Standard), "*.orasav"), Has.Length.EqualTo(2));
		}

		[Test]
		public async Task BrokenSelectionNeverFallsBackToStandardOrRewritesTheSelection()
		{
			var archive = Export(Standard);
			Directory.CreateDirectory(Mods);
			var selection = Path.Combine(Mods, "active.txt");
			File.WriteAllText(selection, new string('a', 64));
			AssertUnpublished(await Import(archive, Original));
			Assert.That(File.ReadAllText(selection), Is.EqualTo(new string('a', 64)));
		}

		[Test]
		public async Task MapIdentityIsStillCheckedBeforePublication()
		{
			var archive = Export(Activate());
			using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
			{
				var manifest = zip.GetEntry("manifest.txt");
				string original;
				using (var reader = new StreamReader(manifest.Open()))
					original = reader.ReadToEnd();
				manifest.Delete();
				using var writer = new StreamWriter(zip.CreateEntry("manifest.txt").Open());
				writer.Write(original.Replace(mapUid, "wrong-map"));
			}

			var result = await Import(archive);
			AssertUnpublished(result);
			Assert.That(result.Message, Does.Contain("Map identity mismatch"));
		}
	}
}
