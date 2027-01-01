using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using NUnit.Framework;
using OpenRA.Network;
using OpenRA.Server;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class MultiplayerSocketTimingTest
	{
		static void SaveCase(string name, long start, object result)
		{
			var folder = Environment.GetEnvironmentVariable("NUKEHOUR_TIMING_TEST_OUTPUT");
			if (!MultiplayerTiming.Enabled || string.IsNullOrEmpty(folder)) return;
			Directory.CreateDirectory(folder);
			File.WriteAllText(Path.Combine(folder, name + ".json"), JsonSerializer.Serialize(new {
				windowStart = start, windowEnd = Stopwatch.GetTimestamp(), result,
				timing = MultiplayerTiming.Buffer.Snapshot() }, new JsonSerializerOptions { WriteIndented = true }));
		}
		static async Task Connected(NetworkConnection c)
		{
			var end = Stopwatch.StartNew();
			while (c.ConnectionState != ConnectionState.Connected && end.ElapsedMilliseconds < 3000) await Task.Delay(2);
			Assert.That(c.ConnectionState, Is.EqualTo(ConnectionState.Connected));
		}
		static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(o);
		static void Header(TcpClient server)
		{
			using var w = new BinaryWriter(server.GetStream(), System.Text.Encoding.UTF8, leaveOpen: true);
			w.Write(ProtocolVersion.Handshake); w.Write(1); w.Flush();
		}
		static NetworkConnection Connect(TcpListener listener) => new(new ConnectionTarget(new[] { new DnsEndPoint("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port) }));

		[Test, Timeout(8000)]
		public async Task SlowReaderDoesNotBlockProductionSendCaller()
		{
			var measurementStart = MultiplayerTiming.Timestamp;
			var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
			try
			{
				using var connection = (IDisposable)Connect(listener); var nc = (NetworkConnection)connection;
				using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3));
				server.ReceiveBufferSize = 1024; Header(server); await Connected(nc);
				var client = Field<TcpClient>(nc, "tcp"); client.SendBufferSize = 1024; client.SendTimeout = 250;
				var longest = 0d; var caller = Environment.CurrentManagedThreadId;
				for (var i = 0; i < 32 && longest < 100; i++)
				{
					var clock = Stopwatch.StartNew();
					((IConnection)nc).Send(i + 1, new[] { Order.FromTargetString("TimingOnly", new string('x', 60000), false) });
					longest = Math.Max(longest, clock.Elapsed.TotalMilliseconds);
				}
				TestContext.Progress.WriteLine($"Controlled slow-reader production send, caller thread={caller}, longest={longest:F3}ms; fixture SendTimeout=250ms.");
				SaveCase("socket-slow-reader", measurementStart, new { longestMs = longest, callerThread = caller, injectedSendTimeoutMs = 250 });
				Assert.That(longest, Is.LessThan(100), "Network backpressure must not stall the game thread.");
				await Task.Delay(400);
				connection.Dispose();
				await Field<BoundedConnectionWriter>(nc, "writer").Completion.WaitAsync(TimeSpan.FromSeconds(1));
				if (MultiplayerTiming.Enabled)
					Assert.That(MultiplayerTiming.Buffer.Snapshot().Samples.Any(s => s.Metric == MultiplayerMetric.ClientSocketWrite && s.ThreadId != caller && s.Duration * 1000d / Stopwatch.Frequency >= 50), Is.True);
			}
			finally { listener.Stop(); }
		}

		[Test]
		public async Task PausedConsumerExposesRealReceiveQueueAgeAndUnbudgetedBatchDrain()
		{
			var measurementStart = MultiplayerTiming.Timestamp;
			var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
			try
			{
				using var connection = (IDisposable)Connect(listener); var nc = (NetworkConnection)connection;
				using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3));
				Header(server); await Connected(nc);
				var queue = Field<ConcurrentQueue<(int FromClient, byte[] Data)>>(nc, "receivedPackets");
				using var manager = new OrderManager(nc);
				using var writer = new BinaryWriter(server.GetStream(), System.Text.Encoding.UTF8, leaveOpen: true);
				for (var i = 1; i <= 128; i++)
				{
					var packet = OrderIO.SerializeSync((i, i * 13, 0));
					writer.Write(packet.Length); writer.Write(2); writer.Write(packet);
				}
				writer.Flush(); var timeout = Stopwatch.StartNew();
				while (queue.Count < 128 && timeout.ElapsedMilliseconds < 3000) await Task.Delay(2);
				Assert.That(queue.Count, Is.EqualTo(128)); await Task.Delay(100);
				((IConnection)nc).Receive(manager);
				Assert.That(queue.Count, Is.Zero);
				SaveCase("receive-burst", measurementStart, new { packets = 128, injectedConsumerPauseMs = 100, remaining = queue.Count });
				if (MultiplayerTiming.Enabled)
					Assert.That(MultiplayerTiming.Buffer.Snapshot().Samples.Any(s => s.Metric == MultiplayerMetric.ClientReceiveQueueAge && s.Duration * 1000d / Stopwatch.Frequency >= 90), Is.True);
			}
			finally { listener.Stop(); }
		}

		[Test, Timeout(8000)]
		public async Task ProductionSenderPreservesOrderAndSyncFraming()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			try
			{
				using var connection = (IDisposable)Connect(listener);
				var client = (NetworkConnection)connection;
				using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3));
				server.ReceiveTimeout = 2000;
				Header(server);
				await Connected(client);
				var sender = (IConnection)client;
				var first = Order.FromTargetString("TimingOnly", "first", false);
				var immediate = Order.FromTargetString("TimingOnly", "immediate", true);
				var last = Order.FromTargetString("TimingOnly", "last", false);
				sender.SendSync(7, 123, 0);
				sender.Send(8, new[] { first });
				sender.SendImmediate(new[] { immediate });
				sender.Send(9, new[] { last });

				using var reader = new BinaryReader(server.GetStream());
				Assert.That(ReadWirePacket(reader), Is.EqualTo(new OrderPacket(new[] { first }).Serialize(8)));
				Assert.That(ReadWirePacket(reader), Is.EqualTo(OrderIO.SerializeSync((7, 123, 0))));
				Assert.That(ReadWirePacket(reader), Is.EqualTo(new OrderPacket(new[] { immediate }).Serialize(0)));
				Assert.That(ReadWirePacket(reader), Is.EqualTo(new OrderPacket(new[] { last }).Serialize(9)));
			}
			finally { listener.Stop(); }
		}

		[Test, Timeout(8000)]
		public async Task ImmediateDisposalAfterLeavingDeliversFinalLeaveInOrder()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			try
			{
				using var connection = (IDisposable)Connect(listener);
				var client = (NetworkConnection)connection;
				using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3));
				server.ReceiveTimeout = 2000;
				Header(server);
				await Connected(client);
				var ticket = System.Text.Json.JsonSerializer.Serialize(new {
					playerId = 1, token = new string('A', 64), epoch = "epoch", core = "core", map = "map", graceSeconds = 30 });
				Assert.That(client.AcceptReconnectTicket(ticket, "core"), Is.True);
				var preceding = Order.FromTargetString("TimingOnly", "before-leave", true);
				((IConnection)client).SendImmediate(new[] { preceding });
				client.LeaveSession();
				connection.Dispose();

				using var reader = new BinaryReader(server.GetStream());
				Assert.That(ReadWirePacket(reader), Is.EqualTo(new OrderPacket(new[] { preceding }).Serialize(0)));
				var leave = Order.FromTargetString("ReconnectLeave", "", true);
				Assert.That(ReadWirePacket(reader), Is.EqualTo(new OrderPacket(new[] { leave }).Serialize(0)));
				Assert.That(reader.BaseStream.ReadByte(), Is.EqualTo(-1), "The drained transport must close after its final packet.");
			}
			finally { listener.Stop(); }
		}

		[Test, Timeout(10000)]
		public async Task LargeFramedBatchesSurviveSlowPartialReads()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			try
			{
				using var connection = (IDisposable)Connect(listener);
				var client = (NetworkConnection)connection;
				using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(2));
				server.ReceiveBufferSize = 16384;
				Header(server);
				await Connected(client);
				Field<TcpClient>(client, "tcp").SendBufferSize = 1024;
				using var expected = new MemoryStream();
				for (var frame = 1; frame <= 4; frame++)
				{
					var orders = new[] { Order.FromTargetString("TimingOnly", new string((char)('a' + frame), 60000), false) };
					var packet = new OrderPacket(orders).Serialize(frame);
					expected.Write(packet.Length);
					expected.Write(packet);
					((IConnection)client).Send(frame, orders);
				}

				using var actual = new MemoryStream();
				using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
				var buffer = new byte[257];
				var reads = 0;
				while (actual.Length < expected.Length)
				{
					var count = await server.GetStream().ReadAsync(buffer.AsMemory(0,
						(int)Math.Min(buffer.Length, expected.Length - actual.Length)), timeout.Token);
					Assert.That(count, Is.GreaterThan(0));
					actual.Write(buffer, 0, count);
					if (++reads % 4 == 0) await Task.Delay(1, timeout.Token);
				}

				Assert.That(actual.ToArray(), Is.EqualTo(expected.ToArray()), "Slow fragmented reads must receive every framed byte in FIFO order.");
				connection.Dispose();
				await Field<BoundedConnectionWriter>(client, "writer").Completion.WaitAsync(TimeSpan.FromSeconds(1));
			}
			finally { listener.Stop(); }
		}

		[Test, Timeout(10000)]
		public async Task HandshakeAndDisposeRaceLeavesNoTransportWorkers()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			try
			{
				for (var i = 0; i < 12; i++)
				{
					using var connection = (IDisposable)Connect(listener);
					var client = (NetworkConnection)connection;
					using var server = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(2));
					var header = Task.Run(() =>
					{
						try { Header(server); }
						catch (IOException) { }
						catch (SocketException) { }
					});
					connection.Dispose();
					await header;
					connection.Dispose();
					Assert.That(client.ConnectionState, Is.EqualTo(ConnectionState.NotConnected));
					Assert.That(Field<Thread>(client, "connectThread").IsAlive, Is.False);
					Assert.That(Field<Thread>(client, "receiveThread")?.IsAlive ?? false, Is.False);
					var writer = Field<BoundedConnectionWriter>(client, "writer");
					if (writer != null) await writer.Completion.WaitAsync(TimeSpan.FromSeconds(1));
				}
			}
			finally { listener.Stop(); }
		}

		static byte[] ReadWirePacket(BinaryReader reader)
		{
			var length = reader.ReadInt32();
			Assert.That(length, Is.InRange(4, 131072));
			var packet = reader.ReadBytes(length);
			Assert.That(packet.Length, Is.EqualTo(length), "The sender must preserve complete framed packets.");
			return packet;
		}
	}
}
