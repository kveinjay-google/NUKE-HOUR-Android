#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Activities;
using OpenRA.FileSystem;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class NighthawkIdleLandingTest
	{
		string directory;
		ModData mod;
		World world;
		Sound oldSound;
		ModData oldMod;
		OrderManager oldOrders;
		Player owner;


		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(Size size, WindowMode mode, float scale, int vertices, int indices, int display, GLProfile profile) => throw new NotSupportedException();
			public ISoundEngine CreateSound(string device) => new OpenRA.Platforms.Default.DummySoundEngine();
			public IHapticEngine CreateHaptics() => new NullHapticEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		[SetUp]
		public void SetUp()
		{
			world = null; mod = null;
			Game.InitializeSettings(Arguments.Empty);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData; oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound) { DisableAllSounds = true };
			directory = Path.Combine(Path.GetTempPath(), "nighthawk-idle-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "nighthawk-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(ChronoResourceDeliveryInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Nighthawk test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$nighthawk-test: test
Rules:
	test|rules.yaml
Weapons:
	test|weapons.yaml
TileSets:
	test|terrain.yaml
ChromeMetrics:
	test|metrics.yaml
Cursors:
	test|cursors.yaml
LoadScreen: BlankLoadScreen
DefaultOrderGenerator: UnitOrderGenerator
TerrainFormat: DefaultTerrain
SpriteSequenceFormat: DefaultSpriteSequence
MapGrid:
	Type: Rectangular
	TileSize: 24,24
GameSpeeds:
	DefaultSpeed: default
	Speeds:
		default:
			Name: Default
			Timestep: 40
			OrderLatency: 3
Assemblies: " + string.Join(", ", assemblies.Select(a => a.Location)) + "\n");
			File.WriteAllText(Path.Combine(modPath, "metrics.yaml"), "Metrics:\n\tWorldSelectCursor: select\n\tWorldDefaultCursor: default\n");
			File.WriteAllText(Path.Combine(modPath, "cursors.yaml"), "Cursors:\n");
			File.WriteAllText(Path.Combine(modPath, "terrain.yaml"), @"General:
	Name: Test
	Id: TEST
Terrain:
	TerrainType@Clear:
		Type: Clear
		Color: 00FF00
	TerrainType@Water:
		Type: Water
		Color: 0000FF
Templates:
	Template@0:
		Id: 0
		Images: unused
		Size: 1,1
		Tiles:
			0: Clear
	Template@1:
		Id: 1
		Images: unused
		Size: 1,1
		Tiles:
			0: Water
");
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), LandingRules());
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), string.Empty);
			using var manifestCheck = new Manifest("nighthawk-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["nighthawk-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 64, 64))
			{
				map.RequiresMod = "nighthawk-test";
				map.SetBounds(new PPos(1, 1), new PPos(62, 62));
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tEnemies: Enemy\n\tFaction: Random\nPlayerReference@Enemy:\n\tName: Enemy\n\tEnemies: Owner\n\tFaction: Random\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "nighthawk-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			orders.LobbyInfo.GlobalSettings.RandomSeed = 1;
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
		}

		[TearDown]
		public void TearDown()
		{
			world?.Dispose(); mod?.Dispose(); Game.Sound?.Dispose(); Game.Sound = oldSound; Game.ModData = oldMod;
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, oldOrders);
			if (directory != null) Directory.Delete(directory, true);
		}

		static string Root()
		{
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null && !(Directory.Exists(Path.Combine(dir.FullName, ".git")) && Directory.Exists(Path.Combine(dir.FullName, "mods", "ra2")))) dir = dir.Parent;
			return dir?.FullName ?? throw new InvalidOperationException("Repository not found");
		}

		static string LandingRules()
		{
			var shad = MiniYaml.FromFile(Path.Combine(Root(), "mods/ra2/rules/aircraft.yaml")).Single(n => n.Key == "shad");
			var traits = shad.Value.Nodes.Where(n => n.Key == "Aircraft" || n.Key == "IdleAircraftLanding")
				.Select(n => n.Key == "Aircraft" ? new MiniYamlNode(n.Key, null, n.Value.Nodes.Concat(
					MiniYaml.FromString("Repulsable: false\n", "fixture"))) : n);
			return @"World:
	ActorMap:
	ScreenMap:
	Selection:
	ControlGroups:
	CreateMapPlayers:
	Faction:
		Name: Test
		InternalName: Random
	BuildingInfluence:
Player:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
blocker:
	Building:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	AlwaysVisible:
" + new[] { new MiniYamlNode("shad", null, traits) }.WriteToString() + "\n\tAlwaysVisible:\n";
		}

		Actor Helicopter(CPos cell)
		{
			var position = world.Map.CenterOfCell(cell) + new WVec(0, 0, 3072);
			return world.CreateActor("shad", new TypeDictionary { new OwnerInit(owner), new CenterPositionInit(position) });
		}

		void Tick(int count) { for (var i = 0; i < count; i++) world.Tick(); }

		[Test]
		public void NighthawkWaitsBeforeLandingOnClearGround()
		{
			var helicopter = Helicopter(new CPos(20, 20));
			Tick(50);
			Assert.That(helicopter.Trait<Aircraft>().AtLandAltitude, Is.False);
			Tick(100);
			Assert.That(helicopter.Trait<Aircraft>().AtLandAltitude, Is.True);
			Assert.That(helicopter.Location, Is.EqualTo(new CPos(20, 20)));
		}

		[Test]
		public void NighthawkRemainsOverWaterEvenWithAdjacentShore()
		{
			var cell = new CPos(20, 20);
			world.Map.Tiles[cell] = new TerrainTile(1, 0);
			var helicopter = Helicopter(cell);
			Tick(250);
			Assert.That(helicopter.Trait<Aircraft>().AtLandAltitude, Is.False);
			Assert.That(helicopter.Location, Is.EqualTo(cell));
		}

		[Test]
		public void NighthawkChoosesNearbyFreeGroundWhenCurrentLandCellIsOccupied()
		{
			var cell = new CPos(20, 20);
			world.CreateActor("blocker", new TypeDictionary { new OwnerInit(owner), new LocationInit(cell) });
			var helicopter = Helicopter(cell);
			Tick(200);
			Assert.That(helicopter.Trait<Aircraft>().AtLandAltitude, Is.True);
			Assert.That(helicopter.Location, Is.Not.EqualTo(cell));
			Assert.That((helicopter.CenterPosition - world.Map.CenterOfCell(cell)).HorizontalLength, Is.LessThanOrEqualTo(1024));
		}

		[Test]
		public void NighthawkHoversWhenAllNearbyLandingCellsAreBlocked()
		{
			var cell = new CPos(20, 20);
			foreach (var candidate in world.Map.FindTilesInCircle(cell, 3))
				world.Map.Tiles[candidate] = new TerrainTile(1, 0);
			world.Map.Tiles[cell] = new TerrainTile(0, 0);
			world.CreateActor("blocker", new TypeDictionary { new OwnerInit(owner), new LocationInit(cell) });
			var helicopter = Helicopter(cell);
			Tick(250);
			Assert.That(helicopter.Trait<Aircraft>().AtLandAltitude, Is.False);
			Assert.That(helicopter.Location, Is.EqualTo(cell));
		}

		[Test]
		public void MoveCommandInterruptsAutomaticLanding()
		{
			var helicopter = Helicopter(new CPos(20, 20));
			Tick(85);
			var aircraft = helicopter.Trait<Aircraft>();
			Assert.That(helicopter.CenterPosition.Z, Is.LessThan(3072));
			var destination = new CPos(28, 20);
			world.Map.Tiles[destination] = new TerrainTile(1, 0);
			aircraft.ResolveOrder(helicopter, new Order("Move", helicopter, Target.FromCell(world, destination), false));
			Tick(200);
			Assert.That(helicopter.Location, Is.EqualTo(destination));
			Assert.That(aircraft.AtLandAltitude, Is.False);
		}

		[Test]
		public void ActiveCommandsResetTheIdleLandingDelay()
		{
			var helicopter = Helicopter(new CPos(20, 20));
			Tick(50);
			helicopter.QueueActivity(false, new Wait(100));
			Tick(110);
			Assert.That(helicopter.Trait<Aircraft>().AtLandAltitude, Is.False);
			Tick(130);
			Assert.That(helicopter.Trait<Aircraft>().AtLandAltitude, Is.True);
		}
	}
}
