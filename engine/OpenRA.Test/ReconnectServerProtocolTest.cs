using System.Linq;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using System.Text.Json;
using System.Security.Cryptography;
using NUnit.Framework;
using OpenRA.Network;
using OpenRA.Server;
using ServerInstance = OpenRA.Server.Server;
using ServerConnection = OpenRA.Server.Connection;

namespace OpenRA.Test
{
	[TestFixture]
	public class ReconnectServerProtocolTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static void Set(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);
		static object Get(object target, string name) => target.GetType().GetField(name, Fields).GetValue(target);
		static object Invoke(object target, string name, params object[] args) => target.GetType().GetMethod(name, Fields).Invoke(target, args);
		static ServerInstance BareServer()
		{
#pragma warning disable SYSLIB0050
			var server = (ServerInstance)FormatterServices.GetUninitializedObject(typeof(ServerInstance));
#pragma warning restore SYSLIB0050
			Set(server, "Settings", new ServerSettings
			{
				EnableReconnection = true
			});
			Set(server, "Type", ServerType.Dedicated);
			Set(server, "Conns", new List<ServerConnection>());
			Set(server, "LobbyInfo", new Session());
			server.LobbyInfo.GlobalSettings.ReconnectionEnabled = true;
			foreach (var name in new[] { "events", "reconnectSlots", "reconnectControls", "reconnectHashes", "reconnectHashWitnesses", "reconnectHashTimes", "serverTraits", "roomMapTransfer", "latencySamples" })
				Set(server, name, Activator.CreateInstance(typeof(ServerInstance).GetField(name, Fields).FieldType));
			Set(server, "clientTelemetry", new ClientConnectionTelemetry());
			Set(server, "Random", new OpenRA.Support.MersenneTwister());
			Set(server, "TempBans", new List<string>());
			Set(server, "liveReplayHistory", new LiveReplayHistory());
			Set(server, "reconnectServerStream", new ReconnectStreamState(2));
			return server;
		}
		[Test]
		public void GuestAdmissionFollowsOnlyValidatedDeluxeConnections()
		{
			var server = BareServer();
			server.Settings.OnlineLobbyDeluxeBuilds = new[] { "com.nukehour.ra2.beta:197" };
			Set(server, "internalState", ServerState.WaitingPlayers);
			Assert.That(server.GuestAdmissionOpen, Is.False);

#pragma warning disable SYSLIB0050
			var connection = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
			Set(connection, "OpensGuestAdmission", true);
			server.Conns.Add(connection);
			Assert.That(server.GuestAdmissionOpen, Is.False);

			connection.Validated = true;
			Assert.That(server.GuestAdmissionOpen, Is.True);
			Set(server, "internalState", ServerState.GameStarted);
			Assert.That(server.GuestAdmissionOpen, Is.False);

			Set(server, "internalState", ServerState.WaitingPlayers);
			server.Conns.Remove(connection);
			Assert.That(server.GuestAdmissionOpen, Is.False);
		}

		[TestCase("latency")]
		[TestCase("stale")]
		[TestCase("disconnects")]
		[TestCase("jitter")]
		public void ReconnectControllerPrefersFreshLowLatencyOverLowestClientId(string reason)
		{
			var server = BareServer();
			foreach (var id in new[] { 1, 2 })
			{
#pragma warning disable SYSLIB0050
				var conn = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
				typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(conn, id);
				conn.Validated = true;
				server.Conns.Add(conn);
			}
			var samples = (Dictionary<int, (int Milliseconds, long SampledAt)>)Get(server, "latencySamples");
			samples[1] = (600, Game.RunTime);
			samples[2] = (40, Game.RunTime);
			if (reason == "stale") samples[1] = (1, Game.RunTime - 6000);
			if (reason == "disconnects")
			{
				samples[1] = (10, Game.RunTime);
				var telemetry = (ClientConnectionTelemetry)Get(server, "clientTelemetry");
				telemetry.Connected(1, "one", "", "");
				telemetry.Disconnected(1);
				telemetry.Connected(1, "one", "", "");
			}
			if (reason == "jitter")
			{
				samples[1] = (30, Game.RunTime);
				var health = new ConnectionHealth(); health.Observe(new[] { 1, 30, 100 }, Game.RunTime);
				Set(server.Conns[0], "Health", health);
			}
			Assert.That(Invoke(server, "ChooseReconnectController"), Is.EqualTo(2));
		}

