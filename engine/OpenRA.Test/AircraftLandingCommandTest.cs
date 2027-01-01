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
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic.Ingame;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Mods.Common.Orders;
using OpenRA.Widgets;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class AircraftLandingCommandTest
	{
		string directory;
		ModData mod;
		World world;
		Sound oldSound;
		ModData oldMod;
		OrderManager oldOrders;
		Player owner;
		object oldFluentBundle;
		static readonly FieldInfo BundleField = typeof(FluentProvider).GetField("modFluentBundle", BindingFlags.Static | BindingFlags.NonPublic);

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
			oldFluentBundle = BundleField.GetValue(null);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData; oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound) { DisableAllSounds = true };
			directory = Path.Combine(Path.GetTempPath(), "aircraft-landing-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "aircraft-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.RA2.Traits.IdleAircraftLandingInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Aircraft landing test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$aircraft-test: test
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
			File.WriteAllText(Path.Combine(modPath, "metrics.yaml"), "Metrics:\n\tWorldSelectCursor: select\n\tWorldDefaultCursor: default\n\tButtonDepth: 0\n\tButtonFont: Regular\n\tButtonTextColor: FFFFFF\n\tButtonTextColorDisabled: 777777\n\tButtonTextContrast: false\n\tButtonTextShadow: false\n\tButtonTextContrastColorDark: 000000\n\tButtonTextContrastColorLight: FFFFFF\n\tButtonTextContrastRadius: 1\n\tButtonCursor: default\n\tClickSound:\n\tClickDisabledSound:\n\tTextFont: Regular\n\tTextColor: FFFFFF\n\tTextContrast: false\n\tTextShadow: false\n\tTextContrastColorDark: 000000\n\tTextContrastColorLight: FFFFFF\n\tTextContrastRadius: 1\n");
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
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), @"World:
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
	PlayerResources:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
helicopter:
	Targetable:
		TargetTypes: Air
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Selectable:
	Aircraft:
		CruiseAltitude: 3072
		LandableTerrainTypes: Clear
		TurnSpeed: 40
		Speed: 140
		AltitudeVelocity: 120
		IdleBehavior: None
		CanHover: true
		CanSlide: true
		VTOL: true
		Repulsable: false
deployable-helicopter:
	Inherits: helicopter
	Aircraft:
		PauseOnCondition: deployed
	GrantConditionOnDeploy:
		DeployedCondition: deployed
		UndeployOnMove: true
landing-deployer:
	Inherits: helicopter
	Aircraft:
		PauseOnCondition: deployed
	AircraftGrantConditionOnDeploy:
		DeployedCondition: deployed
		AllowedTerrainTypes: Clear
		UndeployOnMove: true
service-aircraft:
	Inherits: helicopter
	Aircraft:
		-LandableTerrainTypes:
		TakeOffOnResupply: false
	Rearmable:
		RearmActors: helipad
blocker:
	Targetable:
		TargetTypes: Building
	AlwaysVisible:
	Selectable:
	Building:
		Footprint: x
helipad:
	Inherits: blocker
	Reservable:
