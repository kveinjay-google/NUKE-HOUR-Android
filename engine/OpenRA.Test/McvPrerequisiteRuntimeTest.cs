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
using OpenRA.Support;
using OpenRA.Traits;
namespace OpenRA.Test
{
	// Uses the real tech tree, classic production queue and AI recovery modules.
	// Buildable/prerequisite nodes are read from current RA2 rules; only visual traits are omitted.
	[TestFixture, NonParallelizable]
	public class McvPrerequisiteRuntimeTest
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
			directory = Path.Combine(Path.GetTempPath(), "mcv-prerequisite-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "mcv-test"); Directory.CreateDirectory(modPath);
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
		$mcv-test: test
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
			foreach (var side in new[] { "allied", "soviet", "yuri" })
			{
				var vehicles = MiniYaml.FromFile(Path.Combine(root.FullName, $"mods/ra2/rules/{side}-vehicles.yaml"));
				var mcv = vehicles.First();
				var buildable = mcv.Value.Nodes.Single(n => n.Key == "Buildable");
				actorNodes.Add(new MiniYamlNode(mcv.Key, new MiniYaml(null, new[] {
					new MiniYamlNode("Inherits", "^Unit"),
					new MiniYamlNode("Buildable", new MiniYaml(null, buildable.Value.Nodes.Where(n => n.Key != "Description")
						.Concat(new[] { new MiniYamlNode("BuildDuration", "10") }))) })));
				var structures = MiniYaml.FromFile(Path.Combine(root.FullName, $"mods/ra2/rules/{side}-structures.yaml"));
				foreach (var name in side == "allied" ? new[] { "gaweap", "gadept", "gatech" } : side == "soviet" ? new[] { "naweap", "nadept", "natech" } : new[] { "yaweap", "yagrnd", "yatech" })
				{
					var structure = structures.Single(n => n.Key == name);
					actorNodes.Add(new MiniYamlNode(name, new MiniYaml(null,
						new[] { new MiniYamlNode("Inherits", name.EndsWith("weap") ? "^Factory" : "^Building") }
						.Concat(structure.Value.Nodes.Where(n => n.Key.StartsWith("ProvidesPrerequisite"))))));
				}
			}
			var siege = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/retail-map-additions.yaml")).Single(n => n.Key == "schp");
			actorNodes.Add(new MiniYamlNode("schp", new MiniYaml(null, new[] {
				new MiniYamlNode("Inherits", "^Unit"),
				new MiniYamlNode("Valued", new MiniYaml(null, new[] { new MiniYamlNode("Cost", "1400") })),
				new MiniYamlNode("Buildable", new MiniYaml(null, siege.Value.NodeWithKey("Buildable").Value.Nodes.Where(n => n.Key != "Description")
					.Concat(new[] { new MiniYamlNode("BuildDuration", "10") }))) })));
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
		Name: wheeled
		TerrainSpeeds:
			Clear: 100
	PathFinder:
	BuildingInfluence:
Player:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
	TechTree:
	DeveloperMode:
	PlayerResources:
		DefaultCash: 10000
		SelectableCash: 10000
	PowerManager:
	ClassicProductionQueue:
		Type: Vehicle
	UnitBuilderBotModule:
		UnitQueues: Vehicle
		UnitProductionInterval: 1
		UnitsToBuild:
			amcv: 1
			smcv: 1
			pcv: 1
	McvManagerBotModule:
		McvTypes: amcv, smcv, pcv
		ConstructionYardTypes: gacnst, nacnst, yacnst
		McvFactoryTypes: gaweap, naweap, yaweap
		ScanForNewMcvInterval: 1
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
		Locomotor: wheeled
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
^Factory:
	Inherits: ^Building
	Production:
		Produces: Vehicle
	Exit:
		ExitCell: 1,0
		ExitDelay: 0
gacnst:
	Inherits: ^Building
nacnst:
	Inherits: ^Building
yacnst:
	Inherits: ^Building
" + actorNodes.WriteToString());
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), "");
			using var manifestCheck = new Manifest("mcv-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["mcv-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "mcv-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "mcv-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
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

		sealed class ResolvingBot : IBot
		{
			public Player Player { get; private set; }
			public IBotInfo Info => null;
			public readonly List<Order> Orders = new();
			public void Activate(Player player) => Player = player;
			public void QueueOrder(Order order)
			{
				Orders.Add(order);
				foreach (var resolver in order.Subject.TraitsImplementing<IResolveOrder>()) resolver.ResolveOrder(order.Subject, order);
			}
		}
		ClassicProductionQueue Queue => owner.PlayerActor.Trait<ClassicProductionQueue>();
		static readonly string[][] Factions = { new[] { "amcv", "gaweap", "gadept" }, new[] { "smcv", "naweap", "nadept" }, new[] { "pcv", "yaweap", "yagrnd" } };
		static IEnumerable<TestCaseData> FactionCases => Factions.Select(f => new TestCaseData(f[0], f[1], f[2]));
		static IEnumerable<TestCaseData> BotCases => Factions.SelectMany(f => AiDifficultyCatalog.OfficialProfiles.Select(p => new TestCaseData(f[0], f[1], f[2], p.Id)));

		[TestCaseSource(nameof(FactionCases))]
		public void FactoryAloneCannotQueueNewMcv(string mcv, string factory, string prerequisite)
		{
			Create(factory, new CPos(4, 4)); Tick(2);
			Assert.That(Queue.BuildableItems().Select(a => a.Name), Does.Not.Contain(mcv));
			Queue.ResolveOrder(owner.PlayerActor, Order.StartProduction(owner.PlayerActor, mcv, 1));
			Assert.That(Queue.AllQueued(), Is.Empty);
		}

		[TestCaseSource(nameof(FactionCases))]
		public void LosingPrerequisiteCancelsUnfinishedMcvAndRefundsCash(string mcv, string factory, string prerequisite)
		{
			Create(factory, new CPos(4, 4)); var tech = Create(prerequisite, new CPos(7, 4)); Tick(2);
			var cash = owner.PlayerActor.Trait<PlayerResources>().Cash;
			Queue.ResolveOrder(owner.PlayerActor, Order.StartProduction(owner.PlayerActor, mcv, 1)); Tick(3);
			Assert.That(Queue.AllQueued().Count(), Is.EqualTo(1));
			Assert.That(owner.PlayerActor.Trait<PlayerResources>().Cash, Is.LessThan(cash));
			tech.Kill(tech); Tick(2);
			Assert.That(Queue.AllQueued(), Is.Empty);
			Assert.That(owner.PlayerActor.Trait<PlayerResources>().Cash, Is.EqualTo(cash));
			Queue.ResolveOrder(owner.PlayerActor, Order.StartProduction(owner.PlayerActor, mcv, 1));
			Assert.That(Queue.AllQueued(), Is.Empty);
		}

		[TestCaseSource(nameof(FactionCases))]
		public void LegalProductionCreatesMcvAndLaterPrerequisiteLossPreservesIt(string mcv, string factory, string prerequisite)
		{
			Create(factory, new CPos(4, 4)); var tech = Create(prerequisite, new CPos(7, 4)); Tick(2);
			Queue.ResolveOrder(owner.PlayerActor, Order.StartProduction(owner.PlayerActor, mcv, 1)); Tick(40);
			var produced = world.Actors.Single(a => a.Owner == owner && a.Info.Name == mcv);
			tech.Kill(tech); Tick(2);
			Assert.That(produced.IsInWorld && !produced.IsDead, Is.True);
			Queue.ResolveOrder(owner.PlayerActor, Order.StartProduction(owner.PlayerActor, mcv, 1));
			Assert.That(Queue.AllQueued(), Is.Empty);
		}

		[TestCase("gatech")]
		[TestCase("natech")]
		[TestCase("yatech")]
		public void SiegeChopperRecipeUsesRealQueuePaymentAndCapturedLabPrerequisite(string lab)
		{
			Create("naweap", new CPos(4, 4)); Tick(2);
			Assert.That(Queue.BuildableItems().Select(a => a.Name), Does.Not.Contain("schp"));
			Queue.ResolveOrder(owner.PlayerActor, Order.StartProduction(owner.PlayerActor, "schp", 1));
			Assert.That(Queue.AllQueued(), Is.Empty);
			var tech = Create(lab, new CPos(7, 4)); Tick(2);
			Assert.That(Queue.BuildableItems().Select(a => a.Name), Does.Contain("schp"));
			var cash = owner.PlayerActor.Trait<PlayerResources>().Cash;
			Queue.ResolveOrder(owner.PlayerActor, Order.StartProduction(owner.PlayerActor, "schp", 1)); Tick(40);
			Assert.That(world.Actors.Count(a => a.Owner == owner && a.Info.Name == "schp"), Is.EqualTo(1));
			Assert.That(owner.PlayerActor.Trait<PlayerResources>().Cash, Is.EqualTo(cash - 1400));
			tech.Kill(tech); Tick(2);
			Assert.That(Queue.BuildableItems().Select(a => a.Name), Does.Not.Contain("schp"));
		}

		[Test]
		public void SovietMcvKeepsItsExistingCapturedRepairPadAlternative()
		{
			Create("naweap", new CPos(4, 4)); Create("gadept", new CPos(7, 4)); Tick(2);
			Assert.That(Queue.BuildableItems().Select(a => a.Name), Does.Contain("smcv"));
		}

		[TestCaseSource(nameof(FactionCases))]
		public void ScriptedActorCreationDoesNotRequireAProductionTechTree(string mcv, string factory, string prerequisite)
		{
			var actor = Create(mcv, new CPos(4, 4)); Tick(1);
			Assert.That(actor.IsInWorld && !actor.IsDead, Is.True);
		}

		[TestCaseSource(nameof(BotCases))]
		public void EmergencyBotRequestsUseSamePrerequisitesAcrossDifficulties(string mcv, string factory, string prerequisite, string difficulty)
		{
			typeof(Player).GetField("AiDifficulty").SetValue(owner, AiDifficultyCatalog.GetOfficial(difficulty));
			typeof(Player).GetField("IsBot").SetValue(owner, true);
			typeof(Player).GetField("BotType").SetValue(owner, AiDifficultyCatalog.BotType(difficulty));
			// This headless fixture has no lobby name/localization traits.
			typeof(Player).GetField("resolvedPlayerName", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, "Fixture AI");
			typeof(World).GetField("LocalRandom").SetValue(world, new MersenneTwister(0));
			Create(factory, new CPos(4, 4)); Tick(2);
			var bot = new ResolvingBot(); bot.Activate(owner);
			var manager = owner.PlayerActor.Trait<McvManagerBotModule>();
			var builder = owner.PlayerActor.Trait<UnitBuilderBotModule>();
			for (var i = 0; i < 1000; i++) { ((IBotTick)manager).BotTick(bot); ((IBotTick)builder).BotTick(bot); }
			Assert.That(bot.Orders.Any(o => o.OrderString == "StartProduction" && o.TargetString == mcv), Is.True, "Exercise an actual emergency production request.");
			Assert.That(Queue.AllQueued(), Is.Empty, "AI must not bypass the live prerequisite check.");
			Create(prerequisite, new CPos(7, 4)); Tick(2);
			for (var i = 0; i < 1000 && !Queue.AllQueued().Any(); i++) { ((IBotTick)manager).BotTick(bot); ((IBotTick)builder).BotTick(bot); }
			Assert.That(Queue.AllQueued().Select(q => q.Item), Is.EquivalentTo(new[] { mcv }));
		}
	}
}
