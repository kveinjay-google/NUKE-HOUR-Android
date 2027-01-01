using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Server;

namespace OpenRA.Test
{
	[TestFixture]
	public class GameSaveSendBackpressureTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static Connection Create(out BlockingCollection<byte[]> queue)
		{
#pragma warning disable SYSLIB0050
			var connection = (Connection)FormatterServices.GetUninitializedObject(typeof(Connection));
#pragma warning restore SYSLIB0050
			queue = new BlockingCollection<byte[]>(1);
			typeof(Connection).GetField("sendQueue", Fields).SetValue(connection, queue);
			return connection;
		}

		static bool Send(Connection connection, byte[] packet, int timeout)
		{
			var method = typeof(Connection).GetMethod("TrySendSaveData", Fields);
			Assert.That(method, Is.Not.Null, "Historical save packets need bounded backpressure instead of live-traffic overflow rejection.");
			return (bool)method.Invoke(connection, new object[] { packet, timeout });
		}

		[Test]
		public void SavePacketWaitsForQueueSpaceWithoutDroppingOrReordering()
		{
			var connection = Create(out var queue);
			var first = new byte[] { 1 };
			var second = new byte[] { 2 };
			Assert.That(connection.TrySendData(first), Is.True);
			var send = Task.Run(() => Send(connection, second, 1000));
			try
			{
				Thread.Sleep(30);
				Assert.That(send.IsCompleted, Is.False);
				typeof(Connection).GetField("queuedBytes", Fields).SetValue(connection, 0);
				Assert.That(queue.Take(), Is.SameAs(first));
				Assert.That(send.Wait(2000), Is.True);
				Assert.That(send.Result, Is.True);
				Assert.That(queue.Take(), Is.SameAs(second));
			}
			finally { queue.CompleteAdding(); send.Wait(2000); queue.Dispose(); }
		}

		[TestCase(false)]
		[TestCase(true)]
		public void LocalRestoreWaitsForItsReaderOrShutdown(bool shutdown)
		{
			var connection = Create(out var queue);
#pragma warning disable SYSLIB0050
			var server = (Server.Server)FormatterServices.GetUninitializedObject(typeof(Server.Server));
#pragma warning restore SYSLIB0050
			server.State = ServerState.GameStarted;
			typeof(Connection).GetField("owner", Fields).SetValue(connection, server);
			using (queue)
			using (var entered = new ManualResetEventSlim())
			{
				Assert.That(connection.TrySendData(new byte[1]), Is.True);
				var send = Task.Run(() =>
				{
					entered.Set();
					return Send(connection, new byte[1], 10);
				});
				try
				{
					Assert.That(entered.Wait(1000), Is.True);
					Assert.That(send.Wait(75), Is.False);
					if (shutdown)
						server.Shutdown();
					else
						queue.Take();

					Assert.That(send.Wait(1000), Is.True);
					Assert.That(send.Result, Is.EqualTo(!shutdown));
				}
				finally
				{
					server.Shutdown();
					queue.CompleteAdding();
					send.Wait(1000);
				}
			}
		}

		[Test]
		public void SaveBackpressureTimesOutAndRetainsExistingPacket()
		{
			var connection = Create(out var queue);
			using (queue)
			{
				var first = new byte[] { 1 };
				Assert.That(connection.TrySendData(first), Is.True);
				Assert.That(Send(connection, new byte[] { 2 }, 20), Is.False);
				Assert.That(queue.Take(), Is.SameAs(first));
				Assert.That(connection.QueuedSendBytes, Is.EqualTo(1));
			}
		}

		[Test]
		public void SaveBackpressureStopsOnClosedQueueAndRejectsOversizedPackets()
		{
			var connection = Create(out var queue);
			using (queue)
			{
				Assert.That(Send(connection, new byte[2 * 1024 * 1024 + 1], 20), Is.False);
				queue.CompleteAdding();
				Assert.That(Send(connection, new byte[] { 1 }, 20), Is.False);
				Assert.That(connection.QueuedSendBytes, Is.Zero);
			}
		}
	}
}
