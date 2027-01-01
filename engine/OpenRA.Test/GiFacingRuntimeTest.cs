using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Activities;
using OpenRA.Graphics;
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
	// Real combat/render traits are loaded from the current e1 rules. Only sprite pixels
	// and damage weapons are replaced to keep this regression independent of licensed assets.
	[TestFixture, NonParallelizable]
	public class GiFacingRuntimeTest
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
			directory = Path.Combine(Path.GetTempPath(), "gi-facing-" + Guid.NewGuid().ToString("N"));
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
			var gi = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/allied-infantry.yaml"))
				.Single(n => n.Key == "e1");
			var combatTraits = new HashSet<string> { "AttackFrontal", "AttackTurreted@deployed", "Armament@primary", "Armament@elite",
				"Armament@deployed", "Armament@elite-deployed", "WithInfantryBody", "GrantConditionOnDeploy", "Turreted",
				"WithSpriteTurret", "WithTurretDeployAnimation", "WithTurretAttackAnimation", "WithTurretAttackAnimation@elite" };
			var combat = new MiniYamlNode("e1", new MiniYaml(null, gi.Value.Nodes.Where(n => combatTraits.Contains(n.Key))));
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), @"World:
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
" + new[] { combat }.WriteToString() + @"
	Inherits: ^Unit
	RenderSprites:
	WithInfantryBody:
		StandSequences: stand
		IdleSequences:
	GiFacingObserver:
");
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), string.Join("", new[] { "M60", "M60E", "para", "paraE" }.Select(name => name + @":
	ReloadDelay: 5
	Range: 5c0
	ValidTargets: Ground
	Projectile: InstantHit
	Warhead@Damage: TargetDamage
		Damage: 1
		ValidTargets: Ground
")));
			using var manifestCheck = new Manifest("gi-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["gi-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "gi-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "gi-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
			var sequences = new Dictionary<string, ISpriteSequence>();
			foreach (var name in new[] { "stand", "run", "shoot", "deployed", "deploy", "undeploy", "shoot-deployed" })
				sequences.Add(name, new FacingSequence { Name = name });
			typeof(SequenceSet).GetField("images", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(world.Map.Sequences,
				new Dictionary<string, IReadOnlyDictionary<string, ISpriteSequence>> { { "e1", sequences } });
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
		public void DeploymentAnimationCompletesAndUndeploymentRestoresBody()
		{
			var gi = Create("e1", new CPos(8, 6));
			var deploy = gi.Trait<GrantConditionOnDeploy>();
			var turret = gi.Trait<WithSpriteTurret>();
			deploy.ResolveOrder(gi, new Order("GrantConditionOnDeploy", gi, false));
			Tick(30);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Deployed));
			Assert.That(turret.DefaultAnimation.CurrentSequence.Name, Is.EqualTo("deployed"));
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
			var gi = world.CreateActor("e1", new TypeDictionary { new OwnerInit(owner), new LocationInit(new CPos(8, 6)),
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
				Assert.That(observer.Firings.All(f => f.Weapon == (deployed ? elite ? "parae" : "para" : elite ? "m60e" : "m60")), Is.True);
			}
		}
	}

	public sealed class GiFacingObserverInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) => new GiFacingObserver();
	}

	public sealed class GiFacingObserver : INotifyAttack
	{
		public readonly List<(int Tick, WAngle Facing, string Weapon)> Firings = new();
		public void PreparingAttack(Actor self, in Target target, Armament armament, Barrel barrel) { }
		public void Attacking(Actor self, in Target target, Armament armament, Barrel barrel)
		{
			var facing = armament.Info.Turret == "deploy" ? self.Trait<Turreted>().WorldOrientation.Yaw : self.Trait<IFacing>().Facing;
			Firings.Add((self.World.WorldTick, facing, armament.Info.Weapon.ToLowerInvariant()));
		}
	}
}
