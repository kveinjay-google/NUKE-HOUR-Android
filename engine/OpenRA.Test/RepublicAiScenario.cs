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
	// Executes source AI decisions, queues, production and placement in a bounded headless world.
	public class RepublicAiScenario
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
			var scenario = new RepublicAiScenario { sourceRules = rules };
			try
			{
				scenario.SetUp();
				scenario.Verify();
			}
			finally { scenario.TearDown(); }
		}
		void Verify()
		{
			Create("republic-cacnst", new CPos(28, 28));
			Tick(10);
			var bot = owner.PlayerActor.TraitsImplementing<ModularBot>().Single();
			var baseBuilder = owner.PlayerActor.TraitsImplementing<BaseBuilderBotModule>().Single();
			var unitBuilder = owner.PlayerActor.TraitsImplementing<UnitBuilderBotModule>().Single();
			foreach (var expression in new[] { baseBuilder.Info.RequiresCondition, unitBuilder.Info.RequiresCondition })
				if (expression != null)
					foreach (var condition in expression.Variables)
						owner.PlayerActor.GrantCondition(condition);
			bot.Activate(owner);
			Assert.That(baseBuilder.IsTraitDisabled, Is.False, "Source base builder condition must be enabled.");
			Assert.That(unitBuilder.IsTraitDisabled, Is.False, "Source unit builder condition must be enabled.");
			Console.WriteLine("Republic source AI building queues=" + string.Join(",", baseBuilder.Info.BuildingQueues) +
				"; yards=" + string.Join(",", baseBuilder.Info.ConstructionYardTypes) +
				"; power=" + string.Join(",", baseBuilder.Info.PowerTypes));
			Console.WriteLine("Republic CAWEAP prerequisites=" + string.Join(",", sourceRules.Actors["republic-caweap"].TraitInfo<BuildableInfo>().Prerequisites));
			Console.WriteLine("Republic initial buildable buildings=" + string.Join(",", owner.PlayerActor.TraitsImplementing<ProductionQueue>()
				.Where(q => q.Info.Type == "Building").SelectMany(q => q.BuildableItems()).Select(a => a.Name)));
			var startCash = owner.PlayerActor.Trait<PlayerResources>().Cash;
			var required = new[] { "republic-capowr", "republic-carefn", "republic-cahand", "republic-caweap" };
			for (var i = 0; i < 10000; i++)
			{
				Tick(1);
				if (required.All(name => world.Actors.Any(a => a.Owner == owner && a.Info.Name == name)) &&
					world.Actors.Any(a => a.Owner == owner && a.Info.Name.StartsWith("republic-") && a.Info.HasTraitInfo<MobileInfo>()))
					break;
			}
			var owned = world.Actors.Where(a => a.Owner == owner).Select(a => a.Info.Name).ToArray();
			var queues = owner.PlayerActor.TraitsImplementing<ProductionQueue>()
				.Select(q => q.Info.Type + ": " + string.Join(",", q.AllQueued().Select(i => i.Item + (i.Done ? " done" : " building"))));
			Console.WriteLine("Republic AI actual actors: " + string.Join(",", owned));
			Console.WriteLine("Republic AI queues: " + string.Join("; ", queues));
			foreach (var name in required)
				Assert.That(owned, Does.Contain(name), "Actual source AI must complete and place " + name + " within 10000 ticks.");
			Assert.That(world.Actors.Any(a => a.Owner == owner && a.Info.HasTraitInfo<MobileInfo>()), Is.True,
				"Actual source AI must produce a mobile unit after establishing Chinese production facilities.");
			Assert.That(owner.PlayerActor.Trait<PlayerResources>().Cash, Is.LessThan(startCash), "AI construction must spend real production resources.");
			Console.WriteLine("Republic AI construction milestones: " + string.Join(", ", required.Select(n => n + "=" + owned.Contains(n))) +
				"; produced mobile=" + world.Actors.Any(a => a.Owner == owner && a.Info.HasTraitInfo<MobileInfo>()));
		}
		public void SetUp()
		{
			world = null; mod = null;
			Game.InitializeSettings(Arguments.Empty);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData; oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound);
			directory = Path.Combine(Path.GetTempPath(), "robot-exit-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "republic-world-test"); Directory.CreateDirectory(modPath);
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
		$republic-world-test: test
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
			var wanted = new[] { "BuildableInfo", "ValuedInfo", "HealthInfo", "BuildingInfo", "MobileInfo", "TransformsInfo", "ExitInfo", "ProductionInfo", "RallyPointInfo", "PowerInfo", "GrantConditionOnPowerStateInfo", "ProvidesPrerequisiteInfo", "GivesBuildableAreaInfo", "RequiresBuildableAreaInfo", "BaseProviderInfo" };
			foreach (var name in sourceRules.Actors.Keys.Where(n => n.StartsWith("republic-") && !n.StartsWith("republic-^")))
			{
				var nodes = sourceRules.Actors[name].TraitInfos<TraitInfo>().Where(t => wanted.Contains(t.GetType().Name))
					.Select(t => new MiniYamlNode(t.GetType().Name[..^4] + (t.InstanceName == null ? "" : "@" + t.InstanceName), SerializeTrait(t))).ToList();
				for (var i = 0; i < nodes.Count; i++)
					if (nodes[i].Key == "RallyPoint") nodes[i] = nodes[i].WithValue(nodes[i].Value.WithNodes(nodes[i].Value.Nodes.Where(n => n.Key != "Image").Append(new MiniYamlNode("Image", ""))));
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
			var aiNodes = new[] {
				new MiniYamlNode("ModularBot", SerializeTrait(sourcePlayer.TraitInfos<ModularBotInfo>().First(t => t.Type == "test"))),
				new MiniYamlNode("BaseBuilderBotModule", SerializeTrait(builder)),
				new MiniYamlNode("UnitBuilderBotModule", SerializeTrait(units)) };
			fixtureRules = fixtureRules.Select(n => n.Key == "Player" ? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Where(t => !t.Key.StartsWith("ClassicProductionQueue@")).Concat(sourceQueues).Concat(aiNodes))) : n).ToList();

			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), fixtureRules.WriteToString());
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), "");
			using var manifestCheck = new Manifest("republic-world-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["republic-world-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 64, 64))
			{
				map.RequiresMod = "republic-world-test";
				map.SetBounds(new PPos(1, 1), new PPos(62, 62));
				
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: cuba\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: cuba\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: cuba\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "republic-world-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			scenarioOrders = orders;
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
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
