#region Copyright & License Information
/* Copyright (c) The OpenRA Developers and Contributors. GPL version 3 or later. */
#endregion

using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class OnlineConnectionAdmissionTest
	{
		sealed class QueuedConnection : IConnection
		{
			public int LocalClientId => 7;
			public readonly Queue<Order> ServerOrders = new();
			public int Receives;
			public void StartGame() { }
			public void Send(int frame, IEnumerable<Order> orders) { }
			public void SendImmediate(IEnumerable<Order> orders) { }
			public void SendSync(int frame, int syncHash, ulong defeatState) { }
			public void Dispose() { }
			public void Receive(OrderManager manager)
			{
				Receives++;
				while (ServerOrders.Count > 0)
					manager.ReceiveImmediateOrders(0, new OrderPacket(new[] { ServerOrders.Dequeue() }));
			}
		}

		[TestCase("ServerError", "notification-game-full", false)]
		[TestCase("AuthenticationError", "notification-password-required", true)]
		[TestCase("ServerError", "notification-incompatible-version", false)]
		public void HandshakeSuccessThenRejectionKeepsBrowserAndReadsQueuedReason(string order, string reason, bool authentication)
		{
			var connection = new QueuedConnection();
			using var manager = new OrderManager(connection);
			var state = ConnectionState.Connected;
			var successes = 0;
			var failures = 0;
			var callbacks = new Queue<Action>();
			var admission = new OnlineConnectionAdmission(manager, () => state, () => successes++, () => failures++, callbacks.Enqueue);
			admission.Observe(manager);
			Assert.That(successes, Is.Zero, "TCP handshake does not prove lobby admission.");
			connection.ServerOrders.Enqueue(Order.FromTargetString(order, reason, true));
			state = ConnectionState.NotConnected;
			admission.Observe(manager);
			Assert.That(manager.ServerError, Is.EqualTo(reason));
			Assert.That(manager.AuthenticationFailed, Is.EqualTo(authentication));
			Assert.That(successes, Is.Zero);
			Assert.That(failures, Is.Zero, "Window changes must wait until outside UI iteration.");
			callbacks.Dequeue()();
			Assert.That(failures, Is.EqualTo(1));
			admission.Tick();
			Assert.That(failures, Is.EqualTo(1), "Terminal callbacks must run only once.");
		}

		[Test]
		public void SuccessRequiresLocalClientInActualLobbyOrder()
		{
			var connection = new QueuedConnection();
			using var manager = new OrderManager(connection);
			var successes = 0;
			var callbacks = new Queue<Action>();
			var admission = new OnlineConnectionAdmission(manager, () => ConnectionState.Connected,
				() => successes++, () => Assert.Fail("Unexpected failure"), callbacks.Enqueue);
			admission.Observe(manager);
			Assert.That(successes, Is.Zero);
			connection.ServerOrders.Enqueue(Order.FromTargetString("SyncLobbyClients", "Client@7:\n\tIndex: 7\n\tName: Local\n", true));
			connection.Receive(manager);
			admission.Tick();
			admission.Tick();
			Assert.That(successes, Is.Zero);
			Assert.That(callbacks.Count, Is.EqualTo(1));
			callbacks.Dequeue()();
			Assert.That(successes, Is.EqualTo(1));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CancellationSuppressesAlreadyScheduledOutcome(bool accepted)
		{
			var connection = new QueuedConnection();
			using var manager = new OrderManager(connection);
			if (accepted)
			{
				connection.ServerOrders.Enqueue(Order.FromTargetString("SyncInfo", "Client@7:\n\tIndex: 7\n\tName: Local\n", true));
				connection.Receive(manager);
			}

			var calls = 0;
			var callbacks = new Queue<Action>();
			var admission = new OnlineConnectionAdmission(manager,
				() => accepted ? ConnectionState.Connected : ConnectionState.NotConnected,
				() => calls++, () => calls++, callbacks.Enqueue);
			admission.Tick();
			Assert.That(callbacks.Count, Is.EqualTo(1));
			admission.Cancel();
			callbacks.Dequeue()();
			Assert.That(calls, Is.Zero);
		}

		[Test]
		public void CancellationIgnoresQueuedRejectionAndStaleConnectionEvents()
		{
			var connection = new QueuedConnection();
			using var manager = new OrderManager(connection);
			using var other = new OrderManager(new QueuedConnection());
			var calls = 0;
			var admission = new OnlineConnectionAdmission(manager, () => ConnectionState.NotConnected,
				() => calls++, () => calls++, callback => callback());
			connection.ServerOrders.Enqueue(Order.FromTargetString("ServerError", "notification-game-full", true));
			admission.Observe(other);
			Assert.That(calls, Is.Zero);
			Assert.That(connection.Receives, Is.Zero);
			admission.Cancel();
			admission.Observe(manager);
			admission.Tick();
			Assert.That(calls, Is.Zero);
			Assert.That(connection.Receives, Is.Zero);
		}
	}
}
