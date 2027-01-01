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
using OpenRA.Support;
using OpenRA.Traits;
namespace OpenRA.Test
{
	// One continuous world: source AI builds, mines and produces; fixture-directed
	// attack orders then run source combat and conquest victory without direct damage.
	public class RepublicFullMatchScenario
	{
		string directory;
		Ruleset sourceRules;
		ModData mod;
		World world;
		Sound oldSound;
		ModData oldMod;
		OrderManager oldOrders;
		Player owner;
		OrderManager scenarioOrders;

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(Size size, WindowMode mode, float scale, int vertices, int indices, int display, GLProfile profile) => throw new NotSupportedException();
			public ISoundEngine CreateSound(string device) => new OpenRA.Platforms.Default.DummySoundEngine();
			public IHapticEngine CreateHaptics() => new NullHapticEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		
		static MiniYaml SerializeTrait(TraitInfo trait)
		{
			var yaml = OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(trait);
			if (trait is BuildingInfo building)
			{
				var footprint = string.Concat(Enumerable.Range(0, building.Dimensions.Y).SelectMany(y => Enumerable.Range(0, building.Dimensions.X)
					.Select(x => building.Footprint.TryGetValue(new CVec(x, y), out var cell) ? (char)cell : '_')));
				return yaml.WithNodes(yaml.Nodes.Where(n => n.Key != "Footprint").Append(new MiniYamlNode("Footprint", footprint)));
			}
			return yaml;
		}

		public static void Run(Ruleset rules)
		{
			var scenario = new RepublicFullMatchScenario { sourceRules = rules };
			try
			{
				scenario.SetUp();
				scenario.Verify();
			}
			finally { scenario.TearDown(); }
		}
		void Verify()
		{
			var enemy = world.Players.Single(p => p.InternalName == "Enemy");
			var enemyBase = Create("republic-cacnst", new CPos(52, 28), enemy);
			var mcv = Create("republic-cmcv", new CPos(24, 28));
			Assert.That(world.Actors.Count(a => a.Owner == owner), Is.EqualTo(2), "China starts with its player actor and MCV only.");
			mcv.Trait<Transforms>().ResolveOrder(mcv, new Order("DeployTransform", mcv, false));
			TickUntil(() => world.Actors.Any(a => a.Owner == owner && a.Info.Name == "republic-cacnst"), 200, "MCV deployment");
			Assert.That(mcv.IsInWorld, Is.False, "The source MCV must transform, rather than leave a duplicate unit.");
			Assert.That(owner.WinState, Is.EqualTo(WinState.Undefined));
			Assert.That(enemy.WinState, Is.EqualTo(WinState.Undefined));

			var resourceLayer = world.WorldActor.Trait<IResourceLayer>();
			foreach (var x in Enumerable.Range(12, 6))
				foreach (var y in Enumerable.Range(20, 6))
					resourceLayer.AddResource("Ore", new CPos(x, y), 100);
			var resources = owner.PlayerActor.Trait<PlayerResources>();
			var startCash = resources.Cash;
			var earnedBefore = resources.Earned;
			var bot = owner.PlayerActor.TraitsImplementing<ModularBot>().Single();
			foreach (var module in owner.PlayerActor.TraitsImplementing<IBotTick>().OfType<object>())
			{
				var info = module.GetType().GetField("Info").GetValue(module) as ConditionalTraitInfo;
				if (info?.RequiresCondition != null)
					foreach (var condition in info.RequiresCondition.Variables)
						owner.PlayerActor.GrantCondition(condition);
			}
			bot.Activate(owner);
			var required = new[] { "republic-capowr", "republic-carefn", "republic-cahand", "republic-caweap" };
			TickUntil(() => required.All(n => world.Actors.Any(a => a.Owner == owner && a.Info.Name == n)) &&
				resources.Earned > earnedBefore && ProducedArmy().Any(), 15000, "autonomous Chinese construction, mining and army production");
			Assert.That(resources.Cash, Is.LessThan(startCash + resources.Earned - earnedBefore), "AI must pay for construction and unit production.");
			Assert.That(resources.Earned - earnedBefore, Is.GreaterThan(0), "Real source harvesters must deliver ore and generate income in this same world.");
			Assert.That(world.Actors.Any(a => a.Owner == owner && a.Info.HasTraitInfo<HarvesterInfo>()), Is.True);
			Console.WriteLine($"Republic full match economy tick={world.WorldTick}: buildings={string.Join(",", required)} cash={resources.Cash} mined={resources.Earned - earnedBefore} army={ProducedArmy().Count()}");

			var beforeHP = enemyBase.Trait<IHealth>().HP;
			var issued = new HashSet<uint>();
			for (var tick = 0; tick < 15000 && !enemyBase.IsDead; tick++)
			{
				// All attackers were produced by the genuine source UnitBuilder/Production queue.
				// Issue a normal attack once per new soldier, then allow Attack/Armament/projectile
				// activities to move, reload, fire and kill through their ordinary simulation.
				foreach (var soldier in ProducedArmy().Where(a => !issued.Contains(a.ActorID)))
				{
					var attack = soldier.TraitsImplementing<AttackBase>().FirstOrDefault(a => !a.IsTraitDisabled);
					if (attack == null) continue;
					attack.AttackTarget(Target.FromActor(enemyBase), AttackSource.Default, false, true);
					issued.Add(soldier.ActorID);
				}
				Tick(1);
			}
			Assert.That(issued, Is.Not.Empty, "At least one AI-produced unit must perform a normal attack.");
			Assert.That(enemyBase.IsDead, Is.True, $"Continuous real attacks must destroy the {beforeHP} HP enemy base.");
			TickUntil(() => enemy.WinState == WinState.Lost && owner.WinState == WinState.Won, 100, "conquest victory");
			Console.WriteLine($"Republic full match victory tick={world.WorldTick}: deployed MCV, autonomous buildings, mined={resources.Earned - earnedBefore}, attacking units={issued.Count}, enemy={enemy.WinState}, China={owner.WinState}");
		}

