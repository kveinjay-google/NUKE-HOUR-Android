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
	// Real Mirage trait and current RA2 rules run in a world without licensed graphics.
	[TestFixture, NonParallelizable]
	public class MirageCamouflageRuntimeTest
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
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound);
			directory = Path.Combine(Path.GetTempPath(), "mirage-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "mirage-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.Cnc.Activities.Teleport).Assembly, typeof(AffectedByTemporalInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Mirage camouflage test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$mirage-test: test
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
			var tank = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/allied-vehicles.yaml")).Single(n => n.Key == "mgtk");
			var mirageRule = new MiniYamlNode("mgtk", new MiniYaml(null, tank.Value.Nodes.Where(n => n.Key == "Mirage")));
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
	Targetable:
		TargetTypes: Ground, Vehicle
	Mobile:
		Locomotor: foot
		Speed: 10
	Armament:
		Weapon: Gun
	AttackFrontal:
		FacingTolerance: 512
victim:
	Inherits: ^Unit
engineer:
	Inherits: ^Unit
	-Armament:
	-AttackFrontal:
	CaptureManager:
	Captures:
		CaptureTypes: building
caoild:
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	Building:
		Dimensions: 1,1
		Footprint: x
	Health:
		HP: 1000
	HitShape:
	Targetable:
		TargetTypes: Ground, Structure
	CaptureManager:
	Capturable:
		Types: building
scanner:
	Inherits: ^Unit
	AutoTarget:
		InitialStance: AttackAnything
		ScanRadius: 10
	AutoTargetPriority:
		ValidTargets: Ground
	AttackMove:
detector:
	Inherits: scanner
	IgnoresDisguise:
tree01:
	MirageTarget:
" + new[] { mirageRule }.WriteToString() + @"
	Inherits: ^Unit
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
			using var manifestCheck = new Manifest("mirage-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["mirage-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "mirage-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "mirage-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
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


		Player EnemyPlayer => world.Players.First(p => p.InternalName == "Enemy");
		Actor CamouflagedTank()
		{
			var tank = Create("mgtk", new CPos(6, 4));
			Tick(30);
			Assert.That(tank.Trait<Mirage>().IsMirage, Is.True);
			return tank;
		}

		sealed class CaptureTestBot : IBot
		{
			public Player Player { get; }
			public IBotInfo Info => null;
			public readonly List<Order> Orders = new();

			public CaptureTestBot(Player player) { Player = player; }
			public void Activate(Player player) { }

			public void QueueOrder(Order order)
			{
				Orders.Add(order);
				order.Subject.Trait<Captures>().ResolveOrder(order.Subject, order);
			}
		}

		[TestCase("Neutral")]
		[TestCase("Enemy")]
		[TestCase("Owner")]
		public void EngineerContestsOilOnlyForNonAlliedOwners(string previousOwner)
		{
			var defender = world.Players.First(p => p.InternalName == previousOwner);
			var oil = Create("caoild", new CPos(5, 4), defender);
			var engineer = Create("engineer", new CPos(4, 4));
			var info = new CaptureManagerBotModuleInfo();
			FieldLoader.Load(info, new MiniYaml(null, MiniYaml.FromString(
				"CapturingActorTypes: engineer\nPriorityCaptureActorTypes: caoild\nCapturableRelationships: Neutral\nCheckCaptureTargetsForVisibility: false", "fixture")));
			var module = new CaptureManagerBotModule(owner.PlayerActor, info);
			try
			{
				var bot = new CaptureTestBot(owner);
				((IBotTick)module).BotTick(bot);
				if (defender == owner)
				{
					Assert.That(bot.Orders, Is.Empty);
					return;
				}

				Assert.That(bot.Orders.Single().Target.Actor, Is.SameAs(oil));
				Tick(150);
				Assert.That(oil.Owner, Is.SameAs(owner));
				Assert.That(engineer.IsInWorld, Is.False);
			}
			finally
			{
				((INotifyActorDisposing)module).Disposing(owner.PlayerActor);
			}
		}

		[TestCase("Enemy", true)]
		[TestCase("Neutral", false)]
		[TestCase("Owner", false)]
		public void AssaultPrioritizesOnlyEnemyOil(string oilOwner, bool expectOil)
		{
			var oil = Create("caoild", new CPos(10, 4), world.Players.First(p => p.InternalName == oilOwner));
			var nearbyEnemy = Create("victim", new CPos(5, 4), EnemyPlayer);
			var attacker = Create("scanner", new CPos(4, 4));
			var info = new SquadManagerBotModuleInfo();
			info.PriorityAttackActorTypes.Add("caoild");
			var module = new SquadManagerBotModule(owner.PlayerActor, info);
			try
			{
				var method = typeof(SquadManagerBotModule).GetMethod("FindClosestEnemy",
					BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(Actor) }, null);
				var target = ((Actor Actor, WVec Offset))method.Invoke(module, new object[] { attacker });
				Assert.That(target.Actor, Is.SameAs(expectOil ? oil : nearbyEnemy));
			}
			finally
			{
				((INotifyActorDisposing)module).Disposing(owner.PlayerActor);
			}
		}

		[Test]
		public void ProactiveBotSelectionDoesNotReadThroughTreeDisguise()
		{
			var tank = CamouflagedTank();
			var bot = new SquadManagerBotModule(EnemyPlayer.PlayerActor, new SquadManagerBotModuleInfo());
			Assert.That(bot.IsPreferredEnemyUnit(tank), Is.False);
			tank.Trait<Mirage>().Reveal();
			Assert.That(bot.IsPreferredEnemyUnit(tank), Is.True);
			Tick(30);
			Assert.That(bot.IsPreferredEnemyUnit(tank), Is.False);
		}

		[Test]
		public void MovementWithinOneCellCannotCamouflageEvenAtVeryLowSpeed()
		{
			var tank = CamouflagedTank();
			var mobile = tank.Trait<Mobile>();
			var cell = tank.Location;
			for (var i = 0; i < 50; i++)
			{
				mobile.SetCenterPosition(tank, tank.CenterPosition + new WVec(1, 0, 0));
				Tick(1);
				Assert.That(tank.Location, Is.EqualTo(cell));
				Assert.That(tank.Trait<Mirage>().IsMirage, Is.False, "moving tick " + i);
			}
			Tick(30);
			Assert.That(tank.Trait<Mirage>().IsMirage, Is.True);
		}

		[Test]
		public void IdleEnemyAndAttackMoveIgnoreUndiscoveredTree()
		{
			var tank = CamouflagedTank();
			var scanner = Create("scanner", new CPos(4, 4), EnemyPlayer);
			Assert.That(scanner.Trait<AutoTarget>().ScanForTarget(scanner, true, true, true).Type, Is.EqualTo(TargetType.Invalid));
			Tick(30);
			Assert.That(tank.Trait<Health>().HP, Is.EqualTo(10000));
			((IResolveOrder)scanner.Trait<AttackMove>()).ResolveOrder(scanner,
				new Order("AttackMove", scanner, Target.FromCell(world, new CPos(4, 8)), false));
			Tick(35);
			Assert.That(tank.Trait<Health>().HP, Is.EqualTo(10000));
		}

		[Test]
		public void ExplicitAttackCursorAndForcedFireKeepRetailBehaviour()
		{
			var tank = CamouflagedTank();
			var enemy = Create("victim", new CPos(4, 4), EnemyPlayer);
			var order = ((IIssueOrder)enemy.Trait<AttackFrontal>()).Orders.Single();
			var modifiers = default(TargetModifiers); var cursor = "";
			Assert.That(order.CanTarget(enemy, Target.FromActor(tank), ref modifiers, ref cursor), Is.True);
			Assert.That(modifiers.HasModifier(TargetModifiers.ForceAttack), Is.True);
			enemy.Trait<AttackFrontal>().AttackTarget(Target.FromActor(tank), AttackSource.Default, false, false, true);
			Tick(10);
			Assert.That(tank.Trait<Health>().HP, Is.LessThan(10000));
			Assert.That(tank.Trait<Mirage>().IsMirage, Is.True, "Damage alone must not remove the retail tree disguise.");
		}

		[Test]
		public void FiringRevealsTankAndEnemyKeepsAnAlreadyAcquiredTarget()
		{
			var tank = CamouflagedTank();
			var enemy = Create("scanner", new CPos(4, 4), EnemyPlayer);
			Assert.That(tank.Trait<Armament>().CheckFire(tank, tank.Trait<IFacing>(), Target.FromActor(enemy)), Is.True);
			Assert.That(tank.Trait<Mirage>().IsMirage, Is.False);
			Tick(20);
			var hp = tank.Trait<Health>().HP;
			Assert.That(hp, Is.LessThan(10000));
			Tick(30);
			Assert.That(tank.Trait<Mirage>().IsMirage, Is.True);
			Assert.That(tank.Trait<Health>().HP, Is.LessThan(hp), "Retail units retain a target across re-disguise.");
		}

		[Test]
		public void DetectorCanAcquireCamouflagedTank()
		{
			var tank = CamouflagedTank();
			var detector = Create("detector", new CPos(4, 4), EnemyPlayer);
			Assert.That(detector.Trait<AutoTarget>().ScanForTarget(detector, true, true, true).Actor, Is.SameAs(tank));
		}

		[Test]
		public void DisabledMirageUsesRealOwnerAndResumesDisguiseAfterDelay()
		{
			var tank = CamouflagedTank();
			var token = tank.GrantCondition("chronodisable");
			Assert.That(tank.Trait<Mirage>().IsMirage, Is.False);
			tank.RevokeCondition(token);
			Assert.That(tank.Trait<Mirage>().IsMirage, Is.False);
			Tick(30);
			Assert.That(tank.Trait<Mirage>().IsMirage, Is.True);
		}
	}
}
