using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using OpenRA.Network;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class GameSaveSnapshotEnvelopeTest
	{
		static readonly byte[] Context = SHA256.HashData(Encoding.UTF8.GetBytes("snapshot envelope test"));

		[Test]
		public void EnvelopeAndCodecShareCapacityForTheVerifiedLongGame()
		{
			var limits = new SnapshotLimits();
			Assert.Multiple(() =>
			{
				Assert.That(limits.MaxBytes, Is.EqualTo(GameSaveSnapshot.MaximumGraphBytes));
				Assert.That(limits.MaxBytes, Is.GreaterThan(110790039));
				Assert.That(limits.MaxObjects, Is.GreaterThan(958657));
				Assert.That(limits.MaxValues, Is.GreaterThan(10238921));
				Assert.That(limits.MaxJsonTokens, Is.GreaterThan(59861665));
				Assert.That(GameSaveSnapshot.MaximumEnvelopeBytes, Is.LessThan(320 * 1024 * 1024));
			});
		}

		static byte[] Packet(int frame, params Order[] orders) => new OrderPacket(orders).Serialize(frame);

		static GameSaveSnapshot Snapshot(int worldTick = 120, int localFrame = 120, int netFrame = 41,
			int sentFrame = 40, int serverFrame = 43, int latency = 3, int localClient = 3, float zoom = 1.5f,
			IReadOnlyDictionary<string, int> slots = null, IEnumerable<byte[]> pending = null, byte[] unsent = null, byte[] graph = null,
			SavedWorldRules rules = null) =>
			new(worldTick, 91, 2, localFrame, netFrame, sentFrame, serverFrame, latency, localClient, 400, 500, zoom,
				slots ?? new Dictionary<string, int> { ["Multi0"] = 3, ["Multi1"] = 4 },
				pending ?? Enumerable.Range(41, 3).Select(frame => Packet(frame)),
				unsent ?? Packet(0), graph ?? new byte[] { 1, 2, 3 }, rules);

		[Test]
		public void RetainsArchivedRulesInTheVerifiedEnvelope()
		{
			var rules = SavedWorldRulesTest.Create(SavedWorldRulesTest.Sections());
			var restored = Decode(Encode(Snapshot(rules: rules)));
			Assert.That(restored.Rules.ToBytes(), Is.EqualTo(rules.ToBytes()));
			var raw = Raw(Encode(Snapshot(rules: rules)));
			BitConverter.GetBytes(99).CopyTo(raw, raw.Length - rules.ByteLength);
			Assert.Throws<InvalidDataException>(() => Decode(Envelope(raw)));
		}

		[Test]
		public void ReadsTheEarlierDraftWithoutAnArchivedRulesSection()
		{
			var raw = Raw(Encode(Snapshot()));
			BitConverter.GetBytes(1).CopyTo(raw, 0);
			raw = raw.Take(raw.Length - sizeof(int)).ToArray();
			var restored = Decode(Envelope(raw));
			Assert.That(restored.WorldTick, Is.EqualTo(120));
			Assert.That(restored.Rules, Is.Null);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void BuiltInSaveIdentitySurvivesResavingAndSharing(bool classic)
		{
			const string standard = "nukehour-storage-v1";
			var storage = classic ? Manifest.ClassicYuriStorageVersion : standard;
			var other = classic ? standard : Manifest.ClassicYuriStorageVersion;
			var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nukehour-profile-" + Guid.NewGuid())).FullName;
			try
			{
				using var map = new OpenRA.FileSystem.Folder(Path.Combine(root, "source-map"));
				map.Update("map.yaml", Encoding.UTF8.GetBytes("MapFormat: 12\nRequiresMod: ra2\n"));
				map.Update("map.bin", new byte[] { 1 });
				var lobby = new Session();
				lobby.GlobalSettings.Map = Map.ComputeUID(map);
				var sections = SavedWorldRulesTest.Sections();
				var speed = SavedWorldRulesTest.Create(sections).CreateGameSpeed();
				var capture = typeof(SavedWorldRules).GetMethod("CaptureSpeed", BindingFlags.Static | BindingFlags.NonPublic);
				sections["Speed"] = (string)capture.Invoke(null, new object[] { speed, classic });
				var rules = SavedWorldRulesTest.Create(sections);
				var path = Path.Combine(root, "original.orasav");
				var copy = Path.Combine(root, "copy.orasav");
				GameSave.CreateSnapshot(lobby, null, Snapshot(rules: rules)).Save(path);
				new GameSave(path).Save(copy);
				var restored = new GameSave(copy).Snapshot.Rules;
				Assert.That(restored.ToBytes(), Is.EqualTo(rules.ToBytes()));
				Assert.That(restored.CreateGameSpeed().Timestep, Is.EqualTo(40));
				var archive = copy + ".zip";
				GameSavePackage.Export(copy, map, archive, "ra2", storage);
				Assert.Throws<InvalidDataException>(() => GameSavePackage.Import(copy, root, "ra2", other));
				Assert.Throws<InvalidDataException>(() => GameSavePackage.Import(archive, root, "ra2", other));
				Assert.That(Directory.Exists(Path.Combine(root, "Saves", "ra2", other)), Is.False);
				Assert.That(Directory.Exists(Path.Combine(root, "maps", "ra2", other)), Is.False);
				foreach (var source in new[] { archive, copy })
				{
					var imported = GameSavePackage.Import(source, root, "ra2", storage);
					Assert.That(Path.GetDirectoryName(imported), Is.EqualTo(Path.Combine(root, "Saves", "ra2", storage)));
					Assert.That(File.ReadAllBytes(imported), Is.EqualTo(File.ReadAllBytes(copy)));
				}

				Assert.That(Directory.GetFiles(Path.Combine(root, "maps", "ra2", storage), "*.oramap"), Has.Length.EqualTo(1));
			}
			finally { Directory.Delete(root, true); }
		}

		static byte[] Encode(GameSaveSnapshot snapshot)
		{
			using var stream = new MemoryStream();
			snapshot.Write(stream, Context);
			return stream.ToArray();
		}

		static GameSaveSnapshot Decode(byte[] envelope, byte[] context = null)
		{
			using var stream = new MemoryStream(envelope, false);
			return GameSaveSnapshot.Read(stream, stream.Length, context ?? Context);
		}

		static byte[] Raw(byte[] envelope)
		{
			using var input = new MemoryStream(envelope, 44, envelope.Length - 44, false);
			using var decompressor = new DeflateStream(input, CompressionMode.Decompress);
			using var output = new MemoryStream();
			decompressor.CopyTo(output);
			return output.ToArray();
		}

		static byte[] Envelope(byte[] raw)
		{
			using var compressed = new MemoryStream();
			using (var compressor = new DeflateStream(compressed, CompressionLevel.Fastest, true))
				compressor.Write(raw);
			using var envelope = new MemoryStream();
			envelope.Write(GameSaveSnapshot.Marker);
			envelope.Write(raw.Length);
			envelope.Write((int)compressed.Length);
			envelope.Write(SHA256.HashData(raw));
			compressed.WriteTo(envelope);
			return envelope.ToArray();
		}

		[Test]
		public void RoundTripPreservesStateCommandsAndViewport()
		{
			var pending = new[]
			{
				Packet(41, Order.FromTargetString("StartProduction", "坦克", false)),
				Packet(42), Packet(43)
			};
			var unsent = Packet(0, Order.FromTargetString("PauseGame", "Pause", false));
			var restored = Decode(Encode(Snapshot(pending: pending, unsent: unsent)));
			Assert.Multiple(() =>
			{
				Assert.That(restored.WorldTick, Is.EqualTo(120));
				Assert.That(restored.SyncHash, Is.EqualTo(91));
				Assert.That(restored.DefeatState, Is.EqualTo(2UL));
				Assert.That(restored.LocalFrame, Is.EqualTo(120));
				Assert.That(restored.NetFrame, Is.EqualTo(41));
				Assert.That(restored.SentFrame, Is.EqualTo(40));
				Assert.That(restored.ServerFrame, Is.EqualTo(43));
				Assert.That(restored.OrderLatency, Is.EqualTo(3));
				Assert.That(restored.LocalClientId, Is.EqualTo(3));
				Assert.That(restored.ViewCenterX, Is.EqualTo(400));
				Assert.That(restored.ViewCenterY, Is.EqualTo(500));
				Assert.That(restored.ViewZoom, Is.EqualTo(1.5f));
				Assert.That(restored.ClientSlots, Is.EquivalentTo(new Dictionary<string, int> { ["Multi0"] = 3, ["Multi1"] = 4 }));
				Assert.That(restored.PendingPackets, Is.EqualTo(pending));
				Assert.That(restored.UnsentOrders, Is.EqualTo(unsent));
				Assert.That(restored.Graph, Is.EqualTo(new byte[] { 1, 2, 3 }));
			});
		}

		sealed class RetainingProvider : IGameSaveSnapshotProvider
		{
			readonly byte[] buffer = { 1, 2, 3 };
			public byte[] Capture(World world) => buffer;
			public GameSaveSnapshotState Restore(World world, byte[] payload) => throw new NotSupportedException();
			public void CompletePresentation(World world, OpenRA.Graphics.WorldRenderer renderer) => throw new NotSupportedException();
			public void HandleRestoreFailure(World world) => throw new NotSupportedException();
		}

		static GameSaveSnapshot Captured(IGameSaveSnapshotProvider provider, byte[] graph,
			IReadOnlyDictionary<string, int> slots = null, byte[][] pending = null, byte[] unsent = null,
			SavedWorldRules rules = null)
		{
			// Run the same probe on earlier engines, where TickSnapshotSave called the public constructor.
			var factory = typeof(GameSaveSnapshot).GetMethod("FromCapture", BindingFlags.Static | BindingFlags.NonPublic);
			if (factory == null)
				return Snapshot(slots: slots, pending: pending, unsent: unsent, graph: graph, rules: rules);

			return (GameSaveSnapshot)factory.Invoke(null, BindingFlags.DoNotWrapExceptions, null, new object[]
			{
				provider, 120, 91, 2UL, 120, 41, 40, 43, 3, 3, 400, 500, 1.5f,
				slots ?? new Dictionary<string, int> { ["Multi0"] = 3, ["Multi1"] = 4 },
				pending ?? new[] { Packet(41), Packet(42), Packet(43) }, unsent ?? Packet(0), graph, rules
			}, null);
		}

		[Test]
		public void CaptureOwnershipReusesBuiltInGraph()
		{
			var provider = new OpenRA.Mods.Common.Traits.GameSaveSnapshotProvider();
			var graph = new byte[8 * 1024 * 1024];
			new Random(127).NextBytes(graph);
			Captured(provider, new byte[] { 1 });
			var before = GC.GetAllocatedBytesForCurrentThread();
			var snapshot = Captured(provider, graph);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			var reused = ReferenceEquals(snapshot.Graph, graph);
			var measurement = $"graphBytes={graph.Length} allocatedBytes={allocated} reused={reused}";
			TestContext.Out.WriteLine(measurement);
			Assert.That(reused, Is.True, "Captured graph was copied. " + measurement);
			Assert.That(allocated, Is.LessThan(512 * 1024), measurement);
		}

		[Test]
		public void CaptureOwnershipCopiesBorrowedBuffers()
		{
			var owner = new RetainingProvider();
			var graph = owner.Capture(null);
			var borrowed = Captured(owner, graph);
			var direct = Snapshot(graph: graph);
			owner.Capture(null)[0] = 99;
			Assert.That(borrowed.Graph[0], Is.EqualTo(1));
			Assert.That(direct.Graph[0], Is.EqualTo(1));

			var slots = new Dictionary<string, int> { ["Multi0"] = 3 };
			var pending = new[] { Packet(41), Packet(42), Packet(43) };
			var unsent = Packet(0);
			var snapshot = Captured(new OpenRA.Mods.Common.Traits.GameSaveSnapshotProvider(),
				new byte[] { 1 }, slots, pending, unsent);
			slots["Multi0"] = 7;
			pending[0][0] = 9;
			unsent[0] = 8;
			Assert.That(snapshot.ClientSlots["Multi0"], Is.EqualTo(3));
			Assert.That(snapshot.PendingPackets[0][0], Is.EqualTo(41));
			Assert.That(snapshot.UnsentOrders[0], Is.Zero);
			Assert.DoesNotThrow(snapshot.Validate);
		}

		[Test]
		public void CaptureOwnershipPreservesBytesAndValidation()
		{
			var provider = new OpenRA.Mods.Common.Traits.GameSaveSnapshotProvider();
			var graph = new byte[4097];
			new Random(128).NextBytes(graph);
			var rules = SavedWorldRulesTest.Create(SavedWorldRulesTest.Sections());
			var expected = Encode(Snapshot(graph: graph, rules: rules));
			var actual = Encode(Captured(provider, graph, rules: rules));
			Assert.That(actual, Is.EqualTo(expected));
			Assert.That(Decode(actual).Graph, Is.EqualTo(graph));
			actual[12] ^= 1;
			Assert.Throws<InvalidDataException>(() => Decode(actual));
			Assert.Throws<InvalidDataException>(() => Captured(provider, Array.Empty<byte>()));
			Assert.Throws<InvalidDataException>(() => Captured(provider, new byte[] { 1 }, unsent: Packet(1)));
		}

		[Test]
		public void LargeEnvelopeWritesWithoutAnUncompressedGraphCopy()
		{
			Snapshot().Write(Stream.Null, Context);
			var snapshot = Snapshot(graph: new byte[16 * 1024 * 1024]);
			var before = GC.GetAllocatedBytesForCurrentThread();
			snapshot.Write(Stream.Null, Context);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(allocated, Is.LessThan(4 * 1024 * 1024),
				"Compression must stream the existing graph, not duplicate the full raw envelope.");
			Assert.That(Decode(Encode(snapshot)).Graph, Is.EqualTo(snapshot.Graph));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void LargeEnvelopeReadsIntoOneGraphBuffer(bool incompressible)
		{
			var graph = new byte[4 * 1024 * 1024];
			if (incompressible)
				new Random(127).NextBytes(graph);
			var envelope = Encode(Snapshot(graph: graph));
			Decode(Encode(Snapshot()));
			var before = GC.GetAllocatedBytesForCurrentThread();
			var restored = Decode(envelope);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(allocated, Is.LessThan(graph.Length + 512 * 1024));
			Assert.That(restored.Graph.AsSpan().SequenceEqual(graph), Is.True);
			Assert.That(restored.Graph, Is.Not.SameAs(graph));
		}

		sealed class ShortReadStream : MemoryStream
		{
			public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 3));
			public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, 3)]);
		}

		[Test]
		public void ShortReadsPreserveTheFollowingSection()
		{
			var graph = new byte[4097];
			new Random(82).NextBytes(graph);
			var envelope = Encode(Snapshot(graph: graph));
			using var input = new ShortReadStream();
			input.WriteByte(8);
			input.Write(envelope);
			var end = input.Position;
			input.WriteByte(91);
			input.Position = 1;
			var restored = GameSaveSnapshot.Read(input, end, Context);
			Assert.That(restored.Graph.AsSpan().SequenceEqual(graph), Is.True);
			Assert.That(input.Position, Is.EqualTo(end));
			Assert.That(input.ReadByte(), Is.EqualTo(91));
		}

		[TestCase(-1)]
		[TestCase(1)]
		public void RejectsIncorrectUncompressedLength(int adjustment)
		{
			var envelope = Encode(Snapshot());
			BitConverter.GetBytes(BitConverter.ToInt32(envelope, 4) + adjustment).CopyTo(envelope, 4);
			Assert.Throws<InvalidDataException>(() => Decode(envelope));
		}

		[Test]
		public void RejectsEarlyEndInsideGraphEvenIfDeclaredLengthsMatch()
		{
			var raw = Raw(Encode(Snapshot(graph: new byte[8192])));
			var envelope = Envelope(raw.Take(raw.Length - 203).ToArray());
			BitConverter.GetBytes(raw.Length).CopyTo(envelope, 4);
			Assert.Throws<InvalidDataException>(() => Decode(envelope));
		}

		[Test]
		public void ConstructorCopiesMutableInputBuffersAndSlots()
		{
			var slots = new Dictionary<string, int> { ["Multi0"] = 3, ["Multi1"] = 4 };
			var pending = Enumerable.Range(41, 3).Select(frame => Packet(frame)).ToArray();
			var unsent = Packet(0);
			var graph = new byte[] { 1, 2, 3 };
			var snapshot = Snapshot(slots: slots, pending: pending, unsent: unsent, graph: graph);
			slots["Multi0"] = 9;
			pending[0][0] = 7;
			unsent[0] = 8;
			graph[0] = 9;
			Assert.That(snapshot.ClientSlots["Multi0"], Is.EqualTo(3));
			Assert.That(snapshot.PendingPackets[0][0], Is.EqualTo(41));
			Assert.That(snapshot.UnsentOrders[0], Is.Zero);
			Assert.That(snapshot.Graph[0], Is.EqualTo(1));
			Assert.DoesNotThrow(snapshot.Validate);
		}

		[Test]
		public void ReadsExactlyTheRequestedSectionAtANonzeroStreamOffset()
		{
			var envelope = Encode(Snapshot());
			using var source = new MemoryStream();
			source.Write(new byte[] { 1, 2, 3 });
			source.Write(envelope);
			source.Write(new byte[] { 4, 5 });
			source.Position = 3;
			var restored = GameSaveSnapshot.Read(source, 3 + envelope.Length, Context);
			Assert.That(restored.WorldTick, Is.EqualTo(120));
			Assert.That(source.Position, Is.EqualTo(3 + envelope.Length));
			Assert.That(source.ReadByte(), Is.EqualTo(4));
		}

		[Test]
		public void RejectsMismatchedMetadataContext()
		{
			var context = Context.ToArray();
			context[0] ^= 1;
			Assert.Throws<InvalidDataException>(() => Decode(Encode(Snapshot()), context));
		}

		[TestCase(0)]
		[TestCase(31)]
		[TestCase(33)]
		public void WriteRequiresACompleteContextDigest(int length)
		{
			using var stream = new MemoryStream();
			Assert.Throws<ArgumentException>(() => Snapshot().Write(stream, new byte[length]));
			Assert.That(stream.Length, Is.Zero);
		}

		[TestCase("marker")]
		[TestCase("raw-negative")]
		[TestCase("raw-limit")]
		[TestCase("compressed-negative")]
		[TestCase("compressed-limit")]
		[TestCase("compressed-size")]
		[TestCase("checksum")]
		[TestCase("truncated-header")]
		[TestCase("truncated-body")]
		public void RejectsMalformedEnvelopeHeadersAndChecksum(string mutation)
		{
			var envelope = Encode(Snapshot());
			switch (mutation)
			{
				case "marker": BitConverter.GetBytes(0).CopyTo(envelope, 0); break;
				case "raw-negative": BitConverter.GetBytes(-1).CopyTo(envelope, 4); break;
				case "raw-limit": BitConverter.GetBytes(GameSaveSnapshot.MaximumEnvelopeBytes + 1).CopyTo(envelope, 4); break;
				case "compressed-negative": BitConverter.GetBytes(-1).CopyTo(envelope, 8); break;
				case "compressed-limit": BitConverter.GetBytes(GameSaveSnapshot.MaximumEnvelopeBytes + 1).CopyTo(envelope, 8); break;
				case "compressed-size": BitConverter.GetBytes(1).CopyTo(envelope, 8); break;
				case "checksum": envelope[12] ^= 1; break;
				case "truncated-header": envelope = envelope.Take(43).ToArray(); break;
				case "truncated-body": envelope = envelope.Take(envelope.Length - 1).ToArray(); break;
			}
			Assert.Throws<InvalidDataException>(() => Decode(envelope));
		}

		[Test]
		public void RejectsSectionEndsBeyondActualDataBeforeAllocation()
		{
			var envelope = Encode(Snapshot());
			using var source = new MemoryStream(envelope.Take(envelope.Length - 1).ToArray(), false);
			Assert.Throws<InvalidDataException>(() => GameSaveSnapshot.Read(source, envelope.Length, Context));
		}

		[TestCase("version")]
		[TestCase("world-tick")]
		[TestCase("net-frame")]
		[TestCase("latency")]
		[TestCase("player-count")]
		[TestCase("slot-text")]
		[TestCase("trailing-data")]
		[TestCase("truncated-raw")]
		public void RejectsMalformedRawSectionsEvenWithAValidChecksum(string mutation)
		{
			var raw = Raw(Encode(Snapshot()));
			switch (mutation)
			{
				case "version": BitConverter.GetBytes(99).CopyTo(raw, 0); break;
				case "world-tick": BitConverter.GetBytes(-1).CopyTo(raw, 36); break;
				case "net-frame": BitConverter.GetBytes(0).CopyTo(raw, 56); break;
				case "latency": BitConverter.GetBytes(int.MaxValue).CopyTo(raw, 68); break;
				case "player-count": BitConverter.GetBytes(int.MaxValue).CopyTo(raw, 88); break;
				case "slot-text": raw[96] = 0xFF; break;
				case "trailing-data": raw = raw.Append((byte)0).ToArray(); break;
				case "truncated-raw": raw = raw.Take(3).ToArray(); break;
			}
			Assert.Throws<InvalidDataException>(() => Decode(Envelope(raw)));
		}

		[TestCase("negative-latency")]
		[TestCase("huge-latency")]
		[TestCase("server-overflow")]
		[TestCase("future-sent-frame")]
		[TestCase("world-ahead-of-local")]
		[TestCase("negative-client")]
		public void RejectsInvalidFrontiersWithoutCreatingLargeStorage(string mutation)
		{
			Assert.Throws<InvalidDataException>(() =>
			{
				_ = mutation switch
				{
					"negative-latency" => Snapshot(latency: -1),
					"huge-latency" => Snapshot(latency: int.MaxValue),
					"server-overflow" => Snapshot(netFrame: int.MaxValue, sentFrame: int.MaxValue, serverFrame: int.MinValue),
					"future-sent-frame" => Snapshot(sentFrame: 42, serverFrame: 45),
					"world-ahead-of-local" => Snapshot(localFrame: 119),
					_ => Snapshot(localClient: -1)
				};
			});
		}

		[TestCase(0f)]
		[TestCase(-1f)]
		[TestCase(65f)]
		[TestCase(float.NaN)]
		[TestCase(float.PositiveInfinity)]
		public void RejectsInvalidViewportScale(float zoom) => Assert.Throws<InvalidDataException>(() => Snapshot(zoom: zoom));

		[Test]
		public void AcceptsAZeroLatencyFrontierWithoutPendingCommands()
		{
			var snapshot = Snapshot(serverFrame: 40, latency: 0, pending: Array.Empty<byte[]>());
			Assert.That(Decode(Encode(snapshot)).PendingPackets, Is.Empty);
		}

		[TestCase("missing")]
		[TestCase("duplicate")]
		[TestCase("wrong-unsent-frame")]
		[TestCase("sync")]
		[TestCase("null")]
		public void RejectsMalformedPendingCommandFrontiers(string mutation)
		{
			var pending = Enumerable.Range(41, 3).Select(frame => Packet(frame)).ToArray();
			var unsent = Packet(0);
			if (mutation == "missing")
				pending = pending.Take(2).ToArray();
			else if (mutation == "duplicate")
				pending[1] = Packet(41);
			else if (mutation == "wrong-unsent-frame")
				unsent = Packet(1);
			else if (mutation == "sync")
				pending[0] = OrderIO.SerializeSync((41, 91, 2));
			else
				pending[0] = null;
			Assert.Throws<InvalidDataException>(() => Snapshot(pending: pending, unsent: unsent));
		}

		[Test]
		public void BoundsPendingEnumerationBeforeCopyingPacketData()
		{
			var enumerated = 0;
			IEnumerable<byte[]> EndlessPackets()
			{
				while (true)
				{
					if (++enumerated > 1025)
						throw new InvalidOperationException("Pending enumeration exceeded the validation bound.");
					yield return Packet(41);
				}
			}
			Assert.Throws<InvalidDataException>(() => Snapshot(pending: EndlessPackets()));
			Assert.That(enumerated, Is.EqualTo(1025));
		}

		[Test]
		public void RejectsOversizedPacketsBeforeCloningThem()
		{
			var packet = new byte[1024 * 1024 + 1];
			BitConverter.GetBytes(41).CopyTo(packet, 0);
			var pending = new[] { packet, Packet(42), Packet(43) };
			var before = GC.GetAllocatedBytesForCurrentThread();
			Assert.Throws<InvalidDataException>(() => Snapshot(pending: pending));
			Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(packet.Length));
		}

		[TestCase("unknown-type")]
		[TestCase("truncated-string")]
		[TestCase("invalid-text")]
		[TestCase("unknown-fields")]
		[TestCase("unknown-target")]
		[TestCase("truncated-group")]
		[TestCase("negative-group")]
		[TestCase("huge-group")]
		[TestCase("truncated-terrain")]
		[TestCase("negative-terrain")]
		public void RejectsMalformedOrderPayloadsWithoutResolvingActors(string mutation)
		{
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
			writer.Write(41);
			writer.Write(mutation == "unknown-type" ? (byte)0x00 : (byte)OrderType.Fields);
			if (mutation == "truncated-string")
				writer.Write((byte)127);
			else if (mutation == "invalid-text")
			{
				writer.Write((byte)1);
				writer.Write((byte)0xFF);
			}
			else
			{
				writer.Write("TestOrder");
				var target = mutation.Contains("target") || mutation.Contains("terrain");
				writer.Write((short)(mutation == "unknown-fields" ? 0x4000 : target ? 0x01 : 0x100));
				if (target)
				{
					writer.Write(mutation == "unknown-target" ? (byte)255 : (byte)TargetType.Terrain);
					writer.Write(0);
					writer.Write(0);
					writer.Write(0);
					writer.Write((short)(mutation == "negative-terrain" ? -2 : 1));
				}
				else
					writer.Write(mutation == "negative-group" ? -1 : mutation == "huge-group" ? int.MaxValue : 1);
			}
			writer.Flush();
			Assert.Throws<InvalidDataException>(() => Snapshot(pending: new[] { stream.ToArray(), Packet(42), Packet(43) }));
		}

		[Test]
		public void AcceptsSerializedActorGroupsAndTerrainTargetsWithoutAWorld()
		{
			var target = Target.FromPos(new WPos(100, 200, 300));
			var order = new Order("Move", null, target, true, new Actor[] { null }, new Actor[] { null })
			{
				ExtraData = 2,
				ExtraLocation = new CPos(2, 3),
				TargetString = "test"
			};
			var pending = new[] { Packet(41, order), Packet(42), Packet(43) };
			Assert.That(Decode(Encode(Snapshot(pending: pending))).PendingPackets, Is.EqualTo(pending));
		}

		static SavedWorldRules StreamedSaveRules(out byte[] expected, out int textBytes)
		{
			var sections = SavedWorldRulesTest.Sections();
			sections["Rules"] = new string('a', 1024 * 1024) + "\0\r\n";
			sections["Sequences"] = new string('树', 128 * 1024) + "🌴";
			textBytes = sections.Values.Sum(value => 2 * value.Length);
			using var reference = new MemoryStream();
			using var writer = new BinaryWriter(reference, Encoding.UTF8, true);
			writer.Write(1);
			foreach (var value in sections.Values)
			{
				var bytes = Encoding.UTF8.GetBytes(value);
				writer.Write(bytes.Length);
				writer.Write(bytes);
			}

			writer.Flush();
			expected = reference.ToArray();
			return SavedWorldRulesTest.Create(sections);
		}

		[Test]
		public void StreamedSaveEncodesRulesOnce()
		{
			var rules = StreamedSaveRules(out var expected, out _);
			var before = GC.GetAllocatedBytesForCurrentThread();
			var bytes = rules.ToBytes();
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.Out.WriteLine($"encoded={bytes.Length} allocated={allocated}");
			Assert.That(bytes.AsSpan().SequenceEqual(expected), Is.True);
			bytes[8] ^= 1;
			Assert.That(rules.ToBytes().AsSpan().SequenceEqual(expected), Is.True);
			Assert.That(allocated, Is.LessThan(rules.ByteLength + 65536));
		}

		[Test]
		public void StreamedSaveDecodesRulesWithoutSectionCopies()
		{
			StreamedSaveRules(out var data, out var textBytes);
			var before = GC.GetAllocatedBytesForCurrentThread();
			var rules = SavedWorldRules.FromBytes(data);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.Out.WriteLine($"text={textBytes} allocated={allocated}");
			Assert.That(rules.ToBytes().AsSpan().SequenceEqual(data), Is.True);
			data[8] = 0xFF;
			Assert.Throws<InvalidDataException>(() => SavedWorldRules.FromBytes(data));
			Assert.That(rules.ToBytes()[8], Is.EqualTo((byte)'a'));
			Assert.That(allocated, Is.LessThan(textBytes + 65536));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void StreamedSaveMatchesBufferedEnvelope(bool withRules)
		{
			var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nukehour-direct-" + Guid.NewGuid())).FullName;
			try
			{
				var graph = new byte[4 * 1024 * 1024 + 1];
				new Random(922).NextBytes(graph);
				var rules = withRules ? StreamedSaveRules(out _, out _) : null;
				var snapshot = Snapshot(graph: graph, rules: rules);
				var lobby = new Session();
				lobby.GlobalSettings.Map = "test";
				var path = Path.Combine(root, "slot.orasav");
				GameSave.CreateSnapshot(lobby, null, Snapshot()).Save(path);
				var save = GameSave.CreateSnapshot(lobby, null, snapshot);
				var before = GC.GetAllocatedBytesForCurrentThread();
				save.Save(path);
				var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
				var bytes = File.ReadAllBytes(path);
				TestContext.Out.WriteLine($"file={bytes.Length} allocated={allocated}");
				var meta = BitConverter.ToInt32(bytes, bytes.Length - 12);
				var traits = BitConverter.ToInt32(bytes, bytes.Length - 8);
				Assert.That(meta, Is.EqualTo(44 + BitConverter.ToInt32(bytes, 8)));
				Assert.That(BitConverter.ToInt32(bytes, bytes.Length - 4), Is.EqualTo(GameSave.EOFMarker));
				using var reference = new MemoryStream();
				snapshot.Write(reference, SHA256.HashData(bytes.AsSpan(meta, traits - meta)));
				Assert.That(bytes.AsSpan(0, meta).SequenceEqual(reference.ToArray()), Is.True);
				Assert.That(GameSave.ReadPreviewSettings(path).Map, Is.EqualTo("test"));
				var readback = new GameSave(path).Snapshot;
				Assert.That(readback.Graph.AsSpan().SequenceEqual(graph), Is.True);
				Assert.That(readback.Rules?.ByteLength, Is.EqualTo(rules?.ByteLength));
				Assert.That(allocated, Is.LessThan((rules?.ByteLength ?? 0) + 1024 * 1024));
			}
			finally { Directory.Delete(root, true); }
		}

		sealed class ForwardOnlyOutput : MemoryStream
		{
			public override bool CanSeek => false;
			public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		}

		[Test]
		public void StreamedSavePreservesForwardOnlyOutput()
		{
			using var stream = new ForwardOnlyOutput();
			stream.WriteByte(42);
			var snapshot = Snapshot();
			Assert.Throws<ArgumentException>(() => snapshot.Write(stream, new byte[31]));
			Assert.That(stream.Length, Is.EqualTo(1));
			snapshot.Write(stream, Context);
			stream.WriteByte(17);
			Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 42 }.Concat(Encode(snapshot)).Append((byte)17).ToArray()));
		}

		[TestCase(85)]
		[TestCase(98)]
		[NonParallelizable]
		public void StreamedSaveInterruptedOverwritePreservesPreviousSlotAndCanRetry(int interruptAt)
		{
			var previousMod = Game.ModData;
			var previousPump = Game.ServiceSnapshotLoadEvents;
			var previousProgress = typeof(GameSaveProgress).GetProperties(BindingFlags.Public | BindingFlags.Static)
				.Where(property => property.GetSetMethod(true) != null)
				.Select(property => (Property: property, Value: property.GetValue(null))).ToArray();
			var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nukehour-overwrite-" + Guid.NewGuid())).FullName;
			try
			{
				Game.ModData = null;
				Game.ServiceSnapshotLoadEvents = null;
				GameSaveProgress.Cancel();
				var path = Path.Combine(root, "存档.orasav");
				var lobby = new Session();
				lobby.GlobalSettings.Map = "previous-map";
				GameSave.CreateSnapshot(lobby, null, Snapshot()).Save(path);
				var original = File.ReadAllBytes(path);

				// Incompressible data forces output during compression, before the header is final.
				var graph = new byte[3 * 1024 * 1024];
				new Random(286).NextBytes(graph);
				lobby.GlobalSettings.Map = "replacement-map";
				var next = GameSave.CreateSnapshot(lobby, null, Snapshot(worldTick: 121, localFrame: 121, graph: graph));
				var stop = new IOException("Injected interruption during save overwrite.");
				Game.ServiceSnapshotLoadEvents = () =>
				{
					if (GameSaveProgress.Percentage < interruptAt)
						return;

					Assert.That(Directory.GetFiles(root, "*.tmp"), Has.Length.EqualTo(1));
					Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
					throw stop;
				};

				GameSaveProgress.Begin(false);
				Assert.That(Assert.Throws<IOException>(() => next.Save(path)), Is.SameAs(stop));
				Assert.That(GameSaveProgress.Percentage, Is.InRange(interruptAt, interruptAt == 98 ? 98 : 95));
				GameSaveProgress.FailSave(stop, true);
				Game.ServiceSnapshotLoadEvents = null;
				Assert.That(Directory.GetFiles(root), Has.Length.EqualTo(1));
				Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
				Assert.That(GameSave.ReadPreviewSettings(path).Map, Is.EqualTo("previous-map"));
				Assert.That(new GameSave(path).Snapshot.WorldTick, Is.EqualTo(120));

				GameSaveProgress.Begin(false);
				next.Save(path);
				GameSaveProgress.Complete();
				Assert.That(Directory.GetFiles(root), Has.Length.EqualTo(1));
				Assert.That(GameSave.ReadPreviewSettings(path).Map, Is.EqualTo("replacement-map"));
				var restored = new GameSave(path);
				Assert.That(restored.Snapshot.WorldTick, Is.EqualTo(121));
				Assert.That(restored.Snapshot.Graph.AsSpan().SequenceEqual(graph), Is.True);
			}
			finally
			{
				Game.ServiceSnapshotLoadEvents = previousPump;
				Game.ModData = previousMod;
				foreach (var item in previousProgress)
					item.Property.SetValue(null, item.Value);
				Directory.Delete(root, true);
			}
		}

		[Test]
		public void StreamedSaveRejectsExcessBeforeWriting()
		{
			var type = typeof(GameSaveSnapshot).GetNestedType("SectionWriter", BindingFlags.NonPublic);
			using var file = new MemoryStream();
			using (var section = (Stream)Activator.CreateInstance(type, new object[] { file, 3 }))
			{
				var data = new byte[] { 7, 8, 9 };
				section.Write(data, 0, 1);
				Assert.Throws<InvalidDataException>(() => section.Write(data.AsSpan()));
				Assert.That(file.Length, Is.EqualTo(1));
				section.Write(data.AsSpan(1));
				Assert.Throws<InvalidDataException>(() => section.Write(data, 0, 1));
				Assert.That(section.Length, Is.EqualTo(3));
			}

			file.WriteByte(10);
			Assert.That(file.ToArray(), Is.EqualTo(new byte[] { 7, 8, 9, 10 }));
		}

		[Test]
		public void StreamedSaveRequiresEmptyTemporaryFile()
		{
			var path = Path.Combine(Path.GetTempPath(), "nukehour-guard-" + Guid.NewGuid());
			using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
			var write = typeof(GameSaveSnapshot).GetMethod("Write", BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(FileStream), typeof(byte[]) }, null)
				.CreateDelegate<Action<FileStream, byte[]>>(Snapshot());
			Assert.Throws<ArgumentException>(() => write(file, new byte[31]));
			Assert.That(file.Position, Is.Zero);
			file.Position = 2;
			Assert.Throws<ArgumentException>(() => write(file, Context));
			Assert.That(file.Length, Is.Zero);
			file.Position = 0;
			file.WriteByte(42);
			file.Position = 0;
			Assert.Throws<ArgumentException>(() => write(file, Context));
			Assert.That(file.Length, Is.EqualTo(1));
			Assert.That(file.ReadByte(), Is.EqualTo(42));
		}
	}
}
