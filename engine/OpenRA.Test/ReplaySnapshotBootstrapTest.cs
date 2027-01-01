using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using NUnit.Framework;
using OpenRA.FileFormats;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public class ReplaySnapshotBootstrapTest
	{
		string directory;

		[SetUp]
		public void SetUp() => directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "replay-snapshot-" + Guid.NewGuid())).FullName;

		[TearDown]
		public void TearDown() => Directory.Delete(directory, true);

		static byte[] Packet(int frame, params Order[] orders) => new OrderPacket(orders).Serialize(frame);

		static GameSaveSnapshot Snapshot() => new GameSaveSnapshot(120, 91, 2, 120, 41, 40, 43, 3, 3,
			400, 500, 1.5f, new Dictionary<string, int> { ["Multi0"] = 3, ["Multi1"] = 4 },
			Enumerable.Range(41, 3).Select(frame => Packet(frame)), Packet(0), new byte[] { 1, 2, 3 });

		static Session Lobby()
		{
			var lobby = new Session();
			lobby.GlobalSettings.Map = "saved-map";
			lobby.Slots.Add("Multi0", new Session.Slot { PlayerReference = "Multi0" });
			lobby.Slots.Add("Multi1", new Session.Slot { PlayerReference = "Multi1" });
			lobby.Clients.Add(new Session.Client { Index = 8, Slot = "Multi0", Name = "Player" });
			lobby.Clients.Add(new Session.Client { Index = 9, Slot = "Multi1", Name = "Bot", Bot = "normal", BotControllerClientIndex = 8 });
			return lobby;
		}

		static ReplayMetadata Metadata()
		{
			var info = new GameInformation
			{
				Mod = "ra2", Version = "snapshot-test", ProductVersion = "test", MapUid = "saved-map",
				StartTimeUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), FinalGameTick = 126
			};
			info.Players.Add(new GameInformation.Player { ClientIndex = 8, Name = "Player", IsHuman = true });
			info.Players.Add(new GameInformation.Player { ClientIndex = 9, Name = "Bot", IsBot = true, BotType = "normal" });
			return new ReplayMetadata(info);
		}

		static T Construct<T>(Type[] signature, params object[] arguments)
		{
			try
			{
				return (T)typeof(T).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, signature, null).Invoke(arguments);
			}
			catch (TargetInvocationException exception)
			{
				ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
				throw;
			}
		}

		ReplayRecorder Recorder(string path) => Construct<ReplayRecorder>(new[] { typeof(Func<string>), typeof(Func<string, Stream>) },
			(Func<string>)(() => path), (Func<string, Stream>)File.Create);

		static ReplayConnection Replay(string path) => Construct<ReplayConnection>(new[] { typeof(string), typeof(int?) }, path, 3);

		string Record(GameSaveSnapshot snapshot = null, Action<ReplayRecorder> afterStart = null, Session lobby = null)
		{
			var path = Path.Combine(directory, Guid.NewGuid() + ".orarep");
			var recorder = Recorder(path);
			try
			{
				recorder.Metadata = Metadata();
				recorder.Receive(0, Packet(0, Order.FromTargetString("SyncInfo", (lobby ?? Lobby()).Serialize(), true)));
				if (snapshot != null)
					recorder.SetSnapshot(snapshot);
				recorder.Receive(0, Packet(0, Order.FromTargetString("StartGame", snapshot == null ? "" : "SaveSnapshot: 1\n", true)));
				afterStart?.Invoke(recorder);
			}
			finally
			{
				recorder.Dispose();
			}
			return path;
		}

		static List<(int Client, byte[] Packet)> Records(string path)
		{
			using var stream = File.OpenRead(path);
			var records = new List<(int, byte[])>();
			while (stream.Position < stream.Length)
			{
				var client = stream.ReadInt32();
				if (client == ReplayMetadata.MetaStartMarker)
					break;
				records.Add((client, stream.ReadBytes(stream.ReadInt32())));
			}
			return records;
		}

		static void Rewrite(string path, IEnumerable<(int Client, byte[] Packet)> records, ReplayMetadata metadata = null)
		{
			using var stream = File.Create(path);
			using var writer = new BinaryWriter(stream);
			foreach (var record in records)
			{
				writer.Write(record.Client);
				writer.Write(record.Packet.Length);
				writer.Write(record.Packet);
			}
			(metadata ?? Metadata()).Write(writer);
		}

		static (int Frame, (int ClientId, byte[] Packet)[] Packets)[] Chunks(ReplayConnection connection) =>
			((IEnumerable)typeof(ReplayConnection).GetField("chunks", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(connection)).Cast<object>()
			.Select(chunk => ((int)chunk.GetType().GetField("Frame").GetValue(chunk),
				((int, byte[])[])chunk.GetType().GetField("Packets").GetValue(chunk))).ToArray();

		[Test]
		public void SnapshotIsAvailableBeforeStartAndPreservesSourceAndRestoredPlayerIds()
		{
			var path = Record(Snapshot());
			var connection = new ReplayConnection(path);
			Assert.That(connection.Snapshot.WorldTick, Is.EqualTo(120));
			Assert.That(connection.Snapshot.ClientSlots["Multi0"], Is.EqualTo(3));
			Assert.That(connection.LobbyInfo.ClientInSlot("Multi0").Index, Is.EqualTo(8));
			Assert.That(connection.Snapshot.ClientSlots["Multi1"], Is.EqualTo(4));
			Assert.That(connection.LobbyInfo.ClientInSlot("Multi1").Index, Is.EqualTo(9));
			Assert.That(((IConnection)connection).LocalClientId, Is.EqualTo(-1));
			Assert.That(Chunks(connection).Single().Frame, Is.Zero);
			Assert.That(Records(path).Select(record => record.Client), Is.EqualTo(new[] { 0, GameSaveSnapshot.Marker, 0 }));
		}

		[Test]
		public void PendingFramesAreRestoredOnceAndLaterReplayFramesKeepTheirOrder()
		{
			var path = Record(Snapshot(), recorder =>
			{
				for (var frame = 41; frame <= 45; frame++)
					recorder.Receive(8, Packet(frame));
				recorder.Receive(8, OrderIO.SerializeSync((45, 7, 0)));
			});
			var connection = Replay(path);
			var chunks = Chunks(connection);
			Assert.That(chunks.Select(chunk => chunk.Frame), Is.EqualTo(new[] { 0, 44, 45, 45 }));
			var frames = chunks.SelectMany(chunk => chunk.Packets).Where(packet => OrderIO.TryParseOrderPacket(packet.Packet, out _))
				.Select(packet => BitConverter.ToInt32(packet.Packet, 0)).ToArray();
			Assert.That(frames, Is.EqualTo(new[] { 0, 0, 44, 45 }));
			Assert.That(connection.Snapshot.PendingPackets.Select(packet => BitConverter.ToInt32(packet, 0)), Is.EqualTo(new[] { 41, 42, 43 }));
			Assert.That(connection.TickCount, Is.EqualTo(45));
		}

		[Test]
		public void ReceiveAddsOnlyFutureCommandsAtTheSavedLatency()
		{
			var path = Record(Snapshot(), recorder =>
			{
				for (var frame = 41; frame <= 45; frame++)
					recorder.Receive(8, Packet(frame));
			});
			var connection = Replay(path);
			var chunks = typeof(ReplayConnection).GetField("chunks", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(connection);
			chunks.GetType().GetMethod("Dequeue").Invoke(chunks, null);

			using var manager = new OrderManager(connection) { LobbyInfo = connection.LobbyInfo };
			manager.StartGame();
			var netFrame = typeof(OrderManager).GetProperty("NetFrameNumber");
			netFrame.SetValue(manager, connection.Snapshot.NetFrame);
			foreach (var packet in connection.Snapshot.PendingPackets)
			{
				Assert.That(OrderIO.TryParseOrderPacket(packet, out var orders), Is.True);
				manager.ReceiveOrders(8, orders);
			}
			var pending = (Dictionary<int, Queue<(int Frame, OrderPacket Orders)>>)typeof(OrderManager)
				.GetField("pendingOrders", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager);
			var transport = (IConnection)connection;
			transport.Receive(manager);
			Assert.That(pending[8].Select(orders => orders.Frame), Is.EqualTo(new[] { 41, 42, 43, 44 }));
			transport.Receive(manager);
			Assert.That(pending[8].Count, Is.EqualTo(4));
			netFrame.SetValue(manager, 42);
			transport.Receive(manager);
			Assert.That(pending[8].Select(orders => orders.Frame), Is.EqualTo(new[] { 41, 42, 43, 44, 45 }));
			transport.Receive(manager);
			Assert.That(pending[8].Count, Is.EqualTo(5));
		}

		[Test]
		public void StartupIdentityPreservesUtcTimestampAcrossMetadataRoundTrip()
		{
			var metadata = Metadata().GameInfo;
			var serialized = metadata.Serialize();
			var restored = GameInformation.Deserialize(serialized, "Replay metadata round-trip");
			var bootstrap = typeof(ReplayRecorder).Assembly.GetType("OpenRA.Network.ReplaySnapshotBootstrap");
			var createContext = bootstrap.GetMethod("CreateContext", BindingFlags.Static | BindingFlags.NonPublic);
			using var originalContext = (IncrementalHash)createContext.Invoke(null, new object[] { metadata });
			using var restoredContext = (IncrementalHash)createContext.Invoke(null, new object[] { restored });
			Assert.That(restoredContext.GetHashAndReset(), Is.EqualTo(originalContext.GetHashAndReset()));
			Assert.That(metadata.Serialize(), Is.EqualTo(serialized));
		}

		[Test]
		public void ChangedStartupTimestampInvalidatesSnapshot()
		{
			var path = Record(Snapshot());
			var metadata = Metadata();
			metadata.GameInfo.StartTimeUtc = metadata.GameInfo.StartTimeUtc.AddMinutes(1);
			Rewrite(path, Records(path), metadata);
			Assert.Throws<InvalidDataException>(() => Replay(path));
		}

		[Test]
		public void FinalMatchResultsDoNotInvalidateStartupIdentity()
		{
			var path = Record(Snapshot(), recorder =>
			{
				recorder.Metadata.GameInfo.FinalGameTick = 900;
				var player = recorder.Metadata.GameInfo.Players[0];
				player.Outcome = WinState.Won;
				player.OutcomeTimestampUtc = new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc);
				player.DisconnectFrame = 300;
			});
			Assert.That(Replay(path).Snapshot.WorldTick, Is.EqualTo(120));
			Assert.That(Replay(path).FinalGameTick, Is.EqualTo(900));
		}

		[TestCase("missing")]
		[TestCase("duplicate")]
		[TestCase("late")]
		[TestCase("ordinary-start")]
		public void SnapshotRecordMustMatchExactlyOneDirectStart(string mutation)
		{
			var path = Record(Snapshot());
			var records = Records(path);
			var index = records.FindIndex(record => record.Client == GameSaveSnapshot.Marker);
			if (mutation == "missing")
				records.RemoveAt(index);
			else if (mutation == "duplicate")
				records.Insert(index, records[index]);
			else if (mutation == "late")
				(records[index], records[index + 1]) = (records[index + 1], records[index]);
			else
				records[index + 1] = (0, Packet(0, Order.FromTargetString("StartGame", "", true)));
			Rewrite(path, records);
			Assert.Throws<InvalidDataException>(() => Replay(path));
		}

		[TestCase("lobby")]
		[TestCase("start")]
		[TestCase("metadata")]
		[TestCase("envelope")]
		public void SnapshotDigestBindsEnvelopeLobbyStartAndMetadata(string mutation)
		{
			var path = Record(Snapshot());
			var records = Records(path);
			var metadata = Metadata();
			if (mutation == "lobby")
			{
				var lobby = Lobby();
				lobby.GlobalSettings.RandomSeed++;
				records[0] = (0, Packet(0, Order.FromTargetString("SyncInfo", lobby.Serialize(), true)));
			}
			else if (mutation == "start")
				records[2] = (0, Packet(0, Order.FromTargetString("StartGame", "SaveSnapshot: 1\nUnexpected: true\n", true)));
			else if (mutation == "metadata")
				metadata.GameInfo.Version = "different-version";
			else
				records[1].Packet[12] ^= 1;
			Rewrite(path, records, metadata);
			Assert.Throws<InvalidDataException>(() => Replay(path));
		}

		[TestCase("stale")]
		[TestCase("duplicate")]
		[TestCase("gap")]
		[TestCase("wrong-client")]
		[TestCase("changed-pending")]
		public void RejectsInvalidSnapshotContinuationBeforePlayback(string mutation)
		{
			var path = Record(Snapshot(), recorder =>
			{
				if (mutation == "stale")
					recorder.Receive(8, Packet(1));
				else if (mutation == "gap")
					recorder.Receive(8, Packet(45));
				else if (mutation == "wrong-client")
					recorder.Receive(3, Packet(44));
				else if (mutation == "changed-pending")
					recorder.Receive(8, Packet(41, Order.FromTargetString("PauseGame", "Pause", false)));
				else
				{
					recorder.Receive(8, Packet(44));
					recorder.Receive(8, Packet(44));
				}
			});
			Assert.Throws<InvalidDataException>(() => Replay(path));
		}

		[Test]
		public void RefusesDirectStartWithoutSnapshotBeforeCreatingReplayFile()
		{
			var path = Path.Combine(directory, "missing.orarep");
			var recorder = Recorder(path);
			try
			{
				recorder.Metadata = Metadata();
				Assert.Throws<InvalidDataException>(() => recorder.Receive(0,
					Packet(0, Order.FromTargetString("StartGame", "SaveSnapshot: 1\n", true))));
				Assert.That(File.Exists(path), Is.False);
			}
			finally
			{
				recorder.Dispose();
			}
		}

		[Test]
		public void RejectsRepeatedOrLateSnapshotRegistration()
		{
			var path = Record(Snapshot(), recorder => Assert.Throws<InvalidOperationException>(() => recorder.SetSnapshot(Snapshot())));
			Assert.That(Replay(path).IsValid, Is.True);
			var unused = Recorder(Path.Combine(directory, "unused.orarep"));
			try
			{
				unused.SetSnapshot(Snapshot());
				Assert.Throws<InvalidOperationException>(() => unused.SetSnapshot(Snapshot()));
			}
			finally
			{
				unused.Dispose();
			}
		}

		[Test]
		public void LegacyReplayStillStartsAtItsFirstRegularFrame()
		{
			var path = Record(afterStart: recorder => recorder.Receive(8, Packet(1)));
			var connection = Replay(path);
			Assert.That(connection.IsValid, Is.True);
			Assert.That(connection.Snapshot, Is.Null);
			Assert.That(Chunks(connection).Single().Frame, Is.EqualTo(1));
			Assert.That(Records(path).Any(record => record.Client == GameSaveSnapshot.Marker), Is.False);
		}
	}
}
