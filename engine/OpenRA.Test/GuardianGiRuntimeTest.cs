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
	// Real combat/render traits are loaded from the current Guardian GI rules. Only sprite pixels
	// and damage weapons are replaced to keep this regression independent of licensed assets.
	[TestFixture, NonParallelizable]
	public partial class GuardianGiRuntimeTest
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
			var elevatedMap = TestContext.CurrentContext.Test.MethodName == nameof(ElevatedGuardianMissileTravelsAndDamagesGroundOrAirTarget);
			var isometricMap = elevatedMap || TestContext.CurrentContext.Test.MethodName == nameof(AlliedDepotAcceptsDamagedVehicleAndRepairsIt);
			Game.InitializeSettings(Arguments.Empty);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData; oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound);
			directory = Path.Combine(Path.GetTempPath(), "guardian-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "gi-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.Cnc.Activities.Teleport).Assembly, typeof(AffectedByTemporalInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Chrono test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$gi-test: test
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
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var gi = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/allied-infantry.yaml"))
				.Single(n => n.Key == "ggi");
			var combatTraits = new HashSet<string> { "Mobile", "AttackFrontal", "AttackTurreted@deployed", "Armament@primary", "Armament@elite",
				"Armament@deployed", "Armament@elite-deployed", "WithInfantryBody", "GrantConditionOnDeploy", "Turreted",
				"WithSpriteTurret", "WithTurretDeployAnimation", "WithTurretAttackAnimation", "WithTurretAttackAnimation@elite",
				"Passenger", "Crushable", "Armament@transport", "Armament@transport-elite", "RejectsOrders@deployment" };
			var upgrades = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/defaults.yaml"))
				.Single(n => n.Key == "^GainsExperience").Value.Nodes.Where(n => n.Key == "GainsExperience" || n.Key == "ChangesHealth@ELITE");
			var fv = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/allied-vehicles.yaml")).Single(n => n.Key == "fv");
			var fvKeys = new HashSet<string> { "Cargo", "Armament@primary", "Armament@elite", "Armament@guardian", "Turreted", "AttackTurreted" };
			var fvRule = new MiniYamlNode("fv", new MiniYaml(null, fv.Value.Nodes.Where(n => fvKeys.Contains(n.Key))));
			var combat = new MiniYamlNode("ggi", new MiniYaml(null, gi.Value.Nodes.Where(n => combatTraits.Contains(n.Key)).Concat(upgrades)));
			var resource = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/world.yaml"))
				.Single(n => n.Key == "World").Value.NodeWithKey("ResourceLayer");
			var resourceYaml = new[] { resource }.WriteToString().Replace("TerrainType: Ore", "TerrainType: Clear")
				.Replace("TerrainType: Gems", "TerrainType: Clear").Replace("AllowedTerrainTypes: Clear, Rough, Road", "AllowedTerrainTypes: Clear");
			resourceYaml = string.Join("\n", resourceYaml.Split('\n').Where(l => l.Length > 0).Select(l => "\t" + l));
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), "World:\n" + resourceYaml + @"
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
		QuantizedFacings: 8
	HitShape:
	Health:
		HP: 10000
	Targetable:
		TargetTypes: Ground
	Mobile:
		Locomotor: foot
		Speed: 60
		PauseOnCondition: chronodisable || !undeployed
victim:
	Inherits: ^Unit
	Targetable:
		TargetTypes: Ground, Infantry
victimstructure:
	Inherits: ^Unit
	Targetable:
		TargetTypes: Ground, Structure
victimair:
	Inherits: ^Unit
	Targetable:
		TargetTypes: Air
bfrt:
	Inherits: ^Unit
" + new[] { combat }.WriteToString() + @"
	Inherits: ^Unit
	RenderSprites:
	WithInfantryBody:
		StandSequences: stand
		IdleSequences:
	GiFacingObserver:
	Passenger:
		CargoType: Infantry
" + new[] { fvRule }.WriteToString() + @"
	Inherits: ^Unit
