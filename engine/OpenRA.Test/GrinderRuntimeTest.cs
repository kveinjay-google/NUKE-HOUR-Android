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
	[TestFixture, NonParallelizable]
	public class GrinderRuntimeTest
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
			directory = Path.Combine(Path.GetTempPath(), "grinder-runtime-" + Guid.NewGuid().ToString("N"));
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
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), "control:\n\tRange: 8c0\n");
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
unit:
	Targetable:
		TargetTypes: Unit
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 100
	Mobile:
		Locomotor: wheeled
		Speed: 512
		TurnSpeed: 1023
	MindControllable:
	Passenger:
		CargoType: infantry
	DeliversCash:
		Payload: 700
		Type: infantry
controller:
	Inherits: unit
	Armament:
		Weapon: control
	AttackFrontal:
	MindController:
		ControllingCondition: controlling
		Capacity: 1
		DiscardOldest: false
civilian:
	Inherits: unit
	Valued:
		Cost: 0
	DeliversCash:
		Payload: 100
		CapToActorValue: true
slave:
	Inherits: unit
	DeliversCash:
		Payload: 0
cheap:
	Inherits: unit
	Valued:
		Cost: 500
	Buildable:
		Queue: Infantry
	DeliversCash:
		CapToActorValue: true
transport:
	Inherits: unit
	-Passenger:
	Cargo:
		MaxWeight: 2
		Types: infantry
wrongtype:
	Inherits: unit
	DeliversCash:
		Type: aircraft
grinder:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
		UseTargetableCellsOffsets: true
	Targetable:
		TargetTypes: Structure
	AlwaysVisible:
	Building:
		Footprint: xxx xxx xxx
		Dimensions: 3,3
	AcceptsDeliveredCash:
		ValidTypes: infantry
		RequiresCondition: !disabled

