using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class MultiplayerCheatPolicyTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Field(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);

		[TestCase(1)]
		[TestCase(2)]
		public void DedicatedRoomNeverEnablesDeveloperModeEvenWithCheatsRequested(int humans)
		{
			var lobby = new Session();
			lobby.GlobalSettings.Dedicated = true;
			lobby.GlobalSettings.LobbyOptions["cheats"] = new Session.LobbyOptionState { Value = "True" };
			for (var i = 0; i < humans; i++)
				lobby.Clients.Add(new Session.Client { Index = i, Slot = "Multi" + i });
			var manager = Empty<OrderManager>(); manager.LobbyInfo = lobby;
			var world = Empty<World>(); Field(world, "OrderManager", manager);
			var actor = Empty<Actor>(); Field(actor, "World", world);
			var oldSettings = Game.Settings;
			Game.Settings = Empty<Settings>(); Field(Game.Settings, "Debug", new DebugSettings());
			try
			{
				var mode = new DeveloperMode(new DeveloperModeInfo());
				((INotifyCreated)mode).Created(actor);
				Assert.That(mode.Enabled, Is.False, "A network room must never enable built-in cheats.");
			}
			finally { Game.Settings = oldSettings; }
		}
		[TestCase(true, false, 1, false)]
		[TestCase(true, false, 2, false)]
		[TestCase(true, true, 1, false)]
		[TestCase(false, true, 1, false)]
		[TestCase(false, false, 2, false)]
		[TestCase(false, false, 1, true)]
		public void RoomTypeTakesPriorityOverHumanCount(bool multiplayer, bool dedicated, int humans, bool allowed)
		{
			var lobby = new Session();
			lobby.GlobalSettings.Multiplayer = multiplayer;
			lobby.GlobalSettings.Dedicated = dedicated;
			for (var i = 0; i < humans; i++) lobby.Clients.Add(new Session.Client { Index = i, Slot = "Multi" + i });
			Assert.That(MultiplayerCheatPolicy.AllowsCheats(lobby), Is.EqualTo(allowed));
		}

		[Test]
		public void ServerLockSurvivesResetAndSessionRoundTrip()
		{
			var lobby = new Session();
			for (var i = 0; i < 2; i++)
			{
				lobby.GlobalSettings.LobbyOptions["cheats"] = new Session.LobbyOptionState { Value = "True", PreferredValue = "True" };
				MultiplayerCheatPolicy.EnforceLobby(lobby, true);
				lobby = Session.Deserialize(lobby.Serialize(), "test");
				Assert.That(lobby.GlobalSettings.Multiplayer, Is.True);
				Assert.That(lobby.GlobalSettings.LobbyOptions["cheats"].IsEnabled, Is.False);
				Assert.That(lobby.GlobalSettings.LobbyOptions["cheats"].IsLocked, Is.True);
				Assert.That(lobby.GlobalSettings.LobbyOptions["cheats"].PreferredValue, Is.EqualTo("False"));
			}
		}

		[Test]
		public void SinglePlayerRetainsItsSelectedCheatOption()
		{
			var lobby = new Session();
			lobby.GlobalSettings.LobbyOptions["cheats"] = new Session.LobbyOptionState { Value = "True" };
			MultiplayerCheatPolicy.EnforceLobby(lobby, false);
			Assert.That(MultiplayerCheatPolicy.AllowsCheats(lobby), Is.True);
			Assert.That(lobby.GlobalSettings.LobbyOptions["cheats"].IsEnabled, Is.True);
		}

		[TestCase("DevAll")]
		[TestCase("DevGiveCash")]
		[TestCase("DevGiveCashAll")]
		[TestCase("DevFastBuild")]
		[TestCase("DevFastCharge")]
		[TestCase("DevEnableTech")]
		[TestCase("DevVisibility")]
		[TestCase("DevGiveExploration")]
		[TestCase("DevUnlimitedPower")]
		[TestCase("DevBuildAnywhere")]
		[TestCase("DevLevelUp")]
		[TestCase("DevPlayerExperience")]
		[TestCase("DevKill")]
		[TestCase("DevDispose")]
		[TestCase("PowerOutage")]
		public void ForgedCheatOrderIsRejectedBeforeSubjectResolution(string name)
		{
			var manager = Empty<OrderManager>(); manager.LobbyInfo = new Session();
			var order = new Order(name, null, false);
			Assert.That(new ValidateOrder().OrderValidation(manager, null, 1, order), Is.False);
			Assert.DoesNotThrow(() => typeof(UnitOrders).GetMethod("ProcessOrder", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { manager, null, 1, order }));
		}

		[TestCase("Move")]
		[TestCase("Attack")]
		[TestCase("StartProduction")]
		[TestCase("Surrender")]
		public void NormalOrdersRemainAvailable(string name)
		{
			Assert.That(MultiplayerCheatPolicy.IsCheatOrder(name), Is.False);
		}

	}
}
