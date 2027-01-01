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
	public class MultiplayerDisconnectTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Field(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);

		[TestCase(false)]
		[TestCase(true)]
		public void ConfirmedDisconnectFailsHumanObjectiveEvenBeforeFirstTick(bool existingObjective)
		{
			var world = Empty<World>();
			var td = typeof(World).GetField("TraitDict", Fields); td.SetValue(world, Activator.CreateInstance(td.FieldType, true));
			var manager = Empty<OrderManager>(); manager.LobbyInfo = new Session(); Field(world, "OrderManager", manager);
			Field(world, "gameInfo", new GameInformation());
			var player = Empty<Player>(); Field(player, "Playable", true); Field(player, "<World>k__BackingField", world);
			var actor = Empty<Actor>(); Field(actor, "World", world); Field(actor, "ActorID", 1u); Field(actor, "<Owner>k__BackingField", player); Field(player, "PlayerActor", actor);
			var remaining = Empty<Player>(); remaining.HasObjectives = true;
			world.Players = new[] { player, remaining };
			var objectives = new MissionObjectives(player, new MissionObjectivesInfo()); actor.AddTrait(objectives);
			var victory = Empty<ConquestVictoryConditions>(); Field(victory, "mo", objectives); Field(victory, "info", new ConquestVictoryConditionsInfo());
			Field(victory, "objectiveID", existingObjective ? objectives.Add(player, "Win", "Primary") : -1);
			var handler = victory as INotifyPlayerDisconnected;
			Assert.That(handler, Is.Not.Null, "Conquest must handle confirmed disconnects.");
			handler.PlayerDisconnected(actor, player);
			Assert.That(player.WinState, Is.EqualTo(WinState.Lost));
			Assert.That(objectives.Objectives[0].State, Is.EqualTo(ObjectiveState.Failed));
			Assert.That(remaining.WinState, Is.EqualTo(WinState.Undefined), "Do not defeat teammates or prematurely end a larger match.");
		}
		[TestCase("other")]
		[TestCase("bot")]
		[TestCase("observer")]
		[TestCase("noncombatant")]
		[TestCase("won")]
		[TestCase("lost")]
		[TestCase("singleplayer")]
		public void DisconnectDoesNotForfeitUnrelatedOrIneligiblePlayers(string scenario)
		{
			var world = Empty<World>();
			var manager = Empty<OrderManager>(); manager.LobbyInfo = new Session();
			manager.LobbyInfo.GlobalSettings.Multiplayer = scenario != "singleplayer";
			Field(world, "OrderManager", manager);
			var player = Empty<Player>(); Field(player, "Playable", scenario != "observer");
			Field(player, "IsBot", scenario == "bot"); Field(player, "NonCombatant", scenario == "noncombatant");
			player.WinState = scenario == "won" ? WinState.Won : scenario == "lost" ? WinState.Lost : WinState.Undefined;
			var initial = player.WinState;
			var actor = Empty<Actor>(); Field(actor, "World", world); Field(actor, "<Owner>k__BackingField", scenario == "other" ? Empty<Player>() : player);
			var handler = (INotifyPlayerDisconnected)Empty<ConquestVictoryConditions>();
			Assert.DoesNotThrow(() => handler.PlayerDisconnected(actor, player));
			Assert.That(player.WinState, Is.EqualTo(initial));
		}

	}
}
