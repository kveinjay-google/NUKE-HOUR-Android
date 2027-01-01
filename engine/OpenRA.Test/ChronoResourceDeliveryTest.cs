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
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	// Use the real resource receiver without attaching a graphical sprite body in the headless fixture.
	public sealed class HeadlessChronoRefineryInfo : TraitInfo
	{
		public override object Create(ActorInitializer init)
		{
			var info = new RefineryInfo();
			FieldLoader.Load(info, new MiniYaml(null, MiniYaml.FromString("UseStorage: false\nShowTicks: false\n", "fixture")));
			return new Refinery(init.Self, info);
		}
	}

	[TestFixture, NonParallelizable]
	public class ChronoResourceDeliveryTest
	{
		string directory;
		ModData mod;
		World world;
		Sound oldSound;
		ModData oldMod;
		OrderManager oldOrders;
		Player owner;
		readonly CPos mine = new(4, 4);
		readonly CPos dock = new(15, 4);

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
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound);
			directory = Path.Combine(Path.GetTempPath(), "chrono-delivery-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "chrono-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(ChronoResourceDeliveryInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Chrono test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$chrono-test: test
Rules:
	test|rules.yaml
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
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), @"World:
	ActorMap:
	ScreenMap:
	Selection:
	ControlGroups:
	CreateMapPlayers:
	Faction:
		Name: Test
		InternalName: Random
	BuildingInfluence:
	ResourceClaimLayer:
	ResourceLayer:
		ResourceTypes:
			Ore:
				ResourceIndex: 1
				TerrainType: Clear
				AllowedTerrainTypes: Clear
				MaxDensity: 100
	Locomotor:
		Name: wheeled
		TerrainSpeeds:
			Clear: 100
	PathFinder:
Player:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
	PlayerResources:
		ResourceValues:
			Ore: 25
^Miner:
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Mobile:
		Locomotor: wheeled
		Speed: 512
		PauseOnCondition: paused
		RequiresCondition: !disabled
	DockClientManager:
		SearchForDockDelay: 3
	StoresResources:
		Capacity: 2
		Resources: Ore
	Harvester:
		Resources: Ore
		BaleLoadDelay: 1
		BaleUnloadDelay: 1
		SearchEntireMapOnFailure: true
		SearchOnIdle: true
		WaitDuration: 3
chrono:
	Inherits: ^Miner
	ChronoResourceDelivery:
		CheckTeleportDelay: 2
ordinary:
	Inherits: ^Miner
refinery:
	Targetable:
		TargetTypes: Structure
	AlwaysVisible:
	Building:
		Footprint: =
	HeadlessChronoRefinery:
	DockHost:
		Type: Unload
		DockWait: 1
		RequiresCondition: !disabled
");
			using var manifestCheck = new Manifest("chrono-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["chrono-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "chrono-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				for (var y = 0; y < 12; y++) map.Tiles[new CPos(10, y)] = new TerrainTile(1, 0);
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "chrono-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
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

		Actor Create(string type, CPos cell, Player player = null) => world.CreateActor(type,
			new TypeDictionary { new OwnerInit(player ?? owner), new LocationInit(cell) });
		void Tick(int count) { for (var i = 0; i < count; i++) world.Tick(); }
		void Fill(Actor actor) { actor.Trait<IStoresResources>().AddResource("Ore", 2); }

		[Test]
		public void AutomaticReturnFindsRefineryAcrossWater()
		{
			var refinery = Create("refinery", dock);
			var miner = Create("chrono", mine); Fill(miner);
			Assert.That(miner.Trait<Mobile>().PathFinder.FindPathToTargetCell(miner, new[] { mine }, dock, BlockedByActor.None), Is.Empty);
			Assert.That(miner.Trait<DockClientManager>().ClosestDock(null)?.Actor, Is.SameAs(refinery));
			Tick(60);
			Assert.That(miner.Trait<Harvester>().IsEmpty, Is.True);
			Assert.That(miner.Generation, Is.EqualTo(1));
		}
		[Test]
		public void OrdinaryHarvesterStillRequiresALandRoute()
		{
			Create("refinery", dock);
			var miner = Create("ordinary", mine); Fill(miner);
			Assert.That(miner.Trait<DockClientManager>().ClosestDock(null), Is.Null);
			Tick(30);
			Assert.That(miner.Location, Is.EqualTo(mine));
			Assert.That(miner.Trait<Harvester>().IsFull, Is.True);
		}

		[Test]
		public void OccupiedLandingWaitsThenAutomaticallyRetries()
		{
			Create("refinery", dock);
			var blocker = Create("ordinary", dock);
			var miner = Create("chrono", mine); Fill(miner);
			Tick(20);
			Assert.That(miner.Location, Is.EqualTo(mine));
			Assert.That(miner.Trait<DockClientManager>().ReservedHost, Is.Not.Null);
			blocker.Trait<IPositionable>().SetPosition(blocker, dock + new CVec(2, 0));
			Tick(60);
			Assert.That(miner.Trait<Harvester>().IsEmpty, Is.True);
			Assert.That(miner.Generation, Is.EqualTo(1));
		}

		[TestCase("destroyed")]
		[TestCase("captured")]
		[TestCase("disabled")]
		public void InvalidRefineryWhileWaitingIsReplaced(string invalidation)
		{
			var refinery = Create("refinery", dock);
			Create("ordinary", dock);
			var miner = Create("chrono", mine); Fill(miner);
			Tick(8);
			Assert.That(miner.Trait<DockClientManager>().ReservedHostActor, Is.SameAs(refinery));
			if (invalidation == "destroyed") refinery.Dispose();
			else if (invalidation == "captured") refinery.ChangeOwner(world.Players.First(p => p.InternalName == "Enemy"));
			else refinery.GrantCondition("disabled");
			var replacement = Create("refinery", dock + new CVec(0, 3));
			Tick(65);
			Assert.That(miner.Trait<Harvester>().IsEmpty, Is.True);
			Assert.That(miner.Trait<DockClientManager>().LastReservedHost, Is.SameAs(replacement.Trait<DockHost>()));
		}

		[TestCase("paused")]
		[TestCase("disabled")]
		public void DisabledOrPausedMovementDoesNotTeleport(string condition)
		{
			Create("refinery", dock);
			var miner = Create("chrono", mine); Fill(miner);
			var token = miner.GrantCondition(condition);
			Tick(20);
			Assert.That(miner.Generation, Is.Zero);
			miner.RevokeCondition(token);
			Tick(60);
			Assert.That(miner.Trait<Harvester>().IsEmpty, Is.True);
		}

		[Test]
		public void TwoChronoMinersCannotTeleportOntoEachOther()
		{
			Create("refinery", dock);
			var first = Create("chrono", mine); Fill(first);
			var second = Create("chrono", mine + new CVec(0, 1)); Fill(second);
			for (var i = 0; i < 150; i++)
			{
				Tick(1);
				Assert.That(first.Location, Is.Not.EqualTo(second.Location), "Tick " + i);
			}
			Assert.That(first.Trait<Harvester>().IsEmpty && second.Trait<Harvester>().IsEmpty, Is.True);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void AutomaticProspectingResumesOnReachableOreAfterCrossSeaUnload(bool explicitOrder)
		{
			Create("refinery", dock);
			var resources = world.WorldActor.Trait<IResourceLayer>();
			var localOre = dock + new CVec(0, 3);
			resources.AddResource("Ore", mine, 8);
			resources.AddResource("Ore", localOre, 8);
			var originalDensity = resources.GetResource(mine).Density;
			var localDensity = resources.GetResource(localOre).Density;
			var miner = Create("chrono", mine + new CVec(0, 1));
			if (explicitOrder) miner.QueueActivity(false, new FindAndDeliverResources(miner, mine));
			var harvesting = miner.CurrentActivity;
			Tick(150);
			Assert.That(resources.GetResource(mine).Density, Is.EqualTo(originalDensity - 2), "Harvest one load on the original island.");
			Assert.That(resources.GetResource(localOre).Density, Is.LessThan(localDensity), "After unloading, automatically seek ore reachable from the refinery.");
			Assert.That(miner.CurrentActivity, Is.SameAs(harvesting), "The harvesting parent must survive the teleport.");
		}

		[Test]
		public void TeleportKeepsQueuedManualOrders()
		{
			var refinery = Create("refinery", dock);
			var miner = Create("chrono", mine); Fill(miner);
			var reached = false;
			miner.QueueActivity(false, new MoveToDock(miner, refinery));
			miner.QueueActivity(new CallFunc(() => reached = true));
			Tick(60);
			Assert.That(reached, Is.True);
			Assert.That(miner.Trait<Harvester>().IsEmpty, Is.True);
		}

		[Test]
		public void EmptyMinerDoesNotTeleportToUnreachableOre()
		{
			world.WorldActor.Trait<IResourceLayer>().AddResource("Ore", dock, 8);
			var miner = Create("chrono", mine);
			Tick(80);
			Assert.That(miner.Location, Is.EqualTo(mine));
			Assert.That(miner.Generation, Is.Zero);
			Assert.That(miner.Trait<Harvester>().IsEmpty, Is.True);
		}

		[TestCase("ordinary")]
		[TestCase("chrono")]
		public void AutomaticLocalHarvestUnloadAndResumeStillWorks(string type)
		{
			Create("refinery", mine + new CVec(3, 0));
			var resources = world.WorldActor.Trait<IResourceLayer>();
			var ore = mine + new CVec(0, 2);
			resources.AddResource("Ore", ore, 12);
			var startingDensity = resources.GetResource(ore).Density;
			var miner = Create(type, mine);
			Tick(150);
			Assert.That(resources.GetResource(ore).Density, Is.LessThan(startingDensity - 2), $"{miner.Location}, load {miner.Trait<IStoresResources>().ContentsSum}, {string.Join(",", miner.CurrentActivity.DebugLabelComponents())}");
			Assert.That(miner.CurrentActivity, Is.InstanceOf<FindAndDeliverResources>());
			if (type == "ordinary") Assert.That(miner.Generation, Is.Zero);
		}

		[Test]
		public void CancelPendingTeleportReleasesReservation()
		{
			var refinery = Create("refinery", dock);
			Create("ordinary", dock);
			var miner = Create("chrono", mine); Fill(miner);
			Tick(8);
			miner.QueueActivity(false, new Wait(50));
			Tick(20);
			Assert.That(miner.Generation, Is.Zero);
			Assert.That(miner.Trait<DockClientManager>().ReservedHost, Is.Null);
			Assert.That(refinery.Trait<DockHost>().ReservationCount, Is.Zero);
		}

		[Test]
		public void FullMinerRetriesWhenRefineryBecomesAvailable()
		{
			var miner = Create("chrono", mine); Fill(miner);
			Tick(20);
			Assert.That(miner.Location, Is.EqualTo(mine));
			Create("refinery", dock);
			Tick(60);
			Assert.That(miner.Trait<Harvester>().IsEmpty, Is.True);
			Assert.That(miner.Generation, Is.EqualTo(1));
		}

		[Test]
		public void FullMinerDeliversBeforeHonoringInitialExplicitHarvestOrder()
		{
			Create("refinery", mine + new CVec(0, 3));
			var resources = world.WorldActor.Trait<IResourceLayer>();
			var orderedOre = mine + new CVec(4, 0);
			var nearerOre = mine + new CVec(0, 2);
			resources.AddResource("Ore", orderedOre, 50);
			resources.AddResource("Ore", nearerOre, 50);
			var orderedDensity = resources.GetResource(orderedOre).Density;
			var nearerDensity = resources.GetResource(nearerOre).Density;
			var miner = Create("chrono", mine); Fill(miner);
			miner.QueueActivity(false, new FindAndDeliverResources(miner, orderedOre));
			for (var i = 0; i < 80 && resources.GetResource(orderedOre).Density == orderedDensity; i++) Tick(1);
			Assert.That(resources.GetResource(orderedOre).Density, Is.LessThan(orderedDensity));
			Assert.That(resources.GetResource(nearerOre).Density, Is.EqualTo(nearerDensity));
		}

	}
}