		[Test]
		public void RecoveredClientDoesNotStealAiFromHealthyController()
		{
			var server = BareServer(); server.State = ServerState.GameStarted;
			var registry = new ReconnectSessionRegistry(() => Game.RunTime); Set(server, "reconnectRegistry", registry);
			registry.Register(1, "A", "epoch", "core", "map");
			var buffer = new OrderBuffer(); Set(buffer, "players", new List<int>()); Set(server, "orderBuffer", buffer);
			foreach (var id in new[] { 1, 3 })
			{
#pragma warning disable SYSLIB0050
				var conn = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
				typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(conn, id);
				Set(conn, "ConnectionId", id); Set(conn, "EndPoint", new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 1234));
				Set(conn, "sendQueue", new System.Collections.Concurrent.BlockingCollection<byte[]>(512));
				conn.Validated = id == 3; server.Conns.Add(conn);
				server.LobbyInfo.Clients.Add(new Session.Client { Index = id, Name = "Player" });
			}
			((Dictionary<int, (int Milliseconds, long SampledAt)>)Get(server, "latencySamples"))[3] = (30, Game.RunTime);
			var slotType = typeof(ServerInstance).GetNestedType("ReconnectSlot", BindingFlags.NonPublic);
			var slots = Get(server, "reconnectSlots");
			foreach (var id in new[] { 1, 2 })
			{
				var slot = Activator.CreateInstance(slotType, true); Set(slot, "Detached", true);
				Set(slot, "Stream", new ReconnectStreamState(3));
				if (id == 1) { Set(slot, "Catchup", server.Conns[0]); Set(slot, "ActivationInputFrame", 1); ((ReconnectStreamState)Get(slot, "Stream")).ActivationFrame = 3; }
				slots.GetType().GetMethod("Add").Invoke(slots, new[] { (object)id, slot });
			}
			Set(server, "reconnectServerStream", new ReconnectStreamState(3));
			Invoke(server, "ObserveReconnectPacket", server.Conns[0], 3, Array.Empty<byte>());
			var controls = (SortedDictionary<int, List<Order>>)Get(server, "reconnectControls");
			Assert.That(controls[4].Any(o => o.TargetString == "2 3 ai"), Is.True);
		}

		static async Task<byte[]> ReadExactly(NetworkStream stream, int count)
		{
			var bytes = new byte[count];
			var offset = 0;
			while (offset < count)
			{
				var read = await stream.ReadAsync(bytes.AsMemory(offset, count - offset)).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
				if (read == 0) throw new EndOfStreamException();
				offset += read;
			}
			return bytes;
		}
		static async Task<(int Client, int Frame, byte[] Packet)> ReadFrame(NetworkStream stream)
		{
			var header = await ReadExactly(stream, 12);
			var length = BitConverter.ToInt32(header, 0);
			Assert.That(length, Is.InRange(4, ServerConnection.MaxOrderLength));
			var packet = await ReadExactly(stream, length - 4);
			return (BitConverter.ToInt32(header, 4), BitConverter.ToInt32(header, 8), packet);
		}
		[TestCase(true), TestCase(false), Timeout(10000)]
		public async Task HistoryTailBarrierAndLivePacketsShareOneSocketFifo(bool survivorConnected)
		{
			var server = BareServer();
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			using var peer = new TcpClient();
			var connect = peer.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
			using var accepted = await listener.AcceptSocketAsync().WaitAsync(TimeSpan.FromSeconds(5));
			await connect;
			listener.Stop();
			using var connection = new ServerConnection(server, accepted, "challenge");
			typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(connection, 2);
			server.Conns.Add(connection);
			var slots = Get(server, "reconnectSlots");
			var slotType = typeof(ServerInstance).GetNestedType("ReconnectSlot", BindingFlags.NonPublic);
			var slot = Activator.CreateInstance(slotType, true);
			Set(slot, "Catchup", connection);
			Set(slot, "Detached", true);
			Set(slot, "Deadline", long.MaxValue);
			Set(slot, "Stream", new ReconnectStreamState(2));
			slots.GetType().GetMethod("Add").Invoke(slots, new[]
		 {
(object)2,slot
});
			var hashes = Get(server, "reconnectHashes");
			hashes.GetType().GetMethod("Add").Invoke(hashes, new object[]
			{
2,123
			});
			var witnesses = (Dictionary<int, HashSet<int>>)Get(server, "reconnectHashWitnesses");
			witnesses[2] = new HashSet<int> { 3 };
			((Dictionary<int, long>)Get(server, "reconnectHashTimes"))[2] = Game.RunTime;
#pragma warning disable SYSLIB0050
			var survivor = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
			typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(survivor, 3);
			survivor.Validated = true;
			if (survivorConnected) server.Conns.Add(survivor);
			else ((Dictionary<int, long>)Get(server, "reconnectHashTimes"))[2] = Game.RunTime - 60000;
			var history = (LiveReplayHistory)Get(server, "liveReplayHistory");
			history.Append(1, Array.Empty<byte>(), 2);
			history.Append(2, Array.Empty<byte>(), 2);
			Invoke(server, "TickReconnectSessions");
			Assert.That((bool)Get(slot, "Live"), Is.True, "Previously recorded established evidence must remain usable after all transports drop.");
			server.Conns.Remove(survivor);
			server.DispatchServerOrdersToClients(Array.Empty<byte>(), 3);
			var stream = peer.GetStream();
			var first = await ReadFrame(stream);
			var second = await ReadFrame(stream);
			var barrier = await ReadFrame(stream);
			var live = await ReadFrame(stream);
			Assert.That((first.Client, first.Frame), Is.EqualTo((2, 1)));
			Assert.That((second.Client, second.Frame), Is.EqualTo((2, 2)));
			Assert.That((barrier.Client, barrier.Frame), Is.EqualTo((0, 0)));
			var serialized = new byte[barrier.Packet.Length + 4];
			barrier.Packet.CopyTo(serialized, 4);
			Assert.That(OrderIO.TryParseOrderPacket(serialized, out var orders), Is.True);
			Assert.That(new List<Order>(orders.Orders.GetOrders(null))[0].OrderString, Is.EqualTo("ResumeBarrier"));
			Assert.That((live.Client, live.Frame), Is.EqualTo((0, 3)), "A live packet must follow the history barrier without interleaving.");
			connection.Dispose();
			var eof = new byte[1];
			Assert.That(await stream.ReadAsync(eof.AsMemory()).AsTask().WaitAsync(TimeSpan.FromSeconds(5)), Is.Zero);
		}
		[Test]
		public void ConnectionDetailsSerializeOnlyInPrivateStatusDocument()
		{
			var details = new ClientConnectionSnapshot
			{
				ClientId = 2,
				Name = "Alice",
				IpAddress = "192.0.2.4",
				ClientVersion = "iOS 2.4 (51)",
				ConnectedUtc = DateTime.UtcNow,
				ConnectedSeconds = 125,
				DisconnectCount = 2,
				ReconnectCount = 1,
				LatencyMs = 47.6,
				LatencySampleAgeSeconds = 1,
				Connected = true,
				TakeoverState = "human"
			};
			var status = DedicatedServerStatusDocument.Serialize(DedicatedServerOperationalState.InGame,
				"2.4", "core", "ra2", "linux", "0.0.0.0", 4567, "map", 1, "any", new[] { details });
			using var parsed = JsonDocument.Parse(status);
			var row = parsed.RootElement.GetProperty("clients")[0];
			Assert.That(row.GetProperty("clientId").GetInt32(), Is.EqualTo(2));
			Assert.That(row.GetProperty("ipAddress").GetString(), Is.EqualTo("192.0.2.4"));
			Assert.That(row.GetProperty("clientVersion").GetString(), Is.EqualTo("iOS 2.4 (51)"));
			Assert.That(row.GetProperty("latencyMs").GetDouble(), Is.EqualTo(47.6));
			var lobby = new OnlineLobbyRoomSnapshot("203.0.113.1", 4567, "Room", "us",
				DedicatedServerOperationalState.InGame, "map", "ra2", "core", 1, 8, false, false,
				"engine", 1, 1, "public");
			var publicMetadata = JsonSerializer.Serialize(lobby);
			StringAssert.DoesNotContain("192.0.2.4", publicMetadata);
			StringAssert.DoesNotContain("ipAddress", publicMetadata);
			StringAssert.DoesNotContain("ClientConnections", publicMetadata);
		}

		[Test]
		public void CatchupSyncReportsCannotMintAuthoritativeBarrier()
		{
			var server = BareServer();
#pragma warning disable SYSLIB0050
			var claimant = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
			var sync = OrderIO.SerializeSync((77, 9876, 0));
			var payload = new byte[sync.Length - 4];
			Array.Copy(sync, 4, payload, 0, payload.Length);
			Invoke(server, "ObserveReconnectPacket", claimant, 77, payload);
			Assert.That(((SortedDictionary<int, int>)Get(server, "reconnectHashes")).ContainsKey(77), Is.False);
		}

		[Test]
		public void AllDisconnectedActivationBootstrapsCanonicalFramesToInputBoundary()
		{
			var server = BareServer(); server.OrderLatency = 3;
#pragma warning disable SYSLIB0050
			var claimant = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
			typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(claimant, 2);
			Set(claimant, "ConnectionId", 2);
			Set(claimant, "sendQueue", new System.Collections.Concurrent.BlockingCollection<byte[]>(512));
			server.Conns.Add(claimant);
			var registry = new ReconnectSessionRegistry(() => Game.RunTime);
			var ticket = registry.Register(2, "identity", "epoch", "core", "map"); registry.Disconnect(2);
			Assert.That(registry.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 2, out _), Is.True);
			Set(server, "reconnectRegistry", registry);
			var slotType = typeof(ServerInstance).GetNestedType("ReconnectSlot", BindingFlags.NonPublic);
			var slot = Activator.CreateInstance(slotType, true);
			Set(slot, "Catchup", claimant); Set(slot, "Detached", true); Set(slot, "Live", true);
			Set(slot, "Deadline", Game.RunTime + 180000); Set(slot, "BarrierAt", Game.RunTime);
			Set(slot, "BarrierFrame", 2); Set(slot, "BarrierHash", 123); Set(slot, "Stream", new ReconnectStreamState(2));
			var slots = Get(server, "reconnectSlots"); slots.GetType().GetMethod("Add").Invoke(slots, new[] { (object)2, slot });
			var proof = Order.FromTargetString("ReconnectProof", "2 123", true);
			Assert.That((bool)Invoke(server, "InterpretReconnectOrder", claimant, proof), Is.True);
			var inputFrame = (int)Get(slot, "ActivationInputFrame");
			var projectedFrame = inputFrame + server.OrderLatency;
			Assert.That(((ReconnectStreamState)Get(server, "reconnectServerStream")).LastFrame, Is.EqualTo(projectedFrame - 1));
			Assert.That(((ReconnectStreamState)Get(slot, "Stream")).LastFrame, Is.EqualTo(projectedFrame - 1));
			Assert.That(registry.CanIssueOrders(2, 2), Is.False, "Proof stages activation until the first exact input frame.");
			Assert.That((bool)Invoke(server, "CommitReconnectActivation", claimant, inputFrame, Array.Empty<byte>()), Is.True);
			Assert.That(registry.CanIssueOrders(2, 2), Is.True);
			claimant.Dispose();
		}

		[TestCase(false)]
		[TestCase(true)]
		public void AbandonedActivationPreservesActualFramesAndCancelsFutureHumanControl(bool handoffAlreadyEmitted)
		{
			var server = BareServer(); server.OrderLatency = 3;
#pragma warning disable SYSLIB0050
			var claimant = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
			typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(claimant, 2);
			Set(claimant, "ConnectionId", 2);
			Set(claimant, "sendQueue", new System.Collections.Concurrent.BlockingCollection<byte[]>(512));
			server.Conns.Add(claimant);
			var registry = new ReconnectSessionRegistry(() => Game.RunTime);
			var ticket = registry.Register(2, "identity", "epoch", "core", "map"); registry.Disconnect(2);
			Assert.That(registry.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 2, out _), Is.True);
			Set(server, "reconnectRegistry", registry);
			var slotType = typeof(ServerInstance).GetNestedType("ReconnectSlot", BindingFlags.NonPublic);
			var slot = Activator.CreateInstance(slotType, true);
			Set(slot, "Catchup", claimant); Set(slot, "Detached", true); Set(slot, "Live", true);
			Set(slot, "Deadline", Game.RunTime + 180000); Set(slot, "BarrierAt", Game.RunTime);
			Set(slot, "BarrierFrame", 2); Set(slot, "BarrierHash", 123); Set(slot, "Stream", new ReconnectStreamState(2));
			var slots = Get(server, "reconnectSlots"); slots.GetType().GetMethod("Add").Invoke(slots, new[] { (object)2, slot });

