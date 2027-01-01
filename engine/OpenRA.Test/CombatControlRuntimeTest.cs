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
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;
namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class CombatControlRuntimeTest
	{
		string directory;
		ModData mod;
		World world;
		Sound oldSound;
		ModData oldMod;
		OrderManager oldOrders;
		Player owner;

		// Keep the fixture independent of platform-internal dummy types/friend assemblies.
		sealed class HeadlessSoundEngine : ISoundEngine
		{
			public bool Dummy => true;
			public SoundDevice[] AvailableDevices() => new[] { new SoundDevice(null, "No Sound Output") };
			public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int sampleBits, int sampleRate) => new SilentSource();
			public ISound Play2D(ISoundSource soundSource, bool loop, bool relative, WPos pos, float volume, bool attenuateVolume) => new SilentSound();
			public ISound Play2DStream(Stream stream, int channels, int sampleBits, int sampleRate, bool loop, bool relative, WPos pos, float volume) => new SilentSound();
			public float Volume { get; set; }
			public void PauseSound(ISound sound, bool paused) { }
			public void SetAllSoundsPaused(bool paused) { }
			public void SetSoundVolume(float volume, ISound music, ISound video) { }
			public void StopSound(ISound sound) { }
			public void StopAllSounds() { }
			public void SetListenerPosition(WPos position) { }
			public void SetSoundLooping(bool looping, ISound sound) { }
			public void SetSoundPosition(ISound sound, WPos position) { }
			public void Dispose() { }
		}

		sealed class SilentSource : ISoundSource
		{
			public void Dispose() { }
		}

		sealed class SilentSound : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0;
			public bool Complete => true;
			public void SetPosition(WPos position) { }
		}

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(Size size, WindowMode mode, float scale, int vertices, int indices, int display, GLProfile profile) => throw new NotSupportedException();
			public ISoundEngine CreateSound(string device) => new HeadlessSoundEngine();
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
			directory = Path.Combine(Path.GetTempPath(), "combat-control-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "combat-control-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.Cnc.Activities.Teleport).Assembly, typeof(AffectedByTemporalInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Combat control test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$combat-control-test: test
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
	TerrainType@Ore:
		Type: Ore
		Color: 948060
		TargetTypes: Ground
	TerrainType@Gems:
		Type: Gems
		Color: 8470FF
		TargetTypes: Ground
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
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("RA2_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var rules = Path.Combine(root.FullName, "mods/ra2/rules");
			var all = new[] { "defaults.yaml", "allied-vehicles.yaml", "allied-structures.yaml", "yuri-structures.yaml" }
				.SelectMany(f => MiniYaml.FromFile(Path.Combine(rules, f))).ToList();
			IEnumerable<MiniYamlNode> Keep(string actor, params string[] names) => all.Single(n => n.Key == actor).Value.Nodes
				.Where(n => names.Contains(n.Key)).Select(n => new MiniYamlNode(n.Key, new MiniYaml(n.Value.Value,
					n.Value.Nodes.Where(c => c.Key != "MuzzleSequence" && c.Key != "Sounds"))));
			string Rule(string actor, string parent, IEnumerable<MiniYamlNode> traits) => new[] { new MiniYamlNode(actor,
				new MiniYaml(null, new[] { new MiniYamlNode("Inherits", parent) }.Concat(traits))) }.WriteToString();
			var yaml = @"World:
	ResourceLayer:
		ResourceTypes:
			Ore:
				ResourceIndex: 1
				TerrainType: Ore
				AllowedTerrainTypes: Clear
				MaxDensity: 12
			Gems:
				ResourceIndex: 2
				TerrainType: Gems
				AllowedTerrainTypes: Clear
				MaxDensity: 12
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
		Name: amphibious
		TerrainSpeeds:
			Clear: 100
	PathFinder:
Player:
	FrozenActorLayer:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
	DeveloperMode:
	PowerManager:
		AdviceInterval: 0
	TechTree:
	GrantConditionOnPrerequisiteManager:
^Body:
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 1000
	Targetable:
		TargetTypes: Ground, MindControl
^Building:
	Inherits: ^Body
	Building:
		Footprint: x
^Unit:
	Inherits: ^Body
	Mobile:
		Locomotor: amphibious
		Speed: 150
victim:
	Inherits: ^Unit
	MindControllable:
		Condition: controlled
arnold-target-vehicle:
	Inherits: ^Unit
	Armor:
		Type: Heavy
arnold-target-building:
	Inherits: ^Building
	Armor:
		Type: Concrete
magnet:
	Inherits: ^Unit
factory:
	Inherits: ^Building
	Production:
		Produces: Vehicle
	Exit:
		ExitCell: 1,0
		SpawnOffset: 0,0,0
plant:
	Inherits: ^Building
	Power:
		Amount: 1000
";
			yaml += Rule("garobo", "^Building", Keep("garobo", "Power", "GrantConditionOnPowerState@LOWPOWER", "ProvidesPrerequisite@ROBOT_CONTROL", "ProvidesPrerequisite"));
			yaml += Rule("robo", "^Unit", Keep("robo", "Mobile", "GrantConditionOnPrerequisite@ROBOT_CONTROL", "RejectsOrders@NO_CONTROL", "AttackTurreted", "Turreted", "Armament@primary"));
			yaml += all.Where(n => n.Key == "^DiskDrainable").WriteToString();
			yaml += Rule("yapsyt", "^Building", Keep("yapsyt", "Inherits@DISK", "Power", "GrantConditionOnPowerState@LOWPOWER", "AttackOmni", "MindController", "Armament"));
			yaml += Rule("liftable", "^Unit", Keep("^MagneticLiftable", "MagneticLiftable", "ExternalCondition@MAGNE", "Mobile", "RejectsOrders@MAGNE"));
			yaml += "\tArmament:\n\t\tWeapon: Robogun\n\tAttackOmni:\n";
			yaml += "delayed:\n\tInherits: liftable\n\tArmament:\n\t\tFireDelay: 5\n";
			yaml += "demo-truck:\n\tInherits: ^Unit\n\tHealth:\n\t\tHP: 150\n\tFireWarheadsOnDeath:\n\t\tWeapon: demobomb\n\t\tEmptyWeapon: demobomb\n";
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), yaml);
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), @"Robogun:
	TargetActorCenter: true
	ReloadDelay: 1
	Range: 10c0
	ValidTargets: Ground, MindControl
	Projectile: InstantHit
	Warhead@damage: TargetDamage
		Damage: 1
		ValidTargets: Ground, MindControl