		IEnumerable<Actor> ProducedArmy() => world.Actors.Where(a => a.Owner == owner && !a.IsDead &&
			(a.Info.Name == "republic-pla" || a.Info.Name == "republic-ltnk"));

		void TickUntil(Func<bool> reached, int limit, string milestone)
		{
			for (var i = 0; i < limit && !reached(); i++) Tick(1);
			if (!reached())
			{
				Console.WriteLine("Republic full match missing " + milestone + ": " + string.Join(",", world.Actors.Where(a => a.Owner == owner).Select(a => a.Info.Name)));
				Console.WriteLine("Republic full match harvesters: " + string.Join("; ", world.Actors.Where(a => a.Owner == owner && a.Info.HasTraitInfo<HarvesterInfo>())
					.Select(a => a.Info.Name + "@" + a.Location + " " + string.Join(" -> ", a.CurrentActivity?.DebugLabelComponents() ?? Array.Empty<string>()))));
			}
			Assert.That(reached(), Is.True, "Bounded continuous match must reach " + milestone + ".");
		}
		static MiniYamlNode WeaponNode(string name, WeaponInfo weapon)
		{
			var fields = OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(weapon).Nodes
				.Where(n => n.Key != "Projectile" && n.Key != "Warheads" && n.Key != "Report" && n.Key != "StartBurstReport" && n.Key != "AfterFireSound").ToList();
			if (weapon.Projectile != null)
			{
				var visual = new[] { "Image", "TrailImage", "ContrailLength", "BounceSound", "LaunchSounds" };
				var projectile = OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(weapon.Projectile).Nodes.Where(n => !visual.Contains(n.Key)).ToList();
				if (weapon.Projectile is OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo) projectile.Add(new MiniYamlNode("Image", ""));
				fields.Add(new MiniYamlNode("Projectile", new MiniYaml(weapon.Projectile.GetType().Name[..^4], projectile)));
			}
			for (var i = 0; i < weapon.Warheads.Count; i++)
			{
				var warhead = weapon.Warheads[i];
				// CreateEffect and LeaveSmudge need pixels; keep every gameplay warhead.
				if (warhead.GetType().Name is "CreateEffectWarhead" or "LeaveSmudgeWarhead") continue;
				fields.Add(new MiniYamlNode("Warhead@" + i, new MiniYaml(warhead.GetType().Name[..^7],
					OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(warhead).Nodes)));
			}
			return new MiniYamlNode(name, new MiniYaml(null, fields));
		}
		public void SetUp()
		{
			world = null; mod = null;
			Game.InitializeSettings(Arguments.Empty);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData; oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound) { DisableAllSounds = true };
			directory = Path.Combine(Path.GetTempPath(), "robot-exit-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "republic-full-match-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.Cnc.Activities.Teleport).Assembly, typeof(AffectedByTemporalInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Robot factory exit test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$republic-full-match-test: test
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
			var actorNodes = new List<MiniYamlNode>();
			var wanted = new[] { "BuildableInfo", "ValuedInfo", "HealthInfo", "BuildingInfo", "MobileInfo", "TransformsInfo", "ExitInfo", "ProductionInfo", "RallyPointInfo", "PowerInfo", "GrantConditionOnPowerStateInfo", "ProvidesPrerequisiteInfo", "GivesBuildableAreaInfo", "RequiresBuildableAreaInfo", "BaseProviderInfo", "TargetableInfo", "HarvesterInfo", "DockClientManagerInfo", "DockHostInfo", "StoresResourcesInfo", "StoresPlayerResourcesInfo", "FreeActorInfo", "MustBeDestroyedInfo", "ArmorInfo", "PortableChronoInfo", "GrantConditionOnDeployInfo" };
			foreach (var name in sourceRules.Actors.Keys.Where(n => n.StartsWith("republic-") && !n.StartsWith("republic-^")))
			{
				var nodes = sourceRules.Actors[name].TraitInfos<TraitInfo>().Where(t => wanted.Contains(t.GetType().Name) || ((name == "republic-pla" || name == "republic-ltnk") &&
					new[] { "AttackFrontalInfo", "AttackTurretedInfo", "TurretedInfo", "ArmamentInfo", "GainsExperienceInfo", "FirepowerMultiplierInfo", "ReloadDelayMultiplierInfo" }.Contains(t.GetType().Name)))
					.Select(t => new MiniYamlNode(t.GetType().Name[..^4] + (t.InstanceName == null ? "" : "@" + t.InstanceName), SerializeTrait(t))).ToList();
				for (var i = 0; i < nodes.Count; i++)
					if (nodes[i].Key == "RallyPoint") nodes[i] = nodes[i].WithValue(nodes[i].Value.WithNodes(nodes[i].Value.Nodes.Where(n => n.Key != "Image").Append(new MiniYamlNode("Image", ""))));
				var presentation = new[] { "MuzzleSequence", "DeploySounds", "UndeploySounds", "LevelUpImage", "LevelUpNotification", "LevelUpTextNotification" };
				nodes = nodes.Select(n => n.WithValue(n.Value.WithNodes(n.Value.Nodes.Where(f => !presentation.Contains(f.Key))))).ToList();
				if (sourceRules.Actors[name].HasTraitInfo<RefineryInfo>())
				{
					RepublicHeadlessRefineryInfo.Source = sourceRules.Actors[name].TraitInfo<RefineryInfo>();
					nodes.Add(new MiniYamlNode("RepublicHeadlessRefinery", new MiniYaml(null)));
				}
				nodes.Add(new MiniYamlNode("HitShape", new MiniYaml(null)));
				nodes.Add(new MiniYamlNode("AlwaysVisible", new MiniYaml(null)));
				nodes.Add(new MiniYamlNode("BodyOrientation", new MiniYaml(null, new[] { new MiniYamlNode("QuantizedFacings", "1") })));
				actorNodes.Add(new MiniYamlNode(name, new MiniYaml(null, nodes)));
			}

			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), @"World:
	ActorMap:
	ScreenMap:
	Selection:
	ControlGroups:
	CreateMapPlayers:
	Faction:
		Name: Test
		InternalName: cuba
	Locomotor:
		Name: amphibious
		TerrainSpeeds:
			Clear: 100
			Water: 100
	PathFinder:
	BuildingInfluence:
	ResourceClaimLayer:
	ResourceLayer:
		ResourceTypes:
			Ore:
				ResourceIndex: 1
				TerrainType: Clear
				AllowedTerrainTypes: Clear
				MaxDensity: 100
	MapOptions:
Player:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
	TechTree:
	PlaceBuilding:
	GrantConditionOnPrerequisiteManager:
	DeveloperMode:
	PlayerResources:
		DefaultCash: 100000
		SelectableCash: 100000
		ResourceValues:
			Ore: 25
	PowerManager:
	ClassicProductionQueue@Vehicle:
		Type: Vehicle
	ClassicProductionQueue@Infantry:
		Type: Infantry
	ClassicProductionQueue@Building:
		Type: Building
^Unit:
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 1000
	Valued:
		Cost: 3000
	Mobile:
		Locomotor: amphibious
		Speed: 128
^Building:
	AlwaysVisible:
	HitShape:
	BodyOrientation:
		QuantizedFacings: 1
	Health:
		HP: 1000
	Building:
		Footprint: x
ordinary:
	Inherits: ^Unit
	GainsExperience:
		Conditions:
			100: rank-veteran
			200: rank-elite
	Mobile:
		PauseOnCondition: chronodisable
" + actorNodes.WriteToString());
			var fixtureRules = MiniYaml.FromFile(Path.Combine(modPath, "rules.yaml"));
			// Exercise canonical water/shore locomotion instead of a fixture-only approximation.
			var amphibious = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/world.yaml"))
				.Single(n => n.Key == "^BaseWorld").Value.Nodes.Single(n => n.Key == "Locomotor@AMPHIBIOUS");
			fixtureRules = fixtureRules.Select(n => n.Key == "World" ? n.WithValue(n.Value.WithNodes(
				n.Value.Nodes.Where(t => t.Key != "Locomotor").Concat(MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/world.yaml")).Single(a => a.Key == "^BaseWorld").Value.Nodes.Where(t => t.Key.StartsWith("Locomotor@"))))) : n).ToList();
			var radius = sourceRules.Actors["world"].TraitInfoOrDefault<MapBuildRadiusInfo>();
			if (radius != null)
				fixtureRules = fixtureRules.Select(n => n.Key == "World" ? n.WithValue(n.Value.WithNodes(
					n.Value.Nodes.Append(new MiniYamlNode("MapBuildRadius", SerializeTrait(radius))))) : n).ToList();

			var techProviders = sourceRules.Actors["player"].TraitInfos<TraitInfo>().Where(t => t.GetType().Name is "ProvidesPrerequisiteInfo" or "PlayerProvidesPrerequisiteInfo" or "ProvidesTechPrerequisiteInfo")
				.Select(t => new MiniYamlNode(t.GetType().Name[..^4] + (t.InstanceName == null ? "" : "@" + t.InstanceName), OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(t)));
			fixtureRules = fixtureRules.Select(n => n.Key == "Player" ? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Concat(techProviders))) : n).ToList();

			var sourcePlayer = sourceRules.Actors["player"];
			var builder = sourcePlayer.TraitInfos<BaseBuilderBotModuleInfo>()
				.FirstOrDefault(t => t.InstanceName == "test") ?? sourcePlayer.TraitInfos<BaseBuilderBotModuleInfo>().First();
			var units = sourcePlayer.TraitInfos<UnitBuilderBotModuleInfo>()
				.FirstOrDefault(t => t.InstanceName == builder.InstanceName) ?? sourcePlayer.TraitInfos<UnitBuilderBotModuleInfo>().First();
			var sourceQueues = sourcePlayer.TraitInfos<ProductionQueueInfo>()
				.Select(t => new MiniYamlNode(t.GetType().Name[..^4] + (t.InstanceName == null ? "" : "@" + t.InstanceName), SerializeTrait(t)));
			var harvest = sourcePlayer.TraitInfos<HarvesterBotModuleInfo>().FirstOrDefault(t => t.InstanceName == builder.InstanceName) ?? sourcePlayer.TraitInfos<HarvesterBotModuleInfo>().First();
			var aiNodes = new[] {
				new MiniYamlNode("ModularBot", SerializeTrait(sourcePlayer.TraitInfos<ModularBotInfo>().First(t => t.Type == "test"))),
				new MiniYamlNode("BaseBuilderBotModule", SerializeTrait(builder)),
				new MiniYamlNode("UnitBuilderBotModule", SerializeTrait(units)),
				new MiniYamlNode("HarvesterBotModule", SerializeTrait(harvest)) };
			fixtureRules = fixtureRules.Select(n => n.Key == "Player" ? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Where(t => !t.Key.StartsWith("ClassicProductionQueue@")).Concat(sourceQueues).Concat(aiNodes))) : n).ToList();

