using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Activities;
using OpenRA.Graphics;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.FileSystem;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Support;
namespace OpenRA.Test
{
	// Production rank traits and real kill XP run in a world without licensed graphics.
	[TestFixture, NonParallelizable]
	public class Ra2PromotionRuntimeTest
	{
		string directory;
		ModData mod;
		World world;
		Sound oldSound;
		ModData oldMod;
		OrderManager oldOrders;
		Player owner;
		string[] producibleWithoutExperience;
		string[] ungrantedRankConsumers;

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
			directory = Path.Combine(Path.GetTempPath(), "promotion-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "promotion-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.Cnc.Activities.Teleport).Assembly, typeof(AffectedByTemporalInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Retail promotion test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$promotion-test: test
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
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var sources = new[] { "defaults", "allied-infantry", "soviet-infantry", "yuri-infantry", "allied-vehicles", "soviet-vehicles", "yuri-vehicles", "allied-naval", "soviet-naval", "yuri-naval", "aircraft", "civilian-vehicles", "civilian-naval" };
			var resolved = MiniYaml.Merge(sources.Select(file => MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/" + file + ".yaml"))));
			producibleWithoutExperience = resolved.Where(a => a.Value.Nodes.Any(n => n.Key == "ProducibleWithLevel")
				&& !a.Value.Nodes.Any(n => n.Key == "GainsExperience")).Select(a => a.Key).ToArray();
			ungrantedRankConsumers = resolved.Where(a => !a.Key.StartsWith("^", StringComparison.Ordinal)
				&& !a.Value.Nodes.Any(n => n.Key == "GainsExperience"))
				.SelectMany(a => a.Value.Nodes.SelectMany(t => t.Value.Nodes
					.Where(f => f.Key != "Condition" && f.Key.EndsWith("Condition", StringComparison.Ordinal))
					.Where(f => new[] { "rank-veteran", "rank-elite" }.Any(rank => f.Value.Value?.Contains(rank, StringComparison.Ordinal) == true
						&& !a.Value.Nodes.Any(grant => grant.Key.StartsWith("ExternalCondition", StringComparison.Ordinal)
							&& grant.Value.Nodes.Any(v => v.Key == "Condition" && v.Value.Value == rank))))
					.Select(f => a.Key + "." + t.Key + "." + f.Key)))
				.ToArray();
			var actors = new List<MiniYamlNode>();
			foreach (var actor in resolved.Where(n => !n.Key.StartsWith("^", StringComparison.Ordinal)))
			{
				var nodes = actor.Value.Nodes.Where(n => n.Key == "Valued" || n.Key == "ChangesHealth@ELITE" || n.Key == "ChangesHealth@HOSPITAL" || n.Key == "GainsExperience"
					|| n.Key.Contains("Multiplier@VETERAN", StringComparison.Ordinal) || n.Key.Contains("Multiplier@ELITE", StringComparison.Ordinal))
					.Select(n => n.Key == "GainsExperience" ? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Where(v => v.Key != "LevelUpImage" && v.Key != "LevelUpNotification"))) : n).ToList();
				nodes.Insert(0, new MiniYamlNode("Inherits", "^Unit"));
				actors.Add(new MiniYamlNode(actor.Key, new MiniYaml(null, nodes)));
			}
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), @"World:
	BuildingInfluence:
	ActorMap:
	ScreenMap:
	Selection:
	ControlGroups:
	CreateMapPlayers:
	Faction:
		Name: Test
		InternalName: Random
	Locomotor:
		Name: foot
		TerrainSpeeds:
			Clear: 100
	PathFinder:
Player:
	FrozenActorLayer:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
^Unit:
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 10000
	Mobile:
		Locomotor: foot
		Speed: 100
victim:
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 100
	Mobile:
		Locomotor: foot
		Speed: 100
	Valued:
		Cost: 100
	GivesExperience:
victim50:
	Inherits: victim
	Valued:
		Cost: 50
crate:
	AlwaysVisible:
	Mobile:
		Locomotor: foot
		Speed: 100
	LevelUpCrateAction:
" + actors.WriteToString() + @"

");
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), @"Gun:
	TargetActorCenter: true
	ReloadDelay: 5
	Range: 5c0
	ValidTargets: Ground
	Projectile: InstantHit
	Warhead@Damage: TargetDamage
		Damage: 1
		ValidTargets: Ground
");
			using var manifestCheck = new Manifest("promotion-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["promotion-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "promotion-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "promotion-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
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

		[TestCase("e1")]
		[TestCase("mtnk")]
		public void VeteranDoesNotHealButEliteHealsWithoutDamageCooldown(string type)
		{
			var unit = Create(type, new CPos(6, 4));
			var health = unit.Trait<Health>();
			unit.InflictDamage(unit, new Damage(50));
			var damaged = health.HP;
			unit.GrantCondition("rank-veteran");
			Tick(300);
			Assert.That(health.HP, Is.EqualTo(damaged));
			unit.GrantCondition("rank-elite");
			Tick(1);
			Assert.That(health.HP, Is.EqualTo(damaged + 1));
			Tick(23);
			Assert.That(health.HP, Is.EqualTo(damaged + 1));
			Tick(1);
			Assert.That(health.HP, Is.EqualTo(damaged + 2));
		}

		[Test]
		public void HospitalConditionHealsTwentyEveryFiftyTicksAndStopsOnLoss()
		{
			var unit = Create("e1", new CPos(6, 4));
			var health = unit.Trait<Health>();
			unit.InflictDamage(unit, new Damage(500));
			var damaged = health.HP;
			var token = unit.GrantCondition("hospital-repair");
			Tick(1);
			Assert.That(health.HP, Is.EqualTo(damaged + 20));
			Tick(49);
			Assert.That(health.HP, Is.EqualTo(damaged + 20));
			Tick(1);
			Assert.That(health.HP, Is.EqualTo(damaged + 40));
			unit.RevokeCondition(token);
			Tick(100);
			Assert.That(health.HP, Is.EqualTo(damaged + 40));
		}

		void KillVictims(Actor killer, int count, string type = "victim")
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			for (var i = 0; i < count; i++)
			{
				Create(type, new CPos(10, 5), enemy).Kill(killer);
				Tick(1);
			}
		}

