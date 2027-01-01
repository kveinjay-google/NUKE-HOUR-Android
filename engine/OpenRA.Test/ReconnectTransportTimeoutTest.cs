using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Network;
using OpenRA.Server;
namespace OpenRA.Test
{
	[TestFixture]
	public class ReconnectTransportTimeoutTest
	{
		[TestCase(true, 0)]
		[TestCase(false, 60000)]
		[Timeout(75000)]
		public async Task OnlyOwnedLocalSessionsDisableIdleTimeout(bool localSession, int expectedTimeout)
		{
			var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
			try
			{
				using var client = new NetworkConnection(new ConnectionTarget("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port), localSession: localSession);
				using var peer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(2));
				await peer.GetStream().WriteAsync(BitConverter.GetBytes(ProtocolVersion.Handshake));
				await peer.GetStream().WriteAsync(BitConverter.GetBytes(3));
				var start = System.Diagnostics.Stopwatch.StartNew();
				while (client.ConnectionState != ConnectionState.Connected && start.ElapsedMilliseconds < 1000) await Task.Delay(10);
				Assert.That(client.ConnectionState, Is.EqualTo(ConnectionState.Connected));
				var socket = (TcpClient)typeof(NetworkConnection).GetField("tcp", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(client);
				Assert.That(socket.ReceiveTimeout, Is.EqualTo(expectedTimeout), "Nearby LAN loopback relays must retain remote timeouts.");
				Assert.That(client.IsLocalSession, Is.EqualTo(localSession));
				var writer = typeof(NetworkConnection).GetField("writer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(client);
				var ownedWriter = (bool)typeof(BoundedConnectionWriter).GetField("ownedLocalSession", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(writer);
				Assert.That(ownedWriter, Is.EqualTo(localSession), "A loopback relay must retain remote send deadlines.");
				if (localSession)
				{
					// Exceed the old sixty-second timeout without heartbeats, as with suspension.
					await Task.Delay(62000);
					Assert.That(client.ConnectionState, Is.EqualTo(ConnectionState.Connected));
					Assert.That(client.PrepareForForegroundRecovery(), Is.False);
				}

			}
			finally { listener.Stop(); }
		}

		[Test, Timeout(6000)]
		public async Task ForegroundRecoveryPreservesHealthyTransportAndRetriesStaleLease()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
			try
			{
				var ticket = new ReconnectClientTicket { PlayerId = 2, Token = new string('A', 64), Epoch = "epoch", Core = "core", Map = "map", GraceSeconds = 30 };
				using var client = new NetworkConnection(new ConnectionTarget("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port), ticket);
				using var peer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(2));
				await peer.GetStream().WriteAsync(BitConverter.GetBytes(ProtocolVersion.Handshake));
				await peer.GetStream().WriteAsync(BitConverter.GetBytes(3));
				var start = System.Diagnostics.Stopwatch.StartNew();
				while (client.ConnectionState != ConnectionState.Connected && start.ElapsedMilliseconds < 1000) await Task.Delay(10);
				Assert.That(client.PrepareForForegroundRecovery(), Is.False, "A healthy connection must not be replaced.");
				await Task.Delay(2200);
				Assert.That(client.PrepareForForegroundRecovery(), Is.True, "Return from suspension should not wait for the socket timeout.");
				Assert.That(client.ConnectionState, Is.EqualTo(ConnectionState.NotConnected));
				Assert.That(client.ResumeTicket.Token, Is.EqualTo(ticket.Token));
				Assert.That(client.ReconnectFailed, Is.False);
			}
			finally { listener.Stop(); }
		}

		[Test]
		public void LocalTimeoutExemptionRejectsRemoteServers()
		{
			Assert.Throws<ArgumentException>(() => new NetworkConnection(new ConnectionTarget("192.0.2.1", 1234), localSession: true));
		}

		[TestCase(false, false, false)]
		[TestCase(true, false, true)]
		[TestCase(true, true, false)]
		public void RecoveryIncludesFirstDisconnectedTickButRejectsServerErrors(bool hasTicket, bool hasServerError, bool expected)
		{
			var ticket = hasTicket ? new ReconnectClientTicket { PlayerId = 2, Token = new string('A', 64), Epoch = "epoch", Core = "core", Map = "map", GraceSeconds = 30 } : null;
			using var client = new NetworkConnection(new ConnectionTarget("127.0.0.1", 1), ticket);
			var manager = new OrderManager(client) { ServerError = hasServerError ? "Rejected by server" : null };
			Assert.That(Game.CanRecoverConnection(manager), Is.EqualTo(expected));
			if (hasTicket)
			{
				client.RejectResume();
				Assert.That(Game.CanRecoverConnection(manager), Is.False, "A rejected resume must still show its failure.");
			}
		}

		[Test, Timeout(5000)]
		public async Task TicketDeliveredDuringTransportTeardownRemainsAvailableForRetry()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
			using var client = new NetworkConnection(new ConnectionTarget("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port));
			using var peer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3)); listener.Stop();
			((IDisposable)client).Dispose();
			var json = System.Text.Json.JsonSerializer.Serialize(new { playerId = 2, token = new string('A', 64), epoch = "epoch", core = "core", map = "map", graceSeconds = 30 });
			Assert.That(client.AcceptReconnectTicket(json, "core"), Is.True);
			Assert.That(client.ResumeTicket.PlayerId, Is.EqualTo(2));
		}

		[Test, Timeout(22000)]
		public async Task SilentTransportBecomesRetryableWithoutLosingResumeCapability()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
			var ticket = new ReconnectClientTicket { PlayerId = 2, Token = new string('A', 64), Epoch = "epoch", Core = "core", Map = "map", GraceSeconds = 30 };
			using var client = new NetworkConnection(new ConnectionTarget("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port), ticket);
			using var peer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
			await peer.GetStream().WriteAsync(BitConverter.GetBytes(ProtocolVersion.Handshake));
			await peer.GetStream().WriteAsync(BitConverter.GetBytes(3));
			var start = System.Diagnostics.Stopwatch.StartNew();
			while (client.ConnectionState != ConnectionState.Connected && start.ElapsedMilliseconds < 1000) await Task.Delay(10);
			Assert.That(client.ConnectionState, Is.EqualTo(ConnectionState.Connected));
			while (client.ConnectionState == ConnectionState.Connected && start.ElapsedMilliseconds < 17500) await Task.Delay(20);
			Assert.That(client.ConnectionState, Is.EqualTo(ConnectionState.NotConnected), "A black-holed connection must reach the existing reconnect loop.");
			Assert.That(client.ResumeTicket.Token, Is.EqualTo(ticket.Token));
			Assert.That(client.IsReconnectAttempt, Is.True);
			Assert.That(client.ReconnectFailed, Is.False, "Transport loss must remain retryable.");
			using var retry = new NetworkConnection(client.Target, client.ResumeTicket);
			using var recovered = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(2)); listener.Stop();
			await recovered.GetStream().WriteAsync(BitConverter.GetBytes(ProtocolVersion.Handshake));
			await recovered.GetStream().WriteAsync(BitConverter.GetBytes(4));
			var recovery = System.Diagnostics.Stopwatch.StartNew();
			while (retry.ConnectionState != ConnectionState.Connected && recovery.ElapsedMilliseconds < 1000) await Task.Delay(10);
			Assert.That(retry.ConnectionState, Is.EqualTo(ConnectionState.Connected));
			Assert.That(retry.ResumeTicket.Token, Is.EqualTo(ticket.Token));
		}
	}
}
