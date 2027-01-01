using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class ModManagementImportSafetyTest
	{
		[Test] public void CorruptOversizedAndEscapingCatalogEntriesRemainBoundedAndHidden()
		{
			var root = Path.Combine(Path.GetTempPath(), "mod-catalog-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
			var malformed = Path.Combine(root, new string('a', 64)); Directory.CreateDirectory(malformed); File.WriteAllText(Path.Combine(malformed, "manifest.json"), "{broken");
			var oversized = Path.Combine(root, new string('b', 64)); Directory.CreateDirectory(oversized); File.WriteAllText(Path.Combine(oversized, "manifest.json"), new string('x', 262145));
			var escaping = Path.Combine(root, new string('c', 64)); Directory.CreateDirectory(escaping);
			File.WriteAllText(Path.Combine(escaping, "manifest.json"), "{\"Id\":\"" + new string('c', 64) + "\",\"Fingerprint\":\"" + new string('c', 64) + "\",\"Name\":\"bad\",\"Rules\":[\"../outside.ini\"],\"Maps\":[],\"Reports\":[]}");
			var manager = new ModManagement(root);
			Assert.That(manager.List(), Is.Empty); Assert.That(manager.CatalogErrors, Has.Count.EqualTo(3));
		}
		[TestCase(false)]
		[TestCase(true)]
		public void MacMetadataDoesNotBecomeRepublicGameData(bool archive)
		{
			var root = Path.Combine(Path.GetTempPath(), "mod-mac-metadata-" + Guid.NewGuid().ToString("N"));
			var source = Path.Combine(root, "GHra2");
			Directory.CreateDirectory(Path.Combine(source, "__MACOSX"));
			File.WriteAllText(Path.Combine(source, "rules.ini"), "[CMCV]\nImage=SMCV\n[CACNST]\nImage=NACNST");
			File.WriteAllBytes(Path.Combine(source, "__MACOSX", "._expand01.mix"), new byte[255]);
			File.WriteAllBytes(Path.Combine(source, "._expand02.mix"), new byte[255]);
			var input = source;
			if (archive)
			{
				input = Path.Combine(root, "GHra2.zip");
				ZipFile.CreateFromDirectory(source, input);
			}
			var manager = new ModManagement(Path.Combine(root, "private"));
			var imported = manager.ImportRepublic(input);
			Assert.That(manager.List().Single().Id, Is.EqualTo(imported.Id));
			Assert.That(Directory.GetFiles(manager.ContentDirectory(imported.Id), "*.mix", SearchOption.AllDirectories), Is.Empty);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RepublicImportsOnlyNamedInputsAndReferencedLooseAssets(bool archive)
		{
			var root = Path.Combine(Path.GetTempPath(), "mod-whitelist-" + Guid.NewGuid().ToString("N"));
			var source = Path.Combine(root, "GHra2");
			Directory.CreateDirectory(source);
			File.WriteAllText(Path.Combine(source, "rules.ini"), "[CMCV]\nImage=SMCV\n[CACNST]\nImage=NACNST");
			File.WriteAllBytes(Path.Combine(source, "smcv.vxl"), new byte[10]);
			foreach (var name in new[] { "unrelated.mix", "unrelated.ini", "unrelated.shp", "unrelated.bag", "unrelated.idx", "movies01.mix" })
				File.WriteAllBytes(Path.Combine(source, name), new byte[] { 1 });
			var input = source;
			if (archive)
			{
				input = Path.Combine(root, "GHra2.zip");
				ZipFile.CreateFromDirectory(source, input);
			}
			var manager = new ModManagement(Path.Combine(root, "private"));
			var imported = manager.ImportRepublic(input);
			var files = Directory.GetFiles(manager.ContentDirectory(imported.Id), "*", SearchOption.AllDirectories).Select(Path.GetFileName).ToArray();
			Assert.That(files, Is.EquivalentTo(new[] { "manifest.json", "rules.ini", "smcv.vxl" }));
		}

		[Test]
		public void UnrelatedArchiveEntriesDoNotConsumeTheGameFileLimit()
		{
			var root = Path.Combine(Path.GetTempPath(), "mod-whitelist-many-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(root);
			var input = Path.Combine(root, "GHra2.zip");
			using (var zip = ZipFile.Open(input, ZipArchiveMode.Create))
			{
				using (var writer = new StreamWriter(zip.CreateEntry("rules.ini").Open()))
					writer.Write("[CMCV]\nImage=SMCV\n[CACNST]\nImage=NACNST");
				for (var i = 0; i < 5000; i++) zip.CreateEntry("unused" + i + ".mix");
			}
			var manager = new ModManagement(Path.Combine(root, "private"));
			var imported = manager.ImportRepublic(input);
			Assert.That(manager.List().Single().Id, Is.EqualTo(imported.Id));
		}

		[Test]
		public void PrivateRepublicArchivePublishesSelectableCatalogEntry()
		{
			var source = Environment.GetEnvironmentVariable("RA2_REPUBLIC_ARCHIVE");
			if (string.IsNullOrEmpty(source)) Assert.Ignore("Set RA2_REPUBLIC_ARCHIVE for user-owned input.");
			var manager = new ModManagement(Path.Combine(Path.GetTempPath(), "mod-private-zip-" + Guid.NewGuid().ToString("N")));
			var imported = manager.ImportRepublic(source);
			Assert.That(manager.List().Single().Id, Is.EqualTo(imported.Id));
			manager.Activate(imported.Id);
			Assert.That(manager.Active.Id, Is.EqualTo(imported.Id));
		}

		[TestCase(false)][TestCase(true)] public void UnsafeZipEntriesAreRejectedAndOwnStagingIsCleaned(bool symlink)
		{
			var root = Path.Combine(Path.GetTempPath(), "mod-zip-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
			var zipPath = Path.Combine(root, "source.zip");
			using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
			{
				var entry = zip.CreateEntry("Rules.ini"); if (symlink) entry.ExternalAttributes = unchecked((int)0xa1ff0000);
				using (var writer = new StreamWriter(entry.Open())) writer.Write("[E1]\nCost=42");
				if (!symlink) { using var writer = new StreamWriter(zip.CreateEntry("rules.ini").Open()); writer.Write("[E1]\nCost=99"); }
			}
			var storage = Path.Combine(root, "private"); var manager = new ModManagement(storage);
			Assert.Throws<InvalidDataException>(() => manager.Import(zipPath, "bad"));
			Assert.That(Directory.EnumerateDirectories(storage, ".import-*"), Is.Empty);
			Assert.That(manager.List(), Is.Empty);
		}
	}
}
