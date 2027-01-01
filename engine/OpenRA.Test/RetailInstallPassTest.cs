#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Mods.RA2.Content;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailInstallPassTest
	{
		static readonly Type PassType = typeof(RetailMapInstaller).Assembly.GetType("OpenRA.Mods.RA2.Content.RetailInstallPass", true);
		static readonly bool TimingOnly = (bool)PassType.GetField("TimingOnly").GetValue(null);
		static readonly Func<Stream, bool> Validator = (Func<Stream, bool>)typeof(RetailMapInstaller)
			.GetMethod("ValidatePackage", BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(Func<Stream, bool>));

		string root, cache, path;
		int scans;

		sealed class ForwardOnly : MemoryStream
		{
			public ForwardOnly(byte[] bytes) : base(bytes, false) { }
			public override bool CanSeek => false;
		}

		[SetUp]
		public void SetUp()
		{
			root = Path.Combine(Path.GetTempPath(), "retail-pass-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(root);
			cache = Path.Combine(root, "validated.bin");
			path = Path.Combine(root, "test.oramap");
			scans = 0;
		}

		[TearDown]
		public void TearDown() => Directory.Delete(root, true);

		object Start() => Activator.CreateInstance(PassType, cache);

		static void Finish(object pass) => PassType.GetMethod("Finish").Invoke(pass, new object[] { "test" });

		bool Check(object pass, string identity)
		{
			bool Validate(Stream stream)
			{
				scans++;
				return Validator(stream);
			}

			return (bool)PassType.GetMethod("Check").Invoke(pass, new object[] { path, identity, (Func<Stream, bool>)Validate });
		}

		static readonly byte[] MissionSource = Encoding.ASCII.GetBytes(
			"[Basic]\nName=Fixture\n[Map]\nTheater=TEMPERATE\nSize=0,0,8,4\nLocalSize=0,0,8,4\n[IsoMapPack5]\n1=AAAAAA==\n");

		void WriteMap(bool unsafeEntry = false, string mission = null, string fault = null)
		{
			using var stream = File.Create(path);
			using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
			void Add(string name, byte[] data)
			{
				using var target = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
				if (fault != "empty-" + name)
					target.Write(data);
			}

			const string Metadata = "MapFormat: 12\nRequiresMod: ra2\nTitle: Fixture\nAuthor: QA\nTileset: TEMPERATE\n" +
				"MapSize: 8,8\nBounds: 0,0,8,8\n";
			const string FirstPlayer = "Players:\n\tPlayerReference@Neutral:\n\t\tName: Neutral\n\t\tOwnsWorld: True\n" +
				"\tPlayerReference@Multi0:\n\t\tName: Multi0\n\t\tPlayable: True\n";
			var text = Metadata + (mission == null
				? "Visibility: Lobby\nCategories: Conquest\n" + FirstPlayer +
					"\tPlayerReference@Multi1:\n\t\tName: Multi1\n\t\tPlayable: True\nActors:\n" +
					"\tActor0: mpspawn\n\t\tOwner: Neutral\n\t\tLocation: 1,1\n" +
					"\tActor1: mpspawn\n\t\tOwner: Neutral\n\t\tLocation: 2,2\n"
				: "Visibility: MissionSelector\nCategories: Campaign\n" + FirstPlayer +
					"Actors:\nRules:\n\tWorld:\n\t\tRetailCampaignRuntime:\n\t\t\tPlayer: Multi0\n" +
					$"\t\t\tMission: {mission}\n\t\tMissionData:\n\t\t\tMissionId: {mission}\n" +
					$"\t\t\tBrowserTitle: mission-{mission}-title\n");
			if (fault == "bad-bounds")
				text = text.Replace("Bounds: 0,0,8,8", "Bounds: 1,1,8,8");
			if (fault == "duplicate-field")
				text += "MapSize: 8,8\n";
			if (fault == "misplaced-spawns")
				text = text.Replace("Actors:\n", "Actors:\nRules:\n");
			Add("map.yaml", Encoding.UTF8.GetBytes(text));

			// Same little-endian fields and complete layers as Map.SaveBinaryData.
			const int Cells = 8 * 8;
			var terrain = new byte[17 + 6 * Cells];
			using (var writer = new BinaryWriter(new MemoryStream(terrain)))
			{
				writer.Write((byte)2);
				writer.Write((ushort)8);
				writer.Write((ushort)8);
				writer.Write(17);
				writer.Write(17 + 3 * Cells);
				writer.Write(17 + 4 * Cells);
			}

			if (fault == "bad-version") terrain[0] = 3;
			if (fault == "wrong-size") terrain[1] = 9;
			if (fault == "bad-tiles") terrain[5]++;
			if (fault == "bad-heights") terrain[9]++;
			if (fault == "bad-resources") terrain[13]++;
			if (fault == "short-layer") terrain = terrain[..^1];
			if (fault == "trailer") Array.Resize(ref terrain, terrain.Length + 1);
			Add("map.bin", terrain);
			if (fault == "duplicate-bin")
				Add("MAP.BIN", terrain);
			var preview = new Png(new byte[8 * 8 * 4], SpriteFrameType.Rgba32, 8, 8).Save();
			if (fault == "bad-preview") preview[^1] ^= 1;
			if (fault == "truncated-preview") preview = preview[..^12];
			Add("map.png", preview);

			if (mission != null)
				Add("mission.ini", fault switch
				{
					"wrong-source" => Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(MissionSource).Replace("Fixture", "Changed")),
					"bad-ini" => Encoding.ASCII.GetBytes("[Basic]\nName=Fixture\n"),
					_ => MissionSource,
				});

			if (unsafeEntry)
				archive.CreateEntry("scripts/map.lua");
		}

		static object InstallLegacyMap(object pass, Stream input, string root)
		{
			var install = typeof(RetailMapInstaller).GetMethod("InstallLegacyMap", BindingFlags.NonPublic | BindingFlags.Static);
			// The save-retention patch removes the legacy lazy UID argument.
			var args = install.GetParameters().Length == 7
				? new object[] { null, input, "multi.mix", "arena.map", root, root, pass }
				: new object[] { null, input, "multi.mix", "arena.map", root, root, null, pass };
			return install.Invoke(null, args);
		}

		[Test]
		public void InventoryAndRelaunchInspectOnceUnlessMeasuringTheUnoptimizedPath()
		{
			WriteMap();
			var pass = Start();
			Assert.That(Check(pass, "source-v7"), Is.True);
			Assert.That(Check(pass, null), Is.True);
			Finish(pass);
			Assert.That(File.Exists(cache), Is.EqualTo(!TimingOnly));

			var next = Start();
			Assert.That(Check(next, "source-v7"), Is.True);
			Assert.That(Check(next, null), Is.True);
			Assert.That(scans, Is.EqualTo(TimingOnly ? 4 : 1));

			// Offline-only and third-party files cannot use a prior receipt.
			Assert.That(Check(Start(), null), Is.True);
			Assert.That(scans, Is.EqualTo(TimingOnly ? 5 : 2));
		}

		[Test]
		public void SameSizeSameTimestampMutationAndDeletionAreObserved()
		{
			WriteMap();
			var pass = Start();
			Assert.That(Check(pass, "source-v7"), Is.True);
			Finish(pass);
			var timestamp = File.GetLastWriteTimeUtc(path);
			var bytes = File.ReadAllBytes(path);
			// Alter the timestamp in a ZIP local header. Entry contents and validators still pass.
			bytes[10] ^= 1;
			File.WriteAllBytes(path, bytes);
			File.SetLastWriteTimeUtc(path, timestamp);
			Assert.That(RetailMapInstaller.TryValidateOpenRaMapPackage(path, out _), Is.True);
			Assert.That(Check(pass, null), Is.EqualTo(TimingOnly));
			Assert.That(Check(Start(), "source-v7"), Is.EqualTo(TimingOnly));

			File.Delete(path);
			Assert.That(Check(pass, null), Is.False);
			Assert.That(Check(Start(), "source-v7"), Is.False);
			WriteMap(true);
			Assert.That(Check(Start(), null), Is.False);
			Assert.That(Check(Start(), "source-v7"), Is.False);
		}

		[Test]
		public void OnlyAValidatedAndPublishedReplacementCanBeReused()
		{
			var pass = Start();
			var staging = path + ".staging";
			WriteMap(true);
			File.Move(path, staging);
			var checkStaging = PassType.GetMethod("CheckStaging");
			var args = new object[] { staging, Validator, null };
			Assert.That(checkStaging.Invoke(pass, args), Is.False);
			Assert.That(args[2], Is.Null);
			Assert.That(File.Exists(cache), Is.False);

			WriteMap();
			File.Move(path, staging, true);
			Assert.That(checkStaging.Invoke(pass, args), Is.True);
			File.Move(staging, path);
			PassType.GetMethod("Confirm").Invoke(pass, new[] { path, "source-v7", args[2] });
			Assert.That(Check(pass, null), Is.True);
			Finish(pass);
			Assert.That(Check(Start(), "source-v7"), Is.True);
			Assert.That(scans, Is.EqualTo(TimingOnly ? 2 : 0));
		}

		[Test]
		public void BadReceiptsAndValidationFailuresNeverAuthorizeAnotherPackage()
		{
			WriteMap();
			var first = Start();
			Assert.That(Check(first, "source-v7"), Is.True);
			Finish(first);
			Assert.That(Check(Start(), "different-source-v7"), Is.EqualTo(TimingOnly));
			Assert.That(Check(Start(), "source-v6"), Is.EqualTo(TimingOnly));
			if (!TimingOnly)
			{
				var bytes = File.ReadAllBytes(cache);
				bytes[0] ^= 1;
				File.WriteAllBytes(cache, bytes);
			}

			WriteMap(true);
			var second = Start();
			Assert.That(Check(second, "source-v7"), Is.False);
			Finish(second);
			WriteMap();
			Assert.That(Check(Start(), "source-v7"), Is.True);
			File.WriteAllBytes(cache, new byte[1]);
			File.WriteAllText(path, "invalid archive");
			Assert.That(Check(Start(), "source-v7"), Is.False);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void ReadsOnlyTheSelectedSegmentAndRestoresInputForConversion(bool seekable)
		{
			var bytes = new byte[] { 8, 7, 6 };
			using Stream source = seekable
				? new SegmentStream(new MemoryStream(new byte[] { 0, 9, 8, 7, 6, 5 }), 1, 4)
				: new ForwardOnly(bytes);
			if (seekable)
				source.Position = 1;
			var args = new object[] { source, null };
			using var readable = (Stream)PassType.GetMethod("ReadSource").Invoke(Start(), args);
			Assert.That(args[1], Is.EqualTo(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()));
			Assert.That(ReferenceEquals(readable, source), Is.EqualTo(seekable && !TimingOnly));
			Assert.That(readable.ReadAllBytes(), Is.EqualTo(bytes));
		}

		[Test]
		public void RealMapInstallerKeepsLegacyNamesAndElidesTheSecondValidation()
		{
			var bytes = new byte[] { 1, 2, 3 };
			var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
			path = Path.Combine(root, "retail-multi-arena-" + hash[..12] + "-v7.oramap");
			WriteMap();
			for (var i = 0; i < 2; i++)
			{
				var pass = Start();
				using var input = new MemoryStream(bytes);
				var result = InstallLegacyMap(pass, input, root);
				Assert.That(result, Is.False);
				Assert.That(Check(pass, null), Is.True);
				Finish(pass);
			}

			Assert.That(scans, Is.EqualTo(TimingOnly ? 2 : 0));
		}

		[Test]
		public void RealCampaignInstallerHonorsMissionIdentityAndRetainsOfflineValidation()
		{
			var mission = RetailCampaignCatalog.Resolve("maps02.mix", "sov01t.map");
			path = Path.Combine(root, mission.Id + ".oramap");
			WriteMap(mission: mission.Id);
			var bytes = MissionSource;
			var identity = RetailCampaignInstaller.CacheIdentity(
				Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), mission.CompatibilityRevision);
			File.WriteAllText(Path.ChangeExtension(path, ".cache"), identity + Environment.NewLine);
			var install = typeof(RetailCampaignInstaller).GetMethod("InstallMission", BindingFlags.NonPublic | BindingFlags.Static);
			var check = typeof(RetailCampaignInstaller).GetMethod("CheckAvailable", BindingFlags.NonPublic | BindingFlags.Static);
			for (var i = 0; i < 2; i++)
			{
				var pass = Start();
				using var input = new MemoryStream(bytes);
				var result = install.Invoke(null, new object[] { null, input, "sov01t.map", mission, root, pass });
				Assert.That(result, Is.False);
				Assert.That(check.Invoke(null, new object[] { pass, root, mission.Id }), Is.True);
				Finish(pass);
			}

			Assert.That(check.Invoke(null, new object[] { Start(), root, mission.Id }), Is.True);
			WriteMap(mission: "soviet-02");
			Assert.That(check.Invoke(null, new object[] { Start(), root, mission.Id }), Is.False);
		}

		[TestCase("empty-map.bin")]
		[TestCase("bad-version")]
		[TestCase("wrong-size")]
		[TestCase("bad-tiles")]
		[TestCase("bad-heights")]
		[TestCase("bad-resources")]
		[TestCase("short-layer")]
		[TestCase("trailer")]
		[TestCase("duplicate-bin")]
		[TestCase("bad-bounds")]
		[TestCase("duplicate-field")]
		[TestCase("misplaced-spawns")]
		[TestCase("empty-map.png")]
		[TestCase("bad-preview")]
		[TestCase("truncated-preview")]
		public void InvalidRetailContentIsNeverConfirmed(string fault)
		{
			WriteMap(fault: fault);
			var pass = Start();
			Assert.That(Check(pass, "source-v7"), Is.False);
			Assert.That(Check(pass, null), Is.False);
			var args = new object[] { path, Validator, null };
			Assert.That(PassType.GetMethod("CheckStaging").Invoke(pass, args), Is.False);
			Assert.That(args[2], Is.Null);
			Finish(pass);
			Assert.That(File.Exists(cache), Is.False);
		}

		[Test]
		public void MissingReceiptStillChecksPayloadCrcEvenWhenHeaderAndLengthAreIntact()
		{
			WriteMap();
			var data = File.ReadAllBytes(path);
			// Change the stored ZIP payload without changing its CRC or the map header.
			var name = Encoding.ASCII.GetBytes("map.bin");
			var entry = data.AsSpan().IndexOf(name.AsSpan());
			Assert.That(entry, Is.GreaterThanOrEqualTo(30));
			var extra = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(entry - 2, 2));
			data[entry + name.Length + extra + 17 + 8] ^= 1;
			File.WriteAllBytes(path, data);
			Assert.That(Check(Start(), "source-v7"), Is.False);
		}

		[TestCase("missing")]
		[TestCase("bad")]
		[TestCase("v1")]
		public void UpgradeDoesNotPromoteDamagedMapAndFailedConversionLeavesHistoryAlone(string receipt)
		{
			var bytes = new byte[] { 1, 2, 3 };
			var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
			var name = "retail-multi-arena-" + hash[..12] + "-v7.oramap";
			var old = path = Path.Combine(root, "retail-multi-arena-ffffffffffff-v6.oramap");
			WriteMap();
			var history = File.ReadAllBytes(old);
			path = Path.Combine(root, name);
			WriteMap(fault: "short-layer");
			var damaged = File.ReadAllBytes(path);
			if (receipt == "bad")
				File.WriteAllText(cache, "incomplete");
			if (receipt == "v1")
			{
				static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
				var key = Hash(name);
				var body = key + Hash(key + ":" + hash + "-v7:" + Convert.ToHexString(SHA256.HashData(damaged)));
				File.WriteAllText(cache, Hash("retail-validation-v1" + body) + body);
			}

			var pass = Start();
			using var source = new MemoryStream(bytes);
			// A null modData stops the real converter at its first argument guard.
			// A false cache hit would skip it. No engine or player files are needed.
			var ex = Assert.Throws<TargetInvocationException>(() => InstallLegacyMap(pass, source, root));
			Assert.That(ex.InnerException, Is.TypeOf<ArgumentNullException>());
			Assert.That(((ArgumentNullException)ex.InnerException).ParamName, Is.EqualTo("modData"));
			Assert.That(File.ReadAllBytes(old), Is.EqualTo(history));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(damaged));
			Assert.That(Check(pass, null), Is.False);

			// A valid replacement can be published even after a failed conversion.
			var staging = path + ".staging";
			var destination = path;
			path = staging;
			WriteMap();
			path = destination;
			var args = new object[] { staging, Validator, null };
			Assert.That(PassType.GetMethod("CheckStaging").Invoke(pass, args), Is.True);
			File.Move(staging, path, true);
			PassType.GetMethod("Confirm").Invoke(pass, new[] { path, hash + "-v7", args[2] });
			Finish(pass);
			using var second = new MemoryStream(bytes);
			Assert.That(InstallLegacyMap(Start(), second, root), Is.False);
			Assert.That(File.ReadAllBytes(old), Is.EqualTo(history));
		}

		[TestCase("empty-map.bin")]
		[TestCase("bad-resources")]
		[TestCase("bad-preview")]
		[TestCase("empty-mission.ini")]
		[TestCase("bad-ini")]
		[TestCase("wrong-source")]
		public void CampaignChecksEmbeddedSourceBeforeRegisteringOldContent(string fault)
		{
			var mission = RetailCampaignCatalog.Resolve("maps02.mix", "sov01t.map");
			var hash = Convert.ToHexString(SHA256.HashData(MissionSource)).ToLowerInvariant();
			var identity = RetailCampaignInstaller.CacheIdentity(hash, mission.CompatibilityRevision);
			path = Path.Combine(root, mission.Id + ".oramap");
			WriteMap(mission: mission.Id, fault: fault);
			var original = File.ReadAllBytes(path);
			var marker = Path.ChangeExtension(path, ".cache");
			File.WriteAllText(marker, identity);
			File.WriteAllText(cache, "damaged");
			var install = typeof(RetailCampaignInstaller).GetMethod("InstallMission", BindingFlags.NonPublic | BindingFlags.Static);
			var available = typeof(RetailCampaignInstaller).GetMethod("CheckAvailable", BindingFlags.NonPublic | BindingFlags.Static);
			var pass = Start();
			using var source = new MemoryStream(MissionSource);
			var ex = Assert.Throws<TargetInvocationException>(() =>
				install.Invoke(null, new object[] { null, source, "sov01t.map", mission, root, pass }));
			Assert.That(ex.InnerException, Is.TypeOf<ArgumentNullException>());
			Assert.That(((ArgumentNullException)ex.InnerException).ParamName, Is.EqualTo("modData"));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
			Assert.That(File.ReadAllText(marker), Is.EqualTo(identity));
			Assert.That(available.Invoke(null, new object[] { pass, root, mission.Id }), Is.False);
			Assert.That(available.Invoke(null, new object[] { Start(), root, mission.Id }), Is.False);
			Finish(pass);
			Assert.That(File.ReadAllText(cache), Is.EqualTo("damaged"));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ValidRetailPackageRepairsReceiptWithoutRewritingTheMapOrChangingUid(bool broken)
		{
			var bytes = new byte[] { 1, 2, 3 };
			var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
			path = Path.Combine(root, "retail-multi-arena-" + hash[..12] + "-v7.oramap");
			WriteMap();
			if (broken)
				File.WriteAllText(cache, "invalid");
			string Uid()
			{
				using var map = new OpenRA.FileSystem.ZipFileLoader.ReadOnlyZipFile(File.OpenRead(path), path);
				return Map.ComputeUID(map);
			}

			var old = Uid();
			File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
			var modified = File.GetLastWriteTimeUtc(path);
			var pass = Start();
			using var source = new MemoryStream(bytes);
			Assert.That(InstallLegacyMap(pass, source, root), Is.False);
			Finish(pass);
			Assert.That(File.GetLastWriteTimeUtc(path), Is.EqualTo(modified));
			Assert.That(Uid(), Is.EqualTo(old));
			if (!TimingOnly)
				Assert.That(new FileInfo(cache).Length, Is.EqualTo(192));
		}

		[Test]
		public void OfflineCampaignWithoutMarkerIsCheckedButNeverCached()
		{
			var mission = RetailCampaignCatalog.Resolve("maps02.mix", "sov01t.map");
			path = Path.Combine(root, mission.Id + ".oramap");
			var available = typeof(RetailCampaignInstaller).GetMethod("CheckAvailable", BindingFlags.NonPublic | BindingFlags.Static);
			var pass = Start();
			WriteMap(mission: mission.Id);
			Assert.That(available.Invoke(null, new object[] { pass, root, mission.Id }), Is.True);
			WriteMap(mission: mission.Id, fault: "empty-mission.ini");
			Assert.That(available.Invoke(null, new object[] { pass, root, mission.Id }), Is.False);
			Finish(pass);
			Assert.That(File.Exists(cache), Is.False);
		}
	}
}
