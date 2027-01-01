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
	public sealed class RepublicHeadlessRefineryInfo : TraitInfo
	{
		public static RefineryInfo Source;
		public override object Create(ActorInitializer init)
		{
			var info = new RefineryInfo();
			var yaml = OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(Source);
			FieldLoader.Load(info, yaml.WithNodes(yaml.Nodes.Where(n => n.Key != "ShowTicks").Append(new MiniYamlNode("ShowTicks", "false"))));
			return new Refinery(init.Self, info);
		}
	}

	// Uses the real production exit, movement, tech tree and power conditions from RA2 rules.
		public class RepublicWorldScenario
	{
		string directory;
		Ruleset sourceRules;
		OpenRA.Mods.Common.FileFormats.IniFile sourceIni;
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

		
		static MiniYaml SerializeTrait(TraitInfo trait)
		{
			var yaml = OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(trait);
			if (trait is GainsExperienceInfo)
				return yaml.WithNodes(yaml.Nodes.Where(n => n.Key != "LevelUpImage" && n.Key != "LevelUpNotification").Append(new MiniYamlNode("LevelUpImage", (string)null)).Append(new MiniYamlNode("LevelUpNotification", (string)null)));
			if (trait is BuildingInfo building)
			{
				var footprint = string.Concat(Enumerable.Range(0, building.Dimensions.Y).SelectMany(y => Enumerable.Range(0, building.Dimensions.X)
					.Select(x => building.Footprint.TryGetValue(new CVec(x, y), out var cell) ? (char)cell : '_')));
				return yaml.WithNodes(yaml.Nodes.Where(n => n.Key != "Footprint").Append(new MiniYamlNode("Footprint", footprint)));
			}
			return yaml;
		}

		public static void RunProductionAndDeployment(Ruleset rules, OpenRA.Mods.Common.FileFormats.IniFile ini)
		{
			var scenario = new RepublicWorldScenario { sourceRules = rules, sourceIni = ini };
			try
			{
				scenario.SetUp();
				scenario.Verify();
			}
			finally { scenario.TearDown(); }
		}
		void Verify()
		{
			var mcv = Create("republic-cmcv", new CPos(5, 4));
			mcv.Trait<Transforms>().ResolveOrder(mcv, new Order("DeployTransform", mcv, false));
			Tick(100);
			Assert.That(world.Actors.Any(a => a.Info.Name == "republic-cacnst" && a.Owner == owner), Is.True, "Actual source MCV must deploy into its own construction yard.");
			var buildingQueue = owner.PlayerActor.TraitsImplementing<ProductionQueue>().Single(q => q.Info.Type == "Building");
			Assert.That(buildingQueue.BuildableItems().Select(a => a.Name), Does.Contain("republic-capowr"),
				"Deployment must enable the China power plant without manually refreshing the technology tree.");
			Assert.That(buildingQueue.AllItems().Select(a => a.Name), Does.Not.Contain("gapowr"),
				"Imported Mod production must hide baseline recipes from the original game.");
			Assert.That(buildingQueue.AllItems().Select(a => a.Name), Does.Not.Contain("republic-gapowr"),
				"China production must hide source recipes belonging only to other factions.");
			Create("republic-capowr", new CPos(2, 2));
			Create("republic-carefn", new CPos(2, 7));
			var barracks = Create("republic-cahand", new CPos(7, 3));
			var factory = Create("republic-caweap", new CPos(10, 6));
			Tick(10);
			foreach (var pair in new[] { (barracks, "republic-pla", "Infantry"), (factory, "republic-char", "Vehicle"), (factory, "republic-ltnk", "Vehicle") })
			{
				Assert.That(pair.Item1.Trait<Production>().Produce(pair.Item1, world.Map.Rules.Actors[pair.Item2], pair.Item3,
					new TypeDictionary { new OwnerInit(owner) }, 600), Is.True, "Source factory must produce " + pair.Item2);
				Tick(30);
				Assert.That(world.Actors.Any(a => a.Info.Name == pair.Item2 && a.Owner == owner), Is.True, pair.Item2 + " must leave its factory.");
			}
			var queue = owner.PlayerActor.TraitsImplementing<ProductionQueue>().Single(q => q.Info.Type == "Infantry");
			Assert.That(queue.BuildableItems().Select(a => a.Name), Does.Contain("republic-pla"), "Source prerequisites must enable PLA in the real production queue.");
			var cash = owner.PlayerActor.Trait<PlayerResources>().Cash;
			var existing = world.Actors.Count(a => a.Info.Name == "republic-pla");
			queue.ResolveOrder(owner.PlayerActor, new Order("StartProduction", owner.PlayerActor, false) { TargetString = "republic-pla", ExtraData = 1 });
			Tick(1500);
			Assert.That(world.Actors.Count(a => a.Info.Name == "republic-pla"), Is.EqualTo(existing + 1));
			Assert.That(owner.PlayerActor.Trait<PlayerResources>().Cash, Is.EqualTo(cash - sourceRules.Actors["republic-pla"].TraitInfo<ValuedInfo>().Cost));
			var miner = world.Actors.First(a => a.Info.Name == "republic-char");
			// DockHost moves onto an Actor target: stripping Targetable makes MoveOnto
			// fall back to Terrain and cancel, even when ClosestDock found the refinery.
			var refinery = world.Actors.Single(a => a.Info.Name == "republic-carefn");
			Assert.That(Target.FromActor(refinery).IsValidFor(miner), Is.True, "Headless refinery must preserve source targeting required by the real docking movement.");
			var cashBeforeHarvest = owner.PlayerActor.Trait<PlayerResources>().Cash + owner.PlayerActor.Trait<PlayerResources>().Resources;
			world.WorldActor.Trait<IResourceLayer>().AddResource("Ore", new CPos(16, 8), 100);
			((IResolveOrder)miner.Trait<Harvester>()).ResolveOrder(miner, new Order("Harvest", miner, Target.FromCell(world, new CPos(16, 8)), false));
			Tick(4000);
			Console.WriteLine("Miner location=" + miner.Location + " activity=" + miner.CurrentActivity + " contents=" + miner.Trait<StoresResources>().ContentsSum + "/" + miner.Info.TraitInfo<StoresResourcesInfo>().Capacity + " full=" + miner.Trait<Harvester>().IsFull + " child=" + string.Join(" -> ", miner.CurrentActivity.DebugLabelComponents()) + " playerCapacity=" + owner.PlayerActor.Trait<PlayerResources>().ResourceCapacity + " density=" + world.WorldActor.Trait<IResourceLayer>().GetResource(new CPos(16, 8)).Density + " empty=" + miner.Trait<Harvester>().IsEmpty + " dock=" + miner.Trait<DockClientManager>().ClosestDock(null)?.Actor.Info.Name);
			Assert.That(owner.PlayerActor.Trait<PlayerResources>().Cash + owner.PlayerActor.Trait<PlayerResources>().Resources, Is.GreaterThan(cashBeforeHarvest), "Actual source miner must harvest ore and unload into the source refinery.");
			Console.WriteLine("Republic mining: actual source harvester increased player funds after collecting and unloading ore.");
			var armory = Create("republic-caarmr", new CPos(12, 2));
			var trainees = Enumerable.Range(0, 7).Select(i => Create("republic-pla", new CPos(15, 2 + i))).ToArray();
			RepublicSpecialMechanicsTest.VerifyTrainingOrders(armory, trainees, sourceIni, Tick);
			foreach (var trainee in trainees) trainee.Dispose();
			armory.Dispose(); Tick(1);
			var freshArmory = Create("republic-caarmr", new CPos(12, 2));
			var enemyPlayer = world.Players.First(p => p.InternalName == "Enemy");
			var enemyTrainee = Create("republic-pla", new CPos(16, 2), enemyPlayer);
			RepublicSpecialMechanicsTest.VerifyEnemyTrainingRejected(freshArmory, enemyTrainee, Tick);
			var concurrent = Enumerable.Range(0, 7).Select(i => Create("republic-pla", new CPos(15, 2 + i))).ToArray();
			RepublicSpecialMechanicsTest.VerifyConcurrentTrainingOrders(freshArmory, concurrent, sourceIni, Tick);
			foreach (var trainee in concurrent) trainee.Dispose();
			freshArmory.Dispose(); enemyTrainee.Dispose(); Tick(1);
			var captureArmory = Create("republic-caarmr", new CPos(12, 2));
			var approaching = Create("republic-pla", new CPos(11, 4));
			RepublicSpecialMechanicsTest.VerifyCaptureCancelsTraining(captureArmory, approaching, enemyPlayer, Tick);
			Create("republic-gacnst", new CPos(2, 13));
			Tick(10);
			Assert.That(buildingQueue.BuildableItems().Select(a => a.Name), Does.Contain("republic-gapowr"),
				"Acquiring an Allied source construction yard must unlock its production without changing the selected Mod.");
			var walkingUnit = Create("republic-pla", new CPos(2, 9));
			Assert.That(walkingUnit.TraitsImplementing<IResolveOrder>().Any(t => t.GetType().Name == "PortableChrono"), Is.False);
			var origin = walkingUnit.Location;
			var destination = origin + new CVec(4, 0);
			((IResolveOrder)walkingUnit.Trait<Mobile>()).ResolveOrder(walkingUnit, new Order("Move", walkingUnit, Target.FromCell(walkingUnit.World, destination), false));
			Tick(1);
			Assert.That(walkingUnit.Location, Is.Not.EqualTo(destination), "PLA cannot jump directly to its destination.");
			for (var elapsed = 0; elapsed < 250 && walkingUnit.Location != destination; elapsed++) Tick(1);
			Assert.That(walkingUnit.Location, Is.EqualTo(destination), "PLA must reach its destination by walking.");
			Assert.That(queue.BuildableItems().Select(a => a.Name), Does.Not.Contain("republic-ghost2"), "SEAL must remain locked before the China technology center.");
			Create("republic-catech", new CPos(1, 11));
			Tick(5);
			Assert.That(queue.BuildableItems().Select(a => a.Name), Does.Contain("republic-ghost2"), "China barracks and technology center must unlock SEAL in the actual queue.");
			VerifyGunner();
			VerifyTransportCapacity();
			var healingMiner = Create("republic-char", new CPos(17, 12));
			var health = healingMiner.Trait<Health>();
			healingMiner.InflictDamage(healingMiner, new Damage(20));
			var injured = health.HP;
			Tick(24);
			Assert.That(health.HP, Is.EqualTo(injured + 1), "China miner must self-heal at rookie rank without a repair facility.");
			Tick(24 * 30);
			Assert.That(health.HP, Is.EqualTo(health.MaxHP), "Self-healing must stop at maximum HP.");
			Console.WriteLine("Republic World scenario: deployed China MCV; produced private PLA, miner and tank through actual source Production/Exit traits.");
		}
		void VerifyTransportCapacity()
		{
			foreach (var name in new[] { "republic-bggy", "republic-seek", "republic-capc" })
			{
				var carrier = Create(name, new CPos(17, 10));
				Tick(1);
				var cargo = carrier.Trait<Cargo>();
				var passengers = new List<Actor>();
				for (var i = 0; i < cargo.Info.MaxWeight + 1; i++)
				{
					var passenger = Create("republic-pla", new CPos(18, 10));
					passengers.Add(passenger);
					Assert.That(cargo.Load(carrier, passenger), Is.EqualTo(i < cargo.Info.MaxWeight), name + " capacity boundary");
					if (i < cargo.Info.MaxWeight) world.Remove(passenger);
				}
				foreach (var passenger in passengers.Take(cargo.Info.MaxWeight))
				{
					Assert.That(cargo.Unload(carrier, passenger), Is.SameAs(passenger));
					world.Add(passenger);
					Assert.That(passenger.Trait<Passenger>().Transport, Is.Null);
				}
				Assert.That(cargo.IsEmpty(), Is.True);
				foreach (var passenger in passengers) passenger.Dispose();
				if (name == "republic-capc")
				{
					var heavy = Enumerable.Range(0, 3).Select(i => Create("republic-howi", new CPos(18, 10))).ToArray();
					for (var i = 0; i < heavy.Length; i++)
					{
						Assert.That(cargo.Load(carrier, heavy[i]), Is.EqualTo(i < 2), "Twelve-slot landing craft must hold exactly two six-slot artillery units.");
						if (i < 2) world.Remove(heavy[i]);
					}
					foreach (var passenger in heavy.Take(2)) { cargo.Unload(carrier, passenger); world.Add(passenger); }
					foreach (var passenger in heavy) passenger.Dispose();
				}
				carrier.Dispose(); Tick(1);
			}
			Console.WriteLine("Republic transport: IFV 8, helicopter 10, landing craft 12 infantry capacity and artillery six-slot weight verified through real load/unload callbacks.");
		}

		void VerifyGunner()
		{
			var vehicle = Create("republic-bggy", new CPos(17, 10));
			var cargo = vehicle.Trait<Cargo>();
			Tick(1);
			var occupants = new[] { "republic-pla", "republic-engineer", "republic-hovi", "republic-ghost2" }
				.Select(name => Create(name, new CPos(18, 10))).ToArray();
			Dictionary<string, int> Conditions() => (Dictionary<string, int>)typeof(Actor).GetField("conditionCache", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(vehicle);
			void Mode(string expected)
			{
				Assert.That(Conditions().Where(p => p.Key.StartsWith("ifv-", StringComparison.Ordinal) && p.Value > 0).Select(p => p.Key),
					Is.EqualTo(expected == null ? Array.Empty<string>() : new[] { expected }), "Exactly one first-passenger weapon mode may be active.");
			}
			foreach (var passenger in occupants)
			{
				Assert.That(cargo.Load(vehicle, passenger), Is.True);
				world.Remove(passenger);
				Mode("ifv-mg");
			}
			Assert.That(cargo.Passengers.Count(), Is.EqualTo(4));
			foreach (var pair in occupants.Zip(new[] { "ifv-repair", "ifv-chrono", "ifv-hero", (string)null }))
			{
				Assert.That(cargo.Unload(vehicle, pair.First), Is.SameAs(pair.First));
				world.Add(pair.First);
				Mode(pair.Second);
			}
			Assert.That(cargo.IsEmpty(), Is.True);
			Console.WriteLine("Republic gunner: PLA, engineer, chrono and SEAL select exclusive modes through real Cargo load/unload callbacks.");
		}

		public void SetUp()
		{
			world = null; mod = null;
			Game.InitializeSettings(Arguments.Empty);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData; oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound) { DisableAllSounds = true };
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
			var wanted = new[] { "BuildableInfo", "ValuedInfo", "HealthInfo", "BuildingInfo", "MobileInfo", "TransformsInfo", "ExitInfo", "ProductionInfo", "RallyPointInfo", "PowerInfo", "GrantConditionOnPowerStateInfo", "ProvidesPrerequisiteInfo", "GainsExperienceInfo", "GrantConditionOnDeployInfo", "PortableChronoInfo", "RepublicArmoryInfo", "RepublicArmoryTrainingInfo", "HarvesterInfo", "DockClientManagerInfo", "DockHostInfo", "StoresResourcesInfo", "StoresPlayerResourcesInfo", "TargetableInfo", "RevealsShroudInfo", "CargoInfo", "PassengerInfo", "RepublicGunnerInfo", "ChangesHealthInfo", "AircraftInfo" };
			foreach (var name in new[] { "gapowr", "napowr", "republic-amcv", "republic-gacnst", "republic-gapowr", "republic-napowr", "republic-cmcv", "republic-cacnst", "republic-capowr", "republic-carefn", "republic-cahand", "republic-caweap", "republic-pla", "republic-char", "republic-ltnk", "republic-catech", "republic-caarmr", "republic-bggy", "republic-hovi", "republic-ghost2", "republic-engineer", "republic-howi", "republic-seek", "republic-capc" })
			{
				var nodes = sourceRules.Actors[name].TraitInfos<TraitInfo>().Where(t => wanted.Contains(t.GetType().Name))
					.Select(t => new MiniYamlNode(t.GetType().Name[..^4] + (t.InstanceName == null ? "" : "@" + t.InstanceName), SerializeTrait(t))).ToList();
				for (var i = 0; i < nodes.Count; i++)
					if (nodes[i].Key == "RallyPoint") nodes[i] = nodes[i].WithValue(nodes[i].Value.WithNodes(nodes[i].Value.Nodes.Where(n => n.Key != "Image").Append(new MiniYamlNode("Image", ""))));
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
	GrantConditionOnPrerequisiteManager:
	DeveloperMode:
	PlayerResources:
		DefaultCash: 10000
		SelectableCash: 10000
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
			var techProviders = sourceRules.Actors["player"].TraitInfos<TraitInfo>().Where(t => t.GetType().Name is "ProvidesPrerequisiteInfo" or "PlayerProvidesPrerequisiteInfo" or "ProvidesTechPrerequisiteInfo")
				.Select(t => new MiniYamlNode(t.GetType().Name[..^4] + (t.InstanceName == null ? "" : "@" + t.InstanceName), OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(t)));
			fixtureRules = fixtureRules.Select(n => n.Key == "Player" ? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Concat(techProviders))) : n).ToList();

			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), fixtureRules.WriteToString());
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), "");
			using var manifestCheck = new Manifest("republic-world-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["republic-world-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 48, 32))
			{
				map.RequiresMod = "republic-world-test";
				map.SetBounds(new PPos(1, 1), new PPos(46, 30));
				
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: cuba\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: cuba\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: cuba\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "republic-world-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			foreach (var player in world.Players)
				foreach (var trait in player.PlayerActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
			// Clear-cell mechanics scenario; fog and rendered visibility are separate acceptance checks.
			owner.Shroud.OnShroudChanged += _ => { };
			owner.Shroud.ExploreAll();
		}

				public void TearDown()
		{
			world?.Dispose(); mod?.Dispose(); Game.Sound?.Dispose(); Game.Sound = oldSound; Game.ModData = oldMod;
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, oldOrders);
			if (directory != null) Directory.Delete(directory, true);
		}

		Actor Create(string type, CPos cell, Player player = null) => world.CreateActor(type,
			new TypeDictionary { new OwnerInit(player ?? owner), new LocationInit(cell) });
		void Tick(int count) { for (var i = 0; i < count; i++) world.Tick(); }

	}
}
