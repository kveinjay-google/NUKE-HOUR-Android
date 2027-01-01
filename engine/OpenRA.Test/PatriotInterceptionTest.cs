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
	public sealed class PatriotCombatObserverInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) => new PatriotCombatObserver();
	}

	public sealed class PatriotCombatObserver : INotifyAttack, INotifyKilled
	{
		public Actor Killer;
		public WPos DeathPosition;
		public int Shots;
		public readonly List<(int Tick, string Weapon, string Target)> Firings = new();
		public void Attacking(Actor self, in Target target, Armament armament, Barrel barrel) { Shots++; Firings.Add((self.World.WorldTick, armament.Info.Weapon.ToLowerInvariant(), target.Actor?.Info.Name)); }
		public void PreparingAttack(Actor self, in Target target, Armament armament, Barrel barrel) { }
		public void Killed(Actor self, AttackInfo info) { Killer = info.Attacker; DeathPosition = self.CenterPosition; }
	}

	[TestFixture, NonParallelizable]
	public class PatriotInterceptionTest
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
			directory = Path.Combine(Path.GetTempPath(), "patriot-interception-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "patriot-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(ChronoResourceDeliveryInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Patriot test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$patriot-test: test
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
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), CombatRules());
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), CombatWeapons());
			using var manifestCheck = new Manifest("patriot-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["patriot-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 64, 64))
			{
				map.RequiresMod = "patriot-test";
				map.SetBounds(new PPos(1, 1), new PPos(62, 62));
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tEnemies: Enemy\n\tFaction: Random\nPlayerReference@Enemy:\n\tName: Enemy\n\tEnemies: Owner\n\tFaction: Random\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "patriot-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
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

		static MiniYamlNode Actor(string file, string name)
		{
			var root = Root();
			var paths = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/mod.yaml")).Single(n => n.Key == "Rules").Value.Nodes.Select(n => Path.Combine(root, "mods/ra2", n.Key[4..]));
			return MiniYaml.Merge(paths.Select(path => MiniYaml.FromFile(path))).Single(n => n.Key == name);
		}

		// Load shipping combat traits verbatim. Only presentation/economy traits are omitted.
		static string CombatRules()
		{
			var patriot = Actor("allied-structures.yaml", "nasam");
			var rocket = Actor("soviet-vehicles.yaml", "v3rocket");
			var keep = new[] { "Building", "Health", "Armor", "Turreted", "AttackTurreted", "Armament", "BodyOrientation", "AutoTarget", "AutoTargetPriority", "BallisticMissile", "Targetable", "HitShape", "Power", "GrantConditionOnPowerState" };
			MiniYamlNode Combat(MiniYamlNode actor) => new(actor.Key, null, actor.Value.Nodes
				.Where(n => keep.Contains(n.Key.Split('@')[0]))
				.Concat(MiniYaml.FromString("AlwaysVisible:\nPatriotCombatObserver:\n", "fixture")));
			var nodes = new[] { Combat(patriot), Combat(rocket) }.ToList();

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
	DeveloperMode:
	PowerManager:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
powerplant:
	Building:
	Power:
		Amount: 500
	AlwaysVisible:
aircraft:
	Building:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 10000
	Armor:
		Type: Light
	Targetable:
		TargetTypes: Air
	AlwaysVisible:
" + nodes.WriteToString();
		}

		static string CombatWeapons()
		{
			var files = new[] { "defaults.yaml", "missiles.yaml" }.Select(f => MiniYaml.FromFile(Path.Combine(Root(), "mods/ra2/weapons", f)));
			var weapons = MiniYaml.Merge(files).Where(n => n.Key.StartsWith("RedEye2", StringComparison.Ordinal));
			return weapons.Select(w => new MiniYamlNode(w.Key, null, w.Value.Nodes
				.Where(n => n.Key != "Report" && (!n.Key.StartsWith("Warhead", StringComparison.Ordinal) || n.Value.Value == "SpreadDamage"))
				.Select(n => n.Key == "Projectile" ? new MiniYamlNode(n.Key, n.Value.Value, n.Value.Nodes.Where(f => !new[] { "Image", "TrailImage", "ContrailLength" }.Contains(f.Key))) : n))).WriteToString();
		}

		Actor Defense(bool powered = true, bool complete = true)
		{
			if (powered) world.CreateActor("powerplant", new TypeDictionary { new OwnerInit(owner), new LocationInit(new CPos(45, 45)) });
			var defense = world.CreateActor("nasam", new TypeDictionary { new OwnerInit(owner), new LocationInit(new CPos(32, 32)) });
			if (!complete) defense.GrantCondition("build-incomplete");
			Tick(3);
			return defense;
		}

		Actor Incoming(int launchRange, int lateralOffset = 0, int direction = 1)
		{
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var start = world.Map.CenterOfCell(new CPos(32 - launchRange * direction, 32 + lateralOffset)) + new WVec(0, 0, 300);
			var missile = world.CreateActor(false, "v3rocket", new TypeDictionary { new OwnerInit(enemy), new CenterPositionInit(start), new FacingInit(new WAngle(256)) });
			missile.Trait<BallisticMissile>().Target = Target.FromPos(world.Map.CenterOfCell(new CPos(32, 32)));
			world.Add(missile);
			return missile;
		}

		void Tick(int ticks) { for (var tick = 0; tick < ticks; tick++) world.Tick(); }

		[TestCase(8, 0, 1)]
		[TestCase(12, 0, 1)]
		[TestCase(16, 0, 1)]
		[TestCase(12, 4, 1)]
		[TestCase(12, 0, -1)]
		public void PoweredBuiltPatriotInterceptsIncomingV3(int launchRange, int lateralOffset, int direction)
		{
			var defense = Defense();
			var missile = Incoming(launchRange, lateralOffset, direction);
			var evidence = missile.Trait<PatriotCombatObserver>();
			Tick(180);
			var shots = defense.Trait<PatriotCombatObserver>().Firings;
			TestContext.WriteLine($"range={launchRange} lateral={lateralOffset} direction={direction} shots={string.Join(';', shots)} killedBy={evidence.Killer?.Info.Name} at={evidence.DeathPosition}");
			Assert.That(evidence.Killer, Is.SameAs(defense), "The V3 must be shot down by the battery before its own ground-impact kill.");
			Assert.That(evidence.DeathPosition.Z, Is.GreaterThan(5));
		}

		[TestCase(false, true)]
		[TestCase(true, false)]
		public void UnpoweredOrUnfinishedPatriotCannotIntercept(bool powered, bool complete)
		{
			var defense = Defense(powered, complete);
			var missile = Incoming(12);
			var evidence = missile.Trait<PatriotCombatObserver>();
			Tick(180);
			Assert.That(defense.Trait<PatriotCombatObserver>().Shots, Is.Zero);
			Assert.That(evidence.Killer, Is.SameAs(missile));
		}

		[Test]
		public void OrdinaryAircraftCannotUseTheFasterInterceptorWeapon()
		{
			var defense = Defense();
			world.CreateActor("aircraft", new TypeDictionary { new OwnerInit(world.Players.Single(p => p.InternalName == "Enemy")), new LocationInit(new CPos(29, 32)) });
			Tick(150);
			var shots = defense.Trait<PatriotCombatObserver>().Firings;
			Assert.That(shots.Count, Is.GreaterThan(1));
			Assert.That(shots.All(s => s.Weapon == "redeye2"), Is.True);
			Assert.That(shots.Zip(shots.Skip(1), (a, b) => b.Tick - a.Tick).All(delta => delta == 55), Is.True);
		}

		[Test]
		public void V3RemainsAnAirTargetAndInterceptorExcludesOrdinaryAircraft()
		{
			var defense = Defense();
			var aircraft = world.CreateActor("aircraft", new TypeDictionary { new OwnerInit(world.Players.Single(p => p.InternalName == "Enemy")), new LocationInit(new CPos(29, 32)) });
			var missile = Incoming(16);
			var standard = world.Map.Rules.Weapons["redeye2"];
			var interceptor = world.Map.Rules.Weapons["redeye2interceptor"];
			Assert.That(missile.GetEnabledTargetTypes().Contains("Air"), Is.True, "Other AA must still be able to target airborne V3 rockets.");
			Assert.That(standard.IsValidAgainst(Target.FromActor(aircraft), world, defense), Is.True);
			Assert.That(standard.IsValidAgainst(Target.FromActor(missile), world, defense), Is.False);
			Assert.That(interceptor.IsValidAgainst(Target.FromActor(aircraft), world, defense), Is.False);
			Assert.That(interceptor.IsValidAgainst(Target.FromActor(missile), world, defense), Is.True);
		}

		[Test]
		public void SimultaneousV3SalvoCanSaturateOneBattery()
		{
			var defense = Defense();
			var missiles = Enumerable.Range(0, 8).Select(i => Incoming(16, (i % 4 - 2) * 3, i < 4 ? 1 : -1).Trait<PatriotCombatObserver>()).ToArray();
			Tick(200);
			var intercepted = missiles.Count(m => m.Killer == defense);
			TestContext.WriteLine($"salvo=8 intercepted={intercepted} leaked={8 - intercepted}");
			Assert.That(intercepted, Is.GreaterThan(0).And.LessThan(8));
		}

		[Test]
		public void ExplicitAircraftAttackKeepsThePlayersChosenTarget()
		{
			var defense = Defense();
			var aircraft = world.CreateActor("aircraft", new TypeDictionary { new OwnerInit(world.Players.Single(p => p.InternalName == "Enemy")), new LocationInit(new CPos(29, 32)) });
			((IResolveOrder)defense.Trait<AttackTurreted>()).ResolveOrder(defense, new Order("Attack", defense, Target.FromActor(aircraft), false));
			var missile = Incoming(16);
			var evidence = missile.Trait<PatriotCombatObserver>();
			Tick(180);
			Assert.That(evidence.Killer, Is.SameAs(missile));
			Assert.That(defense.Trait<PatriotCombatObserver>().Firings.All(s => s.Target == "aircraft"), Is.True);
		}

		[Test]
		public void HoldFireStancePreventsAutomaticInterception()
		{
			var defense = Defense();
			defense.Trait<AutoTarget>().SetStance(defense, UnitStance.HoldFire);
			var missile = Incoming(12);
			var evidence = missile.Trait<PatriotCombatObserver>();
			Tick(180);
			Assert.That(defense.Trait<PatriotCombatObserver>().Shots, Is.Zero);
			Assert.That(evidence.Killer, Is.SameAs(missile));
		}

		[Test]
		public void BatteryReactsToV3WhileAnAircraftIsAlreadyEngaged()
		{
			var defense = Defense();
			world.CreateActor("aircraft", new TypeDictionary { new OwnerInit(world.Players.Single(p => p.InternalName == "Enemy")), new LocationInit(new CPos(29, 32)) });
			Tick(30);
			Assert.That(defense.Trait<PatriotCombatObserver>().Shots, Is.GreaterThan(0));
			var missile = Incoming(16);
			var evidence = missile.Trait<PatriotCombatObserver>();
			Tick(180);
			Assert.That(evidence.Killer, Is.SameAs(defense));
		}

	}
}
