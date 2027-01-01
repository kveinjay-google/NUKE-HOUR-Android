#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Mods.Cnc.FileSystem;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailContentImporterTest
	{
		string root;
		string source;
		string content;

		[SetUp]
		public void SetUp()
		{
			root = Path.Combine(Path.GetTempPath(), "openra-retail-import-" + Guid.NewGuid().ToString("N"));
			source = Path.Combine(root, "source");
			content = Path.Combine(root, "Content");
			Directory.CreateDirectory(source);
		}

		[TearDown]
		public void TearDown()
		{
			if (Directory.Exists(root))
				Directory.Delete(root, true);
		}

		string WriteSource(string name, string value = "data")
		{
			if (Path.GetExtension(name).Equals(".mix", StringComparison.OrdinalIgnoreCase))
			{
				var entryName = Path.GetFileName(name).ToLowerInvariant() switch
				{
					"ra2.mix" => "local.mix",
					"language.mix" => "audio.mix",
					"ra2md.mix" => "localmd.mix",
					"langmd.mix" => "audiomd.mix",
					_ => "payload.bin",
				};
				return WriteMixSource(name, entryName);
			}

			var path = Path.Combine(source, name);
			File.WriteAllText(path, value);
			return path;
		}

		string WriteMixSource(string name, string entryName = "payload.bin", bool entryOutsideArchive = false)
		{
			var path = Path.Combine(source, name);
			using var stream = File.Create(path);
			using var writer = new BinaryWriter(stream);
			writer.Write((ushort)0);
			writer.Write((ushort)0);
			writer.Write((ushort)1);
			writer.Write((uint)1);
			writer.Write(PackageEntry.HashFilename(entryName, PackageHashType.CRC32));
			writer.Write(entryOutsideArchive ? 1000u : 0u);
			writer.Write(1u);
			writer.Write((byte)42);
			return path;
		}

		string GameZip(string entryName = "Games/RA2/RA2.MIX")
		{
			var mix = WriteSource("ra2.mix");
			var zip = Path.Combine(source, "game.zip");
			using var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create);
			using (var output = archive.CreateEntry(entryName).Open())
			using (var input = File.OpenRead(mix)) input.CopyTo(output);
			using (var writer = new StreamWriter(archive.CreateEntry("Games/RA2/ra2.exe").Open())) writer.Write("MZ executable");
			return zip;
		}

		[Test]
		public async Task GameZipImportsNestedResourcesWithoutManualExtraction()
		{
			var phases = new System.Collections.Generic.List<string>();
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(new[] { GameZip() }, content, long.MaxValue), CancellationToken.None,
				phase: phases.Add);
			Assert.That(result.Published, Is.True, result.Message);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.mix")), Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.exe")), Is.False);
			Assert.That(phases.Any(p => p.Contains("ZIP")), Is.True);
			Assert.That(Directory.GetDirectories(content, ".zip-import-*").Length, Is.Zero);
		}

		[TestCase("setup.exe", "安装程序")]
		[TestCase("readme.txt", "游戏资源")]
		public async Task ZipWithoutGameDataExplainsRequiredInput(string entryName, string expected)
		{
			var zip = Path.Combine(source, "installer.zip");
			using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
			using (var writer = new StreamWriter(archive.CreateEntry("Game/" + entryName).Open()))
				writer.Write("unsupported content");
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(new[] { zip }, content, long.MaxValue), CancellationToken.None);
			Assert.That(result.Published, Is.False);
			Assert.That(result.Message, Does.Contain(expected));
			Assert.That(result.Message, Does.Contain("ZIP"));
			Assert.That(result.Message, Does.Not.Contain("map.yaml"));
			Assert.That(Directory.Exists(Path.Combine(content, "ra2")), Is.False);
		}

		[Test]
		public async Task ZipCancellationCleansTemporaryExtraction()
		{
			using var cancel = new CancellationTokenSource();
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(new[] { GameZip() }, content, long.MaxValue), cancel.Token,
				(done, total) => cancel.Cancel());
			Assert.That(result.Published, Is.False);
			Assert.That(result.Error, Is.EqualTo(RetailImportError.Cancelled));
			Assert.That(Directory.GetDirectories(content, ".zip-import-*").Length, Is.Zero);
		}

		[Test]
		public async Task ZipConflictingNamesDoNotReplaceInstalledResources()
		{
			var zip = GameZip();
			using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Update))
			using (var writer = new StreamWriter(archive.CreateEntry("Other/ra2.mix").Open())) writer.Write("conflicting data");
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(new[] { zip }, content, long.MaxValue), CancellationToken.None);
			Assert.That(result.Published, Is.False);
			Assert.That(result.Error, Is.EqualTo(RetailImportError.DuplicateFile));
		}

		[TestCase("../ra2.mix")]
		[TestCase("/ra2.mix")]
		[TestCase("C:/ra2.mix")]
		public async Task UnsafeZipPathsNeverPublish(string name)
		{
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(new[] { GameZip(name) }, content, long.MaxValue), CancellationToken.None);
			Assert.That(result.Published, Is.False);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.mix")), Is.False);
		}

		[Test]
		public async Task ZipExpansionHonorsSpaceBudget()
		{
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(new[] { GameZip() }, content, 1), CancellationToken.None);
			Assert.That(result.Published, Is.False);
			Assert.That(result.Error, Is.EqualTo(RetailImportError.InsufficientSpace));
		}

		[Test]
		public void DesktopDirectoryImportIncludesMapsCampaignsAndSkipsExecutables()
		{
			WriteSource("ra2.mix");
			WriteSource("language.mix");
			WriteSource("multi.mix");
			WriteSource("maps01.mix");
			WriteSource("ra2.exe", "must not import");
			var result = OpenRA.Mods.RA2.Installer.RetailImportSourceAction.ImportDirectory(source, content, _ => { });
			Assert.That(result.Published, Is.True, result.Message);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "multi.mix")), Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "maps01.mix")), Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.exe")), Is.False);
		}

		[Test, Explicit("Opt-in real local retail import into isolated test storage.")]
		public void ImportLocalRetailDirectoryForRuntimeAcceptance()
		{
			var source = Environment.GetEnvironmentVariable("NUKEHOUR_TEST_RETAIL_SOURCE");
			var target = Environment.GetEnvironmentVariable("NUKEHOUR_TEST_RETAIL_TARGET");
			Assert.That(source, Is.Not.Null.And.Not.Empty);
			Assert.That(target, Is.Not.Null.And.Not.Empty);
			var result = OpenRA.Mods.RA2.Installer.RetailImportSourceAction.ImportDirectory(source, target, _ => { });
			Assert.That(result.Published, Is.True, result.Message);
		}

		RetailImportRequest BaseRequest(params string[] extras)
		{
			var files = new[] { WriteSource("ra2.mix"), WriteSource("language.mix") }.Concat(extras);
			return new RetailImportRequest(files, content, long.MaxValue);
		}

		[Test]
		public async Task InterruptedPublicationRestoresPreviousBeforeStartupNormalization()
		{
			Assert.That((await new RetailContentImporter().ImportAsync(BaseRequest(), CancellationToken.None)).Published, Is.True);
			Directory.Move(Path.Combine(content, "ra2"), Path.Combine(content, ".previous"));
			RetailContentImporter.NormalizeInstalledContent(content);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.mix")), Is.True);
		}

		[Test]
		public async Task SpaceBudgetIncludesRetainedInstalledFiles()
		{
			var importer = new RetailContentImporter();
			Assert.That((await importer.ImportAsync(BaseRequest(), CancellationToken.None)).Published, Is.True);
			var extra = WriteSource("multimd.mix");
			var result = await importer.ImportAsync(new RetailImportRequest(new[] { extra }, content,
				new FileInfo(extra).Length), CancellationToken.None);
			Assert.That(result.Error, Is.EqualTo(RetailImportError.InsufficientSpace));
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.mix")), Is.True);
		}

		[Test]
		public async Task CompleteBaseContentIsPublishedWithHashes()
		{
			var request = BaseRequest();
			using var sha = SHA256.Create();
			using var input = File.OpenRead(request.SourceFiles.Single(path =>
				Path.GetFileName(path).Equals("ra2.mix", StringComparison.OrdinalIgnoreCase)));
			var expected = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
			var result = await new RetailContentImporter().ImportAsync(request, CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(result.Error, Is.EqualTo(RetailImportError.None));
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.mix")), Is.True);
			Assert.That(result.Hashes["ra2.mix"], Is.EqualTo(expected));
			Assert.That(result.Status.CanEnterGame, Is.False);
		}

		[Test]
		public async Task ImportProgressCountsActualBytesAndMarksUnmeasuredFinalization()
		{
			var request = BaseRequest();
			long lastCopied = 0;
			var finalized = false;
			var expectedTotal = request.SourceFiles.Sum(path => new FileInfo(path).Length);
			var result = await new RetailContentImporter().ImportAsync(request, CancellationToken.None, (copied, total) =>
			{
				if (total == 0)
				{
					finalized = true;
					return;
				}
				Assert.That(total, Is.EqualTo(expectedTotal));
				Assert.That(copied, Is.InRange(lastCopied, total));
				lastCopied = copied;
			});
			Assert.That(result.Published, Is.True);
			Assert.That(lastCopied, Is.EqualTo(expectedTotal));
			Assert.That(finalized, Is.True);
		}

		[Test]
		public async Task ASecondImportAddsMapArchivesWithoutDiscardingExistingContent()
		{
			var importer = new RetailContentImporter();
			Assert.That((await importer.ImportAsync(BaseRequest(), CancellationToken.None)).Published, Is.True);

			var mapArchive = WriteSource("multimd.mix", "maps");
			var result = await importer.ImportAsync(
				new RetailImportRequest(new[] { mapArchive }, content, long.MaxValue), CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(result.Status.CanEnterGame, Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.mix")), Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "language.mix")), Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "multimd.mix")), Is.True);
		}

		[Test]
		public async Task RetailArchiveNamesArePublishedWithCanonicalLowercaseCasing()
		{
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(new[]
				{
					WriteSource("RA2.MIX"),
					WriteSource("LANGUAGE.MIX"),
					WriteSource("MULTIMD.MIX"),
				}, content, long.MaxValue), CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(Directory.EnumerateFiles(Path.Combine(content, "ra2"))
				.Select(Path.GetFileName), Is.EquivalentTo(new[]
				{
					"ra2.mix", "language.mix", "multimd.mix",
				}));
			Assert.That(result.Hashes.Keys, Is.EquivalentTo(new[]
			{
				"ra2.mix", "language.mix", "multimd.mix",
			}));
		}

		[Test]
		public void ExistingRetailArchivesAreMigratedToCanonicalLowercaseCasing()
		{
			var retailRoot = Path.Combine(content, "ra2");
			Directory.CreateDirectory(retailRoot);
			File.WriteAllText(Path.Combine(retailRoot, "RA2.MIX"), "base");
			File.WriteAllText(Path.Combine(retailRoot, "Multi.mix"), "maps");

			var normalize = typeof(RetailContentImporter).GetMethod(
				"NormalizeInstalledContent", BindingFlags.Public | BindingFlags.Static);
			Assert.That(normalize, Is.Not.Null,
				"Installed content needs an upgrade path that does not require re-importing retail files.");
			normalize.Invoke(null, new object[] { content });

			Assert.That(Directory.EnumerateFiles(retailRoot).Select(Path.GetFileName),
				Is.EquivalentTo(new[] { "ra2.mix", "multi.mix" }));
			Assert.That(File.ReadAllText(Path.Combine(retailRoot, "ra2.mix")), Is.EqualTo("base"));
			Assert.That(File.ReadAllText(Path.Combine(retailRoot, "multi.mix")), Is.EqualTo("maps"));
		}

		[TestCase("payload.dylib")]
		[TestCase("payload.exe")]
		[TestCase("payload.dll")]
		public async Task ExecutableExtensionsAreSkippedWhenImportingRetailContent(string name)
		{
			var result = await new RetailContentImporter().ImportAsync(
				BaseRequest(WriteSource(name)), CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(result.Files.Single(file => file.FileName == name).State, Is.EqualTo(RetailImportFileState.Skipped));
			Assert.That(File.Exists(Path.Combine(content, "ra2", name)), Is.False);
		}

		[Test]
		public async Task MixedSelectionReportsImportedSkippedAndFailedFilesWhilePublishingValidFiles()
		{
			var validBase = new[] { WriteSource("ra2.mix"), WriteSource("language.mix") };
			var brokenArchive = WriteInvalidMixSource("damaged.mix");
			var executable = WriteSource("gamemd.exe");
			var request = new RetailImportRequest(validBase.Concat(new[] { brokenArchive, executable, WriteSource("readme.txt") }), content, long.MaxValue);

			var result = await new RetailContentImporter().ImportAsync(request, CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(result.Files.Single(file => file.FileName == "gamemd.exe").State, Is.EqualTo(RetailImportFileState.Skipped));
			Assert.That(result.Files.Single(file => file.FileName == "readme.txt").State, Is.EqualTo(RetailImportFileState.Skipped));
			Assert.That(result.Files.Single(file => file.FileName == "damaged.mix").State, Is.EqualTo(RetailImportFileState.Failed));
			Assert.That(result.Files.Where(file => file.FileName is "ra2.mix" or "language.mix")
				.All(file => file.State == RetailImportFileState.Imported), Is.True);
			Assert.That(Directory.Exists(Path.Combine(content, "ra2")), Is.True);
		}

		[Test]
		public async Task ExecutableMagicIsRejectedEvenWithMixExtension()
		{
			var executable = Path.Combine(source, "payload.mix");
			File.WriteAllBytes(executable, new byte[] { 0xCF, 0xFA, 0xED, 0xFE, 1, 2, 3, 4 });

			var result = await new RetailContentImporter().ImportAsync(
				BaseRequest(executable), CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(result.Files.Single(f => f.FileName == "payload.mix").State, Is.EqualTo(RetailImportFileState.Failed));
			Assert.That(File.Exists(Path.Combine(content, "ra2", "payload.mix")), Is.False);
		}

		[Test]
		public async Task UnsupportedOnlySelectionsAreSkippedAndExplained()
		{
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(new[] { WriteSource("notes.txt") }, content, long.MaxValue), CancellationToken.None);

			Assert.That(result.Error, Is.EqualTo(RetailImportError.UnsupportedFile));
			Assert.That(result.Files.Single(file => file.FileName == "notes.txt").State, Is.EqualTo(RetailImportFileState.Skipped));
			Assert.That(result.Message, Does.Contain("No supported game data files"));
		}

		[TestCase("custom.oramap")]
		[TestCase("custom.zip")]
		public async Task ValidOpenRaMapPackagesAreAccepted(string name)
		{
			var map = WriteOpenRaMapSource(name);
			var result = await new RetailContentImporter().ImportAsync(
				BaseRequest(map), CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(result.Error, Is.EqualTo(RetailImportError.None));
			Assert.That(result.Status.CanEnterGame, Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", name)), Is.True);
		}

		[TestCase("broken.oramap")]
		[TestCase("broken.zip")]
		public async Task InvalidOpenRaMapPackagesAreRejectedBeforePublishing(string name)
		{
			var result = await new RetailContentImporter().ImportAsync(
				BaseRequest(WriteSource(name, "not a map package")), CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(result.Files.Single(f => f.FileName == name).State, Is.EqualTo(RetailImportFileState.Failed));
			Assert.That(File.Exists(Path.Combine(content, "ra2", name)), Is.False);
			Assert.That(Directory.Exists(Path.Combine(content, "ra2")), Is.True);
		}

		[Test]
		public async Task CancellationDoesNotPublishContent()
		{
			using var cancellation = new CancellationTokenSource();
			cancellation.Cancel();

			var result = await new RetailContentImporter().ImportAsync(BaseRequest(), cancellation.Token);

			Assert.That(result.Error, Is.EqualTo(RetailImportError.Cancelled));
			Assert.That(Directory.Exists(Path.Combine(content, "ra2")), Is.False);
		}

		[Test]
		public async Task InsufficientSpaceIsRejectedBeforeCopy()
		{
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(BaseRequest().SourceFiles, content, 1), CancellationToken.None);

			Assert.That(result.Error, Is.EqualTo(RetailImportError.InsufficientSpace));
			Assert.That(Directory.Exists(Path.Combine(content, ".staging")), Is.False);
		}

		[Test]
		public async Task DifferentSizedValidRetailArchivesAreNotHashOrSizeLocked()
		{
			var request = BaseRequest();
			var file = request.SourceFiles.First();
			using (var stream = File.Open(file, FileMode.Open, FileAccess.Write))
			using (var writer = new BinaryWriter(stream))
			{
				stream.Position = 6; writer.Write(4096u);
				stream.Position = 18; writer.Write(4096u);
				stream.SetLength(22 + 4096);
			}
			Assert.That((await new RetailContentImporter().ImportAsync(request, default)).Published, Is.True);
		}

		[Test]
		public async Task SameSizeDifferentArchivesAreNeverSilentlyCombined()
		{
			var request = BaseRequest();
			var nested = Path.Combine(source, "AnotherLanguage"); Directory.CreateDirectory(nested);
			var duplicate = Path.Combine(nested, "RA2.MIX");
			File.Copy(request.SourceFiles.First(), duplicate);
			using (var stream = File.Open(duplicate, FileMode.Open, FileAccess.Write))
			{ stream.Position = stream.Length - 1; stream.WriteByte(43); }
			var result = await new RetailContentImporter().ImportAsync(new RetailImportRequest(
				request.SourceFiles.Append(duplicate), content, long.MaxValue), default);
			Assert.That(result.Files.Count(f => f.State == RetailImportFileState.Failed), Is.EqualTo(2));
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.mix")), Is.False);
			Assert.That(result.Files.First(f => f.State == RetailImportFileState.Failed).Message, Does.Contain("AnotherLanguage"));
			Assert.That(Directory.Exists(Path.Combine(content, "ra2")), Is.True);
		}

		[Test]
		public async Task IdenticalArchivesInSplitInstallationAreImportedOnce()
		{
			var request = BaseRequest(WriteSource("ra2md.mix"), WriteSource("langmd.mix"));
			var nested = Path.Combine(source, "Yuri"); Directory.CreateDirectory(nested);
			var duplicate = Path.Combine(nested, "RA2.MIX");
			File.Copy(request.SourceFiles.Single(x => Path.GetFileName(x) == "ra2.mix"), duplicate);
			var result = await new RetailContentImporter().ImportAsync(new RetailImportRequest(
				request.SourceFiles.Append(duplicate), content, long.MaxValue), default);
			Assert.That(result.Published, Is.True);
			Assert.That(result.Status.CanLaunchYuriGame, Is.True);
			Assert.That(result.Hashes.Count, Is.EqualTo(4));
		}

		[Test]
		public async Task MissingBaseFailureListsRequiredFiles()
		{
			var result = await new RetailContentImporter().ImportAsync(new RetailImportRequest(
				new[] { WriteSource("ra2md.mix"), WriteSource("langmd.mix") }, content, long.MaxValue), default);
			Assert.That(result.Error, Is.EqualTo(RetailImportError.IncompleteBaseContent));
			Assert.That(result.Message, Does.Contain("ra2.mix").And.Contain("language.mix"));
		}

		[Test]
		public async Task DuplicateNamesAreRejectedCaseInsensitively()
		{
			var duplicateDirectory = Path.Combine(source, "duplicate");
			Directory.CreateDirectory(duplicateDirectory);
			var duplicate = Path.Combine(duplicateDirectory, "RA2.MIX");
			File.WriteAllText(duplicate, "duplicate");

			var result = await new RetailContentImporter().ImportAsync(
				BaseRequest(duplicate), CancellationToken.None);

			Assert.That(result.Files.Count(f => f.State == RetailImportFileState.Failed), Is.EqualTo(2));
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2.mix")), Is.False);
		}

		[Test]
		public async Task StaleStagingIsCleanedBeforeSuccessfulImport()
		{
			var stale = Path.Combine(content, ".staging", "interrupted");
			Directory.CreateDirectory(stale);
			File.WriteAllText(Path.Combine(stale, "partial.mix"), "partial");

			var result = await new RetailContentImporter().ImportAsync(BaseRequest(), CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(Directory.EnumerateFileSystemEntries(Path.Combine(content, ".staging")), Is.Empty);
		}

		[Test]
		public async Task RejectedIncrementalImportPreservesPreviousReadyDirectory()
		{
			var importer = new RetailContentImporter();
			Assert.That((await importer.ImportAsync(BaseRequest(), CancellationToken.None)).Published, Is.True);
			File.WriteAllText(Path.Combine(content, "ra2", "marker.dat"), "previous");
			var executable = Path.Combine(source, "replacement.mix");
			File.WriteAllBytes(executable, new byte[] { 0x4D, 0x5A, 1, 2, 3, 4 });

			var failed = await importer.ImportAsync(
				new RetailImportRequest(new[] { executable }, content, long.MaxValue),
				CancellationToken.None);

			Assert.That(failed.Error, Is.EqualTo(RetailImportError.ExecutableContent));
			Assert.That(File.ReadAllText(Path.Combine(content, "ra2", "marker.dat")), Is.EqualTo("previous"));
		}

		[Test]
		public async Task TruncatedKnownMixArchiveCannotSatisfyRuntimeReadiness()
		{
			var result = await new RetailContentImporter().ImportAsync(
				new RetailImportRequest(new[]
				{
					WriteMixSource("ra2.mix", "local.mix"),
					WriteMixSource("language.mix", "audio.mix"),
					WriteInvalidMixSource("multimd.mix"),
				}, content, long.MaxValue), CancellationToken.None);

			Assert.That(result.Published, Is.True);
			Assert.That(result.Files.Single(f => f.FileName == "multimd.mix").State, Is.EqualTo(RetailImportFileState.Failed));
			Assert.That(File.Exists(Path.Combine(content, "ra2", "multimd.mix")), Is.False);
		}

		[Test]
		public async Task BadMapDoesNotDiscardGoodMapOrIncompleteRetailContent()
		{
			var good = WriteOpenRaMapSource("good.oramap");
			var bad = WriteSource("unrelated.zip", "not a map");
			var result = await new RetailContentImporter().ImportAsync(new RetailImportRequest(
				new[] { good, bad, WriteSource("ra2md.mix") }, content, long.MaxValue), default);
			Assert.That(result.Published, Is.True);
			Assert.That(result.Status.CanLaunchBaseGame, Is.False);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "good.oramap")), Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "unrelated.zip")), Is.False);
			Assert.That(result.Files.Single(f => f.FileName == "unrelated.zip").State, Is.EqualTo(RetailImportFileState.Failed));
			var completed = await new RetailContentImporter().ImportAsync(BaseRequest(), default);
			Assert.That(completed.Status.CanLaunchBaseGame, Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "good.oramap")), Is.True);
			Assert.That(File.Exists(Path.Combine(content, "ra2", "ra2md.mix")), Is.True);
		}

		[TestCase("readme.map")]
		[TestCase("readme.mpr")]
		[TestCase("readme.yrm")]
		public async Task FakeLegacyMapIsRejectedWithoutBlockingValidContent(string name)
		{
			var result = await new RetailContentImporter().ImportAsync(BaseRequest(WriteSource(name, "not a map")), default);
			Assert.That(result.Published, Is.True);
			Assert.That(result.Files.Single(f => f.FileName == name).State, Is.EqualTo(RetailImportFileState.Failed));
			Assert.That(File.Exists(Path.Combine(content, "ra2", name)), Is.False);
		}

		[Test]
		public async Task SourceDisappearingDuringCopyDoesNotBlockOtherFilesOrReplaceInstalledVersion()
		{
			var importer = new RetailContentImporter();
			await importer.ImportAsync(BaseRequest(), default);
			var old = File.ReadAllBytes(Path.Combine(content, "ra2", "language.mix"));
			var request = BaseRequest(WriteOpenRaMapSource("new.oramap"));
			var removed = false;
			var result = await importer.ImportAsync(request, default, (done, total) =>
			{
				if (!removed && done > 0)
				{
					removed = true;
					File.Delete(Path.Combine(source, "language.mix"));
				}
			});
			Assert.That(result.Published, Is.True);
			Assert.That(result.Files.Single(f => f.FileName == "language.mix").State, Is.EqualTo(RetailImportFileState.Failed));
			Assert.That(File.ReadAllBytes(Path.Combine(content, "ra2", "language.mix")), Is.EqualTo(old));
			Assert.That(File.Exists(Path.Combine(content, "ra2", "new.oramap")), Is.True);
		}

		string WriteInvalidMixSource(string name)
		{
			var path = Path.Combine(source, name);
			File.WriteAllText(path, "not a mix archive");
			return path;
		}

		string WriteOpenRaMapSource(string name)
		{
			var path = Path.Combine(source, name);
			using var archive = System.IO.Compression.ZipFile.Open(
				path, System.IO.Compression.ZipArchiveMode.Create);
			using (var writer = new StreamWriter(archive.CreateEntry("map.yaml").Open()))
				writer.Write(
					"MapFormat: 12\nRequiresMod: ra2\nPlayers:\n" +
					"\tPlayerReference@Multi0:\n\t\tPlayable: True\n" +
					"\tPlayerReference@Multi1:\n\t\tPlayable: True\n" +
					"Actors:\n\tActor0: mpspawn\n\tActor1: mpspawn\n");

			archive.CreateEntry("map.bin");
			return path;
		}

		[Test]
		public void MixReaderRejectsEntriesOutsideTheArchiveDataArea()
		{
			Assert.Throws<InvalidDataException>(() =>
			{
				using var stream = File.OpenRead(WriteMixSource("invalid.mix", entryOutsideArchive: true));
				using var _ = new MixLoader.MixFile(stream, "invalid.mix", new[] { "payload.bin" });
			});
		}

		[Test]
		public void MixReaderExposesRawEntryCountWithoutRequiringAFilenameDatabase()
		{
			using var stream = File.OpenRead(WriteMixSource("valid.mix"));
			using var mix = new MixLoader.MixFile(stream, "valid.mix", new[] { "payload.bin" });
			var entryCount = typeof(MixLoader.MixFile).GetProperty("EntryCount");

			Assert.That(entryCount, Is.Not.Null,
				"Retail validation needs the raw archive count even when filenames are unresolved.");
			Assert.That(entryCount?.GetValue(mix), Is.EqualTo(1));
		}
	}
}
