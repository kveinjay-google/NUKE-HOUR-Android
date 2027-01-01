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
using OpenRA.FileSystem;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	// Exercise the actual crate collection path without loading retail sprite assets.
	public sealed class HeadlessRewardCrateInfo : TraitInfo
	{
		public readonly int Duration = 0;
		public readonly bool KeepPreplaced = false;

		public override object Create(ActorInitializer init)
		{
			var info = new CrateInfo();
			FieldLoader.Load(info, new MiniYaml(null, new[]
			{
				new MiniYamlNode("Duration", Duration.ToString(System.Globalization.CultureInfo.InvariantCulture)),
				new MiniYamlNode("KeepPreplaced", KeepPreplaced ? "true" : "false"),
			}));
			return new Crate(init, info);
		}
	}

	[TestFixture, NonParallelizable]
	public partial class Ra2CrateRewardTest
	{
		public bool PrismWeapons;
		string directory;
		ModData mod;
		World world;
		Sound oldSound;
		ModData oldMod;
		OrderManager oldOrders;
		Player owner;
		readonly CPos mine = new(4, 4);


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
			directory = Path.Combine(Path.GetTempPath(), "crate-rewards-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "crate-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(Ra2UnitCrateActionInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Crate test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$crate-test: test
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
			var crate = MiniYaml.FromFile(Path.Combine(Root(), "mods/ra2/rules/misc.yaml")).Single(n => n.Key == "crate");
			crate = new MiniYamlNode("crate", new MiniYaml(null,
				crate.Value.Nodes.Where(n => n.Key != "Inherits" && n.Key != "Crate").Select(n =>
					n.Key.Contains("CrateAction") ? new MiniYamlNode(n.Key, new MiniYaml(n.Value.Value,
						n.Value.Nodes.Where(f => f.Key != "Sequence" && f.Key != "Sound" && f.Key != "UseCashTick").ToArray())) : n)
				.Append(new MiniYamlNode("HeadlessRewardCrate", new MiniYaml(null))).ToArray()));

			var cloak = MiniYaml.FromFile(Path.Combine(Root(), "mods/ra2/rules/defaults.yaml")).Single(n => n.Key == "^CrateCloakable");
			var modifiers = MiniYaml.FromFile(Path.Combine(Root(), "mods/ra2/rules/defaults.yaml")).Single(n => n.Key == "^CrateStatModifiers");
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), @"World:
	Ra2CrateRules:
	ActorMap:
	ScreenMap:
	Selection:
	ControlGroups:
	CreateMapPlayers:
	Faction:
		Name: Test
		InternalName: Random
	BuildingInfluence:
	Locomotor:
		Name: tracked
		Crushes: crate
		TerrainSpeeds:
			Clear: 100
	Locomotor@shared:
		Name: shared
		SharesCell: true
		Crushes: crate
		TerrainSpeeds:
			Clear: 100
	PathFinder:
Player:
	Ra2CratePurchase:
		SuccessSound:
	Shroud:
		FogCheckboxEnabled: true
		ExploredMapCheckboxEnabled: false
	PlayerResources:
		DefaultCash: 0
^Unit:
	Inherits: ^CrateStatModifiers
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 100
	Mobile:
		Locomotor: tracked
		Speed: 100
	GainsExperience:
		Conditions:
			500: veteran
			1000: elite
collector:
	Inherits: ^Unit
footcollector:
	Inherits: ^Unit
	Mobile:
		Locomotor: shared
base:
	HitShape:
	BodyOrientation:
		QuantizedFacings: 1
	AlwaysVisible:
	Building:
		Footprint: x
	Health:
		HP: 100
	BaseBuilding:
" + new[] { crate, cloak, modifiers }.WriteToString() + string.Concat(UnitPool.Select(n => n + ":\n\tInherits: ^Unit\n")));

			if (PrismWeapons)
			{
				File.AppendAllText(Path.Combine(modPath, "mod.yaml"), "Weapons:\n\ttest|weapons.yaml\n");
				File.AppendAllText(Path.Combine(modPath, "rules.yaml"), "\n^Unit:\n\tTargetable:\n\t\tTargetTypes: Ground\n");
				// Keep the real resource-clearing warheads active on the empty test map.
				File.AppendAllText(Path.Combine(modPath, "rules.yaml"), "\nWorld:\n\tResourceLayer:\n");
				var definitions = Ra2TestRules.LoadWeapons();
				var prism = definitions.Where(n => new[] { "Comet", "SuperComet", "CometFragment", "SuperCometFragment" }.Contains(n.Key))
					.Select(n => new MiniYamlNode(n.Key, new MiniYaml(null, n.Value.Nodes.Where(t => t.Key != "Report" && !t.Key.StartsWith("Warhead@2") && !t.Key.StartsWith("Warhead@3") && !t.Key.StartsWith("Warhead@4")))));
				File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), prism.WriteToString());
			}

			if (TestContext.CurrentContext.Test.Properties.ContainsKey("economy"))
			{
				var terrainPath = Path.Combine(modPath, "terrain.yaml");
				File.WriteAllText(terrainPath, File.ReadAllText(terrainPath).Replace("Templates:", "\tTerrainType@Ore:\n\t\tType: Ore\n\t\tColor: FFFF00\n\tTerrainType@Gems:\n\t\tType: Gems\n\t\tColor: FF00FF\nTemplates:"));
				File.AppendAllText(Path.Combine(modPath, "rules.yaml"), @"
World:
	Ra2EconomyRules:
	ResourceLayer:
		ResourceTypes:
			Ore:
				ResourceIndex: 1
				TerrainType: Ore
				AllowedTerrainTypes: Clear
				MaxDensity: 1000
			Gems:
				ResourceIndex: 2
				TerrainType: Gems
				AllowedTerrainTypes: Clear
				MaxDensity: 1000
oil:
	AlwaysVisible:
	Ra2OilIncome:
	CashTrickler:
		Amount: 20
		Interval: 100
		ShowTicks: false
drill:
	AlwaysVisible:
	Immobile:
		OccupiesSpace: false
	SeedsResource:
		ResourceType: Ore
		Interval: 23
		MaxRange: 1
");
			}

			if (TestContext.CurrentContext.Test.Properties.ContainsKey("classic-visibility"))
			{
				var player = MiniYaml.FromFile(Path.Combine(Root(), "mods/ra2/rules/player.yaml"))
					.Single(n => n.Key == "^BasePlayer").Value.Nodes.Single(n => n.Key == "Shroud");
				File.AppendAllText(Path.Combine(modPath, "rules.yaml"),
					new[] { new MiniYamlNode("Player", new MiniYaml(null, new[] { player })) }.WriteToString());
				var satellite = MiniYaml.FromFile(Path.Combine(Root(), "mods/ra2/rules/allied-structures.yaml"))
					.Single(n => n.Key == "gaspysat").Value.Nodes.Single(n => n.Key == "RevealsMap");
				File.AppendAllText(Path.Combine(modPath, "rules.yaml"),
					new[] { new MiniYamlNode("visibility-satellite", new MiniYaml(null, new[] {
						new MiniYamlNode("Inherits", "base"), satellite })) }.WriteToString());
			}

			using var manifestCheck = new Manifest("crate-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["crate-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "crate-test";
				if (TestContext.CurrentContext.Test.Properties.ContainsKey("economy"))
				{
					map.Resources[new CPos(2, 2)] = new ResourceTile(2, 1);
					map.Resources[new CPos(2, 3)] = new ResourceTile(2, 1);
				}
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				for (var y = 0; y < 12; y++) map.Tiles[new CPos(10, y)] = new TerrainTile(1, 0);
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "crate-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			if (TestContext.CurrentContext.Test.Properties.ContainsKey("classic-visibility"))
				orders.LobbyInfo.GlobalSettings.LobbyOptions["fog"] = new Session.LobbyOptionState { Value = "True" };

			if (TestContext.CurrentContext.Test.Name.StartsWith("ActualSpawnerAppliesRate", StringComparison.Ordinal))
				orders.LobbyInfo.GlobalSettings.LobbyOptions["crate-rate"] = new Session.LobbyOptionState
				{ Value = (string)TestContext.CurrentContext.Test.Arguments[0] };
			foreach (var key in TestContext.CurrentContext.Test.Properties.Keys)
				if (key.StartsWith("crate-", StringComparison.Ordinal) || key == "crates" || key == "oil-income" || key == "ore-regrowth" || key == "gems-regrowth")
					orders.LobbyInfo.GlobalSettings.LobbyOptions[key] = new Session.LobbyOptionState
					{ Value = (string)TestContext.CurrentContext.Test.Properties.Get(key) };
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
			foreach (var player in world.Players) player.Shroud.OnShroudChanged += _ => { };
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


		static readonly string[] UnitPool = { "mgtk", "sref", "bfrt", "amcv", "cmin", "tnkd", "v3", "apoc", "smcv", "harv", "ttnk", "pcv", "smin" };
		static string Root() => Ra2TestRules.SourceRoot();
		CrateAction Action(Actor crate, string type) => crate.TraitsImplementing<CrateAction>().First(a => a.GetType().Name == type);
		void Collect(Actor crate, Actor collector) => crate.Trait<INotifyCrushed>().OnCrush(crate, collector, new BitSet<CrushClass>("crate"));

		[TestCase("collector")]
		[TestCase("footcollector")]
		public void NormalMovementCollectsCrateAndActivatesReward(string type)
		{
			var cell = new CPos(6, 4);
			var unit = Create(type, mine);
			var crate = Create("crate", cell);
			foreach (var action in crate.TraitsImplementing<CrateAction>())
				typeof(CrateActionInfo).GetField("SelectionShares").SetValue(action.Info,
					action.GetType().Name == "GiveCashCrateAction" ? 1 : 0);
			unit.QueueActivity(unit.Trait<IMove>().MoveTo(cell));
			Tick(100);
			Assert.That(unit.Location, Is.EqualTo(cell));
			Assert.That(crate.Disposed, Is.True);
			Assert.That(owner.PlayerActor.Trait<PlayerResources>().Cash, Is.InRange(2000, 2900));
		}

		[Test]
		public void OriginalEightRewardTypesHaveOriginalAggregateShares()
		{
			var collector = Create("collector", mine);
			var building = Create("base", new CPos(2, 2));
			building.InflictDamage(collector, new Damage(25));
			var crate = Create("crate", mine);
			var shares = crate.TraitsImplementing<CrateAction>().Select(a => a.GetSelectionSharesOuter(collector)).Where(s => s > 0).OrderBy(s => s).ToArray();
			Assert.That(shares, Is.EqualTo(new[] { 10, 10, 10, 10, 10, 20, 20, 20 }));
		}

		[Test]
		public void RandomUnitRewardCreatesOneOwnedUnitWithoutOverlappingCollector()
		{
			var collector = Create("collector", mine);
			var crate = Create("crate", mine);
			var action = Action(crate, "Ra2UnitCrateAction");
			Assert.That(action.GetSelectionSharesOuter(collector), Is.EqualTo(20));
			action.Activate(collector); Tick(1);
			var reward = world.Actors.Single(a => UnitPool.Contains(a.Info.Name));
			Assert.That(reward.Owner, Is.SameAs(owner));
			Assert.That(reward.Location, Is.Not.EqualTo(collector.Location));
		}

		[TestCase("ra2", 10)]
		[TestCase("yr", 13)]
		public void UnitPoolMatchesSelectedRetailRulesAndAllEntriesCanBeDrawn(string ruleSet, int expected)
		{
			world.LobbyInfo.GlobalSettings.LobbyOptions[Ra2GameRulesInfo.OptionId] = new Session.LobbyOptionState { Value = ruleSet };
			var collector = Create("collector", mine);
			var action = Action(Create("crate", mine), "Ra2UnitCrateAction");
			var awarded = new HashSet<string>();
			for (var i = 0; i < 200; i++)
			{
				action.Activate(collector); Tick(1);
				var unit = world.Actors.Single(a => UnitPool.Contains(a.Info.Name));
				awarded.Add(unit.Info.Name); unit.Dispose(); Tick(1);
			}
			Assert.That(awarded.Count, Is.EqualTo(expected));
			Assert.That(awarded.Contains("bfrt"), Is.EqualTo(ruleSet == "yr"));
			Assert.That(awarded.Contains("pcv"), Is.EqualTo(ruleSet == "yr"));
			Assert.That(awarded.Contains("smin"), Is.EqualTo(ruleSet == "yr"));
		}

		[Test]
		public void OccupiedCellsCannotProduceAnEmptyUnitReward()
		{
			var collector = Create("collector", mine);
			var crate = Create("crate", mine);
			for (var y = -1; y <= 1; y++)
				for (var x = -1; x <= 1; x++)
					if (x != 0 || y != 0) Create("collector", mine + new CVec(x, y));
			Assert.That(Action(crate, "Ra2UnitCrateAction").GetSelectionSharesOuter(collector), Is.Zero);
			Assert.That(Action(crate, "GiveCashCrateAction").GetSelectionSharesOuter(collector), Is.GreaterThan(0));
		}

		[Test]
		public void WaterTerrainCannotReceiveLandVehicles()
		{
			var collector = Create("collector", mine);
			var crate = Create("crate", mine);
			for (var y = -1; y <= 1; y++)
				for (var x = -1; x <= 1; x++) world.Map.Tiles[mine + new CVec(x, y)] = new TerrainTile(1, 0);
			Assert.That(Action(crate, "Ra2UnitCrateAction").GetSelectionSharesOuter(collector), Is.Zero);
		}

		[Test]
		public void SimultaneousRewardsReserveDifferentActualCells()
		{
			var collector = Create("collector", mine);
			Action(Create("crate", mine), "Ra2UnitCrateAction").Activate(collector);
			Action(Create("crate", mine), "Ra2UnitCrateAction").Activate(collector);
			Tick(1);
			var units = world.Actors.Where(a => UnitPool.Contains(a.Info.Name)).ToArray();
			Assert.That(units, Has.Length.EqualTo(2));
			Assert.That(units.Select(a => a.Location).Distinct().Count(), Is.EqualTo(2));
		}

		[Test]
		public void VeteranRewardPromotesNearbyFriendlyUnitsButNeverPastElite()
		{
			var collector = Create("collector", mine);
			var friend = Create("collector", mine + new CVec(2, 0));
			var enemy = Create("collector", mine + new CVec(0, 2), world.Players.First(p => p.InternalName == "Enemy"));
			var action = Action(Create("crate", mine), "LevelUpCrateAction");
			Tick(1);
			action.Activate(collector); Tick(1);
			Assert.That(collector.Trait<GainsExperience>().Level, Is.EqualTo(1));
			Assert.That(friend.Trait<GainsExperience>().Level, Is.EqualTo(1));
			Assert.That(enemy.Trait<GainsExperience>().Level, Is.Zero);
			action.Activate(collector); Tick(1);
			Assert.That(collector.Trait<GainsExperience>().Level, Is.EqualTo(2));
			Assert.That(action.GetSelectionSharesOuter(collector), Is.Zero);
		}

		[Test]
		public void FrameEndPlacementRacePaysCashInsteadOfDroppingReward()
		{
			var collector = Create("collector", mine);
			var crate = Create("crate", mine);
			Action(crate, "Ra2UnitCrateAction").Activate(collector);
			for (var y = -1; y <= 1; y++)
				for (var x = -1; x <= 1; x++)
					if (x != 0 || y != 0) Create("collector", mine + new CVec(x, y));
			Tick(1);
			Assert.That(world.Actors.Any(a => UnitPool.Contains(a.Info.Name)), Is.False);
			Assert.That(owner.PlayerActor.Trait<PlayerResources>().Cash, Is.EqualTo(2000));
		}

		[TestCase("crate-firepower", 200)]
		[TestCase("crate-damage", 67)]
		[TestCase("crate-speed", 120)]
		public void PermanentBuffAppliesToNearbyAlliesOnlyAndCannotBeAwardedTwice(string condition, int expected)
		{
			var collector = Create("collector", mine);
			var nearby = Create("collector", mine + new CVec(2, 0));
			var far = Create("collector", mine + new CVec(0, 4));
			var enemy = Create("collector", mine + new CVec(0, 1), world.Players.First(p => p.InternalName == "Enemy"));
			var crate = Create("crate", mine);
			var action = crate.TraitsImplementing<GrantExternalConditionCrateAction>().Single(a =>
				((GrantExternalConditionCrateActionInfo)a.Info).Condition == condition);
			Assert.That(action.GetSelectionSharesOuter(collector), Is.EqualTo(10));
			Tick(1);
			action.Activate(collector);
			Assert.That(action.GetSelectionSharesOuter(collector), Is.Zero);
			Assert.That(action.GetSelectionSharesOuter(nearby), Is.Zero);
			Assert.That(action.GetSelectionSharesOuter(far), Is.EqualTo(10));
			Assert.That(action.GetSelectionSharesOuter(enemy), Is.EqualTo(10));
			int Modifier() => condition == "crate-firepower" ? collector.Trait<IFirepowerModifier>().GetFirepowerModifier() :
				condition == "crate-speed" ? collector.Trait<ISpeedModifier>().GetSpeedModifier() :
				collector.Trait<IDamageModifier>().GetDamageModifier(enemy, new Damage(100));
			Assert.That(Modifier(), Is.EqualTo(expected));
			var another = Create("crate", mine).TraitsImplementing<GrantExternalConditionCrateAction>()
				.Single(a => ((GrantExternalConditionCrateActionInfo)a.Info).Condition == condition);
			Assert.That(another.GetSelectionSharesOuter(collector), Is.Zero);
			another.Activate(collector);
			Assert.That(Modifier(), Is.EqualTo(expected));
		}

		[Test]
		public void HealDamagedOwnedUnitsAndBuildingsAndRejectFullHealthArmy()
		{
			var collector = Create("collector", mine);
			var building = Create("base", new CPos(2, 2));
			var enemy = Create("base", new CPos(2, 7), world.Players.First(p => p.InternalName == "Enemy"));
			enemy.InflictDamage(collector, new Damage(25));
			var action = Action(Create("crate", mine), "Ra2HealBaseCrateAction");
			Assert.That(action.GetSelectionSharesOuter(collector), Is.Zero);
			collector.InflictDamage(collector, new Damage(25));
			Assert.That(action.GetSelectionSharesOuter(collector), Is.EqualTo(10), "A damaged unit alone must qualify for healing");
			building.InflictDamage(collector, new Damage(25));
			Assert.That(action.GetSelectionSharesOuter(collector), Is.EqualTo(10)); action.Activate(collector);
			Assert.That(building.Trait<IHealth>().HP, Is.EqualTo(100));
			Assert.That(collector.Trait<IHealth>().HP, Is.EqualTo(100));
			Assert.That(enemy.Trait<IHealth>().HP, Is.EqualTo(75));
			Assert.That(action.GetSelectionSharesOuter(collector), Is.Zero);
		}

		[Test]
		public void RevealExploresMapAndThenLeavesRewardPool()
		{
			var collector = Create("collector", mine);
			var action = Action(Create("crate", mine), "Ra2RevealMapCrateAction");
			Assert.That(action.GetSelectionSharesOuter(collector), Is.EqualTo(10));
			action.Activate(collector); Tick(1);
			Assert.That(action.GetSelectionSharesOuter(collector), Is.Zero);
		}

		[Test]
		public void RealCollectionDistributionIncludesAllEightEligibleRewards()
		{
			var building = Create("base", new CPos(2, 2));
			var counts = new Dictionary<string, int>();
			for (var i = 0; i < 550; i++)
			{
				var collector = Create("collector", mine);
				if (building.Trait<IHealth>().HP == 100) building.InflictDamage(collector, new Damage(25));
				owner.Shroud.ResetExploration(); Tick(1);
				var cash = owner.PlayerActor.Trait<PlayerResources>().Cash;
				Collect(Create("crate", mine), collector); Tick(1);
				var units = world.Actors.Where(a => UnitPool.Contains(a.Info.Name)).ToArray();
				var granted = collector.TraitsImplementing<ExternalCondition>().Where(t => !t.CanGrantCondition(new object())).ToArray();
				var reward = units.Length > 0 ? "unit" : owner.PlayerActor.Trait<PlayerResources>().Cash > cash ? "cash" :
					collector.Trait<GainsExperience>().Level > 0 ? "veteran" : granted.Length > 0 ? granted.Single().Info.Condition :
					building.Trait<IHealth>().HP == 100 ? "heal" : owner.Shroud.IsExplored(mine) ? "reveal" : "empty";
				counts[reward] = counts.TryGetValue(reward, out var count) ? count + 1 : 1;
				foreach (var unit in units) unit.Dispose();
				collector.Dispose(); Tick(1);
			}
			TestContext.WriteLine(string.Join(", ", counts.OrderBy(c => c.Key).Select(c => c.Key + "=" + c.Value)));
			Assert.That(counts.Keys, Is.EquivalentTo(new[] { "unit", "cash", "veteran", "crate-firepower", "crate-damage", "crate-speed", "heal", "reveal" }));
			foreach (var reward in counts)
				Assert.That(reward.Value, Is.InRange(20, 150), reward.Key + " should have a material share of actual pickups");
		}

		[Test]
		public void RepeatedRealCollectionsIncludeCashUnitsAndUpgrades()
		{
			Create("base", new CPos(2, 2));
			var collector = Create("collector", mine);
			var unitRewards = 0;
			for (var i = 0; i < 100; i++)
			{
				Collect(Create("crate", mine), collector); Tick(1);
				foreach (var unit in world.Actors.Where(a => UnitPool.Contains(a.Info.Name)).ToArray()) { unitRewards++; unit.Dispose(); }
			}
			Assert.That(unitRewards, Is.GreaterThan(0));
			Assert.That(owner.PlayerActor.Trait<PlayerResources>().Cash, Is.GreaterThan(0));
			Assert.That(collector.Trait<GainsExperience>().Level, Is.EqualTo(2));
			Assert.That(collector.TraitsImplementing<ExternalCondition>().Where(t =>
				t.Info.Condition is "crate-firepower" or "crate-damage" or "crate-speed").All(t => !t.CanGrantCondition(new object())), Is.True);
		}
	}
}
