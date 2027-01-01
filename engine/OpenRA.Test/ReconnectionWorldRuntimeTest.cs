using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	public partial class ChronoInfantryTemporalRuntimeTest
	{
		const BindingFlags ReconnectFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static void ReconnectField(object target, string name, object value) => target.GetType().GetField(name, ReconnectFields).SetValue(target, value);

		sealed class ReconnectDefeatNotification : INotifyPlayerDisconnected
		{
			public int Calls;
			public void PlayerDisconnected(Actor self, Player player)
			{
				Calls++;
				player.WinState = WinState.Lost;
			}
		}

		OrderManager ReconnectOrderManager => (OrderManager)typeof(World).GetField("OrderManager", ReconnectFields).GetValue(world);

		void PrepareReconnectPlayer()
		{
			owner.PlayerReference.Playable = true;
			ReconnectField(owner, "Playable", true);
			world.LobbyInfo.GlobalSettings.ReconnectionEnabled = true;
		}

		[Test]
		public void ReconnectControllerStateChangesSyncHashAndHandbackRestoresItWithoutChangingLegacyHashes()
		{
			PrepareReconnectPlayer();
			world.LobbyInfo.GlobalSettings.AITakeoverEnabled = false;
			var enabledHash = world.SyncHash();
			world.LobbyInfo.GlobalSettings.ReconnectionEnabled = false;
			var legacyHash = world.SyncHash();
			world.LobbyInfo.GlobalSettings.ReconnectionEnabled = true;
			world.ApplyReconnectionControl(owner.ClientIndex, 1, "ai");
			Assert.That(world.SyncHash(), Is.Not.EqualTo(enabledHash));
			world.LobbyInfo.GlobalSettings.ReconnectionEnabled = false;
			Assert.That(world.SyncHash(), Is.EqualTo(legacyHash));
			world.LobbyInfo.GlobalSettings.ReconnectionEnabled = true;
			world.ApplyReconnectionControl(owner.ClientIndex, owner.ClientIndex, "human");
			Assert.That(world.SyncHash(), Is.EqualTo(enabledHash));
		}

		[Test]
		public void ReconnectEnabledDisconnectPreservesArmyUntilSyncedExpiry()
		{
			PrepareReconnectPlayer();
			var unit = Create("victim", new CPos(4, 4));
			var defeat = new ReconnectDefeatNotification();
			ReconnectField(world, "notifyDisconnected", new INotifyPlayerDisconnected[] { defeat });
			typeof(World).GetMethod("OnClientDisconnected", ReconnectFields).Invoke(world, new object[] { owner.ClientIndex });
			Assert.That(defeat.Calls, Is.Zero);
			Assert.That(owner.WinState, Is.EqualTo(WinState.Undefined));
			Assert.That(unit.IsDead, Is.False);
			world.ApplyReconnectionControl(owner.ClientIndex, -1, "expired");
			Assert.That(defeat.Calls, Is.EqualTo(1));
			Assert.That(owner.WinState, Is.EqualTo(WinState.Lost));
		}

		[TestCase("expired")]
		[TestCase("human")]
		public void DefeatedTemporaryPlayerExpiryStopsBotAndClearsQueueWithoutRepeatedDefeat(string mode)
		{
			PrepareReconnectPlayer();
			world.ApplyReconnectionControl(owner.ClientIndex, 1, "ai");
			var bot = owner.PlayerActor.Trait<ModularBot>();
			((IBot)bot).QueueOrder(new Order("Attack", owner.PlayerActor, false));
			Assert.That(bot.IsEnabled, Is.True);
			var defeat = new ReconnectDefeatNotification();
			ReconnectField(world, "notifyDisconnected", new INotifyPlayerDisconnected[] { defeat });
			owner.WinState = WinState.Lost;
			world.ApplyReconnectionControl(owner.ClientIndex, mode == "expired" ? -1 : owner.ClientIndex, mode);
			Assert.That(owner.TemporaryControllerClientId, Is.Null);
			Assert.That(bot.IsEnabled, Is.False);
			Assert.That((Queue<Order>)typeof(ModularBot).GetField("orders", ReconnectFields).GetValue(bot), Is.Empty);
			Assert.That(defeat.Calls, Is.Zero);
			world.ApplyReconnectionControl(owner.ClientIndex, 1, "ai");
			Assert.That(owner.TemporaryControllerClientId, Is.Null);
			Assert.That(bot.IsEnabled, Is.False);
		}

		[Test]
		public void LegacyDisconnectStillDeliversDefeatNotification()
		{
			PrepareReconnectPlayer();
			world.LobbyInfo.GlobalSettings.ReconnectionEnabled = false;
			var defeat = new ReconnectDefeatNotification();
			ReconnectField(world, "notifyDisconnected", new INotifyPlayerDisconnected[] { defeat });
			typeof(World).GetMethod("OnClientDisconnected", ReconnectFields).Invoke(world, new object[] { owner.ClientIndex });
			Assert.That(defeat.Calls, Is.EqualTo(1));
			Assert.That(owner.WinState, Is.EqualTo(WinState.Lost));
		}

		[Test]
		public void TemporaryControlHandbackStopsActualBotAndClearsItsQueueAndAuthorization()
		{
			PrepareReconnectPlayer();
			var controller = ReconnectOrderManager.Connection.LocalClientId;
			Assert.That(controller, Is.Not.EqualTo(owner.ClientIndex));
			world.ApplyReconnectionControl(owner.ClientIndex, controller, "ai");
			var bot = owner.PlayerActor.Trait<ModularBot>();
			Assert.That(bot.IsEnabled, Is.True);
			((IBot)bot).QueueOrder(new Order("Attack", owner.PlayerActor, false));
			((IBot)bot).QueueOrder(new Order("Sell", owner.PlayerActor, false));
			var queue = (Queue<Order>)typeof(ModularBot).GetField("orders", ReconnectFields).GetValue(bot);
			Assert.That(queue.Count, Is.EqualTo(1));
			var validator = new ValidateOrder();
			Assert.That(validator.OrderValidation(ReconnectOrderManager, world, controller, new Order("Surrender", owner.PlayerActor, false)), Is.False);
			world.ApplyReconnectionControl(owner.ClientIndex, owner.ClientIndex, "human");
			Assert.That(bot.IsEnabled, Is.False);
			Assert.That(queue, Is.Empty);
			Assert.That(owner.TemporaryControllerClientId, Is.Null);
			world.LobbyInfo.Clients.Add(new Session.Client { Index = owner.ClientIndex });
			Assert.That(validator.OrderValidation(ReconnectOrderManager, world, controller, new Order("Attack", owner.PlayerActor, false)), Is.False);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ReplayAndCatchupCannotActivateActualTemporaryBot(bool catchingUp)
		{
			PrepareReconnectPlayer();
			var manager = ReconnectOrderManager;
			var original = manager.Connection;
			IConnection blocked;
			if (catchingUp)
			{
				var connection = (NetworkConnection)FormatterServices.GetUninitializedObject(typeof(NetworkConnection));
				ReconnectField(connection, "resumeRequested", true);
				var stateField = typeof(NetworkConnection).GetField("reconnectState", ReconnectFields);
				stateField.SetValue(connection, Activator.CreateInstance(stateField.FieldType));
				blocked = connection;
			}
			else
				blocked = (ReplayConnection)FormatterServices.GetUninitializedObject(typeof(ReplayConnection));

			try
			{
				ReconnectField(manager, "<Connection>k__BackingField", blocked);
				world.ApplyReconnectionControl(owner.ClientIndex, 1, "ai");
				Assert.That(owner.TemporaryControllerClientId, Is.EqualTo(1));
				Assert.That(owner.PlayerActor.Trait<ModularBot>().IsEnabled, Is.False);
				world.OnReconnectCaughtUp();
				var bot = owner.PlayerActor.Trait<ModularBot>();
				Assert.That(bot.IsEnabled, Is.False);
				((IBot)bot).QueueOrder(new Order("Attack", owner.PlayerActor, false));
				Assert.That((Queue<Order>)typeof(ModularBot).GetField("orders", ReconnectFields).GetValue(bot), Is.Empty);
			}
			finally { ReconnectField(manager, "<Connection>k__BackingField", original); }
			world.OnReconnectCaughtUp();
			Assert.That(owner.PlayerActor.Trait<ModularBot>().IsEnabled, Is.True);
		}
	}
}
