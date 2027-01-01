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
	// Uses the real production exit, movement, tech tree and power conditions from RA2 rules.
	[TestFixture, NonParallelizable]
	public class RobotFactoryExitRuntimeTest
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
			directory = Path.Combine(Path.GetFullPath(Path.GetTempPath()), "robot-exit-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "robot-test"); Directory.CreateDirectory(modPath);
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
		$robot-test: test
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
			var actors = MiniYaml.Merge(new[] { "defaults", "allied-vehicles", "allied-structures", "allied-infantry", "soviet-structures", "yuri-structures" }
				.Select(name => MiniYaml.FromFile(Path.Combine(root.FullName, $"mods/ra2/rules/{name}.yaml"))));
			var actorNodes = new List<MiniYamlNode>();
			foreach (var name in new[] { "robo", "gaweap", "naweap", "yaweap", "garobo", "gapowr", "gacnst", "gapile", "nahand", "yabrck", "dog", "e1" })
			{
				var actor = actors.Single(n => n.Key == name);
				var isUnit = name is "robo" or "dog" or "e1";
				var wanted = isUnit ? new[] { "Buildable", "Valued", "Mobile", "Hovers", "GrantConditionOnPrerequisite@ROBOT_CONTROL", "RejectsOrders@NO_CONTROL" } :
					new[] { "Buildable", "Valued", "Building", "Exit@1", "Production", "RallyPoint", "Power", "GrantConditionOnPowerState@LOWPOWER" };
				actorNodes.Add(new MiniYamlNode(name, new MiniYaml(null, new[] { new MiniYamlNode("Inherits", name is "dog" or "e1" ? "^FootUnit" : isUnit ? "^Unit" : "^Building") }
					.Concat(actor.Value.Nodes.Where(n => (wanted.Contains(n.Key) || n.Key.StartsWith("Exit@") || n.Key.StartsWith("ProvidesPrerequisite"))).Select(n => n.Key == "RallyPoint" ?
						n.WithValue(n.Value.WithNodes(n.Value.Nodes.Append(new MiniYamlNode("Image", "")))) : n)))));
			}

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
	GrantConditionOnPrerequisiteManager:
	DeveloperMode:
	PlayerResources:
		DefaultCash: 10000
		SelectableCash: 10000
	PowerManager:
	ClassicProductionQueue@Vehicle:
		Type: Vehicle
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
^FootUnit:
	Inherits: ^Unit
	Mobile:
		Locomotor: foot
		Speed: 60
fixture-wall:
	Inherits: ^Building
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
			var giIndex = fixtureRules.FindIndex(n => n.Key == "e1");
			var giRules = fixtureRules[giIndex];
			fixtureRules[giIndex] = giRules.WithValue(giRules.Value.WithNodes(giRules.Value.Nodes.Append(
				new MiniYamlNode("GrantCondition", new MiniYaml(null, new[] { new MiniYamlNode("Condition", "undeployed") })))));
			var treeBuilding = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/trees.yaml"))
				.Single(n => n.Key == "^PassableTree").Value.Nodes.Single(n => n.Key == "Building");
			fixtureRules.Add(new MiniYamlNode("tree01", new MiniYaml(null, new[]
			{
				new MiniYamlNode("Inherits", "^Building"), treeBuilding
			})));

			// Exercise canonical water/shore locomotion instead of a fixture-only approximation.
			var locomotors = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/world.yaml"))
				.Single(n => n.Key == "^BaseWorld").Value.Nodes.Where(n => n.Key is "Locomotor@AMPHIBIOUS" or "Locomotor@FOOT");
			fixtureRules = fixtureRules.Select(n => n.Key == "World" ? n.WithValue(n.Value.WithNodes(
				n.Value.Nodes.Where(t => t.Key != "Locomotor").Concat(locomotors))) : n).ToList();
			var techProviders = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/player.yaml"))
				.Single(n => n.Key == "Player").Value.Nodes.Where(n => n.Key.StartsWith("ProvidesTechPrerequisite") || n.Key == "DebugEliteProductionIconOverlay");
			fixtureRules = fixtureRules.Select(n => n.Key == "Player" ? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Concat(techProviders))) : n).ToList();
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), fixtureRules.WriteToString());
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), "");
			using var manifestCheck = new Manifest("robot-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["robot-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "robot-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "robot-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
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

		[Test]
		public void DebugEliteProductionCameoTracksOwnerToggleAndActualRankEligibility()
		{
			var overlay = owner.PlayerActor.TraitsImplementing<IProductionIconOverlay>().SingleOrDefault();
			Assert.That(overlay, Is.Not.Null, "Canonical player must expose elite production through the shared production overlay interface.");
			var mode = owner.PlayerActor.Trait<DeveloperMode>();
			world.LobbyInfo.GlobalSettings.Multiplayer = false;
			world.LobbyInfo.GlobalSettings.Dedicated = false;
			world.LobbyInfo.Clients.Clear();
			world.LobbyInfo.GlobalSettings.LobbyOptions["cheats"] = new Session.LobbyOptionState { Value = "True" };
			((INotifyCreated)mode).Created(owner.PlayerActor);
			var rankable = world.Map.Rules.Actors["ordinary"];
			Assert.That(overlay.IsOverlayActive(rankable), Is.False);
			Assert.That(overlay.Palette, Is.EqualTo("pips"));
			mode.ResolveOrder(owner.PlayerActor, new Order("DevEliteBuild", owner.PlayerActor, false));
			Assert.That(overlay.IsOverlayActive(rankable), Is.True);
			Assert.That(overlay.IsOverlayActive(world.Map.Rules.Actors["robo"]), Is.False);
			Assert.That(overlay.IsOverlayActive(world.Map.Rules.Actors["gaweap"]), Is.False);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			Assert.That(enemy.PlayerActor.TraitsImplementing<IProductionIconOverlay>().Single().IsOverlayActive(rankable), Is.False);
			mode.ResolveOrder(owner.PlayerActor, new Order("DevEliteBuild", owner.PlayerActor, false));
			Assert.That(overlay.IsOverlayActive(rankable), Is.False, "Toggle off must hide immediately without a tech tree refresh.");
			mode.ResolveOrder(owner.PlayerActor, new Order("DevEliteBuild", owner.PlayerActor, false));
			world.LobbyInfo.GlobalSettings.Dedicated = true;
			((INotifyCreated)mode).Created(owner.PlayerActor);
			Assert.That(overlay.IsOverlayActive(rankable), Is.False, "Cached toggle must never bypass forbidden-room cheat gating.");
		}

		[TestCase(60, 48)]
		[TestCase(96, 72)]
		[TestCase(180, 120)]
		public void DebugEliteProductionRankFitsClassicPhoneAndHdCameos(int width, int height)
		{
			var overlay = owner.PlayerActor.TraitsImplementing<IProductionIconOverlay>().Single();
			using var sheet = new Sheet(SheetType.Indexed, new Size(32, 32));
			var sprite = new Sprite(sheet, new Rectangle(0, 0, 9, 14), TextureChannel.Red, DebugEliteProductionIconOverlay.SpriteScale);
			typeof(DebugEliteProductionIconOverlay).GetField("sprite", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(overlay, sprite);
			var offset = overlay.Offset(new float2(width, height));
			var center = new float2(width / 2f, height / 2f) + offset;
			Assert.That(center.X - sprite.Size.X / 2, Is.GreaterThanOrEqualTo(0));
			Assert.That(center.Y - sprite.Size.Y / 2, Is.GreaterThanOrEqualTo(0));
			Assert.That(center.X + sprite.Size.X / 2, Is.EqualTo(width - 2));
			Assert.That(sprite.Size.Y, Is.LessThanOrEqualTo(48 / 2f), "Badge must leave the lower half of the classic cameo available for its name.");
			Assert.That(center.Y - sprite.Size.Y / 2, Is.EqualTo(2));
		}

		[TestCase(false, false)]
		[TestCase(false, true)]
		[TestCase(true, false)]
		[TestCase(true, true)]
		public void EliteToggleChangesEffectiveProductionForOnlyTheIssuingPlayer(bool lobbyEnabled, bool allCheats)
		{
			var factory = Factory();
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var settings = world.LobbyInfo.GlobalSettings;
			settings.Skirmish = true;
			settings.Multiplayer = settings.Dedicated = false;
			world.LobbyInfo.Clients.Clear();
			settings.LobbyOptions["cheats"] = new Session.LobbyOptionState { Value = "True" };
			settings.LobbyOptions[SkirmishHeroUnlockPolicy.EliteProductionOptionId] =
				new Session.LobbyOptionState { Value = lobbyEnabled.ToString() };
			world.LobbyInfo.Clients.Add(new Session.Client { Slot = "Owner", Index = 1 });
			SkirmishHeroUnlockPolicy.PrepareElitePreset(world.LobbyInfo);

			var mode = owner.PlayerActor.Trait<DeveloperMode>();
			var other = enemy.PlayerActor.Trait<DeveloperMode>();
			((INotifyCreated)mode).Created(owner.PlayerActor);
			((INotifyCreated)other).Created(enemy.PlayerActor);
			CreateMapPlayers.ApplyElitePreset(owner.PlayerActor);
			CreateMapPlayers.ApplyElitePreset(enemy.PlayerActor);
			if (allCheats)
				mode.ResolveOrder(owner.PlayerActor, new Order("DevAll", owner.PlayerActor, false));

			var rankable = world.Map.Rules.Actors["ordinary"];
			var overlay = owner.PlayerActor.TraitsImplementing<IProductionIconOverlay>().Single();
			var expected = lobbyEnabled || allCheats;
			Assert.That(mode.EliteBuild, Is.EqualTo(expected));
			for (var i = 0; i < 6; i++)
			{
				mode.ResolveOrder(owner.PlayerActor, new Order("DevEliteBuild", owner.PlayerActor, false));
				expected = !expected;
				Assert.That(mode.EliteBuild, Is.EqualTo(expected), $"Toggle {i + 1}");
				Assert.That(overlay.IsOverlayActive(rankable), Is.EqualTo(expected));
				Assert.That(mode.FastBuild, Is.EqualTo(allCheats));
				Assert.That(other.EliteBuild, Is.EqualTo(lobbyEnabled));
				Assert.That(SkirmishHeroUnlockPolicy.EliteProductionSelected(settings), Is.EqualTo(lobbyEnabled));

				var before = world.Actors.ToHashSet();
				factory.Trait<Production>().DoProduction(factory, rankable, null, "Vehicle",
					new TypeDictionary { new OwnerInit(owner), new LocationInit(new CPos(12 + i, 4)) });
				Tick(1);
				var unit = world.Actors.Single(a => a.Info == rankable && !before.Contains(a));
				var experience = unit.Trait<GainsExperience>();
				Assert.That(experience.Level, Is.EqualTo(expected ? experience.MaxLevel : 0));
			}
		}

		[Test]
		public void DebugEliteProductionOnlyPromotesFutureUnitsOwnedByEnabledPlayer()
		{
			var factory = Factory();
			var mode = owner.PlayerActor.Trait<DeveloperMode>();
			world.LobbyInfo.GlobalSettings.Multiplayer = false;
			world.LobbyInfo.GlobalSettings.Dedicated = false;
			world.LobbyInfo.Clients.Clear();
			world.LobbyInfo.GlobalSettings.LobbyOptions["cheats"] = new Session.LobbyOptionState { Value = "True" };
			((INotifyCreated)mode).Created(owner.PlayerActor);
			Assert.That(mode.Enabled, Is.True);
			Actor Produce(Player player)
			{
				var before = world.Actors.ToHashSet();
				factory.Trait<Production>().DoProduction(factory, world.Map.Rules.Actors["ordinary"], null, "Vehicle",
					new TypeDictionary { new OwnerInit(player), new LocationInit(new CPos(12, 4)) });
				Tick(1);
				return world.Actors.Single(a => a.Info.Name == "ordinary" && !before.Contains(a));
			}
			var existing = Produce(owner);
			Assert.That(existing.Trait<GainsExperience>().Level, Is.Zero);
			mode.ResolveOrder(owner.PlayerActor, new Order("DevEliteBuild", owner.PlayerActor, false));
			var elite = Produce(owner);
			Assert.That(elite.Trait<GainsExperience>().Level, Is.EqualTo(2), "New production must enter at maximum rank.");
			Assert.That(existing.Trait<GainsExperience>().Level, Is.Zero, "Existing units must retain their rank.");
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			Assert.That(Produce(enemy).Trait<GainsExperience>().Level, Is.Zero);
			mode.ResolveOrder(owner.PlayerActor, new Order("DevEliteBuild", owner.PlayerActor, false));
			Assert.That(Produce(owner).Trait<GainsExperience>().Level, Is.Zero);
			Assert.That(elite.Trait<GainsExperience>().Level, Is.EqualTo(2), "Turning off must not demote units.");
			mode.ResolveOrder(owner.PlayerActor, new Order("DevAll", owner.PlayerActor, false));
			Assert.That(Produce(owner).Trait<GainsExperience>().Level, Is.EqualTo(2), "All cheats includes elite production.");
			// Actors without veterancy must still be produced safely.
			factory.Trait<Production>().DoProduction(factory, world.Map.Rules.Actors["robo"], null, "Vehicle",
				new TypeDictionary { new OwnerInit(owner), new LocationInit(new CPos(14, 4)) });
			Tick(1);
			Assert.That(world.Actors.Any(a => a.Info.Name == "robo"), Is.True);
			world.LobbyInfo.GlobalSettings.Dedicated = true;
			((INotifyCreated)mode).Created(owner.PlayerActor);
			Assert.That(mode.Enabled, Is.False);
			mode.ResolveOrder(owner.PlayerActor, new Order("DevEliteBuild", owner.PlayerActor, false));
			Assert.That(Produce(owner).Trait<GainsExperience>().Level, Is.Zero, "A forbidden room cannot apply cached or requested cheats.");
		}

		Actor Factory(bool powered = true)
		{
			if (powered) Create("gapowr", new CPos(2, 2));
			Create("garobo", new CPos(2, 6));
			var factory = Create("gaweap", new CPos(7, 4));
			Tick(10);
			return factory;
		}

		Actor Produce(Actor factory)
		{
			Assert.That(factory.Trait<Production>().Produce(factory, world.Map.Rules.Actors["robo"], "Vehicle",
				new TypeDictionary { new OwnerInit(owner) }, 600), Is.True);
			Tick(1);
			return world.Actors.Last(a => a.Info.Name == "robo");
		}

		[Test]
		public void PoweredRobotBobsWithoutMovingThenLandsAndRisesWithControllerPower()
		{
			var factory = Factory();
			var robot = Create("robo", new CPos(15, 5));
			var hover = robot.TraitOrDefault<Hovers>();
			Assert.That(hover, Is.Not.Null, "Retail hover locomotion needs a visual hover trait.");
			var position = robot.CenterPosition;
			Tick(100);
			var heights = new HashSet<int>();
			for (var i = 0; i < 32; i++)
			{
				Tick(1);
				heights.Add(hover.WorldVisualOffset.Z);
				Assert.That(robot.CenterPosition, Is.EqualTo(position), "Hover must not alter gameplay position or cell occupancy.");
			}
			Assert.That(heights.Count, Is.GreaterThan(2));
			Assert.That(heights.Min(), Is.GreaterThan(0));
			world.Actors.Single(a => a.Info.Name == "gapowr").Kill(factory);
			Tick(100);
			Assert.That(hover.IsTraitDisabled, Is.True);
			Assert.That(hover.WorldVisualOffset.Z, Is.InRange(-10, 0));
			Assert.That(robot.AcceptsOrder("Move"), Is.False);
			Assert.That(robot.CenterPosition, Is.EqualTo(position));
			Create("gapowr", new CPos(2, 2));
			Tick(100);
			Assert.That(hover.IsTraitDisabled, Is.False);
			Assert.That(hover.WorldVisualOffset.Z, Is.GreaterThan(0));
			Assert.That(robot.AcceptsOrder("Move"), Is.True);
			world.Actors.Single(a => a.Info.Name == "garobo").Kill(factory);
			Tick(100);
			Assert.That(hover.IsTraitDisabled, Is.True);
			Assert.That(hover.WorldVisualOffset.Z, Is.InRange(-10, 0));
		}

		[Test]
		public void ActualAlliedQueuesExposeControlCenterThenRobotAndRequireCompletedPrerequisites()
		{
			Create("gacnst", new CPos(1, 1));
			Create("gapowr", new CPos(1, 7));
			Tick(10);
			var queues = owner.PlayerActor.TraitsImplementing<ClassicProductionQueue>().ToArray();
			var building = queues.Single(q => q.Info.Type == "Building");
			var vehicle = queues.Single(q => q.Info.Type == "Vehicle");
			Assert.That(building.AllItems().Select(a => a.Name), Does.Contain("garobo"), "Control center must appear as a locked building before its factory prerequisite.");
			Assert.That(building.BuildableItems().Select(a => a.Name), Does.Not.Contain("garobo"));
			var factory = Create("gaweap", new CPos(7, 4));
			Tick(10);
			Assert.That(building.BuildableItems().Select(a => a.Name), Does.Contain("garobo"));
			Assert.That(vehicle.AllItems().Select(a => a.Name), Does.Contain("robo"), "Actual factory queue must expose the robot cameo before its center is built.");
			Assert.That(vehicle.BuildableItems().Select(a => a.Name), Does.Not.Contain("robo"));
			var center = Create("garobo", new CPos(14, 1));
			Tick(10);
			Assert.That(vehicle.BuildableItems().Select(a => a.Name), Does.Contain("robo"));
			var robot = Produce(factory);
			Tick(150);
			Assert.That(robot.Trait<Mobile>().IsTraitPaused, Is.False);
			Assert.That(robot.AcceptsOrder("Move"), Is.True);
			center.Kill(factory); Tick(10);
			Assert.That(vehicle.BuildableItems().Select(a => a.Name), Does.Not.Contain("robo"));
			Assert.That(robot.Trait<Mobile>().IsTraitPaused, Is.True);
			Assert.That(robot.AcceptsOrder("Move"), Is.False);
		}

		[Test]
		public void PoweredRobotLeavesFactoryAndReachesRallyPoint()
		{
			var factory = Factory();
			var robot = Produce(factory);
			Assert.That(robot.Trait<Mobile>().IsTraitPaused, Is.False);
			Tick(150);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(factory.Trait<RallyPoint>().Path.Single())));
			Assert.That(robot.IsIdle, Is.True);
		}

		[Test]
		public void SuccessiveVehiclesClearFactoryWithoutAnExplicitRallyPoint()
		{
			var factory = Factory();
			factory.Trait<RallyPoint>().Path.Clear();
			var exit = factory.Location + factory.Trait<Exit>().Info.ExitCell;
			var preferredEgress = exit + new CVec(1, 0);
			for (var i = 0; i < 4; i++)
			{
				Assert.That(factory.Trait<Production>().Produce(factory, world.Map.Rules.Actors["ordinary"], "Vehicle",
					new TypeDictionary { new OwnerInit(owner) }, 600), Is.True);
				Tick(1);
				var vehicle = world.Actors.Last(a => a.Info.Name == "ordinary");
				Tick(150);
				Assert.That(vehicle.Location, Is.Not.EqualTo(exit));
				Assert.That(vehicle.IsIdle, Is.True);
				if (i == 0)
					Assert.That(vehicle.Location, Is.EqualTo(preferredEgress));
			}

			Assert.That(world.Actors.Where(a => a.Info.Name == "ordinary").Select(a => a.Location).Distinct().Count(),
				Is.EqualTo(4));
		}

		[Test]
		public void ParkedFriendlyVehicleYieldsAtTheOnlyFactoryEgress()
		{
			var factory = Factory();
			factory.Trait<RallyPoint>().Path.Clear();
			Create("fixture-wall", new CPos(12, 4));
			Create("fixture-wall", new CPos(12, 6));
			Create("fixture-wall", new CPos(11, 3));
			Create("fixture-wall", new CPos(11, 7));
			var egress = new CPos(12, 5);
			var blocker = Create("ordinary", egress);
			Tick(5);

			Assert.That(factory.Trait<Production>().Produce(factory, world.Map.Rules.Actors["ordinary"], "Vehicle",
				new TypeDictionary { new OwnerInit(owner) }, 600), Is.True);
			Tick(150);
			var produced = world.Actors.Last(a => a.Info.Name == "ordinary");
			Assert.That(blocker.Location, Is.Not.EqualTo(egress));
			Assert.That(produced.Location, Is.EqualTo(egress));
		}

		[TestCase("gaweap")]
		[TestCase("naweap")]
		[TestCase("yaweap")]
		public void VehicleUsesPassableApronToGoAroundBuildingsInFrontOfFactory(string type)
		{
			var factory = Create(type, new CPos(7, 4));
			Tick(10);
			factory.Trait<RallyPoint>().Path.Clear();
			var blocked = new[] { new CPos(12, 4), new CPos(12, 5), new CPos(12, 6) };
			foreach (var cell in blocked)
				Create("fixture-wall", cell);

			Assert.That(factory.Trait<Production>().Produce(factory, world.Map.Rules.Actors["ordinary"], "Vehicle",
				new TypeDictionary { new OwnerInit(owner) }, 600), Is.True, "An open route around the factory apron must remain usable.");
			Tick(1);
			var vehicle = world.Actors.Single(a => a.Info.Name == "ordinary");
			var footprint = factory.Info.TraitInfo<BuildingInfo>();
			for (var tick = 0; tick < 200; tick++)
			{
				Tick(1);
				Assert.That(blocked, Does.Not.Contain(world.Map.CellContaining(vehicle.CenterPosition)), "Exit movement must never cross another building.");
			}

			Assert.That(footprint.Footprint.ContainsKey(vehicle.Location - factory.Location), Is.False,
				"The vehicle must leave the entire factory footprint, including passable apron cells.");
			Assert.That(vehicle.IsIdle, Is.True);
		}

		[TestCase("gaweap")]
		[TestCase("naweap")]
		[TestCase("yaweap")]
		public void SuccessiveVehiclesUseSideRouteWithoutOverlappingBuildings(string type)
		{
			var factory = Create(type, new CPos(7, 4));
			Tick(10);
			factory.Trait<RallyPoint>().Path.Clear();
			var blocked = new[] { new CPos(12, 4), new CPos(12, 5), new CPos(12, 6) };
			foreach (var cell in blocked)
				Create("fixture-wall", cell);

			for (var index = 0; index < 8; index++)
			{
				var produced = false;
				for (var tick = 0; tick < 300; tick++)
				{
					if (!produced)
						produced = factory.Trait<Production>().Produce(factory, world.Map.Rules.Actors["ordinary"], "Vehicle",
							new TypeDictionary { new OwnerInit(owner) }, 600);
					Tick(1);
					foreach (var vehicle in world.Actors.Where(a => a.Info.Name == "ordinary"))
						Assert.That(blocked, Does.Not.Contain(world.Map.CellContaining(vehicle.CenterPosition)));
				}

				Assert.That(produced, Is.True, "Side routes must remain usable during repeated production.");
			}

			var footprint = factory.Info.TraitInfo<BuildingInfo>();
			var vehicles = world.Actors.Where(a => a.Info.Name == "ordinary").ToArray();
			Assert.That(vehicles.Length, Is.EqualTo(8));
			Assert.That(vehicles.All(a => !footprint.Footprint.ContainsKey(a.Location - factory.Location)), Is.True);
			Assert.That(vehicles.Select(a => a.Location).Distinct().Count(), Is.EqualTo(8));
		}

		[Test]
		public void FactoryReservesExitBeforeDeferredActorCreation()
		{
			var factory = Factory();
			var production = factory.Trait<Production>();
			var actor = world.Map.Rules.Actors["ordinary"];
			Assert.That(production.Produce(factory, actor, "Vehicle", new TypeDictionary { new OwnerInit(owner) }, 600), Is.True);
			Assert.That(production.Produce(factory, actor, "Vehicle", new TypeDictionary { new OwnerInit(owner) }, 600), Is.False,
				"Two production requests in one tick must not create overlapping vehicles at the same exit.");
			Tick(1);
			Assert.That(world.Actors.Count(a => a.Info.Name == "ordinary"), Is.EqualTo(1));
		}

		[Test]
		public void FactoryWaitsForAnExitRouteBeforeSpawning()
		{
			var factory = Factory();
			factory.Trait<RallyPoint>().Path.Clear();
			Create("fixture-wall", new CPos(12, 4));
			var wall = Create("fixture-wall", new CPos(12, 5));
			Create("fixture-wall", new CPos(12, 6));
			Create("fixture-wall", new CPos(11, 3));
			Create("fixture-wall", new CPos(11, 7));
			var actor = world.Map.Rules.Actors["ordinary"];
			var production = factory.Trait<Production>();

			Assert.That(production.Produce(factory, actor, "Vehicle", new TypeDictionary { new OwnerInit(owner) }, 600), Is.False);
			wall.Kill(factory);
			Tick(5);
			Assert.That(production.Produce(factory, actor, "Vehicle", new TypeDictionary { new OwnerInit(owner) }, 600), Is.True);
			Tick(150);
			Assert.That(world.Actors.Single(a => a.Info.Name == "ordinary").Location, Is.EqualTo(new CPos(12, 5)));
		}

		[TestCase("gapile", "e1")]
		[TestCase("gapile", "dog")]
		[TestCase("nahand", "e1")]
		[TestCase("nahand", "dog")]
		[TestCase("yabrck", "e1")]
		[TestCase("yabrck", "dog")]
		public void InfantryAndDogsLeaveTheBarracksExit(string building, string unit)
		{
			var barracks = Create(building, new CPos(7, 4));
			Tick(10);
			barracks.Trait<RallyPoint>().Path.Clear();
			var exits = barracks.TraitsImplementing<Exit>().Select(exit => barracks.Location + exit.Info.ExitCell).ToArray();
			Assert.That(barracks.Trait<Production>().Produce(barracks, world.Map.Rules.Actors[unit], "Infantry",
				new TypeDictionary { new OwnerInit(owner) }, 200), Is.True);
			Tick(150);
			Assert.That(exits, Does.Not.Contain(world.Actors.Single(a => a.Info.Name == unit).Location));
		}

		[TestCase("e1")]
		[TestCase("dog")]
		public void TwoRowsOfFootUnitsYieldToAVehicleUsingAShortCorridor(string unit)
		{
			for (var x = 6; x <= 12; x++)
			{
				Create("fixture-wall", new CPos(x, 4));
				Create("fixture-wall", new CPos(x, 6));
			}

			var rear = Create(unit, new CPos(8, 5));
			var front = Create(unit, new CPos(9, 5));
			var vehicle = Create("ordinary", new CPos(7, 5));
			var destination = new CPos(10, 5);
			Tick(5);

			vehicle.QueueActivity(vehicle.Trait<Mobile>().MoveTo(destination, 8));
			Tick(250);

			Assert.That(vehicle.Location, Is.EqualTo(destination));
			Assert.That(rear.Location, Is.Not.EqualTo(vehicle.Location));
			Assert.That(front.Location, Is.Not.EqualTo(vehicle.Location));
		}

		[TestCase("e1")]
		[TestCase("dog")]
		public void FootUnitYieldsWhenVehicleIsOrderedOntoItsCell(string unit)
		{
			var destination = new CPos(8, 5);
			var blocker = Create(unit, destination);
			var vehicle = Create("ordinary", new CPos(7, 5));
			Tick(5);

			vehicle.QueueActivity(vehicle.Trait<Mobile>().MoveTo(destination, 8, evaluateNearestMovableCell: true));
			Tick(150);

			Assert.That(blocker.Location, Is.Not.EqualTo(destination));
			Assert.That(vehicle.Location, Is.EqualTo(destination));
		}

		[Test]
		public void GroundVehicleCanStopOnTreeCell()
		{
			var cell = new CPos(12, 5);
			Create("tree01", cell);
			var vehicle = Create("ordinary", new CPos(10, 5));
			vehicle.QueueActivity(vehicle.Trait<Mobile>().MoveTo(cell, 0));
			Tick(150);

			Assert.That(vehicle.Location, Is.EqualTo(cell));
			Assert.That(vehicle.IsIdle, Is.True);
		}

		[Test]
		public void RobotProducedWithoutPowerClearsFactoryThenStopsAndResumesRallyWhenPowerReturns()
		{
			var factory = Factory(false);
			var robot = Produce(factory);
			Tick(150);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(new CPos(11, 5))), "Uncontrolled robot must clear the factory interior before stopping at its exit.");
			Assert.That(robot.Trait<Mobile>().IsTraitPaused, Is.True);
			Assert.That(robot.AcceptsOrder("Move"), Is.False);
			Create("gapowr", new CPos(2, 2)); Tick(150);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(factory.Trait<RallyPoint>().Path.Single())));
			Assert.That(robot.Trait<Mobile>().IsTraitPaused, Is.False);
		}

		[Test]
		public void PowerLossDuringExitFinishesExitThenStopsUntilRestored()
		{
			var factory = Factory();
			var robot = Produce(factory);
			Tick(5);
			world.Actors.Single(a => a.Info.Name == "gapowr").Kill(factory);
			Tick(150);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(new CPos(11, 5))));
			Assert.That(robot.Trait<Mobile>().IsTraitPaused, Is.True);
			Create("gapowr", new CPos(2, 2)); Tick(150);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(factory.Trait<RallyPoint>().Path.Single())));
		}

		[Test]
		public void DisabledRobotBlocksFurtherProductionSafelyAndPowerRestoresFactoryFlow()
		{
			var factory = Factory(false);
			var robot = Produce(factory);
			Tick(150);
			Assert.That(factory.Trait<Production>().Produce(factory, world.Map.Rules.Actors["robo"], "Vehicle",
				new TypeDictionary { new OwnerInit(owner) }, 600), Is.False, "Do not spawn overlapping tanks at an occupied exit.");
			Tick(10);
			Assert.That(world.Actors.Count(a => a.Info.Name == "robo"), Is.EqualTo(1));
			Create("gapowr", new CPos(2, 2)); Tick(150);
			var next = Produce(factory); Tick(150);
			Assert.That(next.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(next.Location)));
			// The occupied rally cell is adjacent to the exit. A further production
			// attempt must nudge this idle, powered robot clear, then succeed.
			var produced = false;
			for (var retry = 0; retry < 100 && !produced; retry++)
			{
				produced = factory.Trait<Production>().Produce(factory, world.Map.Rules.Actors["robo"], "Vehicle",
					new TypeDictionary { new OwnerInit(owner) }, 600);
				Tick(1);
			}
			Assert.That(produced, Is.True, "Powered tanks must not permanently block the production exit.");
			Assert.That(world.Actors.Count(a => a.Info.Name == "robo"), Is.EqualTo(3));
			Assert.That(robot.Trait<Mobile>().IsTraitPaused, Is.False);
		}

		[Test]
		public void LosingAndRestoringControllerStopsAndRestartsFieldMovement()
		{
			var factory = Factory();
			var robot = Produce(factory); Tick(150);
			world.Actors.Single(a => a.Info.Name == "garobo").Kill(factory); Tick(10);
			var pos = robot.CenterPosition;
			robot.QueueActivity(robot.Trait<Mobile>().MoveTo(new CPos(15, 5), 0));
			Tick(50);
			Assert.That(robot.CenterPosition, Is.EqualTo(pos));
			Assert.That(robot.AcceptsOrder("Move"), Is.False);
			Create("garobo", new CPos(2, 6)); Tick(150);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(new CPos(15, 5))));
			Assert.That(robot.AcceptsOrder("Move"), Is.True);
		}

		[Test]
		public void RobotLeavesFactoryAndReachesWaterRallyPoint()
		{
			var factory = Factory();
			world.Map.Tiles[new CPos(13, 5)] = new TerrainTile(1, 0);
			factory.Trait<RallyPoint>().Path = new List<CPos> { new CPos(13, 5) };
			var robot = Produce(factory); Tick(200);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(new CPos(13, 5))));
		}

		[Test]
		public void PoweredRobotCrossesWaterBarrierAndReturnsToLand()
		{
			var factory = Factory();
			for (var y = 1; y <= 10; y++)
				world.Map.Tiles[new CPos(13, y)] = new TerrainTile(1, 0);
			factory.Trait<RallyPoint>().Path = new List<CPos> { new CPos(15, 5) };
			var robot = Produce(factory);
			Tick(300);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(new CPos(15, 5))),
				"Canonical amphibious locomotion must cross a water barrier to reach land.");
			robot.QueueActivity(robot.Trait<Mobile>().MoveTo(new CPos(13, 5), 0));
			Tick(150);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(new CPos(13, 5))));
			Assert.That(world.Map.GetTerrainInfo(robot.Location).Type, Is.EqualTo("Water"));
			robot.QueueActivity(robot.Trait<Mobile>().MoveTo(new CPos(12, 5), 0));
			Tick(150);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(new CPos(12, 5))));
		}

		[Test]
		public void UncontrolledRobotCannotTurnToNewFacing()
		{
			Factory(false);
			var robot = Create("robo", new CPos(15, 5)); Tick(5);
			var mobile = robot.Trait<Mobile>();
			var facing = mobile.Facing;
			robot.QueueActivity(new Turn(robot, facing + new WAngle(256)));
			Tick(20);
			Assert.That(mobile.Facing, Is.EqualTo(facing));
			Assert.That(robot.IsIdle, Is.False);
			Create("gapowr", new CPos(2, 2)); Tick(40);
			Assert.That(mobile.Facing, Is.EqualTo(facing + new WAngle(256)));
		}


		[Test]
		public void PowerLossAfterExitStopsFieldMovementUntilPowerReturns()
		{
			var factory = Factory();
			var robot = Produce(factory); Tick(150);
			world.Actors.Single(a => a.Info.Name == "gapowr").Kill(factory); Tick(10);
			var pos = robot.CenterPosition;
			robot.QueueActivity(robot.Trait<Mobile>().MoveTo(new CPos(15, 5), 0)); Tick(50);
			Assert.That(robot.CenterPosition, Is.EqualTo(pos));
			Assert.That(robot.AcceptsOrder("Move"), Is.False);
			Create("gapowr", new CPos(2, 2)); Tick(150);
			Assert.That(robot.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(new CPos(15, 5))));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ChronodisabledOrdinaryUnitOnlyCompletesAlreadyAlignedTurn(bool alreadyAligned)
		{
			var unit = Create("ordinary", new CPos(15, 5));
			var mobile = unit.Trait<Mobile>();
			var facing = mobile.Facing;
			var token = unit.GrantCondition("chronodisable");
			var targetFacing = alreadyAligned ? facing : facing + new WAngle(256);
			unit.QueueActivity(new Turn(unit, targetFacing)); Tick(20);
			Assert.That(mobile.Facing, Is.EqualTo(facing));
			Assert.That(unit.IsIdle, Is.EqualTo(alreadyAligned));
			unit.RevokeCondition(token); Tick(40);
			Assert.That(mobile.Facing, Is.EqualTo(targetFacing));
			Assert.That(unit.IsIdle, Is.True);
		}

	}
}