#pragma warning disable SYSLIB0050
			var survivor = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
			typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(survivor, 3); survivor.Validated = true; survivor.LastOrdersFrame = 2;
			Set(survivor, "sendQueue", new System.Collections.Concurrent.BlockingCollection<byte[]>(512)); server.Conns.Add(survivor);
			var speed = new GameSpeed(); Set(speed, "Timestep", 40); var buffer = new OrderBuffer(); buffer.Start(speed, new[] { 3 }); Set(server, "orderBuffer", buffer);
			Set(server, "liveObservationStarted", true);
			Invoke(server, "InterpretReconnectOrder", claimant, Order.FromTargetString("ReconnectProof", "2 123", true));
			var cutover = ((ReconnectStreamState)Get(slot, "Stream")).ActivationFrame;
			if (handoffAlreadyEmitted) Invoke(server, "FillReconnectFrames", cutover);
			var actualLast = ((ReconnectStreamState)Get(slot, "Stream")).LastFrame;
			Assert.That((bool)Invoke(server, "PreserveReconnectSlot", claimant), Is.True);
			Assert.That(((ReconnectStreamState)Get(slot, "Stream")).LastFrame, Is.EqualTo(handoffAlreadyEmitted ? cutover : actualLast));
			var controls = (SortedDictionary<int, List<Order>>)Get(server, "reconnectControls");
			Assert.That(controls.Values.SelectMany(v => v).Any(o => o.TargetString == "2 2 human"), Is.False);
			Assert.That(controls[handoffAlreadyEmitted ? cutover + 1 : 3].Any(o => o.TargetString == "2 3 ai"), Is.True);
			Invoke(server, "FillReconnectFrames", cutover + 1);
			var history = (LiveReplayHistory)Get(server, "liveReplayHistory"); var frames = new List<int>();
			for (var cursor = 0; cursor < history.Count; cursor++)
			{
				history.Read(cursor, out var from, out var packet);
				if (from == 2) frames.Add(BitConverter.ToInt32(packet, 0));
			}
			Assert.That(frames, Is.EqualTo(Enumerable.Range(3, cutover - 1).ToArray()));
			survivor.Dispose();
		}


		static Order ParseOrder((int Client, int Frame, byte[] Packet) frame)
		{
			var bytes = new byte[frame.Packet.Length + 4];
			BitConverter.GetBytes(frame.Frame).CopyTo(bytes, 0); frame.Packet.CopyTo(bytes, 4);
			Assert.That(OrderIO.TryParseOrderPacket(bytes, out var parsed), Is.True);
			return new List<Order>(parsed.Orders.GetOrders(null))[0];
		}

		static async Task<(int Client, int Frame, byte[] Packet)> ReadProtocolFrame(NetworkStream stream)
		{
			while (true)
			{
				var frame = await ReadFrame(stream);
				if (frame.Packet.Length == 0 || frame.Packet[0] != (byte)OrderType.Ping) return frame;
			}
		}

		static async Task SendPacket(NetworkStream stream, int frame, byte[] payload)
		{
			var wire = new byte[payload.Length + 8];
			BitConverter.GetBytes(payload.Length + 4).CopyTo(wire, 0);
			BitConverter.GetBytes(frame).CopyTo(wire, 4); payload.CopyTo(wire, 8);
			await stream.WriteAsync(wire.AsMemory()).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
		}

		static void ProcessSocketEvent(ServerInstance server)
		{
			var events = Get(server, "events"); var itemType = events.GetType().GetGenericArguments()[0];
			var arguments = new object[] { null, 5000 };
			var take = events.GetType().GetMethod("TryTake", new[] { itemType.MakeByRefType(), typeof(int) });
			Assert.That((bool)take.Invoke(events, arguments), Is.True, "A real socket packet must enter the server event queue.");
			itemType.GetMethod("Invoke").Invoke(arguments[0], new object[] { server });
		}

		[TestCase(false, false, false), Timeout(10000)]
		[TestCase(false, false, true)]
		[TestCase(true, false, false)]
		[TestCase(true, true, false)]
		[TestCase(false, true, false)]
		public async Task SignedSerializedResumeCompletesHistoryProofCutoverAndUpdatesPrivateMetrics(bool restartedWaitingRoom, bool previousEpoch, bool halfOpenTransport = false)
		{
			const string core = "nukehour-core-sha256-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
			var server = BareServer(); server.State = ServerState.GameStarted; server.OrderLatency = 3;
			using var rsa = RSA.Create(2048);
			var parameters = rsa.ExportParameters(true);
			var fingerprint = CryptoUtil.PublicKeyFingerprintSha256(rsa.ExportParameters(false));
			Set(server, "clientKeyAdmissionPolicy", new ClientKeyAdmissionPolicy(Array.Empty<string>(), Array.Empty<string>(), true));
#pragma warning disable SYSLIB0050
			var mod = (ModData)FormatterServices.GetUninitializedObject(typeof(ModData));
			var manifest = (Manifest)FormatterServices.GetUninitializedObject(typeof(Manifest));
#pragma warning restore SYSLIB0050
			var metadata = new ModMetadata(); Set(metadata, "Compatibility", core); Set(manifest, "Metadata", metadata); Set(manifest, "Id", "ra2");
			var engine = Game.EngineVersion ?? "Unknown";
			var profile = new RuntimeProfileIdentity("ios", "arm64", engine, "2.4 (51)", "ra2", "dotnet", "external-import");
			var contract = RuntimeContractIdentity.Create(new RuntimeContractInputs(engine, ProtocolVersion.Orders, "ra2", core,
				"ra2-presentation-capability-v2", new string('1', 64), "/fixture"));
			Set(mod, "RuntimeProfile", profile.AsDedicatedServer()); Set(mod, "runtimeContract", new Lazy<RuntimeContractIdentity>(() => contract));
			Set(mod, "Manifest", manifest); Set(server, "ModData", mod); server.LobbyInfo.GlobalSettings.Map = "map";
			var client = new Session.Client { Index = 2, Name = "Alice", IPAddress = "192.0.2.4", State = Session.ClientState.Ready };
			server.LobbyInfo.Clients.Add(client);
			var history = (LiveReplayHistory)Get(server, "liveReplayHistory");
			history.Append(0, Order.FromTargetString("SyncInfo", server.LobbyInfo.Serialize(), true).Serialize(), 0);
			history.Append(0, Order.FromTargetString("StartGame", "", true).Serialize(), 0);
			for (var frame = 1; frame <= 2; frame++) { history.Append(frame, Array.Empty<byte>(), 0); history.Append(frame, Array.Empty<byte>(), 2); }
			var sync = OrderIO.SerializeSync((2, 123, 0)); var syncPayload = new byte[sync.Length - 4]; Array.Copy(sync, 4, syncPayload, 0, syncPayload.Length);
			history.Append(2, syncPayload, 2); client.State = Session.ClientState.Disconnected;
			Set(server, "liveObservationStarted", true);
			((SortedDictionary<int, int>)Get(server, "reconnectHashes"))[2] = 123;
			((Dictionary<int, HashSet<int>>)Get(server, "reconnectHashWitnesses"))[2] = new HashSet<int> { 2 };
			((Dictionary<int, long>)Get(server, "reconnectHashTimes"))[2] = Game.RunTime;
			double clock = 0; var telemetry = new ClientConnectionTelemetry(monotonicSeconds: () => clock);
			telemetry.Connected(2, "Alice", client.IPAddress, "old-version"); clock = 10; telemetry.Disconnected(2, "ai"); clock = 13;
			Set(server, "clientTelemetry", telemetry);
			var speed = new GameSpeed(); Set(speed, "Timestep", 40); var buffer = new OrderBuffer(); buffer.Start(speed, new[] { 2 }); buffer.RemovePlayer(2);
			Set(server, "orderBuffer", buffer);
			var registry = new ReconnectSessionRegistry(() => Game.RunTime);
			var ticket = registry.Register(2, fingerprint, history.Epoch, core, "map"); registry.Disconnect(2); Set(server, "reconnectRegistry", registry);
			var slotType = typeof(ServerInstance).GetNestedType("ReconnectSlot", BindingFlags.NonPublic);
			var slot = Activator.CreateInstance(slotType, true); Set(slot, "Detached", true); Set(slot, "Identity", fingerprint);
			Set(slot, "Deadline", Game.RunTime + 180000); Set(slot, "Stream", new ReconnectStreamState(2));
			Get(server, "reconnectSlots").GetType().GetMethod("Add").Invoke(Get(server, "reconnectSlots"), new[] { (object)2, slot });
			ServerConnection oldTransport = null;
			using var oldPeer = new TcpClient(AddressFamily.InterNetworkV6);
			if (halfOpenTransport)
			{
				// The client changed networks; the server has not received TCP EOF yet.
				registry = new ReconnectSessionRegistry(() => Game.RunTime);
				ticket = registry.Register(2, fingerprint, history.Epoch, core, "map");
				Set(server, "reconnectRegistry", registry); Set(slot, "Detached", false);
				var oldListener = new TcpListener(IPAddress.IPv6Loopback, 0); oldListener.Start();
				var oldConnect = oldPeer.ConnectAsync((IPEndPoint)oldListener.LocalEndpoint);
				var oldSocket = await oldListener.AcceptSocketAsync().WaitAsync(TimeSpan.FromSeconds(5));
				await oldConnect; oldListener.Stop(); Set(server, "nextPlayerIndex", 2);
				oldTransport = new ServerConnection(server, oldSocket, "original-transport");
				oldTransport.Validated = true; oldTransport.LastOrdersFrame = 2;
				server.Conns.Add(oldTransport); Set(server, "validatedConnectionCount", 1);
				Set(server, "nextPlayerIndex", 3);
			}
			var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
			using var peer = new TcpClient(); var connect = peer.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
			using var accepted = await listener.AcceptSocketAsync().WaitAsync(TimeSpan.FromSeconds(5)); await connect; listener.Stop();
			Invoke(server, "AcceptConnection", accepted);
			using var connection = server.Conns.Last(); var stream = peer.GetStream();
			var header = await ReadExactly(stream, 8); Assert.That(BitConverter.ToInt32(header, 0), Is.EqualTo(ProtocolVersion.Handshake));
			var challengeOrder = ParseOrder(await ReadProtocolFrame(stream)); Assert.That(challengeOrder.OrderString, Is.EqualTo("HandshakeRequest"));
			var challenge = HandshakeRequest.Deserialize(challengeOrder.TargetString, "HandshakeRequest");
			Assert.That(challenge.AuthToken, Is.EqualTo(connection.AuthToken));
			var response = new HandshakeResponse
			{
				HandshakeSchema = ProtocolVersion.HandshakeSchema,
				OrdersProtocol = ProtocolVersion.Orders,
				EngineCompatibility = engine,
				Mod = "ra2",
				Version = core,
				RuntimeProfile = profile.Serialize(),
				RuntimeContract = contract.Serialize(),
				Client = new Session.Client { Name = "Alice" },
				ReconnectProtocolVersion = 1,
				ResumeToken = ticket.Token,
				ResumeEpoch = history.Epoch,
				ClientKeyFingerprint = fingerprint,
				ClientKeyPublicKey = CryptoUtil.EncodePEMPublicKey(rsa.ExportParameters(false)),
				ClientKeySignature = CryptoUtil.Sign(parameters, "wrong-challenge")
			};
			Assert.That((bool)Invoke(server, "TryResumeClient", connection, response), Is.False);
			response.ClientKeySignature = CryptoUtil.Sign(parameters, challenge.AuthToken); response.ResumeEpoch = "different-match";
			Assert.That((bool)Invoke(server, "TryResumeClient", connection, response), Is.False);
			response.ResumeEpoch = history.Epoch; server.LobbyInfo.GlobalSettings.Map = "different-map";
			Assert.That((bool)Invoke(server, "TryResumeClient", connection, response), Is.False);
			server.LobbyInfo.GlobalSettings.Map = "map"; Set(metadata, "Compatibility", "different-core");
			Assert.That((bool)Invoke(server, "TryResumeClient", connection, response), Is.False); Set(metadata, "Compatibility", core);
			Assert.That(response.Serialize().Contains("ResumeToken:"), Is.True, "Serializer must include resume capability");
			var roundtrip = HandshakeResponse.Deserialize(response.Serialize(), "HandshakeResponse");
			Assert.That(roundtrip.ResumeToken, Is.EqualTo(ticket.Token));
			Assert.That((bool)Invoke(server, "VerifyReconnectIdentity", connection, roundtrip, null), Is.True);
			if (halfOpenTransport)
			{
				Assert.That(server.Conns.Contains(oldTransport), Is.True, "Failed signature/scope checks must leave the original transport intact.");
				Assert.That(registry.CanIssueOrders(2, 2), Is.True);
			}
			if (previousEpoch) response.ResumeEpoch = "previous-process-epoch";
			var handshake = new Order("HandshakeResponse", null, false) { Type = OrderType.Handshake, IsImmediate = true, TargetString = response.Serialize() };
			if (restartedWaitingRoom) server.State = ServerState.WaitingPlayers;
			await SendPacket(stream, 0, handshake.Serialize()); ProcessSocketEvent(server);
			if (restartedWaitingRoom || previousEpoch)
			{
				var rejected = ParseOrder(await ReadProtocolFrame(stream));
				Assert.That(rejected.OrderString, Is.EqualTo("ServerError"));
				Assert.That(rejected.TargetString, Is.EqualTo("notification-no-permission-to-join"));
				Assert.That(server.Conns.Contains(connection), Is.False);
				Assert.That((int)Get(server, "validatedConnectionCount"), Is.Zero);
				Assert.That(server.LobbyInfo.Clients.Count, Is.EqualTo(1));
				var rejectedEof = new byte[1];
				Assert.That(await stream.ReadAsync(rejectedEof.AsMemory()).AsTask().WaitAsync(TimeSpan.FromSeconds(5)), Is.Zero, "No fresh ticket or lobby admission may follow rejection.");
				return;
			}
			if (halfOpenTransport)
			{
				Assert.That(server.Conns.Contains(oldTransport), Is.False, "Authenticated migration must retire the half-open transport.");
				Assert.That(((System.Collections.Concurrent.BlockingCollection<byte[]>)Get(oldTransport, "sendQueue")).IsAddingCompleted, Is.True);
				Assert.That(server.LobbyInfo.Clients.Single(), Is.SameAs(client), "Migration must retain the logical lobby player.");
				Assert.That(registry.CanIssueOrders(2, 2), Is.False);
				Assert.That(((IPEndPoint)oldTransport.EndPoint).Address, Is.Not.EqualTo(((IPEndPoint)connection.EndPoint).Address));
				Assert.That(await oldPeer.GetStream().ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(5)), Is.Zero);
				ProcessSocketEvent(server); // actual queued disconnect from retired socket must be harmless
				var beforeStalePacket = history.Count;
				server.ReceiveOrders(oldTransport, 3, Array.Empty<byte>());
				Assert.That(history.Count, Is.EqualTo(beforeStalePacket), "Retired transport must not replay orders.");
				Assert.That(server.Conns.Contains(connection), Is.True);
			}
			var begin = ParseOrder(await ReadProtocolFrame(stream)); Assert.That(begin.OrderString, Is.EqualTo("ResumeBegin"), begin.TargetString);
			using var beginData = JsonDocument.Parse(begin.TargetString); Assert.That(beginData.RootElement.GetProperty("playerId").GetInt32(), Is.EqualTo(2));
			Assert.That(connection.PlayerIndex, Is.EqualTo(2)); Assert.That(connection.ConnectionId, Is.Not.EqualTo(2));
			Assert.That(telemetry.Snapshot()[0].TakeoverState, Is.EqualTo("catching-up"));
			Assert.That((bool)Invoke(server, "TryResumeClient", connection, response), Is.False);
			Invoke(server, "TickReconnectSessions");
			var replayCount = history.Count;
			for (var record = 0; record < replayCount; record++) { var historical = await ReadProtocolFrame(stream); Assert.That(historical.Client, Is.AnyOf(0, 2)); }
			var barrier = ParseOrder(await ReadProtocolFrame(stream)); Assert.That(barrier.OrderString, Is.EqualTo("ResumeBarrier"));
			using var barrierData = JsonDocument.Parse(barrier.TargetString);
			Assert.That(barrierData.RootElement.GetProperty("frame").GetInt32(), Is.EqualTo(2)); Assert.That(barrierData.RootElement.GetProperty("hash").GetInt32(), Is.EqualTo(123));
			await SendPacket(stream, 0, Order.FromTargetString("ReconnectProof", "2 123", true).Serialize()); ProcessSocketEvent(server);
			var activated = ParseOrder(await ReadProtocolFrame(stream)); Assert.That(activated.OrderString, Is.EqualTo("ResumeActivated"));
			using var activation = JsonDocument.Parse(activated.TargetString); var inputFrame = activation.RootElement.GetProperty("frame").GetInt32();
			Assert.That(activation.RootElement.GetProperty("token").GetString(), Is.Not.EqualTo(ticket.Token));
			var projected = inputFrame + server.OrderLatency;
			var bootstrapRecords = 2 * (projected - 1 - 2);
			for (var record = 0; record < bootstrapRecords; record++) { var bootstrap = await ReadProtocolFrame(stream); Assert.That(bootstrap.Frame, Is.InRange(3, projected - 1)); }
			Assert.That(registry.CanIssueOrders(2, connection.ConnectionId), Is.False);
			await SendPacket(stream, inputFrame, Array.Empty<byte>()); ProcessSocketEvent(server);
			var ack = await ReadProtocolFrame(stream); Assert.That(ack.Packet[0], Is.EqualTo((byte)OrderType.Ack));
			var controlFrame = await ReadProtocolFrame(stream); Assert.That((controlFrame.Client, controlFrame.Frame), Is.EqualTo((0, projected)));
			var control = ParseOrder(controlFrame); Assert.That(control.OrderString, Is.EqualTo("ReconnectionControl")); Assert.That(control.TargetString, Is.EqualTo("2 2 human"));
			clock = 18; var snapshot = telemetry.Snapshot()[0];
			Assert.That(snapshot.IpAddress, Is.EqualTo(IPAddress.Loopback.ToString())); Assert.That(snapshot.ClientVersion, Is.EqualTo("2.4 (51)"));
			Assert.That(snapshot.DisconnectCount, Is.EqualTo(1)); Assert.That(snapshot.ReconnectCount, Is.EqualTo(1));
			Assert.That(snapshot.ConnectedSeconds, Is.EqualTo(15)); Assert.That(snapshot.TakeoverState, Is.EqualTo("human"));
			Assert.That(registry.CanIssueOrders(2, connection.ConnectionId), Is.True);
			connection.Dispose(); var eof = new byte[1]; Assert.That(await stream.ReadAsync(eof.AsMemory()).AsTask().WaitAsync(TimeSpan.FromSeconds(5)), Is.Zero);
		}

		[Test]
		public void DefeatRevokesLogicalClientLeaseRatherThanWorldPlayerIndex()
		{
			var server = BareServer();
			var registry = new ReconnectSessionRegistry(() => Game.RunTime);
			var defeatedTicket = registry.Register(22, "defeated", "epoch", "core", "map");
			registry.Register(0, "different-client", "epoch", "core", "map");
			Set(server, "reconnectRegistry", registry);
			var slotType = typeof(ServerInstance).GetNestedType("ReconnectSlot", BindingFlags.NonPublic);
			var slots = Get(server, "reconnectSlots");
			slots.GetType().GetMethod("Add").Invoke(slots, new[] { (object)22, Activator.CreateInstance(slotType, true) });
			var defeated = new GameInformation.Player { ClientIndex = 22, Team = 1, Outcome = WinState.Undefined };
			var firstSurvivor = new GameInformation.Player { ClientIndex = 30, Team = 2, Outcome = WinState.Undefined };
			var secondSurvivor = new GameInformation.Player { ClientIndex = 40, Team = 3, Outcome = WinState.Undefined };
			Set(server, "worldPlayers", new List<GameInformation.Player> { defeated, firstSurvivor, secondSurvivor });
			var gameInfo = new GameInformation(); gameInfo.Players.Add(defeated); gameInfo.Players.Add(firstSurvivor); gameInfo.Players.Add(secondSurvivor);
			Set(server, "gameInfo", gameInfo);
			Invoke(server, "SetPlayerDefeat", 0);
			Assert.That(defeated.Outcome, Is.EqualTo(WinState.Lost));
			registry.Disconnect(22);
			Assert.That(registry.TryClaim(defeatedTicket.Token, "defeated", "epoch", "core", "map", 99, out _), Is.False);
			Assert.That(registry.CanIssueOrders(0, 0), Is.True);
		}

		[Test]
		public void GracefulLeaveRevokesOnlyTheOwningTransport()
		{
			typeof(FluentProvider).GetField("modFluentBundle", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, new FluentBundle("en", "", _ => { }));
			var server = BareServer();
			var registry = new ReconnectSessionRegistry(() => Game.RunTime);
			var ticket = registry.Register(2, "owner", "epoch", "core", "map"); Set(server, "reconnectRegistry", registry);
#pragma warning disable SYSLIB0050
			var owner = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
			var spoof = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
			typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(owner, 2); owner.Validated = true;
			Set(owner, "ConnectionId", 2); Set(owner, "sendQueue", new System.Collections.Concurrent.BlockingCollection<byte[]>(512));
			typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(spoof, 2);
			server.Conns.Add(owner); server.Conns.Add(spoof);
			server.LobbyInfo.Clients.Add(new Session.Client { Index = 2, Name = "Owner", State = Session.ClientState.Ready });
			var leave = Order.FromTargetString("ReconnectLeave", "another-player-id-is-ignored", true);
			Assert.That((bool)Invoke(server, "InterpretReconnectOrder", spoof, leave), Is.True);
			Assert.That(registry.CanIssueOrders(2, 2), Is.True);
			server.Conns.Remove(spoof);
			Assert.That((bool)Invoke(server, "InterpretReconnectOrder", owner, leave), Is.True);
			Assert.That(server.Conns.Contains(owner), Is.False);
			registry.Disconnect(2);
			Assert.That(registry.TryClaim(ticket.Token, "owner", "epoch", "core", "map", 99, out _), Is.False);
		}

		[Test, Timeout(10000)]
		public async Task QueuedTrafficKeepsFifoWithoutAnAddedHundredMillisecondWaitPerPacket()
		{
			var server = BareServer(); var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
			using var peer = new TcpClient(); var connect = peer.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
			using var accepted = await listener.AcceptSocketAsync().WaitAsync(TimeSpan.FromSeconds(5)); await connect; listener.Stop();
			using var connection = new ServerConnection(server, accepted, "challenge");
			var create = typeof(ServerInstance).GetMethod("CreateFrame", BindingFlags.NonPublic | BindingFlags.Static);
			var timer = System.Diagnostics.Stopwatch.StartNew();
			for (var frame = 1; frame <= 8; frame++)
			{
				var wire = (byte[])create.Invoke(null, new object[] { 7, frame, Array.Empty<byte>() });
				Assert.That(connection.TrySendData(wire), Is.True);
				var received = await ReadProtocolFrame(peer.GetStream()); Assert.That((received.Client, received.Frame), Is.EqualTo((7, frame)));
			}
			Assert.That(timer.ElapsedMilliseconds, Is.LessThan(500), "Eight idle socket sends must not each pay the old 100ms poll wait.");
			connection.Dispose(); var eof = new byte[1];
			Assert.That(await peer.GetStream().ReadAsync(eof.AsMemory()).AsTask().WaitAsync(TimeSpan.FromSeconds(5)), Is.Zero);
		}

		[Test]
		public void ReconnectRetentionIsBoundedAndLegacyDefaultsStayUnchanged()
		{
			var legacy = new LiveReplayHistory(); var reconnect = LiveReplayHistory.CreateForReconnection();
			Assert.That(legacy.ByteCapacity, Is.EqualTo(32 * 1024 * 1024));
			Assert.That(legacy.RecordCapacity, Is.EqualTo(262144));
			Assert.That(reconnect.ByteCapacity, Is.EqualTo(128 * 1024 * 1024));
			Assert.That(reconnect.RecordCapacity, Is.EqualTo(2097152));
			Assert.Throws<ArgumentOutOfRangeException>(() => new LiveReplayHistory(recordLimit: 2097153));
			var small = new LiveReplayHistory(8, 1); small.Append(1, Array.Empty<byte>(), 2);
			Assert.That(small.Append(2, Array.Empty<byte>(), 2), Is.False);
			Assert.That(small.Available, Is.False);
		}

		[Test]
		public void ExplicitControllerDepartureReassignsDetachedPlayerCanonically()
		{
			var server = BareServer(); server.State = ServerState.GameStarted;
			typeof(FluentProvider).GetField("modFluentBundle", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, new FluentBundle("en", "", _ => { }));
			var registry = new ReconnectSessionRegistry(() => Game.RunTime); Set(server, "reconnectRegistry", registry);
			registry.Register(2, "A", "epoch", "core", "map"); registry.Disconnect(2);
			var slotType = typeof(ServerInstance).GetNestedType("ReconnectSlot", BindingFlags.NonPublic);
			var slot = Activator.CreateInstance(slotType, true); Set(slot, "Detached", true); Set(slot, "Stream", new ReconnectStreamState(2));
			Get(server, "reconnectSlots").GetType().GetMethod("Add").Invoke(Get(server, "reconnectSlots"), new[] { (object)2, slot });
			var connections = new List<ServerConnection>();
			foreach (var id in new[] { 3, 4 })
			{
#pragma warning disable SYSLIB0050
				var conn = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
				typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(conn, id); conn.Validated = true;
				Set(conn, "ConnectionId", id); Set(conn, "sendQueue", new System.Collections.Concurrent.BlockingCollection<byte[]>(512));
				server.Conns.Add(conn); connections.Add(conn);
				server.LobbyInfo.Clients.Add(new Session.Client { Index = id, Name = "Controller", State = Session.ClientState.Ready });
			}
			server.DropClient(connections[0], false);
			var controls = (SortedDictionary<int, List<Order>>)Get(server, "reconnectControls");
			Assert.That(controls[3].Any(o => o.TargetString == "2 4 ai"), Is.True);
		}
		[TestCase(false)]
		[TestCase(true)]
		public void TimeoutPermanentlyRevokesTokensButContinuesAiStreams(bool pendingCatchup)
		{
			var server = BareServer(); server.State = ServerState.GameStarted;
			typeof(FluentProvider).GetField("modFluentBundle", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, new FluentBundle("en", "", _ => { }));
			var registry = new ReconnectSessionRegistry(() => Game.RunTime); Set(server, "reconnectRegistry", registry);
			var ticket = registry.Register(2, "A", "epoch", "core", "map"); registry.Disconnect(2);
			var slotType = typeof(ServerInstance).GetNestedType("ReconnectSlot", BindingFlags.NonPublic);
			var slot = Activator.CreateInstance(slotType, true); Set(slot, "Detached", true); Set(slot, "Stream", new ReconnectStreamState(2));
			Get(server, "reconnectSlots").GetType().GetMethod("Add").Invoke(Get(server, "reconnectSlots"), new[] { (object)2, slot });
			var connections = new List<ServerConnection>();
			foreach (var id in new[] { 3, 4 })
			{
#pragma warning disable SYSLIB0050
				var conn = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
				typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(conn, id); conn.Validated = true;
				Set(conn, "ConnectionId", id); Set(conn, "sendQueue", new System.Collections.Concurrent.BlockingCollection<byte[]>(512));
				server.Conns.Add(conn); connections.Add(conn);
				server.LobbyInfo.Clients.Add(new Session.Client { Index = id, Name = "Controller", State = Session.ClientState.Ready });
			}
			var telemetry = (ClientConnectionTelemetry)Get(server, "clientTelemetry");
			telemetry.Connected(2, "Player", "192.0.2.2", "test"); telemetry.Disconnected(2);
			Set(server, "liveObservationStarted", true);
			ServerConnection catchup = null; string pendingToken = null;
			if (pendingCatchup)
			{
#pragma warning disable SYSLIB0050
				catchup = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
				typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(catchup, 2); Set(catchup, "ConnectionId", 22);
				Set(catchup, "sendQueue", new System.Collections.Concurrent.BlockingCollection<byte[]>(512)); server.Conns.Add(catchup);
				Assert.That(registry.TryClaim(ticket.Token, "A", "epoch", "core", "map", 22, out _), Is.True);
				Assert.That(registry.StageConfirm(2, 22, 2, 123, 2, 123, out var pending), Is.True); pendingToken = pending.Token;
				Set(slot, "Catchup", catchup); Set(slot, "ActivationInputFrame", 7);
				((ReconnectStreamState)Get(slot, "Stream")).ActivationFrame = 10;
				Invoke(server, "ScheduleReconnectControl", 2, 2, "human", 10);
			}
			Invoke(server, "TickReconnectSessions");
			Assert.That(Get(server, "reconnectSlots").GetType().GetProperty("Count").GetValue(Get(server, "reconnectSlots")), Is.EqualTo(1));
			Assert.That((bool)Get(slot, "PermanentAI"), Is.True);
			Assert.That(server.HasReconnectLeases, Is.False);
			Assert.That(telemetry.Snapshot()[0].TakeoverState, Is.EqualTo("ai-permanent"));
			Assert.That(registry.TryClaim(ticket.Token, "A", "epoch", "core", "map", 23, out _), Is.False);
			if (pendingCatchup)
			{
				Assert.That(registry.TryClaim(pendingToken, "A", "epoch", "core", "map", 23, out _), Is.False);
				Assert.That(server.Conns.Contains(catchup), Is.False);
				Assert.That(((System.Collections.Concurrent.BlockingCollection<byte[]>)Get(catchup, "sendQueue")).IsAddingCompleted, Is.True);
			}
			var controls = (SortedDictionary<int, List<Order>>)Get(server, "reconnectControls");
			Assert.That(controls.Values.SelectMany(v => v).Any(o => o.TargetString == "2 2 human"), Is.False);
			Assert.That(controls[3].Any(o => o.TargetString == "2 3 ai"), Is.True);
			Invoke(server, "FillReconnectFrames", 5);
			var history = (LiveReplayHistory)Get(server, "liveReplayHistory"); var retained = history.Count;
			Invoke(server, "TickReconnectSessions"); Assert.That(history.Count, Is.EqualTo(retained));
			Assert.That(((ReconnectStreamState)Get(slot, "Stream")).LastFrame, Is.EqualTo(5));
			server.DropClient(connections[0], false);
			Assert.That(controls[6].Any(o => o.TargetString == "2 4 ai"), Is.True);
		}

		[TestCase(false, true)]
		[TestCase(true, false)]
		public void ExpiryWithoutEligibleAiRevokesAndRemovesLogicalSlot(bool takeover, bool controllerAvailable)
		{
			var server = BareServer(); server.Settings.ReconnectionAITakeover = takeover;
			var registry = new ReconnectSessionRegistry(() => Game.RunTime); Set(server, "reconnectRegistry", registry);
			var ticket = registry.Register(2, "A", "epoch", "core", "map"); registry.Disconnect(2);
			var slotType = typeof(ServerInstance).GetNestedType("ReconnectSlot", BindingFlags.NonPublic);
			var slot = Activator.CreateInstance(slotType, true); Set(slot, "Detached", true); Set(slot, "Stream", new ReconnectStreamState(2));
			Get(server, "reconnectSlots").GetType().GetMethod("Add").Invoke(Get(server, "reconnectSlots"), new[] { (object)2, slot });
			if (controllerAvailable)
			{
#pragma warning disable SYSLIB0050
				var controller = (ServerConnection)FormatterServices.GetUninitializedObject(typeof(ServerConnection));
#pragma warning restore SYSLIB0050
				typeof(ServerConnection).GetProperty("PlayerIndex").SetValue(controller, 3); controller.Validated = true;
				Set(controller, "sendQueue", new System.Collections.Concurrent.BlockingCollection<byte[]>(512)); server.Conns.Add(controller);
			}
			Invoke(server, "TickReconnectSessions");
			Assert.That(Get(server, "reconnectSlots").GetType().GetProperty("Count").GetValue(Get(server, "reconnectSlots")), Is.Zero);
			Assert.That(server.HasReconnectLeases, Is.False);
			Assert.That(registry.TryClaim(ticket.Token, "A", "epoch", "core", "map", 23, out _), Is.False);
		}

	}
}