		[Test]
		public void ActualTankKillsPromoteAtThreeAndSixTimesCost()
		{
			var tank = Create("mtnk", new CPos(6, 4));
			var xp = tank.Trait<GainsExperience>();
			Assert.That(tank.Info.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(700));
			KillVictims(tank, 20); Assert.That(xp.Level, Is.Zero);
			KillVictims(tank, 1); Assert.That(xp.Level, Is.EqualTo(1), "2100 enemy value = 3 x 700 tank cost");
			KillVictims(tank, 20); Assert.That(xp.Level, Is.EqualTo(1));
			KillVictims(tank, 1); Assert.That(xp.Level, Is.EqualTo(2), "4200 cumulative enemy value = 6 x 700");
			KillVictims(tank, 2); Assert.That(xp.Level, Is.EqualTo(2));
		}

		[TestCase("hornet")]
		[TestCase("asw")]
		public void SpawnedAircraftUseTheirActualFiftyCreditCostForPromotion(string type)
		{
			var unit = Create(type, new CPos(6, 4));
			Assert.That(unit.Info.TraitInfo<ValuedInfo>().Cost, Is.EqualTo(50));
			var xp = unit.Trait<GainsExperience>();
			KillVictims(unit, 2, "victim50"); Assert.That(xp.Level, Is.Zero);
			KillVictims(unit, 1, "victim50"); Assert.That(xp.Level, Is.EqualTo(1));
			KillVictims(unit, 2, "victim50"); Assert.That(xp.Level, Is.EqualTo(1));
			KillVictims(unit, 1, "victim50"); Assert.That(xp.Level, Is.EqualTo(2));
		}

		[Test]
		public void ProductionVeterancyNeverReferencesANonTrainableActor()
		{
			Assert.That(producibleWithoutExperience, Is.Empty);
		}

		[Test]
		public void NonTrainableActorsNeverConsumeUngrantableRankConditions()
		{
			Assert.That(ungrantedRankConsumers, Is.Empty,
				"Removing GainsExperience also requires removing rank-dependent weapon/render branches unless an external rank can be granted.");
		}

		[Test]
		public void FriendlyKillsNeverGrantPromotionExperience()
		{
			var tank = Create("mtnk", new CPos(6, 4));
			for (var i = 0; i < 50; i++) Create("victim", new CPos(10, 5)).Kill(tank);
			Assert.That(tank.Trait<GainsExperience>().Experience, Is.Zero);
		}

