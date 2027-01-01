using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;
using ServerType = OpenRA.Server.ServerType;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class LocalSavePreflightTest
	{
		static MiniYaml Yaml(string text) => new(null, MiniYaml.FromString(text, "local-save-preflight"));

		static readonly GameSpeeds Speeds = FieldLoader.Load<GameSpeeds>(Yaml(
			"DefaultSpeed: normal\nSpeeds:\n\tnormal:\n\t\tName: Normal\n\t\tTimestep: 40\n\t\tOrderLatency: 3\n"));

		static MapPreview Preview(int spawns)
		{
			// Avoid loading a mod or touching global Game.ModData just to get the default player color.
			var map = new MapPreview(null, "local", MapGridType.Rectangular, null);
			var data = typeof(MapPreview).GetField("innerData", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(map);
			var players = new MapPlayers();
			foreach (var name in new[] { "A", "B" })
			{
				var player = (PlayerReference)FormatterServices.GetUninitializedObject(typeof(PlayerReference));
				player.Name = name;
				player.Playable = true;
				players.Players.Add(name, player);
			}

			var faction = FieldLoader.Load<FactionInfo>(Yaml("InternalName: allies\n"));
			var world = spawns > 0 ? new ActorInfo("world", faction, new MapStartingLocationsInfo()) : new ActorInfo("world", faction);
			data.GetType().GetField("Players").SetValue(data, players);
			data.GetType().GetField("SpawnPoints").SetValue(data, new CPos[spawns]);
			data.GetType().GetField("actors", BindingFlags.NonPublic | BindingFlags.Instance)
				.SetValue(data, new Lazy<(ActorInfo, ActorInfo)>(() => (world, new ActorInfo("player"))));
			return map;
		}

		static Session Lobby()
		{
			var session = new Session();
			session.GlobalSettings.Map = "local";
			session.GlobalSettings.MapStatus = Session.MapStatus.Playable;
			session.GlobalSettings.EnableSingleplayer = true;
			session.Slots.Add("A", new Session.Slot { PlayerReference = "A" });
			session.Slots.Add("B", new Session.Slot { PlayerReference = "B" });
			session.Clients.Add(new Session.Client { Index = 1, Slot = "A", Faction = "allies" });
			session.Clients.Add(new Session.Client { Index = 2, Slot = "B", Faction = "allies", Bot = "bot" });
			return session;
		}

		static bool CanEnableGameSaves(ServerType type, int humanClients)
		{
			var check = typeof(OpenRA.Server.Server).GetMethod("CanEnableGameSaves", BindingFlags.Static | BindingFlags.NonPublic)
				.CreateDelegate<Func<ServerType, int, bool>>();
			return check(type, humanClients);
		}

		[TestCase(ServerType.Local, true)]
		[TestCase(ServerType.Skirmish, true)]
		[TestCase(ServerType.Multiplayer, false)]
		[TestCase(ServerType.Dedicated, false)]
		[TestCase((ServerType)99, false)]
		public void OnlyLocalSessionsOfferSavesWithOneHumanAndBots(ServerType type, bool expected)
		{
			// A self-hosted LAN room with only the host and AI still uses a multiplayer connection.
			var lobby = Lobby();
			Assert.That(lobby.NonBotClients.Count(), Is.EqualTo(1));
			Assert.That(CanEnableGameSaves(type, lobby.NonBotClients.Count()), Is.EqualTo(expected));
		}

		[TestCase(ServerType.Local, 0)]
		[TestCase(ServerType.Local, 2)]
		[TestCase(ServerType.Skirmish, 0)]
		[TestCase(ServerType.Skirmish, 2)]
		[TestCase(ServerType.Multiplayer, 2)]
		public void SavesRequireExactlyOneHumanClient(ServerType type, int humanClients)
		{
			Assert.That(CanEnableGameSaves(type, humanClients), Is.False);
		}

		static GameSave Legacy(Session session, MapPreview map)
		{
			var save = new GameSave();
			save.StartGame(session, map);
			return save;
		}

		[TestCase(0, false)]
		[TestCase(2, false)]
		[TestCase(2, true)]
		public void SupportsMissionsSkirmishesAndSpectators(int spawns, bool spectator)
		{
			var map = Preview(spawns);
			var session = Lobby();
			if (spectator)
				session.Clients[0].Slot = null;
			var save = Legacy(session, map);
			var before = new List<MiniYamlNode> { save.GlobalSettings.Serialize() }.WriteToString();
			Assert.DoesNotThrow(() => LocalSavePreflight.Validate(save, map, Speeds));
			Assert.That(new List<MiniYamlNode> { save.GlobalSettings.Serialize() }.WriteToString(), Is.EqualTo(before));
			Assert.That(save.SlotClients.Count, Is.EqualTo(spectator ? 1 : 2));
		}

		[TestCase("empty")]
		[TestCase("required")]
		[TestCase("multiplayer")]
		[TestCase("unknown-map")]
		[TestCase("old-slot")]
		[TestCase("old-speed")]
		[TestCase("old-faction")]
		[TestCase("zero-interval")]
		[TestCase("few-spawns")]
		[TestCase("duplicate-spawn")]
		[TestCase("bad-spawn")]
		public void RefusesBlockedOrIncompatibleSaves(string problem)
		{
			var map = Preview(problem == "few-spawns" ? 1 : 2);
			var lobby = Lobby();
			switch (problem)
			{
				case "empty": lobby.Clients.Clear(); break;
				case "required": lobby.Slots["B"].Required = true; lobby.Clients.RemoveAt(1); break;
				case "multiplayer": lobby.GlobalSettings.EnableSingleplayer = false; break;
				case "unknown-map": lobby.GlobalSettings.MapStatus = Session.MapStatus.Unknown; break;
				case "old-speed": lobby.GlobalSettings.LobbyOptions["gamespeed"] = new Session.LobbyOptionState { Value = "removed" }; break;
				case "old-faction": lobby.Clients[1].Faction = "removed"; break;
				case "zero-interval": lobby.GlobalSettings.NetFrameInterval = 0; break;
				case "duplicate-spawn": lobby.Clients[0].SpawnPoint = lobby.Clients[1].SpawnPoint = 1; break;
				case "bad-spawn": lobby.Clients[0].SpawnPoint = 3; break;
			}

			var save = Legacy(lobby, map);
			if (problem == "old-slot")
				map.Players.Players.Remove("B");
			Assert.Throws<InvalidDataException>(() => LocalSavePreflight.Validate(save, map, Speeds));
			Assert.That(save.GlobalSettings.MapStatus, Is.EqualTo(lobby.GlobalSettings.MapStatus));
			Assert.That(save.GlobalSettings.EnableSingleplayer, Is.EqualTo(lobby.GlobalSettings.EnableSingleplayer));
		}

		[Test]
		public void ArchivedSpeedSurvivesRemovalFromCurrentManifestButBadSnapshotClockIsRejected()
		{
			var map = Preview(2);
			var lobby = Lobby();
			lobby.GlobalSettings.LobbyOptions["gamespeed"] = new Session.LobbyOptionState { Value = "removed" };
			var rules = SavedWorldRulesTest.Create(SavedWorldRulesTest.Sections());
			var snapshot = new GameSaveSnapshot(3, 0, 0, 3, 2, 1, 1, 0, 1, 0, 0, 1,
				new Dictionary<string, int> { ["A"] = 1, ["B"] = 2 },
				Array.Empty<byte[]>(), new byte[4], new byte[] { 1 }, rules);
			var save = GameSave.CreateSnapshot(lobby, map, snapshot);
			Assert.DoesNotThrow(() => LocalSavePreflight.Validate(save, map, Speeds));
			save.GlobalSettings.NetFrameInterval = 1;
			Assert.Throws<InvalidDataException>(() => LocalSavePreflight.Validate(save, map, Speeds));
		}
	}
}