TowerMindControl:
	ReloadDelay: 1
	Range: 10c0
	ValidTargets: MindControl
	Projectile: InstantHit
");
			// Keep the real product resource warhead while using the headless fixture projectile.
			var clear = ProductionWeapons().Single(n => n.Key == "Robogun").Value.Nodes
				.Where(n => n.Value.Value == "DestroyResource");
			File.AppendAllText(Path.Combine(modPath, "weapons.yaml"), new[] {
				new MiniYamlNode("Robogun", new MiniYaml(null, clear)) }.WriteToString());
			var termigun = ProductionWeapons().Single(n => n.Key == "RetailMapTERMIGUN");
			File.AppendAllText(Path.Combine(modPath, "weapons.yaml"), new[]
			{
				termigun.WithValue(termigun.Value.WithNodes(termigun.Value.Nodes
					.Where(n => n.Key != "Report" && n.Value.Value != "CreateEffect" && n.Value.Value != "DestroyResource")))
			}.WriteToString());
			var demo = ProductionWeapons().Single(n => n.Key == "demobomb");
			File.AppendAllText(Path.Combine(modPath, "weapons.yaml"), new[] {
				demo.WithValue(demo.Value.WithNodes(demo.Value.Nodes.Where(n => n.Key == "Warhead@1Dam_impact"))) }.WriteToString());
			using var manifestCheck = new Manifest("combat-control-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["combat-control-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "combat-control-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "combat-control-test" }, mod.Manifest.Get<MapGrid>().Type, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
		}
		static List<MiniYamlNode> ProductionWeapons()
		{
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("RA2_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var folder = Path.Combine(root.FullName, "mods/ra2");
			var manifest = MiniYaml.FromFile(Path.Combine(folder, "mod.yaml")).Single(n => n.Key == "Weapons");
			return MiniYaml.Merge(manifest.Value.Nodes.Select(n => (IReadOnlyCollection<MiniYamlNode>)MiniYaml.FromFile(Path.Combine(folder, n.Key.Split('|')[1]))));
		}

		[TestCase("arnold-target-vehicle", 8)]
		[TestCase("arnold-target-building", 40)]
		public void RepeatedAdjacentDemolitionTruckDeathsDestroyBase(string actor, int trucks)
		{
			var victim = Create(actor, new CPos(6, 2), Enemy);
			Tick(1);
			for (var i = 0; i < trucks && !victim.IsDead; i++)
			{
				var truck = Create("demo-truck", new CPos(5, 2));
				Tick(1);
				truck.Kill(truck);
				Tick(1);
			}
			Assert.That(victim.IsDead, Is.True);
		}

		[TestCase("arnold-target-vehicle", 150)]
		[TestCase("arnold-target-building", 30)]
		public void DemolitionBlastUsesRetailDamageAgainstBaseArmor(string actor, int damage)
		{
			var source = Create("victim", new CPos(2, 2));
			var victim = Create(actor, new CPos(6, 2), Enemy);
			Tick(1);
			var weapon = world.Map.Rules.Weapons["demobomb"];
			var target = Target.FromPos(victim.CenterPosition);
			weapon.Impact(target, new WarheadArgs { Weapon = weapon, SourceActor = source,
				WeaponTarget = target, DamageModifiers = Array.Empty<int>() });
			Assert.That(victim.Trait<Health>().HP, Is.EqualTo(1000 - damage));
		}

		[TestCase("arnold-target-vehicle")]
		[TestCase("arnold-target-building")]
		public void ArnoldDirectHitAppliesRetailArmoredDamage(string actor)
		{
			var source = Create("victim", new CPos(2, 2));
			var victim = Create(actor, new CPos(6, 2), Enemy);
			Tick(1);
			var health = victim.Trait<Health>();
			var weapon = world.Map.Rules.Weapons["retailmaptermigun"];
			var hp = health.HP;
			weapon.Projectile.Create(new ProjectileArgs
			{
				Weapon = weapon,
				SourceActor = source,
				Source = source.CenterPosition,
				PassiveTarget = victim.CenterPosition + new WVec(512, 0, 0),
				GuidedTarget = Target.FromActor(victim),
				DamageModifiers = Array.Empty<int>(),
			}).Tick(world);
			Assert.That(hp - health.HP, Is.EqualTo(1));
		}

		[Test]
		public void OrdinaryGroundWeaponsClearOreAndGemsAndRestoreUnderlyingTerrain()
		{
			var weapons = ProductionWeapons();
			var source = Create("victim", new CPos(2, 2));
			var resources = world.WorldActor.Trait<IResourceLayer>();
			var cell = new CPos(6, 6);var adjacent = new CPos(7, 6);
			foreach (var name in new[] { "M1Carbine", "M60", "120mm", "120mmE", "20mmrapid", "CoilBolt", "AGGatling", "PrismShot", "V3Weapon", "PLAHandGrenade", "PLARailGround" })
			{
				var node = weapons.Single(n => n.Key == name);
				var warheads = node.Value.Nodes.Where(n => n.Key.StartsWith("Warhead@", StringComparison.Ordinal) && n.Value.Value == "DestroyResource").ToArray();
				Assert.That(warheads.Length, Is.GreaterThan(0), name + " must damage ground resources");
				foreach (var type in new[] { "Ore", "Gems" })
				foreach (var density in new[] { 1, 12 })
				{
					resources.ClearResources(cell);resources.ClearResources(adjacent);
					var tile = world.Map.Tiles[cell];
					resources.AddResource(type, cell, density);resources.AddResource(type, adjacent, 12);
					Assert.That(world.Map.GetTerrainInfo(cell).Type, Is.EqualTo(type));
					var target = Target.FromPos(world.Map.CenterOfCell(cell));
					var args = new WarheadArgs { SourceActor = source, WeaponTarget = target, ImpactPosition = target.CenterPosition };
					foreach (var n in warheads) { var warhead = new DestroyResourceWarhead();FieldLoader.Load(warhead, n.Value);warhead.DoImpact(target, args); }
					Assert.That(resources.GetResource(cell).Type, Is.Null, name + " / " + type);
					Assert.That(resources.GetResource(adjacent).Density, Is.EqualTo(12), "Only the impact cell is cleared");
					Assert.That(world.Map.GetTerrainInfo(cell).Type, Is.EqualTo("Clear"));
					Assert.That(world.Map.CustomTerrain[cell], Is.EqualTo(byte.MaxValue));
					Assert.That(world.Map.Tiles[cell], Is.EqualTo(tile), "Reveal original ground rather than replace map tiles");
				}
			}
		}

		[Test]
		public void ForcedGroundAttackFiresAndClearsBothResources()
		{
			var unit = Create("liftable", new CPos(5, 2));
			var cell = new CPos(6, 2);
			var resources = world.WorldActor.Trait<IResourceLayer>();
			foreach (var type in new[] { "Ore", "Gems" })
			{
				resources.AddResource(type, cell, 12);
				unit.Trait<AttackOmni>().AttackTarget(Target.FromCell(world, cell), AttackSource.Default, false, true, false);
				Tick(10);
				Assert.That(resources.GetResource(cell).Type, Is.Null, type);
				Assert.That(world.Map.GetTerrainInfo(cell).Type, Is.EqualTo("Clear"));
			}
		}

		[Test]
		public void GroundResourceDestructionCoversDamageWeaponsButNotSupportOrAntiAir()
		{
			var weapons = ProductionWeapons();
			bool Ground(MiniYamlNode n) => n.Value.Nodes.FirstOrDefault(f => f.Key == "ValidTargets") is not MiniYamlNode targets
				|| targets.Value.Value.Split(',').Select(t => t.Trim())
					.Any(t => t == "Ground" || t == "DiskDrain" || t == "DiskSteal");
			foreach (var weapon in weapons.Where(n => !n.Key.StartsWith("^", StringComparison.Ordinal)))
			{
				var damage = weapon.Value.Nodes.Where(n => n.Key.StartsWith("Warhead@", StringComparison.Ordinal)
					&& (n.Value.Value == "SpreadDamage" || n.Value.Value == "TargetDamage"
						|| n.Value.Value == "RadiationSpreadDamage" || n.Value.Value == "RadiationTargetDamage") && Ground(n))
					.Any(n => n.Value.Nodes.Any(f => f.Key == "Damage" && int.Parse(f.Value.Value, System.Globalization.CultureInfo.InvariantCulture) > 0));
				if (!Ground(weapon) || !damage)
					Assert.That(weapon.Value.Nodes.Any(n => n.Key == "Warhead@ResourceClear"), Is.False, weapon.Key);
				if (Ground(weapon) && damage)
					Assert.That(weapon.Value.Nodes.Any(n => n.Value.Value == "DestroyResource" || n.Value.Value == "NuclearResourceDamage"), Is.True, weapon.Key);
			}
			foreach (var name in new[] { "RepairBullet", "MindControl", "SuperMindControl", "FlakGuyAAGun", "FlakTrackAAGun", "CavalryGrenade", "PLAPortableAT", "PLAUSVExplosion" })
				Assert.That(weapons.Single(n => n.Key == name).Value.Nodes.Any(n => n.Value.Value == "DestroyResource"), Is.False, name);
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
		[Test]
		public void RobotStartsOperableAndTracksPowerAndOwnership()
		{
			var plant = Create("plant", new CPos(2, 2));
			Create("garobo", new CPos(3, 2)); Tick(3);
			var factory = Create("factory", new CPos(4, 2));
			Assert.That(factory.Trait<Production>().Produce(factory, world.Map.Rules.Actors["robo"], "Vehicle", new TypeDictionary { new OwnerInit(owner) }, 0), Is.True); Tick(30);
			var robot = world.Actors.Single(a => a.Info.Name == "robo");
			Assert.That(robot.Location, Is.EqualTo(new CPos(5, 2)), "Produced robot must exit factory");
			Assert.That(robot.AcceptsOrder("Move"), Is.True, "New robot must accept move with powered control center");
			Assert.That(robot.Trait<Mobile>().IsTraitPaused, Is.False);
			robot.QueueActivity(robot.Trait<Mobile>().MoveTo(new CPos(6, 2), 0)); Tick(60);
			Assert.That(robot.Location, Is.EqualTo(new CPos(6, 2)), "Production/rally movement must execute");
			var victim = Create("victim", new CPos(8, 2), Enemy);
			robot.Trait<AttackTurreted>().AttackTarget(Target.FromActor(victim), AttackSource.Default, false, true, false); Tick(60);
			Assert.That(victim.Trait<Health>().HP, Is.LessThan(1000), "Produced robot must attack");
			plant.Dispose(); Tick(3);
			Assert.That(robot.AcceptsOrder("Move"), Is.False);
			Create("plant", new CPos(2, 2)); Tick(3);
			Assert.That(robot.AcceptsOrder("Move"), Is.True);
			robot.ChangeOwner(Enemy); Tick(3);
			Assert.That(robot.AcceptsOrder("Move"), Is.False);
			Create("plant", new CPos(2, 3), Enemy); Create("garobo", new CPos(3, 3), Enemy); Tick(3);
			Assert.That(robot.AcceptsOrder("Move"), Is.True);
		}

		[Test]
		public void TowerPowerLossReleasesControlAndRecoveryAllowsNewControl() => CheckTowerPowerLoss(false);

		[Test]
		public void TowerDirectDiscDrainReleasesControlAndRecoveryAllowsNewControl() => CheckTowerPowerLoss(true);

		void CheckTowerPowerLoss(bool discDrain)
		{
			var plant = Create("plant", new CPos(2, 2));
			var tower = Create("yapsyt", new CPos(3, 2));
			var victim = Create("victim", new CPos(4, 2), Enemy); Tick(3);
			var victim2 = Create("victim", new CPos(4, 3), Enemy);
			var victim3 = Create("victim", new CPos(4, 4), Enemy);
			var gun = tower.Trait<Armament>();
			Assert.That(gun.CheckFire(tower, null, Target.FromActor(victim)), Is.True); Tick(2);
			Assert.That(victim.Owner, Is.SameAs(owner));
			Assert.That(gun.CheckFire(tower, null, Target.FromActor(victim2)), Is.True); Tick(2);
			Assert.That(gun.CheckFire(tower, null, Target.FromActor(victim3)), Is.True); Tick(2);
			Assert.That(tower.Trait<MindController>().Slaves.Count(), Is.EqualTo(3));
			var drainToken = Actor.InvalidConditionToken;
			if (discDrain) drainToken = tower.GrantCondition("diskdrain");
			else plant.Dispose();
			Tick(3);
			Assert.That(victim.Owner, Is.SameAs(Enemy), "Low power must release previously controlled units");
			Assert.That(tower.Trait<MindController>().Slaves, Is.Empty);
			Assert.That(victim2.Owner, Is.SameAs(Enemy)); Assert.That(victim3.Owner, Is.SameAs(Enemy));
			Assert.That(gun.CheckFire(tower, null, Target.FromActor(victim)), Is.False);
			if (discDrain) tower.RevokeCondition(drainToken);
			else Create("plant", new CPos(2, 2));
			Tick(3);
			Assert.That(gun.CheckFire(tower, null, Target.FromActor(victim)), Is.True); Tick(2);
			Assert.That(victim.Owner, Is.SameAs(owner));
		}

		[Test]
		public void MagneticLiftPreventsWeaponFireAndLandingRestoresIt()
		{
			var unit = Create("liftable", new CPos(5, 2));
			var magnet = Create("magnet", new CPos(3, 2), Enemy);
			var victim = Create("victim", new CPos(6, 2), Enemy); Tick(2);
			var gun = unit.Trait<Armament>();
			Assert.That(gun.CheckFire(unit, unit.Trait<Mobile>(), Target.FromActor(victim)), Is.True); Tick(2);
			var lift = unit.Trait<MagneticLiftable>(); lift.Capture(unit, magnet); lift.PullToward(unit, magnet);
			Assert.That(unit.CenterPosition.Z, Is.GreaterThan(0));
			Assert.That(gun.CheckFire(unit, unit.Trait<Mobile>(), Target.FromActor(victim)), Is.False, "Lifted unit must not fire");
			lift.Release(unit); Tick(2);
			Assert.That(gun.CheckFire(unit, unit.Trait<Mobile>(), Target.FromActor(victim)), Is.True);
		}
		[Test]
		public void MagneticLiftCancelsDelayedProjectileAndPassengerFire()
		{
			var unit = Create("delayed", new CPos(5, 2));
			var magnet = Create("magnet", new CPos(3, 2), Enemy);
			var victim = Create("victim", new CPos(6, 2), Enemy); Tick(2);
			var gun = unit.Trait<Armament>();
			Assert.That(gun.CheckFire(unit, unit.Trait<Mobile>(), Target.FromActor(victim)), Is.True);
			unit.Trait<MagneticLiftable>().Capture(unit, magnet); Tick(10);
			Assert.That(victim.Trait<Health>().HP, Is.EqualTo(1000), "Pending shot must be cancelled while airborne");
			var passenger = Create("liftable", new CPos(5, 3));
			var passengerGun = passenger.Trait<Armament>(); passengerGun.AttackController = unit;
			Assert.That(passengerGun.CheckFire(passenger, passenger.Trait<Mobile>(), Target.FromActor(victim)), Is.False);
			unit.Trait<MagneticLiftable>().Release(unit); Tick(2);
			Assert.That(passengerGun.CheckFire(passenger, passenger.Trait<Mobile>(), Target.FromActor(victim)), Is.True);
		}

	}
}