		[TestCase("engineer")]
		[TestCase("dog")]
		[TestCase("spy")]
		[TestCase("terror")]
		[TestCase("ivan")]
		[TestCase("civan")]
		[TestCase("amcv")]
		[TestCase("cmin")]
		[TestCase("robo")]
		[TestCase("smcv")]
		[TestCase("pdplane")]
		[TestCase("dron")]
		[TestCase("dtruck")]
		[TestCase("v3rocket")]
		[TestCase("pcv")]
		[TestCase("caos")]
		[TestCase("mind")]
		[TestCase("lcrf")]
		[TestCase("sapc")]
		[TestCase("dmisl")]
		[TestCase("yhvr")]
		[TestCase("bpln")]
		[TestCase("bus")]
		[TestCase("limo")]
		[TestCase("pick")]
		[TestCase("car")]
		[TestCase("wini")]
		[TestCase("propa")]
		[TestCase("cop")]
		[TestCase("euroc")]
		[TestCase("trucka")]
		[TestCase("truckb")]
		[TestCase("suvb")]
		[TestCase("suvw")]
		[TestCase("stang")]
		[TestCase("ptruck")]
		[TestCase("taxi")]
		[TestCase("tug")]
		[TestCase("cruise")]
		public void RetailUntrainableUnitsCannotGainKillsOrVeterancyCrates(string type)
		{
			var unit = Create(type, new CPos(6, 4));
			Assert.That(unit.TraitOrDefault<GainsExperience>(), Is.Null);
			KillVictims(unit, 1);
			var action = Create("crate", new CPos(6, 5)).TraitsImplementing<CrateAction>().Single();
			Assert.That(action.GetSelectionShares(unit), Is.Zero);
			unit.GrantCondition("rank-veteran"); unit.GrantCondition("rank-elite");
			Assert.That(Product(unit.TraitsImplementing<IFirepowerModifier>().Select(t => t.GetFirepowerModifier())), Is.EqualTo(100));
			Assert.That(Product(unit.TraitsImplementing<ISpeedModifier>().Select(t => t.GetSpeedModifier())), Is.EqualTo(100));
			Assert.That(unit.TraitsImplementing<ChangesHealth>().Any(t => !t.IsTraitDisabled), Is.False);
		}

		static int Product(IEnumerable<int> values) => OpenRA.Mods.Common.Util.ApplyPercentageModifiers(100, values);

		[TestCase("e1", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("ggi", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("snipe", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("ghost", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("ccomand", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("ptroop", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("tany", 60, 100, 110, 60, 100, 110, 67)]
		[TestCase("jumpjet", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("cleg", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("e2", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("flakt", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("shk", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("deso", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("yuri", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("yuripr", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("boris", 60, 100, 110, 60, 100, 110, 67)]
		[TestCase("init", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("brute", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("virus", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("slav", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("mtnk", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("tnkd", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("fv", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("bfrt", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("sref", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("mgtk", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("harv", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("htk", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("htnk", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("apoc", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("ttnk", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("v3", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("smin", 100, 100, 100, 100, 100, 100, 100)]
		[TestCase("ltnk", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("ytnk", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("tele", 100, 120, 100, 60, 120, 100, 67)]
		[TestCase("disk", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("dest", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("aegis", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("dlph", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("carrier", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("sub", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("hyd", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("sqd", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("dred", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("bsub", 60, 120, 110, 60, 120, 110, 67)]
		[TestCase("shad", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("zep", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("orca", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("beag", 100, 120, 110, 60, 120, 110, 67)]
		[TestCase("hornet", 100, 100, 110, 100, 100, 110, 67)]
		[TestCase("asw", 100, 100, 100, 100, 100, 100, 100)]
		[TestCase("cona", 100, 100, 100, 100, 100, 100, 100)]
		[TestCase("cdest", 60, 120, 110, 60, 120, 110, 67)]
		public void RetailAbilitiesApplyOnceAndRespectEachUnitsRankFlags(string type, int veteranRof, int veteranSpeed, int veteranFirepower,
			int eliteRof, int eliteSpeed, int eliteFirepower, int receivedDamagePercent)
		{
			var unit = Create(type, new CPos(6, 4));
			var xp = unit.Trait<GainsExperience>();
			Assert.That(Product(unit.TraitsImplementing<IFirepowerModifier>().Select(t => t.GetFirepowerModifier())), Is.EqualTo(100));
			xp.GiveLevels(1, true);
			CheckModifiers(unit, veteranRof, veteranSpeed, veteranFirepower, receivedDamagePercent);
			xp.GiveLevels(1, true);
			CheckModifiers(unit, eliteRof, eliteSpeed, eliteFirepower, receivedDamagePercent);
			Assert.That(Product(unit.TraitsImplementing<IInaccuracyModifier>().Select(t => t.GetInaccuracyModifier())), Is.EqualTo(100));
		}

		static void CheckModifiers(Actor unit, int rof, int speed, int firepower, int receivedDamagePercent)
		{
			Assert.That(Product(unit.TraitsImplementing<IFirepowerModifier>().Select(t => t.GetFirepowerModifier())), Is.EqualTo(firepower), "firepower");
			Assert.That(Product(unit.TraitsImplementing<ISpeedModifier>().Select(t => t.GetSpeedModifier())), Is.EqualTo(speed), "speed");
			Assert.That(Product(unit.TraitsImplementing<IReloadModifier>().Select(t => t.GetReloadModifier())), Is.EqualTo(rof), "reload");
			var before = unit.Trait<Health>().HP;
			unit.InflictDamage(unit, new Damage(300));
			Assert.That(before - unit.Trait<Health>().HP, Is.EqualTo(3 * receivedDamagePercent), "1 / 1.5 armor rounded to engine's 67% modifier");
		}
	}
}
