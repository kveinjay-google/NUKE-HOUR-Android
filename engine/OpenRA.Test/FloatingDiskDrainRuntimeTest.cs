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
namespace OpenRA.Test
{
	public sealed class DiskDrainTestVisibilityInfo : TraitInfo<DiskDrainTestVisibility> { }
	public sealed class DiskDrainTestVisibility : IVisibilityModifier
	{
		public bool Visible = true;
		public bool IsVisible(Actor self, Player viewer) => Visible;
	}

	// Real aircraft, attack, drain, target markers and power traits run with current RA2 rules.
	// Only graphics/audio and laser projectiles are omitted for asset-independent headless tests.
	[TestFixture, NonParallelizable]
	public class FloatingDiskDrainRuntimeTest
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
			var roofTest = TestContext.CurrentContext.Test.MethodName.StartsWith("DiskRoof");
			var fogApproachTest = TestContext.CurrentContext.Test.MethodName == "DiskRoofGroundCreatedDiscApproachesVisibleEnemyThroughFog";
			Game.InitializeSettings(Arguments.Empty);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData; oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound);
			directory = Path.Combine(Path.GetTempPath(), "disk-drain-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "disk-drain-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.Cnc.Activities.Teleport).Assembly, typeof(AffectedByTemporalInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Floating Disc drain test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$disk-drain-test: test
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
		TargetTypes: Ground
		Color: 00FF00
	TerrainType@Water:
		Type: Water
		TargetTypes: Water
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
			var rules = Path.Combine(root.FullName, "mods/ra2/rules");
			var disk = MiniYaml.FromFile(Path.Combine(rules, "yuri-vehicles.yaml")).Single(n => n.Key == "disk");
			var diskKeys = new HashSet<string> { "Aircraft", "AttackAircraft", "FloatingDiskDrain", "Turreted", "Hovers@CRUISING" };
			var diskTraits = disk.Value.Nodes.Where(n => diskKeys.Contains(n.Key) || n.Key.StartsWith("Armament@"))
				.Select(n => new MiniYamlNode(n.Key, new MiniYaml(n.Value.Value,
					n.Value.Nodes.Where(c => c.Key != "MuzzleSequence"))));
			// Fixture-only lifecycle hook: retail aircraft have no ChronoDisable trait.
			// Preserve the product rules and inject a synthetic condition for the disabled-trait case.
			var fixtureDiskTraits = diskTraits.Select(n => n.Key == "FloatingDiskDrain"
				? new MiniYamlNode(n.Key, new MiniYaml(n.Value.Value, n.Value.Nodes.Where(c => c.Key != "RequiresCondition")
					.Append(new MiniYamlNode("RequiresCondition", "!test-disable")))) : n);
			var diskRule = new MiniYamlNode("disk", new MiniYaml(null, fixtureDiskTraits));
			var defaults = MiniYaml.FromFile(Path.Combine(rules, "defaults.yaml"));
			var targetParents = defaults.Where(n => n.Key == "^DiskDrainable" || n.Key == "^DiskStealable");
			var buildings = MiniYaml.FromFile(Path.Combine(rules, "allied-structures.yaml"))
				.Concat(MiniYaml.FromFile(Path.Combine(rules, "yuri-structures.yaml")))
				.Concat(MiniYaml.FromFile(Path.Combine(rules, "soviet-structures.yaml")));
			var buildingKeys = new HashSet<string> { "Inherits@DISK", "DiskDrainTarget", "Power", "AffectedByPowerOutage", "GrantConditionOnPowerState@LOWPOWER" };
			var buildingRules = new[] { "gapowr", "garefn", "nasam", "yaggun", "atesla", "tesla", "naflak", "gtgcan" }.Select(name =>
			{
				var actor = buildings.Single(n => n.Key == name);
				var nodes = actor.Value.Nodes.Where(n => buildingKeys.Contains(n.Key) || (roofTest && n.Key == "IsometricSelectable")).ToList();
				nodes.Add(new MiniYamlNode("Inherits", "^Building"));
				if (name == "nasam" || name == "yaggun" || name == "naflak" || name == "gtgcan" || name == "tesla")
				{
					nodes.AddRange(actor.Value.Nodes.Where(n => n.Key == "AttackTurreted" || n.Key == "Turreted" || n.Key == "AttackTesla"));
					nodes.Add(new MiniYamlNode("Armament", new MiniYaml(null, new[] { new MiniYamlNode("Weapon", "Probe") })));
				}
				if (name == "atesla")
				{
					nodes.AddRange(actor.Value.Nodes.Where(n => n.Key == "AttackPrismSupported"));
					// Retain the real tower's 2500-height muzzle and support armament;
					// substitute only its graphical projectile with the fixture probe.
					nodes.AddRange(actor.Value.Nodes.Where(n => n.Key.StartsWith("Armament"))
						.Select(n => new MiniYamlNode(n.Key, new MiniYaml(null,
							n.Value.Nodes.Where(c => c.Key != "Weapon").Append(new MiniYamlNode("Weapon", "Probe"))))));
				}
				return new MiniYamlNode(name, new MiniYaml(null, nodes));
			});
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
Player:
	FrozenActorLayer:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
	DeveloperMode:
	PowerManager:
		AdviceInterval: 0
	PlayerResources:
		DefaultCash: 1000
		SelectableCash: 1000
^Building:
	DiskDrainTestVisibility:
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 1000
	Building:
		Footprint: x
	Targetable:
		TargetTypes: Ground, Structure
largeplant:
	Inherits: gapowr
	Building:
		Dimensions: 2,2
		Footprint: xx xx
	HitShape:
		UseTargetableCellsOffsets: true
ordinary:
	Inherits: ^Building
" + targetParents.WriteToString() + buildingRules.WriteToString() + new[] { diskRule }.WriteToString() + @"
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 1000
	Targetable:
		TargetTypes: Air
");
			if (fogApproachTest)
			{
				var fixturePath = Path.Combine(modPath, "rules.yaml");
				File.WriteAllText(fixturePath, File.ReadAllText(fixturePath)
					.Replace("FogCheckboxEnabled: false", "FogCheckboxEnabled: true")
					.Replace("ExploredMapCheckboxEnabled: true", "ExploredMapCheckboxEnabled: false")
					.Replace("^Building:\n\tDiskDrainTestVisibility:\n\tAlwaysVisible:", "^Building:\n\tDiskDrainTestVisibility:\n\tHiddenUnderFog:"));
				File.AppendAllText(fixturePath, "\tRevealsShroud:\n" + string.Join("\n", disk.Value.Nodes.Single(n => n.Key == "RevealsShroud").Value.Nodes.Select(n => "\t\t" + n.Key + ": " + n.Value.Value)) + "\n");
			}
			File.AppendAllText(Path.Combine(modPath, "rules.yaml"), "plainaircraft:\n\tInherits: disk\n\t-FloatingDiskDrain:\n");
			var diskWeapons = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/weapons/yuri.yaml"))
				.Where(n => n.Key.StartsWith("Disk")).Select(n => new MiniYamlNode(n.Key, new MiniYaml(null,
					n.Value.Nodes.Where(c => c.Key != "Report" && c.Key != "Warhead@2Eff").Select(c =>
						c.Key == "Projectile" && c.Value.Value == "LaserZap" ? new MiniYamlNode("Projectile", "InstantHit") : c))));
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), diskWeapons.WriteToString() + @"Probe:
	ReloadDelay: 100
	Range: 5c0
	ValidTargets: Air
	Projectile: InstantHit
	Warhead@damage: TargetDamage
		Damage: 1
		ValidTargets: Air