");
			var dropPlane = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/aircraft.yaml")).Single(n => n.Key == "pdplane");
			File.AppendAllText(Path.Combine(modPath, "rules.yaml"), new[] {
				new MiniYamlNode("drop-test", new MiniYaml(null, dropPlane.Value.Nodes.Where(n => n.Key == "ParaDrop" || n.Key == "Cargo")
					.Select(n => n.Key == "ParaDrop" ? new MiniYamlNode("ParaDrop", new MiniYaml(null, n.Value.Nodes.Where(f => f.Key != "ChuteSound"))) : n)
					.Prepend(new MiniYamlNode("Inherits", "^Unit"))))
			}.WriteToString());
			foreach (var armor in new[] { "None", "Flak", "Plate", "Light", "Medium", "Heavy", "Wood", "Steel", "Concrete", "Drone", "Rocket" })
				File.AppendAllText(Path.Combine(modPath, "rules.yaml"), $"victim{armor.ToLowerInvariant()}:\n\tInherits: ^Unit\n\tArmor:\n\t\tType: {armor}\n\tHitShape:\n\t\tType: Circle\n\t\t\tRadius: 128\n");
			// Exercise the actual hero health traits, including inherited removal of generic rank healing.
			var heroBase = new MiniYamlNode("^HeroHealthTest", new MiniYaml(null,
				upgrades.Append(new MiniYamlNode("Inherits", "^Unit"))));
			var heroRules = new List<MiniYamlNode> { heroBase };
			foreach (var item in new[] { ("allied-infantry.yaml", "tany"), ("soviet-infantry.yaml", "boris"),
				("soviet-infantry.yaml", "yuripr") })
			{
				var actor = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules", item.Item1)).Single(n => n.Key == item.Item2);
				var traits = actor.Value.Nodes.Where(n => n.Key.StartsWith("ChangesHealth@") || n.Key.StartsWith("-ChangesHealth@")
					|| n.Key == "Health" || n.Key == "GainsExperience").Prepend(new MiniYamlNode("Inherits", "^HeroHealthTest"));
				heroRules.Add(new MiniYamlNode(item.Item2, new MiniYaml(null, traits)));
			}
			var yuriHero = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/yuri-infantry.yaml")).Single(n => n.Key == "yurix");
			heroRules.Add(new MiniYamlNode("yurix", new MiniYaml(null, yuriHero.Value.Nodes.Where(n => n.Key == "Inherits"))));
			File.AppendAllText(Path.Combine(modPath, "rules.yaml"), heroRules.WriteToString());
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), string.Join("", new[] { "GuardianM60", "GuardianM60E", "MissileLauncher", "MissileLauncherE", "IFVHoverMissile", "IFVHoverMissileE", "CRMissileLauncher" }.Select(name => name + @":
	ReloadDelay: 5
	Range: 5c0
	ValidTargets: Ground
	TargetActorCenter: true
	Projectile: InstantHit
	Warhead@Damage: TargetDamage
		Damage: 1
		ValidTargets: Ground
")));
			var fortress = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/allied-vehicles.yaml")).Single(n => n.Key == "bfrt");
			var defaults = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/defaults.yaml"));
			var fortressTargetBase = fortress.Value.NodeWithKey("Inherits@AUTOTARGET").Value.Value == "^AutoTargetAllAssaultMove" ? "^AutoTargetAll" : "^AutoTargetGround";
			File.AppendAllText(Path.Combine(modPath, "rules.yaml"), new[] {
				new MiniYamlNode("^FortressTargeting", new MiniYaml(null, defaults.Single(n => n.Key == fortressTargetBase).Value.Nodes)),
				new MiniYamlNode("bfrt", new MiniYaml(null, fortress.Value.Nodes.Where(n => n.Key == "AutoTarget" || n.Key == "Cargo" || n.Key == "AttackOpenTopped" || n.Key == "AttackFrontal" || n.Key.StartsWith("Armament@"))
					.Prepend(new MiniYamlNode("Inherits@TARGETING", "^FortressTargeting"))))
			}.WriteToString());
			File.AppendAllText(Path.Combine(modPath, "weapons.yaml"), string.Join("", new[] { "20mmrapid", "20mmrapidE" }.Select(name => name + @":
	ReloadDelay: 5
	Range: 5c512
	TargetActorCenter: true
	ValidTargets: Ground
	Projectile: InstantHit
	Warhead@Damage: TargetDamage
		Damage: 1
		ValidTargets: Ground
")));
			foreach (var missile in new[] { "MissileLauncher", "MissileLauncherE" })
				File.AppendAllText(Path.Combine(modPath, "weapons.yaml"), missile + ":\n\tValidTargets: Ground, Air\n\tWarhead@Damage: TargetDamage\n\t\tValidTargets: Ground, Air\n");
			var bunkerTraits = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/soviet-structures.yaml"))
				.Single(n => n.Key == "nabnkr").Value.Nodes.Where(n => n.Key == "Cargo" || n.Key == "AttackOpenTopped"
					|| n.Key == "AutoTarget" || n.Key.StartsWith("WithSpriteBody"));
			var targetTraits = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/defaults.yaml"))
				.Single(n => n.Key == "^AutoTargetAll").Value.Nodes;
			File.AppendAllText(Path.Combine(modPath, "rules.yaml"), new[] {
				new MiniYamlNode("^BunkerTargeting", new MiniYaml(null, targetTraits)),
				new MiniYamlNode("bunker", new MiniYaml(null, bunkerTraits.Prepend(new MiniYamlNode("Inherits@TARGETING", "^BunkerTargeting")).Prepend(new MiniYamlNode("Inherits", "^Unit"))))
			}.WriteToString() + @"
	RenderSprites:
		Image: ggi
	WithMakeAnimation:
		Condition: build-incomplete
	GiFacingObserver:
");
			File.AppendAllText(Path.Combine(modPath, "rules.yaml"), "\nggi-alt:\n\tInherits: ggi\n\tRenderSprites:\n\t\tImage: ggi\n");
			var bunkerWeapons = new HashSet<string>();
			foreach (var item in new[] { ("allied-infantry.yaml", "e1"), ("soviet-infantry.yaml", "e2"), ("yuri-infantry.yaml", "init"), ("soviet-infantry.yaml", "shk"), ("allied-infantry.yaml", "snipe"), ("yuri-infantry.yaml", "virus"), ("allied-infantry.yaml", "engineer") })
			{
				var soldier = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules", item.Item1)).Single(n => n.Key == item.Item2);
				var arms = soldier.Value.Nodes.Where(n => n.Key.Split('@')[0] == "Armament").ToArray();
				foreach (var arm in arms) bunkerWeapons.Add(arm.Value.NodeWithKey("Weapon").Value.Value);
				File.AppendAllText(Path.Combine(modPath, "rules.yaml"), new[] { new MiniYamlNode(item.Item2, new MiniYaml(null,
					arms.Concat(upgrades).Prepend(new MiniYamlNode("Inherits", "^Unit")))) }.WriteToString() + @"
	AttackFrontal:
	RenderSprites:
		Image: ggi
	Passenger:
		CargoType: Infantry
");
			}
			File.AppendAllText(Path.Combine(modPath, "weapons.yaml"), string.Join("", bunkerWeapons.Select(name => name + @":
	ReloadDelay: 5
	Range: 8c0
	ValidTargets: Ground
	TargetActorCenter: true
	Projectile: InstantHit
	Warhead@Damage: TargetDamage
		Damage: 1
		ValidTargets: Ground
")));
			if (TestContext.CurrentContext.Test.MethodName.StartsWith("BattleFortressAdvance", StringComparison.Ordinal))
				File.AppendAllText(Path.Combine(modPath, "rules.yaml"), @"
World:
	Locomotor@FORTRESS:
		Name: battlefortress
		Crushes: infantry, vehicle
		TerrainSpeeds:
			Clear: 100
bfrt:
	Mobile:
		Locomotor: battlefortress
	GiFacingObserver:
victimcrush:
	Inherits: victim
	Crushable:
		CrushClasses: vehicle
		WarnProbability: 0
");
			if (isometricMap)
			{
				var manifestPath = Path.Combine(modPath, "mod.yaml");
				File.WriteAllText(manifestPath, File.ReadAllText(manifestPath).Replace("Type: Rectangular", "Type: RectangularIsometric\n\tMaximumTerrainHeight: 16"));
			}
			AddMinerCombatFixture(modPath, root.FullName);
			AddDepotFixture(modPath, root.FullName);
			AddBruteFixture(modPath, root.FullName);
			AddSuperweaponFixture(modPath);
			using var manifestCheck = new Manifest("gi-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["gi-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], isometricMap ? 48 : 20, isometricMap ? 64 : 12))
			{
				map.RequiresMod = "gi-test";
				map.SetBounds(new PPos(1, 1), isometricMap ? new PPos(46, 60) : new PPos(18, 10));
				if (elevatedMap)
					foreach (var cell in map.AllCells) map.Height[cell] = 2;
				// ImportRA2MapCommand writes the original OverlayDataPack byte as ResourceTile.Index.
				// Sparse and boundary patches must keep that density when the map is loaded.
				map.Resources[new CPos(2, 2)] = new ResourceTile(1, 11);
				map.Resources[new CPos(3, 2)] = new ResourceTile(1, 5);
				map.Resources[new CPos(4, 2)] = new ResourceTile(2, 8);

				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "gi-test" }, mod.Manifest.Get<MapGrid>().Type, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
			var sequences = new Dictionary<string, ISpriteSequence>();
			foreach (var name in new[] { "stand", "run", "shoot", "deployed", "deploy", "undeploy", "shoot-deployed", "idle", "make", "garrisoned", "garrison-muzzle" })
				sequences.Add(name, new FacingSequence { Name = name });
			typeof(SequenceSet).GetField("images", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(world.Map.Sequences,
				new Dictionary<string, IReadOnlyDictionary<string, ISpriteSequence>> { { "ggi", sequences } });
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

		// Records the facing requested by the real body/turret Animation at each shot.
		sealed class FacingSequence : ISpriteSequence
		{
			public string Name { get; set; }
			public WAngle LastFacing;
			public int Length => 6;
			public int Facings => 8;
			public int Tick => 40;
			public int ZOffset => 0;
			public int ShadowZOffset => 0;
			public Rectangle Bounds => new(0, 0, 16, 16);
			public bool IgnoreWorldTint => true;
			public float Scale => 1;
			public void ResolveSprites(SpriteCache cache) { }
			public Sprite GetSprite(int frame) => null;
			public Sprite GetSprite(int frame, WAngle facing) { LastFacing = facing; return null; }
			public (Sprite Sprite, WAngle Rotation) GetSpriteWithRotation(int frame, WAngle facing) => (GetSprite(frame, facing), WAngle.Zero);
			public Sprite GetShadow(int frame, WAngle facing) => null;
			public float GetAlpha(int frame) => 1;
		}

		[Test]
		public void DeployedGuardianApproachesDistantEnemyWhenOrderedToAttack()
		{
			var gi = Create("ggi", new CPos(8, 6));
			var target = Create("victim", new CPos(20, 6), world.Players.First(p => p.InternalName == "Enemy"));
			var deploy = gi.Trait<GrantConditionOnDeploy>();
			deploy.ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Deployed));
			var order = new Order("Attack", gi, Target.FromActor(target), false);
			foreach (var resolver in gi.TraitsImplementing<IResolveOrder>())
				resolver.ResolveOrder(gi, order);
			Tick(400);
			Assert.That(gi.Location, Is.Not.EqualTo(new CPos(8, 6)), "A valid distant attack must not leave the unit immobile.");
			Assert.That(gi.Trait<GiFacingObserver>().Firings, Is.Not.Empty,
				$"The attack must continue after undeployment. Location={gi.Location}, deploy={deploy.DeployState}, " +
				$"activity={gi.CurrentActivity?.GetType().Name ?? "none"}, " +
				$"controllers={string.Join(", ", gi.TraitsImplementing<AttackBase>().Select(a => $"{a.GetType().Name}:disabled={a.IsTraitDisabled}"))}");
		}

		[Test]
		public void DeployedGuardianAttackOrderProducesReplayHashTrace()
		{
			var gi = Create("ggi", new CPos(8, 6));
			var target = Create("victim", new CPos(20, 6), world.Players.First(p => p.InternalName == "Enemy"));
			gi.Trait<GrantConditionOnDeploy>().ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			var order = new Order("Attack", gi, Target.FromActor(target), false);
			foreach (var resolver in gi.TraitsImplementing<IResolveOrder>())
				resolver.ResolveOrder(gi, order);
			for (var i = 0; i < 250; i++)
			{
				world.Tick();
				TestContext.WriteLine($"GUARDIAN-HASH {i} {world.SyncHash()}");
			}
			Assert.That(gi.Trait<GiFacingObserver>().Firings, Is.Not.Empty);
		}

		[Test]
		public void DeployedGuardianDoesNotResumeAttackOnDestroyedTarget()
		{
			var gi = Create("ggi", new CPos(8, 6));
			var target = Create("victim", new CPos(20, 6), world.Players.First(p => p.InternalName == "Enemy"));
			gi.Trait<GrantConditionOnDeploy>().ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			var order = new Order("Attack", gi, Target.FromActor(target), false);
			foreach (var resolver in gi.TraitsImplementing<IResolveOrder>())
				resolver.ResolveOrder(gi, order);
			Tick(2);
			target.Kill(gi);
			Tick(400);
			Assert.That(target.IsDead, Is.True);
			Assert.That(gi.Trait<GiFacingObserver>().Firings, Is.Empty, "A destroyed target must not be attacked during or after handoff.");
		}

		[Test]
		public void DeployedGuardianStopOrderCancelsPendingAttack()
		{
			var gi = Create("ggi", new CPos(8, 6));
			var target = Create("victim", new CPos(20, 6), world.Players.First(p => p.InternalName == "Enemy"));
			var deploy = gi.Trait<GrantConditionOnDeploy>();
			deploy.ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			var attackOrder = new Order("Attack", gi, Target.FromActor(target), false);
			foreach (var resolver in gi.TraitsImplementing<IResolveOrder>())
				resolver.ResolveOrder(gi, attackOrder);
			Tick(2);
			var stopOrder = new Order("Stop", gi, false);
			foreach (var resolver in gi.TraitsImplementing<IResolveOrder>())
				resolver.ResolveOrder(gi, stopOrder);
			Tick(400);
			Assert.That(gi.Trait<GiFacingObserver>().Firings, Is.Empty, "Stop must cancel the pending attack through the state transition.");
		}

		[Test]
		public void DeployedGuardianAttackCanBeReplacedDuringUndeployment()
		{
			var gi = Create("ggi", new CPos(8, 6));
			var target = Create("victim", new CPos(20, 6), world.Players.First(p => p.InternalName == "Enemy"));
			var deploy = gi.Trait<GrantConditionOnDeploy>();
			deploy.ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			gi.TraitsImplementing<AttackBase>().Single(a => !a.IsTraitDisabled)
				.AttackTarget(Target.FromActor(target), AttackSource.Default, false, true, false);
			Tick(2);
			gi.QueueActivity(false, gi.Trait<Mobile>().MoveTo(new CPos(8, 9)));
			Tick(400);
			Assert.That(gi.Trait<GiFacingObserver>().Firings, Is.Empty, "Replacing the attack must not resurrect it after undeployment.");
		}

		[Test]
		public void DeployedGuardianUndeploysBeforeMoving()
		{
			var gi = Create("ggi", new CPos(8, 6));
			var deploy = gi.Trait<GrantConditionOnDeploy>();
			deploy.ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Deployed));
			Assert.That(gi.AcceptsOrder("Move"), Is.True, "The actual order validation must permit a deployed Guardian GI to move.");
			Assert.That(gi.AcceptsOrder("EnterTransport"), Is.False);
			var mobile = gi.Trait<Mobile>();
			var issuer = (IIssueOrder)mobile;
			var target = Target.FromCell(world, new CPos(10, 6));
			var targeter = issuer.Orders.Single(o => o.OrderID == "Move");
			var modifiers = TargetModifiers.None;
			string cursor = null;
			Assert.That(targeter.CanTarget(gi, target, ref modifiers, ref cursor), Is.True);
			Assert.That(cursor, Is.EqualTo(mobile.Info.Cursor), "An automatically undeploying Guardian GI must show an actionable move cursor.");
			var order = issuer.IssueOrder(gi, targeter, target, false);
			Assert.That(order.OrderString, Is.EqualTo("Move"));
			((IResolveOrder)mobile).ResolveOrder(gi, order);
			Tick(100);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Undeployed));
			Assert.That(gi.Location, Is.Not.EqualTo(new CPos(8, 6)));
		}


		[TestCase("chronodisable")]
		[TestCase("parachute")]
		public void DisabledGuardianKeepsBlockedMoveCursor(string condition)
		{
			var gi = Create("ggi", new CPos(8, 6));
			gi.Trait<GrantConditionOnDeploy>().ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			gi.GrantCondition(condition);
			var mobile = gi.Trait<Mobile>();
			Assert.That(mobile.IsTraitPaused, Is.True);
			var issuer = (IIssueOrder)mobile;
			var targeter = issuer.Orders.Single(o => o.OrderID == "Move");
			var target = Target.FromCell(world, new CPos(10, 6));
			var modifiers = TargetModifiers.None;
			string cursor = null;
			Assert.That(targeter.CanTarget(gi, target, ref modifiers, ref cursor), Is.True);
			Assert.That(cursor, Is.EqualTo(mobile.Info.BlockedCursor));
		}

		[Test]
		public void DeploymentAnimationCompletesAndUndeploymentRestoresBody()
		{
			var gi = Create("ggi", new CPos(8, 6));
			var deploy = gi.Trait<GrantConditionOnDeploy>();
			var turret = gi.Trait<WithSpriteTurret>();
			deploy.ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Deployed));
			Assert.That(turret.DefaultAnimation.CurrentSequence.Name, Is.EqualTo("deployed"));
			Assert.That(turret.IsTraitDisabled, Is.False, "Deployed missile body must be visible outside the editor.");
			Assert.That(gi.Trait<WithInfantryBody>().IsTraitDisabled, Is.True);
			deploy.ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Undeployed));
			Assert.That(gi.Trait<WithInfantryBody>().IsTraitDisabled, Is.False);
		}

		[TestCase(false, false)]
		[TestCase(false, true)]
		[TestCase(true, false)]
		[TestCase(true, true)]
		public void ActualGiCombatAndSpriteTraitsTurnBeforeFiringThenRetarget(bool deployed, bool elite)
		{
			var gi = world.CreateActor("ggi", new TypeDictionary { new OwnerInit(owner), new LocationInit(new CPos(8, 6)),
				new FacingInit(new WAngle(512)), new DeployStateInit(deployed ? DeployState.Deployed : DeployState.Undeployed) });
			if (elite) gi.GrantCondition("rank-elite");
			var target = Create("victim", new CPos(8, 4), world.Players.First(p => p.InternalName == "Enemy"));
			var attack = gi.TraitsImplementing<AttackBase>().Single(a => !a.IsTraitDisabled);
			var observer = gi.Trait<GiFacingObserver>();
			Animation animation = deployed ? gi.Trait<WithSpriteTurret>().DefaultAnimation :
				(Animation)typeof(WithInfantryBody).GetField("DefaultAnimation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(gi.Trait<WithInfantryBody>());
			foreach (var cell in new[] { new CPos(8, 4), new CPos(8, 8), new CPos(10, 6), new CPos(6, 6), new CPos(10, 4), new CPos(6, 8), new CPos(10, 8), new CPos(6, 4) })
			{
				target.Trait<Mobile>().SetPosition(target, cell);
				observer.Firings.Clear();
				var desired = (target.CenterPosition - gi.CenterPosition).Yaw;
				attack.AttackTarget(Target.FromActor(target), AttackSource.Default, false, false, false);
				for (var tick = 0; tick < 60 && observer.Firings.Count == 0; tick++)
				{
					var previousFacing = deployed ? gi.Trait<Turreted>().WorldOrientation.Yaw : gi.Trait<IFacing>().Facing;
					world.Tick();
					_ = animation.Image;
					if (observer.Firings.Count != 0)
					{
						Assert.That(previousFacing, Is.EqualTo(desired), "Must already face the new target before the firing tick.");
						Assert.That(((FacingSequence)animation.CurrentSequence).LastFacing, Is.EqualTo(desired), "Rendered firing sprite must use the aiming facing.");
						Assert.That(animation.CurrentSequence.Name, Is.EqualTo(deployed ? "shoot-deployed" : "shoot"));
					}
				}
				Assert.That(observer.Firings, Is.Not.Empty, "GI should fire at the nearby enemy.");
				Assert.That(observer.Firings.All(f => f.Facing == desired), Is.True);
				Assert.That(observer.Firings.All(f => f.Weapon == (deployed ? elite ? "missilelaunchere" : "missilelauncher" : elite ? "guardianm60e" : "guardianm60")), Is.True);
			}
		}
		[Test]
		public void OnlyEliteHealsEveryTwentyFourTicksWithoutDamageCooldown()
		{
			var unit = Create("ggi", new CPos(8, 6));
			var health = unit.Trait<IHealth>();
			unit.InflictDamage(unit, new Damage(40));
			var damaged = health.HP;
			Tick(300);
			Assert.That(health.HP, Is.EqualTo(damaged));
			unit.Trait<GainsExperience>().GiveLevels(1, true);
			Tick(300);
			Assert.That(health.HP, Is.EqualTo(damaged));
			unit.Trait<GainsExperience>().GiveLevels(1, true);
			Tick(1);
			Assert.That(health.HP, Is.EqualTo(damaged + 1));
			Tick(23);
			Assert.That(health.HP, Is.EqualTo(damaged + 1));
			Tick(1);
			Assert.That(health.HP, Is.EqualTo(damaged + 2));
			for (var i = 0; i < 24; i++)
			{
				unit.InflictDamage(unit, new Damage(1));
				Tick(1);
			}
			Assert.That(health.HP, Is.EqualTo(damaged + 3 - 24), "Continuous damage must not suppress elite regeneration.");
			Tick(4000);
			Assert.That(health.HP, Is.EqualTo(health.MaxHP));
		}

		[Test]
		public void HeroesUseOneHealingStreamAtEveryRankAndPreserveTheirDamageCooldown(
			[Values("tany", "boris", "yuripr", "yurix")] string actor, [Values(0, 1, 2)] int rank)
		{
			var unit = Create(actor, new CPos(8, 6));
			if (rank > 0) unit.Trait<GainsExperience>().GiveLevels(rank, true);
			var health = unit.Trait<IHealth>();
			var maximum = actor.StartsWith("yuri", StringComparison.Ordinal) ? 150 : 200;
			Assert.That(health.MaxHP, Is.EqualTo(maximum));
			var damaged = maximum - 100;
			unit.InflictDamage(unit, new Damage(100));
			var cooldown = actor == "boris" ? 0 : 125;
			Tick(cooldown);
			Assert.That(health.HP, Is.EqualTo(damaged + 0), "Tanya/Yuri suppress healing for 125 ticks; Boris retains no cooldown.");
			Tick(1);
			Assert.That(health.HP, Is.EqualTo(damaged + 1), "Exactly one healing stream should be active.");
			var delay = rank == 0 ? 20 : 16;
			Tick(delay - 1);
			Assert.That(health.HP, Is.EqualTo(damaged + 1));
			Tick(1);
			Assert.That(health.HP, Is.EqualTo(damaged + 2));
			if (actor == "boris")
			{
				unit.InflictDamage(unit, new Damage(1));
				Tick(delay);
				Assert.That(health.HP, Is.EqualTo(damaged + 2), "Boris retains his existing regeneration during combat.");
			}
			else
			{
				// Repeated hits reset Tanya/Yuri's new cooldown.
				for (var hit = 0; hit < 8; hit++)
				{
					unit.InflictDamage(unit, new Damage(1));
					Tick(100);
					Assert.That(health.HP, Is.EqualTo(damaged + 1 - hit));
				}
			}
			if (rank < 2) unit.Trait<GainsExperience>().GiveLevels(2 - rank, true);
			Tick(4000);
			Assert.That(health.HP, Is.EqualTo(maximum), "Promotion retains healing without exceeding maximum health.");
		}

		[TestCase(false)]
		[TestCase(true)]
		public void BattleFortressLoadsMissileArmamentAndRestoresRifleOnUnload(bool elite)
		{
			var passenger = Create("ggi", new CPos(8, 6));
			if (elite) passenger.Trait<GainsExperience>().GiveLevels(2, true);
			var carrier = Create("bfrt", new CPos(9, 6));
			Tick(1);
			world.Remove(passenger);
			Assert.That(carrier.Trait<Cargo>().Load(carrier, passenger), Is.True);
			var arms = carrier.Trait<AttackOpenTopped>().Armaments.Where(a => !a.IsTraitDisabled).ToArray();
			Assert.That(arms.Select(a => a.Info.Weapon), Is.EqualTo(new[] { elite ? "MissileLauncherE" : "MissileLauncher" }));
			carrier.Trait<Cargo>().Unload(carrier, passenger);
			Assert.That(carrier.Trait<AttackOpenTopped>().Armaments, Is.Empty);
			var enabled = passenger.TraitsImplementing<Armament>().Where(a => !a.IsTraitDisabled).ToArray();
			Assert.That(enabled.Select(a => a.Info.Weapon), Is.EqualTo(new[] { elite ? "GuardianM60E" : "GuardianM60" }));
			world.Add(passenger);
		}

		[Test]
		public void ImportedMapResourceDensitySurvivesAtSparsePatchEdges()
		{
			var resources = world.WorldActor.Trait<IResourceLayer>();
			Assert.That(resources.GetResource(new CPos(2, 2)).Density, Is.EqualTo(11));
			Assert.That(resources.GetResource(new CPos(3, 2)).Density, Is.EqualTo(5));
			Assert.That(resources.GetResource(new CPos(4, 2)).Density, Is.EqualTo(8));
			Assert.That(resources.RemoveResource("Ore", new CPos(2, 2)), Is.EqualTo(1));
			Assert.That(resources.GetResource(new CPos(2, 2)).Density, Is.EqualTo(10));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void IfvUsesGuardianMissileOnlyWhileGuardianIsInside(bool elite)
		{
			var passenger = Create("ggi", new CPos(8, 6));
			var ifv = Create("fv", new CPos(9, 6));
			if (elite) ifv.GrantCondition("rank-elite");
			Tick(1);
			world.Remove(passenger);
			Assert.That(ifv.Trait<Cargo>().Load(ifv, passenger), Is.True);
			Assert.That(ifv.TraitsImplementing<Armament>().Where(a => !a.IsTraitDisabled).Select(a => a.Info.Weapon),
				Is.EqualTo(new[] { "CRMissileLauncher" }));
			ifv.Trait<Cargo>().Unload(ifv, passenger);
			Assert.That(ifv.TraitsImplementing<Armament>().Where(a => !a.IsTraitDisabled).Select(a => a.Info.Weapon),
				Is.EqualTo(new[] { elite ? "IFVHoverMissileE" : "IFVHoverMissile" }));
			world.Add(passenger);
		}

		[Test]
		public void DeploymentPreventsCrushingAndUndeploymentRestoresIt()
		{
			var unit = Create("ggi", new CPos(8, 6));
			var crusher = Create("victim", new CPos(8, 4), world.Players.First(p => p.InternalName == "Enemy"));
			var crush = unit.Trait<ICrushable>();
			var classes = new BitSet<CrushClass>("infantry");
			Assert.That(crush.CrushableBy(unit, crusher, classes), Is.True);
			unit.Trait<GrantConditionOnDeploy>().ResolveOrder(unit, new Order("GrantConditionOnDeploy", unit, false));
			Tick(30);
			Assert.That(crush.CrushableBy(unit, crusher, classes), Is.False);
			unit.Trait<GrantConditionOnDeploy>().ResolveOrder(unit, new Order("GrantConditionOnDeploy", unit, false));
			Tick(30);
			Assert.That(crush.CrushableBy(unit, crusher, classes), Is.True);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RetailAndBaseFallbackSequenceFramesDecodeWithoutRendering(bool useYuri)
		{
			var assetDirectory = Environment.GetEnvironmentVariable("NUKEHOUR_RETAIL_AUDIT_DIRECTORY");
			if (string.IsNullOrEmpty(assetDirectory))
				Assert.Ignore("Optional local retail asset audit; no retail pixels are stored in the repository.");
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var nodes = MiniYaml.Merge(new IReadOnlyCollection<MiniYamlNode>[] {
				MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/sequences/defaults.yaml")),
				MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/sequences/allied-infantry.yaml")) });
			var guardian = nodes.Single(n => n.Key == "ggi");
			// Separate hit/death effects use shared base assets. Audit all character-owned frames here.
			guardian = guardian.WithValue(guardian.Value.WithNodes(guardian.Value.Nodes.Where(n =>
				!new[] { "die4", "die5", "die6", "mindcontrol" }.Contains(n.Key))));
			guardian = OpenRA.Mods.RA2.Graphics.Ra2SpriteSequenceLoader.PrepareGuardianSequences(guardian, useYuri, useYuri);
			var files = new OpenRA.FileSystem.FileSystem("retail-audit", new Dictionary<string, Manifest>(), Array.Empty<IPackageLoader>());
			files.Mount(new Folder(assetDirectory));
			using var cache = new SpriteCache(files, new ISpriteLoader[] { new OpenRA.Mods.Common.SpriteLoaders.ShpTSLoader() }, 2048, 2048);
			ISpriteSequenceLoader loader = new OpenRA.Mods.Common.Graphics.TilesetSpecificSpriteSequenceLoader(mod);
			var sequences = loader.ParseSequences(mod, "TEST", cache, guardian);
			var reservations = (System.Collections.IDictionary)typeof(SpriteCache).GetField("spriteReservations", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(cache);
			var tokens = reservations.Keys.Cast<int>().ToArray();
			Assert.That(sequences.Keys, Does.Contain("shoot-deployed"));
			Assert.That(tokens.Length, Is.GreaterThan(10));
			Assert.DoesNotThrow(() => cache.ValidateReservationAssets(tokens));
			files.UnmountAll();
		}

		[Test]
		public void RealGuardianWeaponsHaveRetailDamageRangeAndAirGroundTargeting()
		{
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var nodes = MiniYaml.Merge(new IReadOnlyCollection<MiniYamlNode>[] {
				MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/weapons/defaults.yaml")),
				MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/weapons/missiles.yaml")),
				MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/weapons/mgs.yaml")) });
			foreach (var pair in new[] { ("IFVHoverMissile", "HoverMissile"), ("IFVHoverMissileE", "HoverMissileE") })
			{
				var adjusted = new WeaponInfo(nodes.Single(n => n.Key == pair.Item1).Value);
				var original = new WeaponInfo(nodes.Single(n => n.Key == pair.Item2).Value);
				Assert.That(adjusted.ReloadDelay, Is.EqualTo(40));
				Assert.That(original.ReloadDelay, Is.EqualTo(50), "Shared outpost weapon must keep its cadence.");
				Assert.That(adjusted.Burst, Is.EqualTo(original.Burst));
				Assert.That(adjusted.Range, Is.EqualTo(original.Range));
				Assert.That(adjusted.Warheads.OfType<OpenRA.Mods.Common.Warheads.SpreadDamageWarhead>().Single().Damage,
					Is.EqualTo(original.Warheads.OfType<OpenRA.Mods.Common.Warheads.SpreadDamageWarhead>().Single().Damage));
			}
			foreach (var name in new[] { "GuardianM60", "GuardianM60E" })
				Assert.That(new WeaponInfo(nodes.Single(n => n.Key == name).Value).ReloadDelay, Is.EqualTo(16));
			foreach (var item in new[] { ("MissileLauncher", 40, 40, 1), ("MissileLauncherE", 50, 20, 1), ("CRMissileLauncher", 30, 40, 2) })
			{
				var weapon = new WeaponInfo(nodes.Single(n => n.Key == item.Item1).Value);
				Assert.That(weapon.Range.Length, Is.EqualTo(8192));
				Assert.That(weapon.MinRange.Length, Is.EqualTo(1024));
				Assert.That(weapon.ReloadDelay, Is.EqualTo(item.Item3));
				Assert.That(weapon.Burst, Is.EqualTo(item.Item4));
				Assert.That(weapon.ValidTargets.Overlaps(new BitSet<TargetableType>("Air")), Is.True);
				Assert.That(weapon.ValidTargets.Overlaps(new BitSet<TargetableType>("Ground")), Is.True);
				Assert.That(weapon.Warheads.OfType<OpenRA.Mods.Common.Warheads.SpreadDamageWarhead>().Single().Damage, Is.EqualTo(item.Item2));
			}
		}

		[Test]
		public void GuardianMissileProximityImpactRetainsRetailDamageAgainstEveryArmor(
			[Values("MissileLauncher", "MissileLauncherE", "CRMissileLauncher")] string weaponName,
			[Values(0, 200, 298)] int proximityOffset, [Values(100, 110)] int firepower)
		{
			var nodes = Ra2TestRules.LoadWeapons();
			var yaml = nodes.Single(n => n.Key == weaponName).Value;
			yaml = yaml.WithNodes(yaml.Nodes.Where(n => n.Key == "Warhead@1Dam"));
			var weapon = new WeaponInfo(yaml);
			foreach (var warhead in weapon.Warheads.OfType<IRulesetLoaded<WeaponInfo>>())
				warhead.RulesetLoaded(world.Map.Rules, weapon);
			var shooter = Create("ggi", new CPos(8, 6));
			// GUARDWH retail armor order and percentages; proximity detonation must not
			// introduce an additional damage penalty before these armor multipliers.
			foreach (var armor in new[] { ("None", 20), ("Flak", 20), ("Plate", 20), ("Light", 100),
				("Medium", 50), ("Heavy", 100), ("Wood", 10), ("Steel", 10), ("Concrete", 10), ("Drone", 100), ("Rocket", 100) })
			{
				var victim = Create("victim" + armor.Item1.ToLowerInvariant(), new CPos(8, 3),
					world.Players.First(p => p.InternalName == "Enemy"));
				// ActorMap commits newly created spatial entries at the tick boundary.
				Tick(1);
				var impact = victim.CenterPosition + new WVec(proximityOffset, 0, 0);
				weapon.Impact(Target.FromPos(impact), new WarheadArgs {
					SourceActor = shooter, ImpactPosition = impact, DamageModifiers = new[] { firepower } });
				var raw = weaponName == "MissileLauncherE" ? 50 : weaponName == "CRMissileLauncher" ? 30 : 40;
				var expected = OpenRA.Mods.Common.Util.ApplyPercentageModifiers(raw, new[] { firepower, armor.Item2 });
				Assert.That(10000 - victim.Trait<IHealth>().HP, Is.EqualTo(expected),
					$"{weaponName} vs {armor.Item1}, offset {proximityOffset}, firepower {firepower}%");
				world.Remove(victim);
			}
		}

		[Test]
		public void RealGuardianMissileTravelsAndDamagesGroundOrAirTarget(
			[Values("MissileLauncher", "MissileLauncherE", "CRMissileLauncher")] string weaponName,
			[Values] bool airborne, [Values(1, 4, 8)] int distance)
		{
			var nodes = Ra2TestRules.LoadWeapons();
			var yaml = nodes.Single(n => n.Key == weaponName).Value;
			// Retain the real missile trajectory and damage, omitting only sprite/sound effects.
			yaml = yaml.WithNodes(yaml.Nodes.Where(n => n.Key != "Report" && (!n.Key.StartsWith("Warhead@") || n.Key == "Warhead@1Dam")));
			var projectile = yaml.NodeWithKey("Projectile");
			projectile = projectile.WithValue(projectile.Value.WithNodes(projectile.Value.Nodes
				.Where(n => n.Key != "Image" && n.Key != "TrailImage" && n.Key != "ContrailLength")
				.Append(new MiniYamlNode("ContrailLength", "0"))));
			yaml = yaml.WithNodes(yaml.Nodes.Where(n => n.Key != "Projectile").Append(projectile));
			var weapon = new WeaponInfo(yaml);
			foreach (var warhead in weapon.Warheads.OfType<IRulesetLoaded<WeaponInfo>>())
				warhead.RulesetLoaded(world.Map.Rules, weapon);
			var shooter = Create("ggi", new CPos(8, 10));
			var victim = Create(airborne ? "victimair" : "victim", new CPos(8, 10 - distance), world.Players.First(p => p.InternalName == "Enemy"));
			if (airborne) victim.Trait<Mobile>().SetCenterPosition(victim, victim.CenterPosition + new WVec(0, 0, 2048));
			var source = shooter.CenterPosition + new WVec(0, 0, 360);
			var target = Target.FromActor(victim);
			var missile = weapon.Projectile.Create(new ProjectileArgs {
				Weapon = weapon, SourceActor = shooter, Source = source, CurrentSource = () => source,
				Facing = (victim.CenterPosition - source).Yaw, CurrentMuzzleFacing = () => (victim.CenterPosition - source).Yaw,
				GuidedTarget = target, PassiveTarget = victim.CenterPosition,
				DamageModifiers = Array.Empty<int>(), InaccuracyModifiers = Array.Empty<int>(), RangeModifiers = Array.Empty<int>() });
			world.Add(missile);
			Tick(100);
			var expectedDamage = weaponName == "MissileLauncherE" ? 50 : weaponName == "CRMissileLauncher" ? 30 : 40;
			Assert.That(victim.Trait<IHealth>().HP, Is.EqualTo(10000 - expectedDamage),
				$"{weaponName} must inflict full damage on the {(airborne ? "air" : "ground")} target at {distance} cells.");
		}

		[Test]
		public void ElevatedGuardianMissileTravelsAndDamagesGroundOrAirTarget(
			[Values("MissileLauncher", "MissileLauncherE", "CRMissileLauncher")] string weaponName,
			[Values] bool airborne, [Values(1, 4, 8)] int distance)
		{
			var nodes = Ra2TestRules.LoadWeapons();
			var yaml = nodes.Single(n => n.Key == weaponName).Value;
			// Retain the real missile trajectory and damage, omitting only sprite/sound effects.
			yaml = yaml.WithNodes(yaml.Nodes.Where(n => n.Key != "Report" && (!n.Key.StartsWith("Warhead@") || n.Key == "Warhead@1Dam")));
			var projectile = yaml.NodeWithKey("Projectile");
			projectile = projectile.WithValue(projectile.Value.WithNodes(projectile.Value.Nodes
				.Where(n => n.Key != "Image" && n.Key != "TrailImage" && n.Key != "ContrailLength")
				.Append(new MiniYamlNode("ContrailLength", "0"))));
			yaml = yaml.WithNodes(yaml.Nodes.Where(n => n.Key != "Projectile").Append(projectile));
			var weapon = new WeaponInfo(yaml);
			foreach (var warhead in weapon.Warheads.OfType<IRulesetLoaded<WeaponInfo>>())
				warhead.RulesetLoaded(world.Map.Rules, weapon);
			Assert.That(world.Map.Grid.Type, Is.EqualTo(MapGridType.RectangularIsometric));
			var shooter = Create("ggi", new CPos(20, 0));
			var victim = Create(airborne ? "victimair" : "victim", new CPos(20, 0), world.Players.First(p => p.InternalName == "Enemy"));
			victim.Trait<Mobile>().SetCenterPosition(victim, shooter.CenterPosition + new WVec(distance * 1024, 0, airborne ? 3072 : 0));
			var source = shooter.CenterPosition + new WVec(0, 0, 360);
			var target = Target.FromActor(victim);
			var missile = weapon.Projectile.Create(new ProjectileArgs {
				Weapon = weapon, SourceActor = shooter, Source = source, CurrentSource = () => source,
				Facing = (victim.CenterPosition - source).Yaw, CurrentMuzzleFacing = () => (victim.CenterPosition - source).Yaw,
				GuidedTarget = target, PassiveTarget = victim.CenterPosition,
				DamageModifiers = Array.Empty<int>(), InaccuracyModifiers = Array.Empty<int>(), RangeModifiers = Array.Empty<int>() });
			world.Add(missile);
			Tick(100);
			var expectedDamage = weaponName == "MissileLauncherE" ? 50 : weaponName == "CRMissileLauncher" ? 30 : 40;
			Assert.That(victim.Trait<IHealth>().HP, Is.EqualTo(10000 - expectedDamage),
				$"{weaponName} must inflict full damage on the {(airborne ? "air" : "ground")} target at {distance} cells.");
		}

	}

}