			var victory = sourcePlayer.TraitInfos<TraitInfo>().Where(t => t is MissionObjectivesInfo or ConquestVictoryConditionsInfo)
				.Select(t => new MiniYamlNode(t.GetType().Name[..^4], t is ConquestVictoryConditionsInfo
					? SerializeTrait(t).WithNodes(SerializeTrait(t).Nodes.Where(n => n.Key != "SuppressNotifications").Append(new MiniYamlNode("SuppressNotifications", "true"))) : SerializeTrait(t)));
			fixtureRules = fixtureRules.Select(n => n.Key == "Player" ? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Concat(victory))) : n).ToList();
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), fixtureRules.WriteToString());
			var weapons = new[] { "republic-pla", "republic-ltnk" }.SelectMany(n => sourceRules.Actors[n].TraitInfos<ArmamentInfo>())
				.Select(a => a.Weapon.ToLowerInvariant()).Distinct().Select(n => WeaponNode(n, sourceRules.Weapons[n])).ToList();
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), weapons.WriteToString());
			using var manifestCheck = new Manifest("republic-full-match-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["republic-full-match-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 64, 64))
			{
				map.RequiresMod = "republic-full-match-test";
				map.SetBounds(new PPos(1, 1), new PPos(62, 62));
				
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: cuba\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: cuba\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: cuba\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "republic-full-match-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			scenarioOrders = orders;
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var actor in new[] { world.WorldActor }.Concat(world.Players.Select(p => p.PlayerActor)))
				foreach (var trait in actor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			// Renderer-free worlds still need a shroud observer: Shroud.Tick skips
			// resolved-cell updates when OnShroudChanged has no subscribers.
			foreach (var player in world.Players)
			{
				player.Shroud.OnShroudChanged += _ => { };
				player.Shroud.ExploreAll();
			}
			owner = world.Players.First(p => p.InternalName == "Owner");
		}

				public void TearDown()
		{
			world?.Dispose(); mod?.Dispose(); Game.Sound?.Dispose(); Game.Sound = oldSound; Game.ModData = oldMod;
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, oldOrders);
			if (directory != null) Directory.Delete(directory, true);
		}

		Actor Create(string type, CPos cell, Player player = null) => world.CreateActor(type,
			new TypeDictionary { new OwnerInit(player ?? owner), new LocationInit(cell) });
		void Tick(int count)
		{
			// Preserve genuine ModularBot selection/queueing. The headless fixture dispatches its
			// queued orders directly because it has no lobby/network frame pump.
			var orders = (List<Order>)typeof(OrderManager).GetField("localOrders", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(scenarioOrders);
			for (var i = 0; i < count; i++)
			{
				world.Tick();
				var pending = orders.ToArray();
				orders.Clear();
				foreach (var order in pending)
					foreach (var resolver in order.Subject.TraitsImplementing<IResolveOrder>())
						resolver.ResolveOrder(order.Subject, order);
			}
		}

	}
}