");
			if (TestContext.CurrentContext.Test.MethodName.StartsWith("VirusTerrain"))
			{
				File.AppendAllText(Path.Combine(modPath, "rules.yaml"), "viruscloud:\n\tVirusCloudPosition:\n");
				var virus = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/weapons/yuri.yaml")).Single(n => n.Key == "Virusgun");
				var cloud = virus.Value.Nodes.Single(n => n.Key == "Warhead@TerrainCloud");
				File.AppendAllText(Path.Combine(modPath, "weapons.yaml"), new[] { new MiniYamlNode("PoisonProbe", new MiniYaml(null, new[] { cloud })) }.WriteToString());
			}
			if (roofTest)
			{
				var manifestPath = Path.Combine(modPath, "mod.yaml");
				File.WriteAllText(manifestPath, File.ReadAllText(manifestPath).Replace("Type: Rectangular", "Type: RectangularIsometric\n\tMaximumTerrainHeight: 16").Replace("TileSize: 24,24", "TileSize: 60,30"));
			}
			using var manifestCheck = new Manifest("disk-drain-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["disk-drain-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], roofTest ? 48 : 20, roofTest ? 64 : 12))
			{
				map.RequiresMod = "disk-drain-test";
				map.SetBounds(new PPos(1, 1), roofTest ? new PPos(46, 60) : new PPos(18, 10));
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "disk-drain-test" }, mod.Manifest.Get<MapGrid>().Type, mod.GetRulesYaml());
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


		Player Enemy => world.Players.First(p => p.InternalName == "Enemy");
		PowerManager EnemyPower => Enemy.PlayerActor.Trait<PowerManager>();
		PlayerResources Funds(Player player) => player.PlayerActor.Trait<PlayerResources>();

		Actor Disc(CPos cell, Player player = null) => world.CreateActor("disk", new TypeDictionary
		{
			new OwnerInit(player ?? owner),
			new CenterPositionInit(world.Map.CenterOfCell(cell) + new WVec(0, 0, 2560))
		});

		void Attack(Actor disc, Actor target, bool force = false)
			=> disc.Trait<AttackAircraft>().AttackTarget(Target.FromActor(target), AttackSource.Default, false, true, force);

		void UntilDraining(Actor disc, int maximumTicks = 180)
		{
			for (var i = 0; i < maximumTicks && !disc.Trait<FloatingDiskDrain>().IsDraining; i++) Tick(1);
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.True,
				"Flight must reach the center and initiate a maintained drain; position=" + disc.CenterPosition);
		}

		void Stop(Actor disc)
		{
			var order = new Order("Stop", disc, false);
			foreach (var resolver in disc.TraitsImplementing<IResolveOrder>()) resolver.ResolveOrder(disc, order);
			Tick(2);
		}

		[Test]
		public void VirusTerrainImpactsSpawnCloudsOnlyForTerrainOrders()
		{
			var source = Disc(new CPos(4, 4));
			var victim = Create("ordinary", new CPos(10, 4), Enemy);
			var weapon = world.Map.Rules.Weapons["poisonprobe"];
			var point = world.Map.CenterOfCell(new CPos(9, 4));
			weapon.Impact(Target.FromPos(point), source); Tick(1);
			var clouds = world.Actors.Where(a => a.Info.Name == "viruscloud").ToArray();
			Assert.That(clouds.Length, Is.EqualTo(3));
			Assert.That(clouds.All(a => a.Owner == owner && (a.CenterPosition - point).HorizontalLength < 256), Is.True);
			weapon.Impact(Target.FromActor(victim), source); Tick(1);
			Assert.That(world.Actors.Count(a => a.Info.Name == "viruscloud"), Is.EqualTo(3), "Actor hits retain death-trigger behavior without doubling clouds");
			weapon.Impact(Target.FromPos(point), source); Tick(1);
			Assert.That(world.Actors.Count(a => a.Info.Name == "viruscloud"), Is.EqualTo(6), "Repeated area fire creates another pulse of clouds");
		}

		[Test]
		public void GroupLaserAttackAllDiscsFireWithoutExclusiveDrainSlot()
		{
			var target = Create("ordinary", new CPos(10, 4), Enemy);
			var discs = new[] { Disc(new CPos(7, 4)), Disc(new CPos(7, 4)), Disc(new CPos(7, 4)) };
			foreach (var d in discs) Attack(d, target);
			Tick(20);
			Assert.That(target.Trait<Health>().HP, Is.EqualTo(730), "All three lasers hit for 90");
			Assert.That(discs.All(d => !d.Trait<FloatingDiskDrain>().IsDraining), Is.True);
		}

		[TestCase("gapowr")]
		[TestCase("garefn")]
		public void GroupDrainHasOneWinnerAndWaitingDiscsTakeOver(string type)
		{
			var target = Create(type, new CPos(10, 4), Enemy);
			var discs = new[] { Disc(new CPos(8, 4)), Disc(new CPos(7, 4)), Disc(new CPos(6, 4)) };
			foreach (var d in discs) Attack(d, target);
			Tick(180);
			Assert.That(discs.Count(d => d.Trait<FloatingDiskDrain>().IsDraining), Is.EqualTo(1));
			Assert.That(discs[0].Trait<FloatingDiskDrain>().IsDraining, Is.True, "Closest disc wins");
			var positions = discs.Select(d => d.CenterPosition).ToArray();
			Tick(60);
			for (var i = 0; i < discs.Length; i++)
				Assert.That((discs[i].CenterPosition - positions[i]).HorizontalLengthSquared, Is.Zero, "No crowd circling");
			discs[0].Kill(target); Tick(180);
			Assert.That(discs.Skip(1).Count(d => d.Trait<FloatingDiskDrain>().IsDraining), Is.EqualTo(1), "Waiting disc takes over");
		}

		[TestCase(false)]
		[TestCase(true)]
		public void GroupDrainReleasesSlotAfterStopOrRetarget(bool retarget)
		{
			var target = Create("gapowr", new CPos(10, 4), Enemy);
			var other = Create("garefn", new CPos(20, 4), Enemy);
			var first = Disc(new CPos(8, 4));
			var waiting = Disc(new CPos(6, 4));
			Attack(first, target); Attack(waiting, target); Tick(180);
			Assert.That(first.Trait<FloatingDiskDrain>().IsDraining, Is.True);
			if (retarget) Attack(first, other); else Stop(first);
			Tick(240);
			Assert.That(waiting.Trait<FloatingDiskDrain>().IsDraining, Is.True);
			Assert.That(target.Trait<DiskDrainTarget>().Drainer, Is.SameAs(waiting));
		}

		[TestCase("gapowr")]
		[TestCase("garefn")]
		public void ForcedAttackFromLaserRangeDestroysDrainableBuildingWithoutDraining(string type)
		{
			var target = Create(type, new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(4, 4));
			var order = new Order("ForceAttack", disc, Target.FromActor(target), false);
			foreach (var resolver in disc.TraitsImplementing<IResolveOrder>()) resolver.ResolveOrder(disc, order);
			for (var i = 0; i < 1500 && !target.IsDead; i++)
			{
				Tick(1);
				Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.False);
			}
			Assert.That(target.IsDead, Is.True, "Repeated forced laser fire must destroy the building.");
		}

		[TestCase("gapowr", false)]
		[TestCase("garefn", false)]
		[TestCase("gapowr", true)]
		[TestCase("garefn", true)]
		[TestCase("nasam", false)]
		[TestCase("atesla", true)]
		public void ForcedAttackDamagesDrainableBuildingAndReleasesExistingDrain(string type, bool elite)
		{
			var target = Create(type, new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(4, 4));
			if (elite) disc.GrantCondition("rank-elite");
			Attack(disc, target);
			UntilDraining(disc);
			Assert.That(target.Trait<Health>().HP, Is.EqualTo(1000));
			Assert.That(disc.Trait<AttackAircraft>().ChooseArmamentsForTarget(Target.FromActor(target), true)
				.Select(a => a.Info.Weapon), Does.Contain(elite ? "DiskLaserForcedE" : "DiskLaserForced"));
			var order = new Order("ForceAttack", disc, Target.FromActor(target), false);
			foreach (var resolver in disc.TraitsImplementing<IResolveOrder>()) resolver.ResolveOrder(disc, order);
			Tick(120);
			Assert.That(target.Trait<Health>().HP, Is.LessThan(1000), "Forced attack must use the damaging laser.");
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.False);
			Assert.That(target.Trait<DiskDrainTarget>().Drainer, Is.Null);
			Assert.That(EnemyPower.ActivePowerDrains, Is.Zero);
			var damagedHp = target.Trait<Health>().HP;
			Attack(disc, target);
			UntilDraining(disc);
			Tick(100);
			Assert.That(target.Trait<Health>().HP, Is.EqualTo(damagedHp), "An ordinary order must restore draining without laser damage.");
		}

		[TestCase("gapowr", DiskDrainMode.Power, "diskdrain")]
		[TestCase("garefn", DiskDrainMode.Cash, "disksteal")]
		[TestCase("nasam", DiskDrainMode.Defense, "diskdrain")]
		[TestCase("yaggun", DiskDrainMode.Defense, "diskdrain")]
		[TestCase("atesla", DiskDrainMode.Defense, "diskdrain")]
		public void ActualRulesFlyToDrainTargetInsteadOfFiringNormalLaser(string type, DiskDrainMode mode, string weapon)
		{
			var target = Create(type, new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(4, 4));
			Assert.That(target.Info.TraitInfo<DiskDrainTargetInfo>().Mode, Is.EqualTo(mode));
			Assert.That(disc.Trait<AttackAircraft>().ChooseArmamentsForTarget(Target.FromActor(target), false)
				.Select(a => a.Info.Weapon.ToLowerInvariant()).Distinct(), Is.EqualTo(new[] { weapon }));
			var origin = disc.CenterPosition;
			Attack(disc, target);
			Tick(5);
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.False, "Cannot drain from normal laser range.");
			UntilDraining(disc);
			Assert.That(disc.CenterPosition, Is.Not.EqualTo(origin));
			Assert.That((disc.CenterPosition - target.CenterPosition).HorizontalLength, Is.LessThanOrEqualTo(256));
			Tick(80);
			Assert.That(target.Trait<Health>().HP, Is.EqualTo(1000), "Draining must never laser-damage the target.");
		}

		[Test]
		public void DiskRoofGroundCreatedDiscApproachesVisibleEnemyThroughFog()
		{
			var target = Create("atesla", new CPos(20, 4), Enemy);
			var disc = Create("disk", new CPos(18, 2));
			Tick(40);
			Assert.That(target.CanBeViewedByPlayer(owner), Is.True, "Target must initially be visible before the roof approach.");
			disc.Trait<AttackAircraft>().AttackTarget(Target.FromActor(target), AttackSource.Default, true, true, false);
			UntilDraining(disc, 300);
			Assert.That((disc.CenterPosition - target.CenterPosition).HorizontalLength, Is.LessThanOrEqualTo(256));
			Tick(120);
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.True, "Roof climb must retain visibility and maintained drain.");
		}

		[Test]
		public void DiskRoofDoesNotChangeAircraftWithoutAltitudeProvider()
		{
			var plane = world.CreateActor("plainaircraft", new TypeDictionary {
				new OwnerInit(owner), new CenterPositionInit(world.Map.CenterOfCell(new CPos(20, 0)) + new WVec(0, 0, 4096)) });
			Tick(100);
			Assert.That(plane.Trait<Aircraft>().HasDynamicCruiseAltitude, Is.False);
			Assert.That(plane.Trait<Aircraft>().CruiseAltitude.Length, Is.EqualTo(2560));
			Assert.That(world.Map.DistanceAboveTerrain(plane.CenterPosition).Length, Is.EqualTo(4096),
				"Unmodified hovering aircraft retain their existing idle-height behavior.");
		}

		[Test]
		public void DiskRoofAltitudeAccountsForDifferentTargetAndAircraftTerrain()
		{
			world.Map.Height[new CPos(20, 0)] = 4;
			world.Map.Height[new CPos(20, 4)] = 2;
			var target = Create("atesla", new CPos(20, 4), Enemy);
			var disc = Disc(new CPos(20, 0));
			Attack(disc, target); Tick(2);
			var grid = world.Map.Grid;
			var pixels = target.Info.TraitInfo<IsometricSelectableInfo>().Height + 32;
			var roofOffset = (pixels * grid.TileScale + grid.TileSize.Height - 1) / grid.TileSize.Height;
			var discTerrain = disc.CenterPosition.Z - world.Map.DistanceAboveTerrain(disc.CenterPosition).Length;
			Assert.That(disc.Trait<Aircraft>().CruiseAltitude.Length,
				Is.EqualTo(Math.Max(2560, target.CenterPosition.Z + roofOffset - discTerrain)));
			UntilDraining(disc); Tick(80);
			Assert.That(disc.CenterPosition.Z - target.CenterPosition.Z, Is.EqualTo(roofOffset));
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.True);
		}

		[Test]
		public void DiskRoofActualAltitudeClearsTargetAndReturnsAfterMove()
		{
			var target = Create("atesla", new CPos(20, 4), Enemy);
			var disc = Disc(new CPos(20, 0));
			Attack(disc, target); UntilDraining(disc); Tick(80);
			var roofHeight = target.Info.TraitInfo<IsometricSelectableInfo>().Height;
			var clearance = (roofHeight + 32) * world.Map.Grid.TileScale / world.Map.Grid.TileSize.Height;
			Assert.That(disc.CenterPosition.Z - target.CenterPosition.Z, Is.GreaterThanOrEqualTo(clearance));
			((IResolveOrder)disc.Trait<Aircraft>()).ResolveOrder(disc,
				new Order("Move", disc, Target.FromCell(world, new CPos(20, 10)), false));
			Tick(160);
			Assert.That(world.Map.DistanceAboveTerrain(disc.CenterPosition).Length, Is.EqualTo(2560));
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.False);
		}

		[Test]
		public void DiskRoofHiddenTargetRestoresBaseAndKeepsAirborne()
		{
			var target = Create("atesla", new CPos(20, 4), Enemy);
			var disc = Disc(new CPos(20, 0));
			Attack(disc, target); UntilDraining(disc); Tick(80);
			Assert.That(world.Map.DistanceAboveTerrain(disc.CenterPosition).Length, Is.GreaterThan(2560));
			target.Trait<DiskDrainTestVisibility>().Visible = false;
			Tick(160);
			Assert.That(world.Map.DistanceAboveTerrain(disc.CenterPosition).Length, Is.EqualTo(2560));
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.False);
		}

		[Test]
		public void DiskRoofHoverHasVisibleNaturalCycleWhileDraining()
		{
			var target = Create("atesla", new CPos(20, 4), Enemy);
			var disc = Disc(new CPos(20, 0));
			Attack(disc, target); UntilDraining(disc); Tick(80);
			var hover = disc.Trait<Hovers>();
			var offsets = new List<int>();
			for (var i = 0; i < 240; i++)
			{
				Tick(1); offsets.Add(hover.WorldVisualOffset.Z);
				Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.True);
				Assert.That(world.Map.DistanceAboveTerrain(disc.CenterPosition).Length, Is.GreaterThan(2560));
			}
			var spanPixels = (offsets.Max() - offsets.Min()) * world.Map.Grid.TileSize.Height / (double)world.Map.Grid.TileScale;
			Assert.That(spanPixels, Is.InRange(4.0, 6.0), "Hover amplitude should be about 2.5 pixels on either side.");
			Assert.That(disc.Info.TraitInfo<HoversInfo>().Ticks * 4, Is.EqualTo(96), "Full cycle should last 3.84 seconds at the default timestep.");
		}

		[Test]
		public void LargeBuildingMustBeDrainedAtCenterRatherThanNearestFootprintCell()
		{
			var plant = Create("largeplant", new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(4, 1));
			Attack(disc, plant); UntilDraining(disc);
			Assert.That((disc.CenterPosition - plant.CenterPosition).HorizontalLength, Is.LessThanOrEqualTo(256));
		}

		[Test]
		public void DrainingOnePlantCutsTheEntireBaseDespiteBackupGeneration()
		{
			var plant = Create("gapowr", new CPos(10, 4), Enemy);
			var backup = Create("gapowr", new CPos(13, 4), Enemy);
			var defense = Create("nasam", new CPos(13, 6), Enemy);
			Tick(2);
			Assert.That(EnemyPower.PowerState, Is.EqualTo(PowerState.Normal));
			Assert.That(defense.Trait<AttackTurreted>().IsTraitPaused, Is.False);
			var disc = Disc(new CPos(5, 4)); Attack(disc, plant); UntilDraining(disc);
			Assert.That(EnemyPower.ActivePowerDrains, Is.EqualTo(1));
			Assert.That(EnemyPower.PowerState, Is.EqualTo(PowerState.Critical));
			Assert.That(backup.Trait<Power>().IsTraitDisabled, Is.True);
			Assert.That(defense.Trait<AttackTurreted>().IsTraitPaused, Is.True);
			Stop(disc);
			Assert.That(EnemyPower.HasPowerOutage, Is.False);
			Assert.That(backup.Trait<Power>().IsTraitDisabled, Is.False);
			Assert.That(defense.Trait<AttackTurreted>().IsTraitPaused, Is.False);
		}

		[TestCase("nasam")]
		[TestCase("yaggun")]
		[TestCase("tesla")]
		[TestCase("naflak")]
		[TestCase("gtgcan")]
		public void DefenseDrainDisablesOnlyTheTargetDefense(string type)
		{
			Create("gapowr", new CPos(13, 4), Enemy);
			var target = Create(type, new CPos(10, 4), Enemy);
			var other = Create(type, new CPos(13, 6), Enemy);
			var disc = Disc(new CPos(5, 4)); Attack(disc, target); UntilDraining(disc);
			Assert.That(target.Trait<AttackBase>().IsTraitPaused, Is.True);
			Assert.That(other.Trait<AttackBase>().IsTraitPaused, Is.False);
			var hp = disc.Trait<Health>().HP;
			target.Trait<AttackBase>().AttackTarget(Target.FromActor(disc), AttackSource.Default, false, false);
			Tick(30);
			Assert.That(disc.Trait<Health>().HP, Is.EqualTo(hp), "Drained tower must not damage the disc");
			Assert.That(EnemyPower.ActivePowerDrains, Is.Zero);
			Assert.That(EnemyPower.HasPowerOutage, Is.False);
			Stop(disc);
			Assert.That(target.Trait<AttackBase>().IsTraitPaused, Is.False);
		}

		[Test]
		public void PrismTowerIsSuppressedFromAboveAndResumesAfterDiscLeaves()
		{
			Create("gapowr", new CPos(13, 4), Enemy);
			var tower = Create("atesla", new CPos(10, 4), Enemy);
			var neighbor = Create("atesla", new CPos(13, 6), Enemy);
			var disc = Disc(new CPos(4, 4));
			Assert.That(tower.Trait<AttackPrismSupported>().IsTraitPaused, Is.False);
			Attack(disc, tower);
			UntilDraining(disc);
			Assert.That((disc.CenterPosition - tower.CenterPosition).HorizontalLength, Is.LessThanOrEqualTo(256));
			Assert.That(disc.CenterPosition.Z, Is.GreaterThan(tower.CenterPosition.Z + 2500));
			Tick(60);
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.True);
			Assert.That(tower.Trait<AttackPrismSupported>().IsTraitPaused, Is.True);
			Assert.That(neighbor.Trait<AttackPrismSupported>().IsTraitPaused, Is.False);
			Assert.That(EnemyPower.ActivePowerDrains, Is.Zero);
			((IResolveOrder)disc.Trait<Aircraft>()).ResolveOrder(disc,
				new Order("Move", disc, Target.FromCell(world, new CPos(4, 8)), false));
			Tick(20);
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.False);
			Assert.That(tower.Trait<AttackPrismSupported>().IsTraitPaused, Is.False);
		}

		[Test]
		public void CashDrainTransfersExactlyThirtyPerThirtyTicksWithoutOverdraft()
		{
			var target = Create("garefn", new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(5, 4)); Attack(disc, target); UntilDraining(disc);
			Funds(Enemy).Cash = 35; Funds(Enemy).Resources = 0; Funds(owner).Cash = 100;
			Tick(29);
			Assert.That(Funds(owner).Cash, Is.EqualTo(100));
			Tick(1);
			Assert.That(Funds(owner).Cash, Is.EqualTo(130));
			Assert.That(Funds(Enemy).Cash, Is.EqualTo(5));
			Tick(30);
			Assert.That(Funds(owner).Cash, Is.EqualTo(135));
			Assert.That(Funds(Enemy).Cash, Is.Zero);
			Tick(90);
			Assert.That(Funds(owner).Cash, Is.EqualTo(135));
			Assert.That(EnemyPower.HasPowerOutage, Is.False);
			Stop(disc); Funds(Enemy).Cash = 100; Tick(30);
			Assert.That(Funds(owner).Cash, Is.EqualTo(135));
		}

		[Test]
		public void MultipleDiscsAndSpyOutageReleaseTheirOwnSourcesIndependently()
		{
			var plant = Create("gapowr", new CPos(10, 4), Enemy);
			var backup = Create("gapowr", new CPos(13, 4), Enemy);
			var a = Disc(new CPos(5, 4)); Attack(a, plant); UntilDraining(a);
			// Keep approach paths apart: normal aircraft repulsion should end a drain when pushed away.
			var b = Disc(new CPos(13, 8)); Attack(b, backup); UntilDraining(b);
			Assert.That(EnemyPower.ActivePowerDrains, Is.EqualTo(2));
			EnemyPower.TriggerPowerOutage(100);
			Stop(a);
			Assert.That(EnemyPower.ActivePowerDrains, Is.EqualTo(1));
			Stop(b);
			Assert.That(EnemyPower.ActivePowerDrains, Is.Zero);
			Assert.That(EnemyPower.HasPowerOutage, Is.True);
			Assert.That(backup.Trait<Power>().IsTraitDisabled, Is.True);
			Tick(101);
			Assert.That(EnemyPower.HasPowerOutage, Is.False);
			Assert.That(backup.Trait<Power>().IsTraitDisabled, Is.False);
		}

		[Test]
		public void SpyTimerExpiryCannotRestorePowerWhileADiscStillDrains()
		{
			var plant = Create("gapowr", new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(5, 4)); Attack(disc, plant); UntilDraining(disc);
			EnemyPower.TriggerPowerOutage(10); Tick(15);
			Assert.That(EnemyPower.PowerOutageRemainingTicks, Is.Zero);
			Assert.That(EnemyPower.ActivePowerDrains, Is.EqualTo(1));
			Assert.That(EnemyPower.HasPowerOutage, Is.True);
			Assert.That(plant.Trait<Power>().IsTraitDisabled, Is.True);
			var added = Create("gapowr", new CPos(13, 4), Enemy);
			Assert.That(added.Trait<Power>().IsTraitDisabled, Is.True, "A new power plant must join the active base outage.");
			Stop(disc);
			Assert.That(EnemyPower.HasPowerOutage, Is.False);
			Assert.That(added.Trait<Power>().IsTraitDisabled, Is.False);
		}

		[TestCase("no-order")]
		[TestCase("wrong-target")]
		[TestCase("out-of-range")]
		[TestCase("landed")]
		public void DirectDrainCallStillRequiresAValidHoveringAttack(string reason)
		{
			var target = Create("gapowr", new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(10, 4));
			if (reason != "no-order")
			{
				var activeTarget = reason == "wrong-target" ? Create("gapowr", new CPos(13, 4), Enemy) : target;
				disc.Trait<AttackAircraft>().SetRequestedTarget(Target.FromActor(activeTarget));
			}
			if (reason == "out-of-range") disc.Trait<Aircraft>().SetPosition(disc, target.CenterPosition + new WVec(1024, 0, 2560));
			if (reason == "landed") disc.Trait<Aircraft>().SetPosition(disc, target.CenterPosition);
			disc.Trait<FloatingDiskDrain>().BeginDrain(target);
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.False);
			Assert.That(EnemyPower.ActivePowerDrains, Is.Zero);
		}

		[TestCase("garefn")]
		[TestCase("gapowr")]
		[TestCase("atesla")]
		public void DisposedDrainTargetReleasesEffectsWithoutReadingDestroyedTraits(string type)
		{
			var target = Create(type, new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(5, 4)); Attack(disc, target); UntilDraining(disc);
			var drain = disc.Trait<FloatingDiskDrain>();
			target.Dispose();
			Tick(1); // Disposal completes at frame end, before the next drain tick.
			Assert.That(target.Disposed, Is.True);
			Assert.DoesNotThrow(() => Tick(2));
			Assert.That(drain.IsDraining, Is.False);
			Assert.That(EnemyPower.ActivePowerDrains, Is.Zero);
		}

		[TestCase("stop")]
		[TestCase("move")]
		[TestCase("disc-death")]
		[TestCase("target-death")]
		[TestCase("disc-capture")]
		[TestCase("target-capture")]
		[TestCase("disabled")]
		[TestCase("removed")]
		public void DrainEndsAndReleasesPowerOnLifecycleChange(string change)
		{
			var plant = Create("gapowr", new CPos(10, 4), Enemy);
			var backup = Create("gapowr", new CPos(13, 4), Enemy);
			var disc = Disc(new CPos(5, 4)); Attack(disc, plant); UntilDraining(disc);
			var drain = disc.Trait<FloatingDiskDrain>();
			switch (change)
			{
				case "stop": Stop(disc); break;
				case "move": ((IResolveOrder)disc.Trait<Aircraft>()).ResolveOrder(disc,
					new Order("Move", disc, Target.FromCell(world, new CPos(4, 8)), false)); break;
				case "disc-death": disc.Kill(plant); break;
				case "target-death": plant.Kill(disc); break;
				case "disc-capture": disc.ChangeOwner(Enemy); break;
				case "target-capture": plant.ChangeOwner(owner); break;
				case "disabled": disc.GrantCondition("test-disable"); break;
				case "removed": world.Remove(disc); break;
			}
			Tick(5);
			Assert.That(drain.IsDraining, Is.False, change);
			Assert.That(EnemyPower.ActivePowerDrains, Is.Zero, change);
			Assert.That(EnemyPower.HasPowerOutage, Is.False, change);
			Assert.That(backup.Trait<Power>().IsTraitDisabled, Is.False, change);
		}

		[TestCase("Owner")]
		[TestCase("Neutral")]
		public void ForcedAttackCannotDrainAlliedOrNeutralBuildings(string playerName)
		{
			var player = world.Players.First(p => p.InternalName == playerName);
			var plant = Create("gapowr", new CPos(10, 4), player);
			var disc = Disc(new CPos(10, 4)); Attack(disc, plant, true);
			Tick(70);
			disc.Trait<FloatingDiskDrain>().BeginDrain(plant);
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.False);
			Assert.That(player.PlayerActor.Trait<PowerManager>().ActivePowerDrains, Is.Zero);
			Assert.That(plant.Trait<Health>().HP, Is.EqualTo(1000));
		}

		[Test]
		public void HiddenTargetReleasesMaintainedDrainEvenWhileAttackRetainsActor()
		{
			var plant = Create("gapowr", new CPos(10, 4), Enemy);
			var backup = Create("gapowr", new CPos(13, 4), Enemy);
			var disc = Disc(new CPos(5, 4)); Attack(disc, plant); UntilDraining(disc);
			var drain = disc.Trait<FloatingDiskDrain>();
			plant.Trait<DiskDrainTestVisibility>().Visible = false;
			Assert.That(plant.CanBeViewedByPlayer(owner), Is.False);
			Assert.That(disc.Trait<AttackAircraft>().RequestedTarget.Actor, Is.SameAs(plant));
			// Bot target recalculation retains the Actor even when it becomes hidden.
			// Exercise the drain tick before an attack activity could clear that target.
			((ITick)drain).Tick(disc);
			Assert.That(drain.IsDraining, Is.False);
			Assert.That(EnemyPower.ActivePowerDrains, Is.Zero);
			Assert.That(backup.Trait<Power>().IsTraitDisabled, Is.False);
			drain.BeginDrain(plant);
			Assert.That(drain.IsDraining, Is.False, "A retained target cannot reconnect through fog.");
		}

		[Test]
		public void DrainWarheadIgnoresDisposedSourceWithoutLookingUpDestroyedTraits()
		{
			var plant = Create("gapowr", new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(10, 4));
			var weapon = world.Map.Rules.Weapons["diskdrain"];
			disc.Dispose(); Tick(1);
			Assert.That(disc.Disposed, Is.True);
			Assert.DoesNotThrow(() => weapon.Impact(Target.FromActor(plant), new WarheadArgs { SourceActor = disc }));
			Assert.That(EnemyPower.ActivePowerDrains, Is.Zero);
			Assert.That(plant.Trait<Power>().IsTraitDisabled, Is.False);
		}

		[Test]
		public void OrdinaryBuildingsStillUseTheLaser()
		{
			var target = Create("ordinary", new CPos(10, 4), Enemy);
			var disc = Disc(new CPos(6, 4));
			Assert.That(disc.Trait<AttackAircraft>().ChooseArmamentsForTarget(Target.FromActor(target), false)
				.Select(a => a.Info.Weapon.ToLowerInvariant()), Does.Contain("disklaser"));
			Attack(disc, target); Tick(90);
			Assert.That(target.Trait<Health>().HP, Is.LessThan(1000));
			Assert.That(disc.Trait<FloatingDiskDrain>().IsDraining, Is.False);
		}
	}
}