");
			using var manifestCheck = new Manifest("aircraft-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["aircraft-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 64, 64))
			{
				map.RequiresMod = "aircraft-test";
				map.SetBounds(new PPos(1, 1), new PPos(62, 62));
				for (var y = 30; y < 55; y++)
					for (var x = 30; x < 55; x++) map.Tiles[new CPos(x, y)] = new TerrainTile(1, 0);
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "aircraft-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
			typeof(World).GetMethod("SetLocalPlayer", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(world, new object[] { owner });
		}

		[TearDown]
		public void TearDown()
		{
			world?.Dispose(); mod?.Dispose(); Game.Sound?.Dispose(); Game.Sound = oldSound; Game.ModData = oldMod;
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, oldOrders);
			BundleField.SetValue(null, oldFluentBundle);
			if (directory != null) Directory.Delete(directory, true);
		}

		Actor Create(string type, CPos cell, Player player = null) => world.CreateActor(type,
			new TypeDictionary { new OwnerInit(player ?? owner), new LocationInit(cell) });
		void Tick(int count) { for (var i = 0; i < count; i++) world.Tick(); }

		Actor Hovering(string type = "helicopter")
		{
			var actor = Create(type, new CPos(5, 5));
			Tick(2);
			actor.CancelActivity();
			actor.Trait<Aircraft>().SetPosition(actor, world.Map.CenterOfCell(new CPos(5, 5)) + new WVec(0, 0, 3072));
			return actor;
		}

		[Test]
		public void ExplicitForceMoveLandsHelicopterAtSelectedClearCell()
		{
			var actor = Hovering();
			var aircraft = actor.Trait<Aircraft>();
			var cell = new CPos(14, 12);
			var target = Target.FromCell(world, cell);
			var targeter = new Aircraft.AircraftMoveOrderTargeter(aircraft);
			var modifiers = TargetModifiers.ForceMove;
			string cursor = null;
			Assert.That(targeter.CanTarget(actor, target, ref modifiers, ref cursor), Is.True);
			var order = aircraft.IssueOrder(actor, targeter, target, false);
			Assert.That(order.OrderString, Is.EqualTo("Land"));
			aircraft.ResolveOrder(actor, order);
			Tick(250);
			Assert.That(actor.Location, Is.EqualTo(cell));
			Assert.That(aircraft.AtLandAltitude, Is.True);
		}

		[Test]
		public void OrdinaryMoveKeepsHelicopterHovering()
		{
			var actor = Hovering();
			var aircraft = actor.Trait<Aircraft>();
			aircraft.ResolveOrder(actor, new Order("Move", actor, Target.FromCell(world, new CPos(14, 12)), false));
			Tick(250);
			Assert.That(aircraft.AtLandAltitude, Is.False);
			Assert.That(world.Map.DistanceAboveTerrain(actor.CenterPosition), Is.EqualTo(aircraft.Info.CruiseAltitude));
		}

		[Test]
		public void LandingOnWaterWithNoNearbyShoreRemainsAirborne()
		{
			var actor = Hovering();
			var aircraft = actor.Trait<Aircraft>();
			aircraft.ResolveOrder(actor, new Order("Land", actor, Target.FromCell(world, new CPos(42, 42)), false));
			Tick(700);
			Assert.That(aircraft.AtLandAltitude, Is.False);
		}

		[Test]
		public void BlockedLandingCellFallsBackToLegalNearbyGround()
		{
			var actor = Hovering();
			var aircraft = actor.Trait<Aircraft>();
			var cell = new CPos(14, 12);
			Create("blocker", cell);
			aircraft.ResolveOrder(actor, new Order("Land", actor, Target.FromCell(world, cell), false));
			Tick(250);
			Assert.That(aircraft.AtLandAltitude, Is.True);
			Assert.That(actor.Location, Is.Not.EqualTo(cell));
			Assert.That(aircraft.CanLand(actor.Location), Is.True);
		}

		[Test]
		public void QueuedLandingWaitsForExistingMoveAndReachesFinalGroundTarget()
		{
			var actor = Hovering();
			var aircraft = actor.Trait<Aircraft>();
			aircraft.ResolveOrder(actor, new Order("Move", actor, Target.FromCell(world, new CPos(22, 6)), false));
			var first = actor.CurrentActivity;
			var landCell = new CPos(14, 12);
			aircraft.ResolveOrder(actor, new Order("Land", actor, Target.FromCell(world, landCell), true));
			Assert.That(actor.CurrentActivity, Is.SameAs(first));
			Tick(400);
			Assert.That(actor.Location, Is.EqualTo(landCell));
			Assert.That(aircraft.AtLandAltitude, Is.True);
		}

		[Test]
		public void HelipadForceEnterStillDocksServiceAircraft()
		{
			var actor = Hovering("service-aircraft");
			var helipad = Create("helipad", new CPos(14, 12));
			var aircraft = actor.Trait<Aircraft>();
			aircraft.ResolveOrder(actor, new Order("ForceEnter", actor, Target.FromActor(helipad), false));
			Tick(400);
			Assert.That(aircraft.AtLandAltitude, Is.True);
			Assert.That(aircraft.ReservedActor, Is.SameAs(helipad));
		}


		[TestCase(false)]
		[TestCase(true)]
		public void DeployedAircraftUndeploysBeforeMove(bool directActivity)
		{
			var actor = Create("deployable-helicopter", new CPos(10, 10));
			Tick(1); actor.CancelActivity();
			var aircraft = actor.Trait<Aircraft>();
			aircraft.SetPosition(actor, world.Map.CenterOfCell(actor.Location));
			var deploy = actor.Trait<GrantConditionOnDeploy>();
			deploy.Deploy();
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Deployed));
			if (directActivity)
				actor.QueueActivity(false, aircraft.MoveTo(new CPos(24, 10)));
			else
				aircraft.ResolveOrder(actor, new Order("Move", actor, Target.FromCell(world, new CPos(24, 10)), false));
			Tick(250);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Undeployed));
			Assert.That(actor.Location, Is.Not.EqualTo(new CPos(10, 10)));
		}


		[Test]
		public void AircraftDeploymentWaitsUntilLandedAndPreservesIdentity()
		{
			var actor = Hovering("landing-deployer");
			var aircraft = actor.Trait<Aircraft>();
			var deploy = actor.Trait<GrantConditionOnDeploy>();
			foreach (var resolver in actor.TraitsImplementing<IResolveOrder>())
				resolver.ResolveOrder(actor, new Order("GrantConditionOnDeploy", actor, false));
			Tick(1);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Undeployed));
			Tick(100);
			Assert.That(aircraft.AtLandAltitude, Is.True);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Deployed));
			Assert.That(actor.Disposed, Is.False);
			aircraft.ResolveOrder(actor, new Order("Move", actor, Target.FromCell(world, new CPos(24, 10)), false));
			Tick(250);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Undeployed));
			Assert.That(actor.Location, Is.Not.EqualTo(new CPos(10, 10)));
		}

		[Test]
		public void AircraftDeploymentRejectsWaterAndCanBeCancelledBeforeLanding()
		{
			var actor = Hovering("landing-deployer");
			var aircraft = actor.Trait<Aircraft>();
			var deploy = actor.Trait<GrantConditionOnDeploy>();
			aircraft.SetPosition(actor, world.Map.CenterOfCell(new CPos(40, 40)) + new WVec(0, 0, 3072));
			foreach (var resolver in actor.TraitsImplementing<IResolveOrder>())
				resolver.ResolveOrder(actor, new Order("GrantConditionOnDeploy", actor, false));
			Tick(100);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Undeployed));
			aircraft.SetPosition(actor, world.Map.CenterOfCell(new CPos(10, 10)) + new WVec(0, 0, 3072));
			foreach (var resolver in actor.TraitsImplementing<IResolveOrder>())
				resolver.ResolveOrder(actor, new Order("GrantConditionOnDeploy", actor, false));
			Tick(1);
			aircraft.ResolveOrder(actor, new Order("Move", actor, Target.FromCell(world, new CPos(24, 10)), false));
			Tick(250);
			Assert.That(deploy.DeployState, Is.EqualTo(DeployState.Undeployed));
		}

		[TestCase("en", "Land")]
		[TestCase("zh-CN", "降落")]
		public void HelicopterSelectionShowsExplicitLandingActionAndServiceAircraftKeepForceMove(string language, string expected)
		{
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var text = File.ReadAllText(Path.Combine(root.FullName, "mods", "ra2", "fluent", language == "en" ? "" : language, "chrome.ftl"));
			BundleField.SetValue(null, new FluentBundle(language, text, error => Assert.Fail(error.Message)));
			var widget = new ContainerWidget();
			var button = new ButtonWidget(mod) { Id = "FORCE_MOVE" };
			var label = new LabelWidget(mod) { Id = "LABEL", GetText = () => "Force" };
			button.AddChild(label);
			button.AddChild(new ImageWidget { Id = "ICON" });
			widget.AddChild(button);
			_ = new CommandBarLogic(widget, world, new Dictionary<string, MiniYaml>());
			var helicopter = Hovering();
			world.Selection.Add(helicopter);
			Assert.That(label.GetText(), Is.EqualTo(expected));
			Sync.RunUnsynced(world, button.OnClick);
			Assert.That(world.OrderGenerator, Is.TypeOf<ForceModifiersOrderGenerator>());
			Assert.That(((ForceModifiersOrderGenerator)world.OrderGenerator).Modifiers, Is.EqualTo(Modifiers.Alt));
			world.Selection.Remove(helicopter);
			world.Selection.Add(Hovering("service-aircraft"));
			Assert.That(label.GetText(), Is.EqualTo("Force"));
		}

		[TestCase(1558, 720, 844, 390, 47, 47)]
		[TestCase(1560, 720, 932, 430, 59, 59)]
		[TestCase(2400, 1080, 914, 411, 0, 0)]
		[TestCase(1180, 820, 1180, 820, 0, 0)]
		public void TouchLandingActionAppearsWithoutMovingAnchoredToggleOrHidingSavedCommands(
			int width, int height, int pointsWidth, int pointsHeight, int left, int right)
		{
			const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
			var bar = new CustomCommandBarWidget(world);
			var buttons = (Dictionary<string, ButtonWidget>)typeof(CustomCommandBarWidget).GetField("buttons", flags).GetValue(bar);
			foreach (var id in CommandBarCatalog.AllIds)
			{
				var button = new ButtonWidget(mod) { Id = id };
				buttons.Add(id, button);
				bar.AddChild(button);
			}
			var landingLabel = new LabelWidget(mod) { Id = "LABEL" };
			var landingIcon = new ImageWidget { Id = "ICON" };
			buttons["FORCE_MOVE"].AddChild(landingLabel);
			buttons["FORCE_MOVE"].AddChild(landingIcon);
			((Dictionary<string, LabelWidget>)typeof(CustomCommandBarWidget).GetField("labels", flags).GetValue(bar))["FORCE_MOVE"] = landingLabel;
			((Dictionary<string, ImageWidget>)typeof(CustomCommandBarWidget).GetField("icons", flags).GetValue(bar))["FORCE_MOVE"] = landingIcon;
			var collapse = new ButtonWidget(mod) { Id = "COLLAPSE_TOGGLE" };
			bar.AddChild(collapse);
			typeof(CustomCommandBarWidget).GetField("collapseButton", flags).SetValue(bar, collapse);
			var saved = CommandBarLayoutPolicy.NormalizeVisibleOrder(CommandBarCatalog.DefaultVisibleIds(), true, 1).ToList();
			typeof(CustomCommandBarWidget).GetField("visibleOrder", flags).SetValue(bar, saved);
			typeof(CustomCommandBarWidget).GetField("expanded", flags).SetValue(bar, true);
			var layout = typeof(CustomCommandBarWidget).GetMethod("ApplyTouchLayout", flags);
			var snapshot = new IosScreenSnapshot(new Size(width, height), new Size(pointsWidth, pointsHeight), new IosSafeAreaInsets(left, 0, right, 21));
			layout.Invoke(bar, new object[] { snapshot, false, null });
			var originalToggle = collapse.RenderBounds;
			var originalViewport = IosViewportControlsLayout.Create(snapshot, 112, bar.ViewportObstacleBounds);
			var initiallyVisible = buttons.Where(p => p.Value.IsVisible()).Select(p => p.Key).ToArray();
			var helicopter = Hovering();
			world.Selection.Add(helicopter);
			layout.Invoke(bar, new object[] { snapshot, false, null });
			Assert.That(buttons["FORCE_MOVE"].IsVisible(), Is.True, "Touch layouts must expose the explicit landing action.");
			Assert.That(landingLabel.IsVisible(), Is.False, "The touch bar uses icons, including contextual actions.");
			Assert.That(landingIcon.IsVisible(), Is.True);
			Assert.That(landingIcon.RenderBounds.Width, Is.GreaterThan(0));
			Assert.That(landingIcon.RenderBounds.Height, Is.GreaterThan(0));
			Assert.That(buttons["FORCE_MOVE"].RenderBounds.Contains(landingIcon.RenderBounds), Is.True);
			Assert.That(collapse.RenderBounds, Is.EqualTo(originalToggle));
			Assert.That(IosViewportControlsLayout.Create(snapshot, 112, bar.ViewportObstacleBounds).JoystickBounds, Is.EqualTo(originalViewport.JoystickBounds));
			foreach (var id in initiallyVisible)
				Assert.That(buttons[id].IsVisible(), Is.True, id);
			foreach (var button in buttons.Values.Where(b => b.IsVisible()))
			{
				Assert.That(snapshot.SafeBounds.Contains(button.RenderBounds), Is.True, button.Id);
				Assert.That(button.RenderBounds.IntersectsWith(originalViewport.JoystickBounds), Is.False, button.Id);
			}
			world.Selection.Remove(helicopter);
			layout.Invoke(bar, new object[] { snapshot, false, null });
			Assert.That(buttons["FORCE_MOVE"].IsVisible(), Is.False);
			Assert.That(saved, Does.Not.Contain("FORCE_MOVE"), "The contextual action must not change saved command preferences.");
		}

	}
}
