using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Content;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	// Production, money, power, conditions and shared queues tick in a real World.
	// Only the unit body/artwork is replaced: each probe has a known 1000-tick base duration.
	[TestFixture, NonParallelizable]
	public sealed class MultiFactoryProductionRuntimeTest
	{
		string directory;
		ModData mod;
		World world;
		Sound oldSound;
		ModData oldMod;
		OrderManager oldOrders;
		Player owner;
		Actor power;
		static readonly string[] Types = { "Building", "Support", "Infantry", "Vehicle", "Ship", "Aircraft" };

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(Size size, WindowMode mode, float scale, int vertices, int indices, int display, GLProfile profile) => throw new NotSupportedException();
			public ISoundEngine CreateSound(string device) => new OpenRA.Platforms.Default.DummySoundEngine();
			public IHapticEngine CreateHaptics() => new NullHapticEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		static string Root()
		{
			var configured = Environment.GetEnvironmentVariable("RA2_MAP_ADMISSION_ROOT");
			if (!string.IsNullOrEmpty(configured)) return configured;
			foreach (var start in new[] { Environment.CurrentDirectory, TestContext.CurrentContext.TestDirectory })
				for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
					if (File.Exists(Path.Combine(d.FullName, "mods/ra2/rules/player.yaml"))) return d.FullName;
			throw new InvalidOperationException("Set RA2_MAP_ADMISSION_ROOT to the source repository.");
		}

		[SetUp]
		public void SetUp() => Initialize(null);

		void Initialize(Ruleset republicRules)
		{
			Game.InitializeSettings(Arguments.Empty);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData;
			oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound);
			directory = Path.Combine(Path.GetTempPath(), "multi-factory-" + Guid.NewGuid().ToString("N"));
			var path = Path.Combine(directory, "factory-test"); Directory.CreateDirectory(path);
			var assemblies = new[] { typeof(MobileInfo).Assembly, GetType().Assembly };
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(path, "mod.yaml"), @"Metadata:
	Title: Factory timing test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$factory-test: test
Rules:
	test|rules.yaml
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
			File.WriteAllText(Path.Combine(path, "metrics.yaml"), "Metrics:\n\tWorldSelectCursor: select\n\tWorldDefaultCursor: default\n");
			File.WriteAllText(Path.Combine(path, "cursors.yaml"), "Cursors:\n");
			File.WriteAllText(Path.Combine(path, "terrain.yaml"), @"General:
	Name: Test
	Id: TEST
Terrain:
	TerrainType@Clear:
		Type: Clear
		Color: 00FF00
Templates:
	Template@0:
		Id: 0
		Images: unused
		Size: 1,1
		Tiles:
			0: Clear
");
			var root = Root();
			var player = MiniYaml.FromFile(Path.Combine(root, "mods/ra2/rules/player.yaml")).Single(n => n.Key == "Player");
			var queues = republicRules == null ? player.Value.Nodes.Where(n => n.Key.StartsWith("ClassicProductionQueue@", StringComparison.Ordinal))
				: republicRules.Actors["player"].TraitInfos<ClassicProductionQueueInfo>().Select(t => new MiniYamlNode("ClassicProductionQueue@" + t.Type, LegacyMapRuleCompatibility.SerializeFields(t)));
			// Audio is unrelated to timing and the isolated world deliberately has no voice packages.
			queues = queues.Select(n => n.WithValue(n.Value.WithNodes(n.Value.Nodes.Where(f => !f.Key.EndsWith("Audio", StringComparison.Ordinal) && !f.Key.EndsWith("TextNotification", StringComparison.Ordinal)))));
			var actorNodes = new List<MiniYamlNode>();
			var names = new[] { "gacnst", "nacnst", "yacnst", "gapile", "nahand", "yabrck", "gaweap", "naweap", "yaweap", "gayard", "nayard", "yayard", "gaairc" };
			var buildings = new[] { "allied", "soviet", "yuri" }.SelectMany(f => MiniYaml.FromFile(Path.Combine(root, "mods/ra2/rules/" + f + "-structures.yaml"))).ToArray();
			foreach (var name in names)
			{
				var source = buildings.Single(n => n.Key == name);
				actorNodes.Add(source.WithValue(new MiniYaml(null, source.Value.Nodes.Where(n => n.Key == "Production" || n.Key == "Power")
					.Concat(new[] { new MiniYamlNode("AlwaysVisible", ""), new MiniYamlNode("Inherits", "^ActorMapBounds"), new MiniYamlNode("Health", ""), new MiniYamlNode("PrimaryBuilding", "") }))));
			}
			if (republicRules != null)
				foreach (var name in new[] { "republic-cahand", "republic-caweap" })
					actorNodes.Add(new MiniYamlNode(name, new MiniYaml(null, republicRules.Actors[name].TraitInfos<ProductionInfo>()
						.Select(t => new MiniYamlNode("Production", LegacyMapRuleCompatibility.SerializeFields(t))).Append(new MiniYamlNode("AlwaysVisible", "")))));
			var rules = @"World:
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
	PlaceBuilding:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
	TechTree:
	DeveloperMode:
	PowerManager:
		AdviceInterval: 0
	PlayerResources:
		DefaultCash: 100000
		SelectableCash: 100000
" + string.Join("\n", queues.WriteToString().TrimEnd().Split('\n').Select(l => "\t" + l)) + @"
^ActorMapBounds:
	HitShape:
	BodyOrientation:
		QuantizedFacings: 1
test-structure:
	Inherits: ^ActorMapBounds
	AlwaysVisible:
	Building:
		Footprint: x
		TerrainTypes: Clear
	Valued:
		Cost: 100
	Buildable:
		Queue: Building
		BuildDuration: 10
		BuildDurationModifier: 100
power:
	AlwaysVisible:
	Power:
		Amount: 10000
pausable:
	Inherits: gapile
	Production:
		PauseOnCondition: test-pause
" + actorNodes.WriteToString();
			foreach (var type in Types)
				rules += "probe-" + type.ToLowerInvariant() + ":\n\tAlwaysVisible:\n\tValued:\n\t\tCost: 1000\n\tBuildable:\n\t\tQueue: " + type + "\n\t\tBuildDuration: 1000\n\t\tBuildDurationModifier: 100\n";
			File.WriteAllText(Path.Combine(path, "rules.yaml"), rules);
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["factory-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "factory-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n", "fixture");
				Directory.CreateDirectory(Path.Combine(path, "map")); map.Save(new Folder(Path.Combine(path, "map")));
			}
			var package = new Folder(Path.Combine(path, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(path), MapClassification.System, new[] { "factory-test" }, mod.Manifest.Get<MapGrid>().Type, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			world.LobbyInfo.GlobalSettings.Multiplayer = false;
			world.LobbyInfo.GlobalSettings.Dedicated = false;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
			power = Create("power"); Tick(2);
		}

		[TearDown]
		public void TearDown()
		{
			world?.Dispose(); mod?.Dispose(); Game.Sound?.Dispose(); Game.Sound = oldSound; Game.ModData = oldMod;
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, oldOrders);
			if (directory != null) Directory.Delete(directory, true);
		}

		Actor Create(string name, Player player = null) => world.CreateActor(name, new TypeDictionary { new OwnerInit(player ?? owner) });
		void Tick(int count) { for (var i = 0; i < count; i++) world.Tick(); }
		ClassicProductionQueue Queue(string type) => owner.PlayerActor.TraitsImplementing<ClassicProductionQueue>().Single(q => q.Info.Type == type);
		ProductionItem Start(string type)
		{
			var queue = Queue(type);
			queue.ResolveOrder(owner.PlayerActor, new Order("StartProduction", owner.PlayerActor, false) { TargetString = "probe-" + type.ToLowerInvariant(), ExtraData = 1 });
			Assert.That(queue.CurrentItem(), Is.Not.Null, type + " must accept a production order");
			return queue.CurrentItem();
		}
		int Finish(ProductionItem item)
		{
			var previousUnits = world.Actors.Count(a => a.Info.Name == item.Item && a.Owner == owner);
			var ticks = 0;
			while (!item.Done && ticks < 4000) { Tick(1); ticks++; }
			Assert.That(item.Done, Is.True, "Bounded production must complete");
			Tick(2);
			Assert.That(item.Queue.CurrentItem(), Is.Null, "Completed probe must exit its actual Production trait");
			Assert.That(world.Actors.Count(a => a.Info.Name == item.Item && a.Owner == owner), Is.EqualTo(previousUnits + 1));
			return ticks;
		}

		[TestCase(false)]
		[TestCase(true)]
		public void StructureOrdersRequireALiveConstructionYard(bool finished)
		{
			var yard = Create("gacnst");
			var queue = Queue("Building");
			Tick(2);
			var start = new Order("StartProduction", owner.PlayerActor, false) { TargetString = "test-structure", ExtraData = 1 };
			if (finished)
			{
				queue.ResolveOrder(owner.PlayerActor, start);
				Tick(20);
				Assert.That(queue.CurrentItem()?.Done, Is.True);
			}

			// Resolve both orders in the frame the yard dies, before the next queue tick.
			world.AddFrameEndTask(w =>
			{
				yard.Kill(yard);
				if (finished)
					((IResolveOrder)owner.PlayerActor.Trait<PlaceBuilding>()).ResolveOrder(owner.PlayerActor,
						new Order("PlaceBuilding", owner.PlayerActor, Target.FromCell(w, new CPos(5, 5)), false)
						{
							TargetString = "test-structure",
							ExtraData = owner.PlayerActor.ActorID,
						});
				else
				{
					queue.ResolveOrder(owner.PlayerActor, start);
					Assert.That(queue.CurrentItem(), Is.Null);
				}
			});
			Tick(1);
			Assert.That(world.Actors.Any(a => a.Info.Name == "test-structure"), Is.False);

			Create("nacnst");
			Tick(2);
			queue.ResolveOrder(owner.PlayerActor, start);
			Assert.That(queue.CurrentItem(), Is.Not.Null);
		}

		[TestCase("Infantry", "gapile")]
		[TestCase("Vehicle", "gaweap")]
		[TestCase("Ship", "gayard")]
		[TestCase("Building", "gacnst")]
		[TestCase("Support", "gacnst")]
		[TestCase("Aircraft", "gaairc")]
		public void ActualProductionTicksFollowFactoryCounts(string type, string producer)
		{
			var current = 0;
			foreach (var count in new[] { 1, 2, 3, 4, 6 })
			{
				while (current < count) { Create(producer); current++; }
				Tick(2);
				var expectedPercent = type == "Aircraft" ? new[] { 100, 86, 75, 67, 60, 55 }[count - 1] : new[] { 100, 75, 60, 50, 45, 40 }[count - 1];
				var expected = (type == "Vehicle" ? 700 : 1000) * expectedPercent / 100;
				var item = Start(type);
				var elapsed = Finish(item);
				TestContext.WriteLine(type + " factories=" + count + " actual ticks=" + elapsed);
				Assert.That(elapsed, Is.EqualTo(expected));
				Assert.That(item.RemainingCost, Is.Zero);
			}
		}

		[TestCase("Infantry", "gapile", 300)]
		[TestCase("Vehicle", "gaweap", 210)]
		public void MultiplayerSpeedAndFactoryBonusMultiply(string type, string producer, int expected)
		{
			world.LobbyInfo.GlobalSettings.Multiplayer = true;
			Create(producer); Create(producer); Tick(2);
			Assert.That(Finish(Start(type)), Is.EqualTo(expected));
		}

		[Test]
		public void AddedDestroyedAndIncompleteFactoriesRescaleActiveProduction()
		{
			Create("gapile"); Tick(2);
			var item = Start("Infantry"); Tick(200);
			Assert.That(item.RemainingTime, Is.EqualTo(800));
			var second = Create("nahand"); var token = second.GrantCondition("build-incomplete"); Tick(1);
			Assert.That(item.TotalTime, Is.EqualTo(1000));
			second.RevokeCondition(token); Tick(1);
			Assert.That(item.TotalTime, Is.EqualTo(750));
			Assert.That(item.RemainingTime, Is.EqualTo(598));
			second.Kill(second); Tick(1);
			// Disposal runs at frame end; the next production tick sees the removed factory.
			var before = item.RemainingTime; Tick(1);
			Assert.That(item.TotalTime, Is.EqualTo(1000));
			Assert.That(item.RemainingTime, Is.EqualTo(before * 1000 / 750 - 1));
			Finish(item);
		}

		[Test]
		public void PausedFactoriesAndPlayerPausePreserveProgress()
		{
			var first = Create("pausable"); var second = Create("pausable"); Tick(2);
			var item = Start("Infantry"); Tick(100);
			Assert.That(item.TotalTime, Is.EqualTo(750));
			var pause = second.GrantCondition("test-pause"); Tick(1);
			Assert.That(item.TotalTime, Is.EqualTo(1000));
			var allPause = first.GrantCondition("test-pause"); var remaining = item.RemainingTime; Tick(20);
			Assert.That(item.RemainingTime, Is.EqualTo(remaining));
			first.RevokeCondition(allPause); second.RevokeCondition(pause);
			item.Pause(true); Tick(1); remaining = item.RemainingTime; Tick(20);
			Assert.That(item.TotalTime, Is.EqualTo(750));
			Assert.That(item.RemainingTime, Is.EqualTo(remaining));
			item.Pause(false); Finish(item);
		}

		[Test]
		public void LowPowerRetainsFactoryBonusButTriplesElapsedTicks()
		{
			Create("gapile"); Create("nahand"); power.Dispose(); Tick(3);
			Assert.That(owner.PlayerActor.Trait<PowerManager>().PowerState, Is.Not.EqualTo(PowerState.Normal));
			var item = Start("Infantry");
			Assert.That(Finish(item), Is.EqualTo(2248));
			Assert.That(item.TotalTime, Is.EqualTo(750));
		}

		[TestCase("gapile", "nahand", "Infantry")]
		[TestCase("gaweap", "naweap", "Vehicle")]
		public void SetPrimaryOrderIsIdempotentAndRoutesProduction(string firstType, string secondType, string queue)
		{
			var first = Create(firstType);
			var second = Create(secondType);
			Tick(2);

			void SetPrimary(Actor actor) => ((IResolveOrder)actor.Trait<PrimaryBuilding>())
				.ResolveOrder(actor, new Order(PrimaryBuilding.SetPrimaryOrder, actor, false));

			SetPrimary(first);
			SetPrimary(second);
			SetPrimary(second);

			Assert.That(first.Trait<PrimaryBuilding>().IsPrimary, Is.False);
			Assert.That(Queue(queue).MostLikelyProducer().Actor, Is.SameAs(second));
		}

		[Test]
		public void PrimarySelectionAndForeignFactoriesDoNotChangeOwnedMixedFactionBonus()
		{
			var allied = Create("gapile"); var soviet = Create("nahand"); Create("yabrck");
			Create("gapile", world.Players.First(p => p.InternalName == "Enemy")); Tick(2);
			allied.Trait<PrimaryBuilding>().SetPrimaryProducer(allied, true);
			Assert.That(Queue("Infantry").MostLikelyProducer().Actor, Is.SameAs(allied));
			var item = Start("Infantry"); Tick(100);
			soviet.Trait<PrimaryBuilding>().SetPrimaryProducer(soviet, true);
			Assert.That(Queue("Infantry").MostLikelyProducer().Actor, Is.SameAs(soviet));
			Assert.That(Finish(item) + 100, Is.EqualTo(600));
		}

		[Test]
		public void IncompleteAirfieldsDoNotAccelerateOrEnableAircraftProduction()
		{
			var first = Create("gaairc");
			var firstToken = first.GrantCondition("build-incomplete"); Tick(2);
			Assert.That(Queue("Aircraft").Enabled, Is.False, "Construction animation must finish before the airport is usable");
			first.RevokeCondition(firstToken); Tick(2);
			var item = Start("Aircraft"); Tick(100);
			var second = Create("gaairc"); var secondToken = second.GrantCondition("build-incomplete"); Tick(1);
			Assert.That(item.TotalTime, Is.EqualTo(1000));
			second.RevokeCondition(secondToken); Tick(1);
			Assert.That(item.TotalTime, Is.EqualTo(860));
			Finish(item);
		}

		[Test]
		public void MissingFundsHoldProductionDespiteMultipleFactories()
		{
			Create("gapile"); Create("nahand"); Tick(2);
			var funds = owner.PlayerActor.Trait<PlayerResources>();
			Assert.That(funds.TakeCash(funds.Cash, true), Is.True);
			var item = Start("Infantry"); Tick(20);
			Assert.That(item.TotalTime, Is.EqualTo(750));
			var remaining = item.RemainingTime; Tick(20);
			Assert.That(item.RemainingTime, Is.EqualTo(remaining), "Factory bonuses cannot bypass payment");
			funds.GiveCash(1000);
			Assert.That(Finish(item), Is.EqualTo(remaining));
			Assert.That(funds.Cash, Is.Zero);
		}

		// Called by the private Republic import integration after overlay resolution.
		public static void VerifyRepublicInheritance(Ruleset rules)
		{
			var fixture = new MultiFactoryProductionRuntimeTest();
			try
			{
				fixture.Initialize(rules);
				fixture.ActualProductionTicksFollowFactoryCounts("Infantry", "republic-cahand");
				fixture.ActualProductionTicksFollowFactoryCounts("Vehicle", "republic-caweap");
			}
			finally { fixture.TearDown(); }
		}
	}
}
