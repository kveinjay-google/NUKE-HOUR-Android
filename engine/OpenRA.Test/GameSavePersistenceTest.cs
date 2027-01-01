using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public class GameSavePersistenceTest
	{
		string directory;
		[SetUp]
		public void SetUp() => directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nukehour-save-" + Guid.NewGuid())).FullName;
		[TearDown]
		public void TearDown() => Directory.Delete(directory, true);

		[Test]
		public void PrematureSaveDoesNotDestroyExistingSave()
		{
			var path = Path.Combine(directory, "existing.orasav");
			File.WriteAllText(path, "previous save");
			Assert.Throws<InvalidOperationException>(() => new GameSave().Save(path));
			Assert.That(File.ReadAllText(path), Is.EqualTo("previous save"));
		}

		[TestCase(0)]
		[TestCase(4)]
		[TestCase(11)]
		public void TruncatedSaveIsRejectedAsInvalidData(int length)
		{
			var path = Path.Combine(directory, "broken.orasav");
			File.WriteAllBytes(path, new byte[length]);
			Assert.Throws<InvalidDataException>(() => new GameSave(path));
		}

		[Test]
		public void PreviewReadsMapWithoutLoadingOrdersOrTraitData()
		{
			var path = Path.Combine(directory, "preview.orasav");
			using (var file = File.Create(path))
			{
				file.SetLength(2 * 1024 * 1024);
				file.Position = file.Length;
				var metadataOffset = (int)file.Position;
				file.Write(GameSave.MetadataMarker);
				file.Write(50);
				file.Write(48);
				file.Write(new byte[Order.SyncHashOrderLength]);
				file.WriteLengthPrefixedString(Encoding.UTF8, new List<MiniYamlNode> { new Session.Global { Map = "preview-map" }.Serialize() }.WriteToString());
				var traitOffset = (int)file.Position;
				file.Write(GameSave.TraitDataMarker);
				// Intentionally invalid trait data: a preview must never read it.
				file.Write(int.MaxValue);
				file.Write(metadataOffset);
				file.Write(traitOffset);
				file.Write(GameSave.EOFMarker);
			}

			Assert.That(GameSave.ReadPreviewSettings(path).Map, Is.EqualTo("preview-map"));
		}

		[TestCase(-1)]
		[TestCase(int.MaxValue)]
		public void PreviewRejectsUnboundedMetadataStrings(int length)
		{
			var path = Path.Combine(directory, "bad-length.orasav");
			using (var file = File.Create(path))
			{
				file.Write(GameSave.MetadataMarker);
				file.Write(0);
				file.Write(0);
				file.Write(new byte[Order.SyncHashOrderLength]);
				file.Write(length);
				var traitOffset = (int)file.Position;
				file.Write(GameSave.TraitDataMarker);
				file.Write(0);
				file.Write(0);
				file.Write(traitOffset);
				file.Write(GameSave.EOFMarker);
			}

			Assert.Throws<InvalidDataException>(() => GameSave.ReadPreviewSettings(path));
		}

		[TestCase(0)]
		[TestCase(11)]
		public void PreviewRejectsTruncatedFiles(int length)
		{
			var path = Path.Combine(directory, "preview-broken.orasav");
			File.WriteAllBytes(path, new byte[length]);
			Assert.Throws<InvalidDataException>(() => GameSave.ReadPreviewSettings(path));
		}

		static void WriteSmallSave(string path, string traitData = "0:\n\tCamera: 100,200\n", byte[] firstOrder = null)
		{
			using (var file = File.Create(path))
			{
				for (var frame = 1; frame <= 50; frame++)
				{
					var data = frame == 1 && firstOrder != null ? firstOrder : Array.Empty<byte>();
					file.Write(data.Length + 8);
					file.Write(frame);
					file.Write(0);
					file.Write(data);
				}

				var metadataOffset = (int)file.Position;
				file.Write(GameSave.MetadataMarker);
				file.Write(50);
				file.Write(48);
				file.Write(OrderIO.SerializeSync((48, 1234, 0)).Skip(4).ToArray());
				file.WriteLengthPrefixedString(Encoding.UTF8, new List<MiniYamlNode> { new Session.Global { Map = "test-map" }.Serialize() }.WriteToString());
				file.WriteLengthPrefixedString(Encoding.UTF8, "Slot@Multi0:\n\tPlayerReference: Multi0\n");
				file.WriteLengthPrefixedString(Encoding.UTF8, "SlotClient@Multi0:\n\tSlot: Multi0\n");
				var traitOffset = (int)file.Position;
				file.Write(GameSave.TraitDataMarker);
				file.WriteLengthPrefixedString(Encoding.UTF8, traitData);
				file.Write(metadataOffset);
				file.Write(traitOffset);
				file.Write(GameSave.EOFMarker);
			}
		}

		[Test]
		public void LegacySavesRequireAPackageToIdentifyClassicYuri()
		{
			var path = Path.Combine(directory, "legacy.orasav");
			WriteSmallSave(path);
			using var map = new OpenRA.FileSystem.Folder(Path.Combine(directory, "source-map"));
			map.Update("map.yaml", Encoding.UTF8.GetBytes("MapFormat: 12\nRequiresMod: ra2\n"));
			map.Update("map.bin", new byte[] { 1 });
			var save = new GameSave(path);
			save.GlobalSettings.Map = Map.ComputeUID(map);
			save.Save(path);

			const string classic = Manifest.ClassicYuriStorageVersion;
			Assert.Throws<InvalidDataException>(() => GameSavePackage.Import(path, directory, "ra2", classic));
			var legacy = GameSavePackage.Import(path, directory, "ra2", "nukehour-storage-v1");
			Assert.That(new GameSave(legacy).Snapshot, Is.Null);
			GameSavePackage.Export(path, map, path + ".zip", "ra2", classic);
			var imported = GameSavePackage.Import(path + ".zip", directory, "ra2", classic);
			Assert.That(new GameSave(imported).Snapshot, Is.Null);
			Assert.That(File.ReadAllBytes(imported), Is.EqualTo(File.ReadAllBytes(path)));
		}

		[Test]
		public void SavesCanBeLoadedAndSavedAgainWithChineseNamesAndTraitData()
		{
			var path = Path.Combine(directory, "战役一.orasav");
			WriteSmallSave(path);

			var save = new GameSave(path);
			save.Save(path);
			var loaded = new GameSave(path);
			Assert.That(loaded.GlobalSettings.Map, Is.EqualTo("test-map"));
			Assert.That(loaded.LastOrdersFrame, Is.EqualTo(50));
			Assert.That(loaded.LastSyncFrame, Is.EqualTo(48));
			Assert.That(loaded.TraitData[0].Nodes[0].Value.Value, Is.EqualTo("100,200"));
			Assert.That(Directory.GetFiles(directory).Length, Is.EqualTo(1));
		}

		[TestCase(-1)]
		[TestCase(1)]
		[TestCase(int.MaxValue)]
		public void TraitLengthMustMatchTheSectionBeforeTheFooter(int length)
		{
			var path = Path.Combine(directory, "bad-traits.orasav");
			WriteSmallSave(path);
			using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite))
			{
				file.Seek(-8, SeekOrigin.End);
				var offset = file.ReadInt32();
				file.Position = offset + 4;
				file.Write(length);
			}

			Assert.Throws<InvalidDataException>(() => new GameSave(path));
		}

		[Test]
		public void SeveralLegalTraitsCanExceedOneNetworkPacketOnDisk()
		{
			var path = Path.Combine(directory, "large.orasav");
			WriteSmallSave(path);
			var save = new GameSave(path);
			var value = new string('x', 48000);
			for (var i = 1; i <= 3; i++)
				save.AddTraitData(i, new MiniYaml(null, new List<MiniYamlNode> { new("State", value) }));

			save.Save(path);
			var loaded = new GameSave(path);
			Assert.That(loaded.TraitData.Count, Is.EqualTo(4));
			for (var i = 1; i <= 3; i++)
				Assert.That(loaded.TraitData[i].Nodes[0].Value.Value, Is.EqualTo(value));
		}

		[TestCase(0, -1)]
		[TestCase(1, -1)]
		[TestCase(2, -1)]
		[TestCase(0, int.MaxValue)]
		[TestCase(1, int.MaxValue)]
		[TestCase(2, int.MaxValue)]
		public void MetadataLengthsAreValidatedBeforeAllocation(int section, int length)
		{
			var path = Path.Combine(directory, "bad-metadata.orasav");
			WriteSmallSave(path);
			using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite))
			{
				file.Seek(-12, SeekOrigin.End);
				file.Position = file.ReadInt32() + 12 + Order.SyncHashOrderLength;
				for (var i = 0; i < section; i++)
				{
					var previousLength = file.ReadInt32();
					file.Position += previousLength;
				}

				file.Write(length);
			}

			Assert.Throws<InvalidDataException>(() => new GameSave(path));
		}

		[TestCase(-1)]
		[TestCase(0)]
		[TestCase(7)]
		[TestCase(int.MinValue)]
		[TestCase(int.MaxValue)]
		[TestCase(604)]
		public void InvalidOrderLengthsAreRejectedBeforeRestore(int length)
		{
			var path = Path.Combine(directory, "bad-order.orasav");
			WriteSmallSave(path);
			using (var file = File.OpenWrite(path))
				file.Write(length);
			Assert.Throws<InvalidDataException>(() => new GameSave(path));
		}

		[TestCase(-1)]
		[TestCase(1)]
		[TestCase(int.MaxValue)]
		public void InvalidOrderSlotsAreRejectedBeforeRestore(int slot)
		{
			var path = Path.Combine(directory, "bad-slot.orasav");
			WriteSmallSave(path);
			using (var file = File.OpenWrite(path))
			{
				file.Position = 8;
				file.Write(slot);
			}

			Assert.Throws<InvalidDataException>(() => new GameSave(path));
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(3)]
		[TestCase(int.MaxValue)]
		public void MissingOrRepeatedOrderFramesAreRejectedBeforeRestore(int secondFrame)
		{
			var path = Path.Combine(directory, "bad-frame.orasav");
			WriteSmallSave(path);
			using (var file = File.OpenWrite(path))
			{
				file.Position = 16;
				file.Write(secondFrame);
			}

			Assert.Throws<InvalidDataException>(() => new GameSave(path));
		}

		[TestCase(49, 48)]
		[TestCase(51, 48)]
		[TestCase(50, -1)]
		[TestCase(50, 51)]
		public void CheckpointFramesMustMatchCompleteOrderHistory(int ordersFrame, int syncFrame)
		{
			var path = Path.Combine(directory, "bad-checkpoint.orasav");
			WriteSmallSave(path);
			using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite))
			{
				file.Seek(-12, SeekOrigin.End);
				file.Position = file.ReadInt32() + 4;
				file.Write(ordersFrame);
				file.Write(syncFrame);
			}

			Assert.Throws<InvalidDataException>(() => new GameSave(path));
		}

		[TestCase("-1:\n\tCamera: 1,2\n")]
		[TestCase("2147483648:\n\tCamera: 1,2\n")]
		[TestCase("invalid:\n\tCamera: 1,2\n")]
		[TestCase("0:\n\tCamera: 1,2\n0:\n\tCamera: 3,4\n")]
		public void InvalidTraitIdentifiersAreRejectedBeforeRestore(string traitData)
		{
			var path = Path.Combine(directory, "bad-trait-id.orasav");
			WriteSmallSave(path, traitData);
			Assert.Throws<InvalidDataException>(() => new GameSave(path));
		}

		static Session PrepareRestore(GameSave save)
		{
			typeof(GameSave).GetField("clientsBySlotIndex", BindingFlags.Instance | BindingFlags.NonPublic)
				.SetValue(save, new[] { 7 });
			return new Session
			{
				Slots = save.Slots,
				Clients = new List<Session.Client> { new() { Index = 7, Slot = "Multi0" } }
			};
		}

		[Test]
		public void LargeLocalOrderPacketRetainsItsBytesThroughLoadAndResave()
		{
			var path = Path.Combine(directory, "large-order.orasav");
			var packet = Enumerable.Repeat((byte)0xFF, Server.Connection.MaxOrderLength + 1).ToArray();
			WriteSmallSave(path, firstOrder: packet);
			var save = new GameSave(path);
			save.Save(path);
			var loaded = new GameSave(path);
			var lobby = PrepareRestore(loaded);
			byte[] restored = null;
			loaded.ParseOrders(lobby, (frame, client, data) => { if (frame == 1) restored = data; });
			Assert.That(restored, Is.EqualTo(packet));
		}

		[Test]
		public void InterruptedRestoreCannotOverwritePreviouslyRecordedOrders()
		{
			var path = Path.Combine(directory, "interrupted.orasav");
			WriteSmallSave(path);
			var save = new GameSave(path);
			var lobby = PrepareRestore(save);
			Assert.Throws<IOException>(() => save.ParseOrders(lobby, (frame, client, data) =>
			{
				if (frame == 2)
					throw new IOException("Disconnected during restore");
			}));

#pragma warning disable SYSLIB0050
			var connection = (Server.Connection)FormatterServices.GetUninitializedObject(typeof(Server.Connection));
#pragma warning restore SYSLIB0050
			typeof(Server.Connection).GetProperty("PlayerIndex").SetValue(connection, 7);
			save.DispatchOrders(connection, 51, Array.Empty<byte>());
			save.Save(path);
			var loaded = new GameSave(path);
			var restoredFrames = new List<int>();
			loaded.ParseOrders(PrepareRestore(loaded), (frame, client, data) =>
			{
				if (frame > 0 && data.Length == 0)
					restoredFrames.Add(frame);
			});
			Assert.That(restoredFrames, Is.EqualTo(Enumerable.Range(1, 51)));
		}

		[Test]
		public void FailedReplacementPreservesExistingSaveAndRemovesTemporaryFile()
		{
			var source = Path.Combine(directory, "source.orasav");
			WriteSmallSave(source);
			var save = new GameSave(source);
			var target = Directory.CreateDirectory(Path.Combine(directory, "existing.orasav")).FullName;
			var oldFile = Path.Combine(target, "previous.orasav");
			File.WriteAllText(oldFile, "previous save");
			Assert.Throws<IOException>(() => save.Save(target));
			Assert.That(File.ReadAllText(oldFile), Is.EqualTo("previous save"));
			Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
			save.Save(source);
			Assert.That(new GameSave(source).LastOrdersFrame, Is.EqualTo(50));
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		public void UnreadableMetadataCannotReplaceAnExistingSave(int section)
		{
			var path = Path.Combine(directory, "metadata-overflow.orasav");
			WriteSmallSave(path);
			var previous = File.ReadAllBytes(path);
			var save = new GameSave(path);
			var value = new string('界', 50000);
			switch (section)
			{
				case 0:
					save.GlobalSettings.ServerName = value;
					break;
				case 1:
					save.Slots["Multi0"].PlayerReference = value;
					break;
				case 2:
					save.SlotClients["Multi0"] = new SlotClient(new Session.Client { Slot = "Multi0", Faction = value });
					break;
			}

			Assert.Throws<InvalidDataException>(() => save.Save(path));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(previous));
			Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
			Assert.That(new GameSave(path).LastOrdersFrame, Is.EqualTo(50));
		}

		[Test]
		public void NewTraitSnapshotRemovesTraitsOmittedByTheCurrentWorld()
		{
			var path = Path.Combine(directory, "trait-snapshot.orasav");
			WriteSmallSave(path);
			var save = new GameSave(path);
			save.BeginTraitData();
			save.AddTraitData(1, new MiniYaml(null, new List<MiniYamlNode> { new("Camera", "300,400") }));
			Assert.That(save.TraitData.Keys, Is.EquivalentTo(new[] { 0 }));

			save.Save(path);
			Assert.That(save.TraitData.Keys, Is.EquivalentTo(new[] { 1 }));
			var loaded = new GameSave(path);
			Assert.That(loaded.TraitData.Keys, Is.EquivalentTo(new[] { 1 }));
			Assert.That(loaded.TraitData[1].Nodes[0].Value.Value, Is.EqualTo("300,400"));
		}

		[Test]
		public void EmptyTraitSnapshotRemovesPreviouslySavedTraitData()
		{
			var path = Path.Combine(directory, "empty-trait-snapshot.orasav");
			WriteSmallSave(path);
			var save = new GameSave(path);
			save.BeginTraitData();
			save.Save(path);
			Assert.That(save.TraitData, Is.Empty);
			Assert.That(new GameSave(path).TraitData, Is.Empty);
		}

		[Test]
		public void FailedTraitSnapshotPreservesCommittedTraitsAndCanBeRetried()
		{
			var path = Path.Combine(directory, "trait-retry.orasav");
			WriteSmallSave(path);
			var previous = File.ReadAllBytes(path);
			var save = new GameSave(path);
			save.BeginTraitData();
			save.AddTraitData(1, new MiniYaml(null, new List<MiniYamlNode> { new("Camera", "300,400") }));
			var blockedPath = Directory.CreateDirectory(Path.Combine(directory, "blocked.orasav")).FullName;
			Assert.Throws<IOException>(() => save.Save(blockedPath));
			Assert.That(save.TraitData.Keys, Is.EquivalentTo(new[] { 0 }));
			Assert.That(File.ReadAllBytes(path), Is.EqualTo(previous));
			Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);

			save.Save(path);
			Assert.That(save.TraitData.Keys, Is.EquivalentTo(new[] { 1 }));
			Assert.That(new GameSave(path).TraitData.Keys, Is.EquivalentTo(new[] { 1 }));
		}

		[Test]
		public void NewTraitSnapshotReplacesAnAbandonedPendingSnapshot()
		{
			var path = Path.Combine(directory, "trait-abandoned.orasav");
			WriteSmallSave(path);
			var save = new GameSave(path);
			save.BeginTraitData();
			save.AddTraitData(1, new MiniYaml(null, new List<MiniYamlNode> { new("Camera", "300,400") }));
			save.BeginTraitData();
			save.AddTraitData(2, new MiniYaml(null, new List<MiniYamlNode> { new("Camera", "500,600") }));
			save.Save(path);
			Assert.That(save.TraitData.Keys, Is.EquivalentTo(new[] { 2 }));
			Assert.That(new GameSave(path).TraitData.Keys, Is.EquivalentTo(new[] { 2 }));
		}
	}
}