");
			using var manifestCheck = new Manifest("chrono-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["chrono-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "chrono-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				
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
			world.RenderPlayer = world.Players.First(p => p.InternalName == "Enemy");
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
		void Deliver(Actor unit, Actor target)
		{
			foreach (var resolver in unit.TraitsImplementing<IResolveOrder>())
				resolver.ResolveOrder(unit, new Order("DeliverCash", unit, Target.FromActor(target), false));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RecyclesAfterEnteringAndPaysConfiguredSoylentIndependentOfHealth(bool damaged)
		{
			var target = Create("grinder", new CPos(12, 4));
			var donor = Create("unit", mine);
			if (damaged) donor.InflictDamage(donor, new Damage(75));
			var cash = owner.PlayerActor.Trait<PlayerResources>(); var before = cash.Cash;
			Assert.That(donor.Trait<Mobile>().PathFinder.FindPathToTargetCell(donor, new[] { mine }, new CPos(11, 4), BlockedByActor.None), Is.Not.Empty);
			Deliver(donor, target); Tick(1);
			Assert.That(cash.Cash, Is.EqualTo(before), "No remote payment before entry.");
			Tick(150);
			Assert.That(donor.Disposed, Is.True);
			Assert.That(cash.Cash - before, Is.EqualTo(700));
			Tick(30); Assert.That(cash.Cash - before, Is.EqualTo(700), "Only one payout.");
		}

		[TestCase("enemy")]
		[TestCase("wrongtype")]
		[TestCase("ordinary-building")]
		public void DirectOrdersCannotBypassReceiverEligibility(string invalid)
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var target = Create(invalid == "ordinary-building" ? "unit" : "grinder", new CPos(12, 4), invalid == "enemy" ? enemy : owner);
			var donor = Create(invalid == "wrongtype" ? "wrongtype" : "unit", mine);
			var cash = target.Owner.PlayerActor.Trait<PlayerResources>(); var before = cash.Cash;
			Deliver(donor, target); Tick(150);
			Assert.That(donor.Disposed, Is.False);
			Assert.That(cash.Cash, Is.EqualTo(before));
		}

		[Test]
		public void CapturedReceiverCancelsAnAlreadyMovingDonor()
		{
			var target = Create("grinder", new CPos(12, 4));
			var donor = Create("unit", mine);
			Deliver(donor, target); Tick(2);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			target.ChangeOwner(enemy); Tick(150);
			Assert.That(donor.Disposed, Is.False);
		}
		[Test]
		public void ModPriceBelowRetailSoylentCannotGenerateUnlimitedMoney()
		{
			var target = Create("grinder", new CPos(12, 4));
			var donor = Create("cheap", mine);
			var cash = owner.PlayerActor.Trait<PlayerResources>(); var before = cash.Cash;
			Deliver(donor, target); Tick(150);
			Assert.That(donor.Disposed, Is.True);
			Assert.That(cash.Cash - before, Is.EqualTo(500));
		}

		[TestCase("disabled")]
		[TestCase("destroyed")]
		public void InvalidatedReceiverNeverConsumesOrPaysForDonor(string invalid)
		{
			var target = Create("grinder", new CPos(12, 4));
			var donor = Create("unit", mine);
			var cash = owner.PlayerActor.Trait<PlayerResources>(); var before = cash.Cash;
			Deliver(donor, target); Tick(2);
			if (invalid == "disabled") target.GrantCondition("disabled"); else target.Dispose();
			Tick(150);
			Assert.That(donor.Disposed, Is.False);
			Assert.That(cash.Cash, Is.EqualTo(before));
		}

		[Test]
		public void LowPowerConditionDoesNotDisableRetailGrinder()
		{
			var target = Create("grinder", new CPos(12, 4));
			target.GrantCondition("lowpower");
			var donor = Create("unit", mine); Deliver(donor, target); Tick(150);
			Assert.That(donor.Disposed, Is.True);
		}

		[Test]
		public void TransferredEnemyUnitCanBeRecycledByItsCurrentOwner()
		{
			var target = Create("grinder", new CPos(12, 4));
			var donor = Create("unit", mine, world.RenderPlayer);
			donor.ChangeOwner(owner); Tick(1);
			Deliver(donor, target); Tick(150);
			Assert.That(donor.Disposed, Is.True);
		}

		[Test]
		public void TransportDisposalRetainsExistingPassengerCleanupWithoutDuplicateRefunds()
		{
			var target = Create("grinder", new CPos(12, 4));
			var transport = Create("transport", mine);
			var passenger = Create("unit", mine + new CVec(0, 1));
			Tick(1);
			Assert.That(transport.Trait<Cargo>().Load(transport, passenger), Is.True);
			world.Remove(passenger);
			var cash = owner.PlayerActor.Trait<PlayerResources>(); var before = cash.Cash;
			Deliver(transport, target); Tick(150);
			Assert.That(transport.Disposed && passenger.Disposed, Is.True);
			Assert.That(cash.Cash - before, Is.EqualTo(700));
		}

		[Test]
		public void RecyclingMindControlledUnitReleasesControllerCapacity()
		{
			var target = Create("grinder", new CPos(12, 4));
			var controller = Create("controller", new CPos(3, 7));
			var donor = Create("unit", mine, world.RenderPlayer);
			var mind = controller.Trait<MindController>();
			((INotifyAttack)mind).Attacking(controller, Target.FromActor(donor), controller.Trait<Armament>(), null);
			Tick(1);
			Assert.That(donor.Owner, Is.SameAs(owner));
			Assert.That(mind.Slaves, Does.Contain(donor));
			Deliver(donor, target); Tick(150);
			Assert.That(donor.Disposed, Is.True);
			Assert.That(mind.Slaves, Is.Empty);
		}

		[Test]
		public void HeadlessServerCanRecycleWithoutRenderingCashText()
		{
			world.RenderPlayer = null;
			var target = Create("grinder", new CPos(12, 4));
			var donor = Create("unit", mine); Deliver(donor, target); Tick(150);
			Assert.That(donor.Disposed, Is.True);
		}

		[TestCase("civilian", 100)]
		[TestCase("slave", 0)]
		public void RetailCivilianAndZeroSoylentExceptionsRemainRecyclable(string type, int value)
		{
			var target = Create("grinder", new CPos(12, 4));
			var donor = Create(type, mine);
			var cash = owner.PlayerActor.Trait<PlayerResources>(); var before = cash.Cash;
			Deliver(donor, target); Tick(150);
			Assert.That(donor.Disposed, Is.True);
			Assert.That(cash.Cash - before, Is.EqualTo(value));
		}

	}
}
