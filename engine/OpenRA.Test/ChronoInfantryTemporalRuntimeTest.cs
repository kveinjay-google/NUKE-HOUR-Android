// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, which is free software. It is made
// available under the terms of the GNU General Public License
// as published by the Free Software Foundation, either version 3 of
// the License, or (at your option) any later version.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Activities;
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
	[TestFixture, NonParallelizable]
	public partial class ChronoInfantryTemporalRuntimeTest
	{
		static string RepositoryRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
			Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source), "..", ".."));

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
			directory = Path.Combine(Path.GetTempPath(), "chrono-infantry-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "chrono-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.Cnc.Activities.Teleport).Assembly, typeof(AffectedByTemporalInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			var productionEdition = TestContext.CurrentContext.Test.Properties.Get("CampaignProduction") as string ??
				Environment.GetEnvironmentVariable("OPENRA_TEST_CAMPAIGN_PRODUCTION");
			var productionScenario = productionEdition is "ra2" or "yr";
			var baseGameProduction = productionEdition == "ra2";
			if (baseGameProduction)
				File.WriteAllText(Path.Combine(modPath, "rules.ini"), "[BuildingTypes]\n5=test-barracks\n9=test-buildable\n[InfantryTypes]\n80=victim\n");
			var campaignFog = Equals(TestContext.CurrentContext.Test.Properties.Get("CampaignFog"), "true");
			var campaignIsometric = Equals(TestContext.CurrentContext.Test.Properties.Get("CampaignIsometric"), "true");
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), (@"Metadata:
	Title: Chrono test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$chrono-test: test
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
SpriteFormats: PngSheet
Sequences:
	test|sequences.yaml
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
Assemblies: " + string.Join(", ", assemblies.Select(a => a.Location)) + "\n")
				.Replace("Type: Rectangular\n", campaignIsometric ? "Type: RectangularIsometric\n" : "Type: Rectangular\n")
				.Replace("$chrono-test: test", baseGameProduction ? "$chrono-test:" : "$chrono-test: test")
				.Replace("test|", baseGameProduction ? "" : "test|"));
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
		Color: FFFF00
	TerrainType@Gems:
		Type: Gems
		Color: FF00FF
	TerrainType@Road:
		Type: Road
		Color: 808080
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
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), (@"World:
	CrateSpawner:
		CheckboxEnabled: false
		InitialSpawnDelay: 10000
		PlacementSlotLimit: 256
		ReplaceCollectedAndExpired: true
		WaterChance: 0
	Ra2CrateRules:
	SpawnMapActors:
	# This fixture supplies a flat deck at the ElevatedBridge index. Register only one layer there.
	ChronoTestMovementLayer:
	BuildingInfluence:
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
	Locomotor@tracked:
		Name: tracked
		TerrainSpeeds:
			Clear: 100
	Locomotor@naval:
		Name: naval
		TerrainSpeeds:
			Water: 100
	Locomotor@campaignphysical:
		Name: campaignphysical
		AllowOutsidePlayableBounds: true
		TerrainSpeeds:
			Clear: 100
	Locomotor@amphibious:
		Name: amphibious
		TerrainSpeeds:
			Clear: 100
			Water: 100
	Locomotor@shared:
		Name: shared
		Crushes: crate
		SharesCell: true
		TerrainSpeeds:
			Clear: 100
	PathFinder:
Player:
	DeveloperMode:
	TechTree:
	SupportPowerManager:
	PowerManager:
	PlayerResources:
		DefaultCash: 0
	ModularBot@test:
		Type: fixture
		Name: fixture
	RetailCampaignDamageEvents:
	FrozenActorLayer:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
namisl:
	NukePower:
		MissileWeapon: TestGun
		ChargeInterval: 10
		FlightDelay: 2
yappet:
	IonCannonPower:
		OrderName: PsychicDominator
		Weapon: LightningStorm
		Effect: test-effect
		WeaponDelay: 0
yagntc:
	Inherits: yappet
	IonCannonPower:
		OrderName: GeneticMutator
gaweat:
	WeatherControlSupportPower:
		OrderName: WeatherControlDevice
		Weapon: LightningStorm
		Duration: 6
		HitDelay: 1
		ScatterCount: 0
gatech:
	ForceShieldPower:
		OrderName: ForceShield
		ChargeInterval: 100
		BlackoutDuration: 2

gacsph:
	ChronoshiftPower:
		OrderName: Chronoshift
		Dimensions: 1, 1
		Footprint: x
		ChargeInterval: 10
script-chronowarp:
	ChronoshiftPower:
		OrderName: ChronoWarp
		SourcePower: Chronoshift
		Dimensions: 1, 1
		Footprint: x
		ChargeInterval: 10
campaignironrecipient:
	Inherits: ^Unit
	ExternalCondition:
		Condition: invulnerability
	DamageMultiplier:
		Modifier: 0
		RequiresCondition: invulnerability
campaignironconsumer:
	Power:
		Amount: -100
nairon:
	GrantExternalConditionPower:
		Condition: invulnerability
		Dimensions: 1, 1
		Footprint: x
		ChargeInterval: 10
campaignsuperweapon:
	AlwaysVisible:
	GrantExternalConditionPower@iron:
		Condition: invulnerability
		Dimensions: 1, 1
		Footprint: x
		ChargeInterval: 10
		StartFullyCharged: true
	GrantExternalConditionPower@other:
		OrderName: OtherCampaignPower
		Condition: invulnerability
		Dimensions: 1, 1
		Footprint: x
		ChargeInterval: 10
		StartFullyCharged: true
^Unit:
	AlwaysVisible:
	BodyOrientation:
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 125
	Targetable:
		TargetTypes: Ground
	Mobile:
		Locomotor: foot
		Speed: 128
		PauseOnCondition: chronodisable || chrono-recharge
	AffectedByTemporal:
		Condition: chronodisable
		EraseDamageMultiplier: 1000
	AttackFrontal:
chronotank:
	Inherits: ^Unit
	ChronoshiftableWithSpriteEffect:
		RequiresCondition: !chrono-disabled
		ChronoshiftSound:
		ReturnToOrigin: false
chronotransport:
	Inherits: chronotank
	Cargo:
		Types: infantry
		MaxWeight: 5
		EjectOnDeath: true
chronomortal:
	Inherits: chronotank
	ChronoshiftableWithSpriteEffect:
		ExplodeInstead: true
chronoship:
	Inherits: chronotank
	Mobile:
		Locomotor: naval
chronoamphibious:
	Inherits: chronotank
	Mobile:
		Locomotor: amphibious
chrono:
	Inherits: ^Unit
	PortableChrono:
		UseForNormalMove: true
		HasDistanceLimit: false
		ChronoshiftSound:
		DistanceBasedCharge: true
		ChargeCondition: chrono-recharge
		PauseOnCondition: chronodisable
	Armament:
		Weapon: Erase
chronoforce:
	Inherits: chrono
	PortableChrono:
		UseForNormalMove: false
campaignpickupcrate:
	AlwaysVisible:
	RenderSprites:
	Crate:
		TerrainTypes: Clear
crate:
	AlwaysVisible:
	HeadlessRewardCrate:
		Duration: 6000
		KeepPreplaced: true
	Ra2ScriptedCrateAction@icbm:
		RewardType: icbm
	Ra2ScriptedCrateAction@ore:
		RewardType: ore
		SelectionShares: 0
	Ra2ScriptedCrateAction@cloak:
		RewardType: cloak
	Ra2ScriptedCrateAction@explosion:
		RewardType: explosion
	Ra2ScriptedCrateAction@gas:
		RewardType: gas
	Ra2ScriptedCrateAction@napalm:
		WaterFallbackReward: cash
		RewardType: napalm
	Ra2ScriptedCrateAction@darkness:
		RewardType: darkness
	Ra2ScriptedCrateAction@invulnerability:
		RewardType: invulnerability
	Ra2ScriptedCrateAction@ion-storm:
		RewardType: ion-storm
	Ra2ScriptedCrateAction@pod:
		RewardType: pod
	GiveCashCrateAction:
		RewardType: cash
		Amount: 2000
		RandomBonus: 900
		SelectionShares: 20
weightedorecrate:
	Inherits: crate
	-GiveCashCrateAction:
	Ra2ScriptedCrateAction@ore:
		SelectionShares: 5
testcrate:
	AlwaysVisible:
	HeadlessRewardCrate:
chronoshared:
	Inherits: chrono
	Mobile:
		Locomotor: shared
chronohunt:
	Inherits: chrono
	AutoTarget:
		InitialStance: AttackAnything
		ScanRadius: 20
	AutoTargetPriority:
		ValidTargets: Ground
	AttackMove:
	Guard:
hiddenvictim:
	Inherits: victim
	-AlwaysVisible:
	HiddenUnderFog:
chronopassenger:
	Inherits: chrono
	RenderSprites:
	Passenger:
		CargoType: infantry
slowpassenger:
	Inherits: slowgun
	RenderSprites:
	Passenger:
		CargoType: infantry
carrier:
	Inherits: ^Unit
	-AttackFrontal:
	AttackOpenTopped:
		PortOffsets: 0,0,0
		PersistentTargeting: false
	Cargo:
		Types: infantry
		MaxWeight: 5
chronoelite:
	Inherits: chrono
	Armament:
		Weapon: EraseElite
chronoifv:
	Inherits: chrono
	Armament:
		Weapon: EraseIfv
dual-follower:
	Inherits: chronofollow
	AttackFollow:
		RequiresCondition: !inactive-attack
		ContinueWithEnabledAttackOnDisable: true
	AttackFollow@disabled:
		RequiresCondition: inactive-attack
chronofollow:
	Inherits: chrono
	-AttackFrontal:
	AttackFollow:
victim:
	Inherits: ^Unit
	Guardable:
		Range: 2c0
	Armament:
		Weapon: TestGun
campaigncontrolled:
	Inherits: victim
	MindControllable:
campaigncontroller:
	Inherits: victim
	MindController:
		ControllingCondition: controlling
campaignaircraft:
	Inherits: ^Unit
	-Mobile:
	-AttackFrontal:
	Aircraft:
		CanHover: true
		Speed: 128
campaignparaplane:
	Inherits: campaignaircraft
	Cargo:
		MaxWeight: 2
		Types: Infantry
	ParaDrop:
campaignparatrooper:
	Inherits: victim
	Passenger:
		CargoType: Infantry
caairp:
	ParatroopersPower:
		OrderName: AlliedParatroopers
		UnitType: campaignparaplane
		DropItems: campaignparatrooper
amradr:
	ParatroopersPower:
		OrderName: AmericanParatroopers
		UnitType: campaignparaplane
		DropItems: campaignparatrooper, campaignparatrooper
campaignboundaryaircraft:
	Inherits: campaignaircraft
	Aircraft:
		CanSlide: true
campaignphysicalaircraft:
	Inherits: campaignboundaryaircraft
	Aircraft:
		RepulsionUsesAllocatedMapBounds: true
campaigntruck:
	Inherits: chronotransport
	Passenger:
		CargoType: Vehicle
		Weight: 3
campaignboat:
	Inherits: chronoship
	Cargo:
		Types: infantry, Vehicle
		MaxWeight: 12
		AllowEmptyTransports: true
campaigncivilian:
	Inherits: campaignunit
	ScaredyCat:
		PanicDuration: 250

campaignphysicalscout:
	Inherits: campaignphysicalunit
	RevealsShroud:
		Range: 3c0
campaignphysicalunit:
	Inherits: campaignunit
	Mobile:
		Locomotor: campaignphysical
campaignwaypoint:
	Immobile:
		OccupiesSpace: false
campaignunit:
	Inherits: victim
	AttackMove:
	Selectable:
campaignterrain:
	Inherits: campaignunit
	RetailTerrainObject:
cloakcollector:
	Inherits: campaignunit
	ExternalCondition@CRATE-CLOAK:
		Condition: crate-cloak
		TotalCap: 1
	Cloak@CRATE:
		RequiresCondition: crate-cloak
		InitialDelay: 0
gaspronecollector:
	Inherits: explosioncollector
	TakeCover:
		Duration: -1
		DamageModifiers:
			Prone300Percent: 300
explosioncollector:
	Inherits: campaignunit
	Health:
		HP: 4000
napalmcollector:
	Inherits: campaignunit
	Health:
		HP: 2000
campaignengineer:
	Inherits: campaignunit
	CaptureManager:
	Captures:
		CaptureTypes: Building
		ConsumedByCapture: false
campaigncapturable:
	Inherits: building
	CaptureManager:
	Capturable:
		Types: Building
campaignspy:
	Inherits: campaignunit
	Disguise:
		DisguisedCondition: disguise
		RevealDisguiseOn: Infiltrate
	Infiltrates:
		Types: Ground
campaigndisguisetarget:
	Inherits: campaignunit
	Tooltip:
		Name: fixture-disguise
campaignturret:
	Inherits: campaignunit
	-AttackFrontal:
	Turreted:
	AttackTurreted:
campaignuntargetable:
	Inherits: campaignunit
	-Targetable:
vehicle:
	Inherits: victim
	Health:
		HP: 400
campaignbunkerpassenger:
	Inherits: vehicle
	Passenger:
		CargoType: Vehicle
natbnk:
	Inherits: building
	Cargo:
		Types: Vehicle
		MaxWeight: 1
building:
	Inherits: victim
	-Mobile:
	-AttackFrontal:
	AttackOmni:
	Building:
		Dimensions: 1,1
		Footprint: x
		TerrainTypes: Clear
	Health:
		HP: 1000
campaignwall:
	Inherits: building
	BlocksProjectiles:
campaigngate:
	Inherits: building
	Gate:
		CloseDelay: 1
		TransitionDelay: 2
campaigngarrisoninfantry:
	Inherits: campaignunit
	Garrisoner:
		GarrisonType: infantry
	Passenger:
		CargoType: Infantry
nabnkr:
	Inherits: building
	Cargo:
		Types: Infantry
		MaxWeight: 2
		AfterLoadDelay: 0
campaigncivilianbuilding:
	Inherits: building
	Garrisonable:
		Types: infantry
		MaxWeight: 2
campaignbioreactor:
	Inherits: building
	Cargo:
		Types: infantry
		MaxWeight: 1
		AfterLoadDelay: 0
campaignsellable:
	Inherits: building
	Valued:
		Cost: 200
	Sellable:
		ShowTicks: false
campaignrecyclable:
	Inherits: campaignunit
	DeliversCash:
		Type: Recycling
		Payload: 275
campaigngrinder:
	Inherits: building
	AcceptsDeliveredCash:
		ValidTypes: Recycling
campaignpowerplant:
	Inherits: building
	Power:
		Amount: 100
	ToggleConditionOnOrder@SCRIPTPOWER:
		Condition: script-power-off
		OrderName: PowerDown
	GrantCondition@SCRIPTLOWPOWER:
		Condition: lowpower
		RequiresCondition: script-power-off
	PowerMultiplier@SCRIPTPOWER:
		Modifier: 0
		RequiresCondition: script-power-off
	DamageMultiplier:
		Modifier: 50
		RequiresCondition: lowpower
campaignpowered:
	Inherits: building
	ToggleConditionOnOrder:
		Condition: powereddown
		OrderName: PowerDown
	DamageMultiplier:
		Modifier: 50
		RequiresCondition: powereddown
campaignchargeable:
	Inherits: building
	ExternalCondition:
		Condition: charged
	DamageMultiplier:
		Modifier: 50
		RequiresCondition: charged
slowgun:
	Inherits: victim
	Armament:
		FireDelay: 3
").Replace("FogCheckboxEnabled: false", campaignFog ? "FogCheckboxEnabled: true" : "FogCheckboxEnabled: false")
				.Replace("ExploredMapCheckboxEnabled: true", campaignFog ? "ExploredMapCheckboxEnabled: false" : "ExploredMapCheckboxEnabled: true")
				.Replace("World:\n", productionScenario ? "World:\n\tRetailCampaignRuntime:\n\t\tMapScenario: true\n\t\tRetailExpansion: " +
					(baseGameProduction ? "false" : "true") + "\n\t\tPlayer: Owner\n\t\tSourceBase64: " +
					Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(ProductionScenarioSource(baseGameProduction))) + "\n" : "World:\n")
				.Replace("Player:\n\tDeveloperMode:", productionScenario ? "Player:\n\tMissionObjectives:\n\tPlaceBuilding:\n\tClassicProductionQueue@Infantry:\n\t\tType: Infantry\n\tClassicProductionQueue@Building:\n\t\tType: Building\n\tDeveloperMode:" : "Player:\n\tDeveloperMode:")
				.Replace("victim:\n", productionScenario ? "test-barracks:\n\tAlwaysVisible:\n\tProduction:\n\t\tProduces: Infantry, Building\n" + ProductionScenarioBuildingRules + "victim:\n\tValued:\n\t\tCost: 90\n\tBuildable:\n\t\tQueue: Infantry\n\t\tBuildDuration: 200\n\t\tBuildDurationModifier: 100\n" : "victim:\n"));
			var gasWeapons = MiniYaml.FromFile(Path.Combine(RepositoryRoot(), "mods", "ra2", "weapons", "misc.yaml"))
				.Where(node => node.Key is "RetailGasCrate" or "RetailGasCloud");
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), gasWeapons.WriteToString() + @"RetailExplosionCrate:
	Warhead@Damage: TargetDamage
		Damage: 500
RetailNapalmCrate:
	Warhead@Damage: SpreadDamage
		Damage: 600
		Range: 0, 0c512
		Falloff: 100, 50
		DamageCalculationType: CenterPosition
TestCharge:
	Range: 10c0
	ValidTargets: Ground
	Projectile: ElectricBolt
		HitTargetActor: true
	Warhead@charge: GrantExternalCondition
		Condition: charged
		Range: 42
		ValidTargets: Ground
		ValidRelationships: Ally
LightningStorm:
	Warhead@Damage: SpreadDamage
		Damage: 1
		Spread: 1c0
		ValidTargets: Ground
TestGun:
	TargetActorCenter: true
	ReloadDelay: 1
	Range: 20c0
	ValidTargets: Ground
	Projectile: InstantHit
	Warhead@Damage: TargetDamage
		Damage: 1
		ValidTargets: Ground
Erase:
	TargetActorCenter: true
	ReloadDelay: 120
	Range: 5c0
	ValidTargets: Ground
	Projectile: RadBeam
		HitTargetActor: true
		TrackTemporalChannel: true
		BeamDuration: 5
		ScaleAmplitudeWithDuration: false
	Warhead@Damage: TemporalDamage
		Damage: 8
		ValidTargets: Ground
EraseElite:
	Inherits: Erase
	Warhead@Damage: TemporalDamage
		Damage: 16
EraseIfv:
	Inherits: Erase
	Warhead@Damage: TemporalDamage
		Damage: 5
");
			var effectFilename = (baseGameProduction ? "" : "test|") + "effect.png";
			File.WriteAllText(Path.Combine(modPath, "sequences.yaml"),
				$"test-effect:\n\tidle:\n\t\tFilename: {effectFilename}\nlargesmoke:\n\tidle:\n\t\tFilename: {effectFilename}\n");
			var effect = new OpenRA.FileFormats.Png(new byte[16], OpenRA.Graphics.SpriteFrameType.Rgba32, 2, 2);
			File.WriteAllBytes(Path.Combine(modPath, "effect.png"), effect.Save());
			var fireFilename = (baseGameProduction ? "" : "test|") + "fire.png";
			File.AppendAllText(Path.Combine(modPath, "sequences.yaml"),
				$"fire03:\n\tidle:\n\t\tFilename: {fireFilename}\n\t\tLength: *\n");
			var fire = new OpenRA.FileFormats.Png(new byte[48], OpenRA.Graphics.SpriteFrameType.Rgba32, 6, 2,
				embeddedData: new Dictionary<string, string> { { "FrameSize", "2,2" } });
			File.WriteAllBytes(Path.Combine(modPath, "fire.png"), fire.Save());
			using var manifestCheck = new Manifest("chrono-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["chrono-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "chrono-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				foreach (var cell in map.AllCells) map.Tiles[cell] = new TerrainTile(0, 0);

				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "chrono-test" }, sourceMap.Grid.Type, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
			foreach (var player in world.Players)
			{
				player.Shroud.OnShroudChanged += _ => { };
				if (!campaignFog)
					player.Shroud.ExploreAll();
			}
			Tick(1);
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

		[TestCase("victim")]
		[TestCase("vehicle")]
		[TestCase("building")]
		public void FrozenTargetCannotFireBeforeItsNextTraitTick(string type)
		{
			var attacker = Create("chrono", new CPos(4, 4));
			var victim = Create(type, new CPos(6, 4), world.Players.First(p => p.InternalName == "Enemy"));
			victim.Trait<AffectedByTemporal>().AddDamage(8, attacker, default);
			Assert.That(victim.Trait<Armament>().CheckFire(victim, victim.TraitOrDefault<IFacing>(), Target.FromActor(attacker)), Is.False);
		}

		[Test]
		public void AlreadyScheduledProjectileDoesNotFireAfterFreeze()
		{
			var attacker = Create("chrono", new CPos(4, 4));
			var victim = Create("slowgun", new CPos(6, 4), world.Players.First(p => p.InternalName == "Enemy"));
			Assert.That(victim.Trait<Armament>().CheckFire(victim, victim.Trait<IFacing>(), Target.FromActor(attacker)), Is.True);
			Attack(attacker, victim);
			victim.Trait<AffectedByTemporal>().AddDamage(8, attacker, default);
			Tick(6);
			Assert.That(attacker.Trait<Health>().HP, Is.EqualTo(125));
		}

		[Test]
		public void NewChronoInfantryTeleportsDirectlyAlongItsRallyPath()
		{
			var unit = world.CreateActor("chrono", new TypeDictionary { new OwnerInit(owner),
				new LocationInit(new CPos(4, 4)), new CenterPositionInit(world.Map.CenterOfCell(new CPos(3, 4))),
				new CreationActivityDelayInit(2), new RallyPointInit(new[] { new CPos(12, 4) }) });
			Tick(5);
			Assert.That(unit.Generation, Is.EqualTo(1));
			Assert.That(unit.Location, Is.EqualTo(new CPos(12, 4)));
		}
		void Attack(Actor source, Actor target)
			=> source.Trait<AttackBase>().AttackTarget(Target.FromActor(target), AttackSource.Default, false, false, true);

		Actor Enemy() => Create("victim", new CPos(6, 4), world.Players.First(p => p.InternalName == "Enemy"));

		void StartBeam(Actor attacker, Actor victim)
		{
			Attack(attacker, victim);
			for (var i = 0; i < 10 && victim.Trait<AffectedByTemporal>().ChannelTokenFor(attacker) == 0; i++) Tick(1);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.True);
		}

		[TestCase("chrono", "victim", 125, 8)]
		[TestCase("chrono", "vehicle", 400, 8)]
		[TestCase("chrono", "building", 1000, 8)]
		[TestCase("chronoelite", "victim", 125, 16)]
		[TestCase("chronoelite", "vehicle", 400, 16)]
		[TestCase("chronoelite", "building", 1000, 16)]
		[TestCase("chronoifv", "victim", 125, 5)]
		[TestCase("chronoifv", "vehicle", 400, 5)]
		[TestCase("chronoifv", "building", 1000, 5)]
		public void ARealTemporalWeaponErasesAtItsPerTickStrengthWithoutConventionalDamage(string source, string type, int hp, int damage)
		{
			var attacker = Create(source, new CPos(4, 4));
			var victim = Create(type, new CPos(6, 4), world.Players.First(p => p.InternalName == "Enemy"));
			StartBeam(attacker, victim);
			Tick((hp * 10 + damage - 1) / damage - 1);
			Assert.That(victim.IsDead, Is.False);
			Assert.That(victim.Trait<Health>().HP, Is.EqualTo(hp));
			Tick(1);
			Assert.That(victim.IsDead, Is.True);
		}

		[TestCase("stop")]
		[TestCase("death")]
		[TestCase("move")]
		public void BreakingTheLastBeamRestoresTargetAndDiscardsProgress(string reason)
		{
			var attacker = Create("chrono", new CPos(4, 4));
			var victim = Enemy();
			StartBeam(attacker, victim); Tick(20);
			if (reason == "death") attacker.Kill(victim);
			else if (reason == "move") attacker.Trait<Mobile>().SetPosition(attacker, new CPos(5, 5));
			else attacker.CancelActivity();
			Tick(1);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.False);
			Assert.That(((ISelectionBar)victim.Trait<AffectedByTemporal>()).GetValue(), Is.Zero);
			Assert.That(victim.Trait<Health>().HP, Is.EqualTo(125));
			Assert.That(victim.Trait<Armament>().CheckFire(victim, victim.Trait<IFacing>(),
				Target.FromActor(Create("chrono", new CPos(4, 6)))), Is.True);
		}

		[Test]
		public void ARemainingSecondBeamKeepsTheVictimFrozen()
		{
			var a = Create("chrono", new CPos(4, 4));
			var b = Create("chrono", new CPos(4, 5));
			var victim = Enemy();
			StartBeam(a, victim); StartBeam(b, victim); Tick(5);
			a.CancelActivity(); Tick(1);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.True);
			Assert.That(victim.Trait<Armament>().CheckFire(victim, victim.Trait<IFacing>(), Target.FromActor(b)), Is.False);
			b.CancelActivity(); Tick(1);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.False);
		}

		void TeleportOrder(Actor unit, CPos cell, bool queued)
			=> unit.TraitsImplementing<IResolveOrder>().Single(t => t.GetType().Name == "PortableChrono")
				.ResolveOrder(unit, new Order("PortableChronoTeleport", unit, Target.FromCell(world, cell), queued));

		[Test]
		public void QueuedTeleportsWaitForPhaseInAndCannotShootDuringIt()
		{
			var unit = Create("chrono", new CPos(4, 4));
			var target = Enemy();
			TeleportOrder(unit, new CPos(8, 4), false);
			TeleportOrder(unit, new CPos(12, 4), true);
			Tick(2);
			Assert.That(unit.Generation, Is.EqualTo(1));
			Assert.That(unit.Trait<Mobile>().IsTraitPaused, Is.True);
			Assert.That(unit.Trait<Armament>().CheckFire(unit, unit.Trait<IFacing>(), Target.FromActor(target)), Is.False);
			Tick(60);
			Assert.That(unit.Generation, Is.EqualTo(2));
			Assert.That(unit.Location, Is.EqualTo(new CPos(12, 4)));
			Assert.That(unit.Trait<Mobile>().IsTraitPaused, Is.False);
			target.Trait<Mobile>().SetPosition(target, new CPos(10, 4));
			Assert.That(unit.Trait<Armament>().CheckFire(unit, unit.Trait<IFacing>(), Target.FromActor(target)), Is.True);
		}

		[Test]
		public void StopCancelsQueuedTeleportWithoutCancellingPhaseIn()
		{
			var unit = Create("chrono", new CPos(4, 4));
			TeleportOrder(unit, new CPos(8, 4), false);
			TeleportOrder(unit, new CPos(12, 4), true);
			Tick(2); unit.CancelActivity(); Tick(30);
			Assert.That(unit.Generation, Is.EqualTo(1));
			Assert.That(unit.Location, Is.EqualTo(new CPos(8, 4)));
			Assert.That(unit.Trait<Mobile>().IsTraitPaused, Is.False);
		}

		[Test]
		public void EnemyClickIsNotInterceptedByNormalTeleportTargeter()
		{
			var unit = Create("chrono", new CPos(4, 4));
			var targeter = unit.TraitsImplementing<IIssueOrder>().Single(t => t.GetType().Name == "PortableChrono")
				.Orders.Single(o => o.OrderID == "PortableChronoTeleport");
			var modifiers = default(TargetModifiers); var cursor = "";
			Assert.That(targeter.CanTarget(unit, Target.FromActor(Enemy()), ref modifiers, ref cursor), Is.False);
		}

		[TestCase(0, 16)]
		[TestCase(1024, 16)]
		[TestCase(3072, 16)]
		[TestCase(4096, 21)]
		[TestCase(9216, 48)]
		[TestCase(1448, 16)]
		[TestCase(-1, 16)]
		public void PhaseInUsesRetailLeptonDistanceAndIntegerTicks(int distance, int ticks)
			=> Assert.That(OpenRA.Mods.Cnc.Traits.ChronoInfantryTiming.ChargeTicks(distance), Is.EqualTo(ticks));

		[Test]
		public void UnfrozenDelayedProjectileActuallyDamagesItsTarget()
		{
			var attacker = Create("chrono", new CPos(4, 4));
			var gun = Create("slowgun", new CPos(6, 4), world.Players.First(p => p.InternalName == "Enemy"));
			Assert.That(gun.Trait<Armament>().CheckFire(gun, gun.Trait<IFacing>(), Target.FromActor(attacker)), Is.True);
			Tick(6);
			Assert.That(attacker.Trait<Health>().HP, Is.EqualTo(124));
		}

		[TestCase("retarget")]
		[TestCase("range")]
		[TestCase("capture")]
		[TestCase("target-capture")]
		[TestCase("freeze")]
		public void InterruptedChannelImmediatelyReleasesItsOldTarget(string reason)
		{
			var attacker = Create("chrono", new CPos(4, 4));
			var victim = Enemy();
			StartBeam(attacker, victim); Tick(3);
			if (reason == "retarget") Attack(attacker, Create("victim", new CPos(6, 5), victim.Owner));
			else if (reason == "range") victim.Trait<Mobile>().SetPosition(victim, new CPos(15, 4));
			else if (reason == "capture") attacker.ChangeOwner(victim.Owner);
			else if (reason == "target-capture") victim.ChangeOwner(attacker.Owner);
			else attacker.Trait<AffectedByTemporal>().AddDamage(8, victim, default);
			Tick(2);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.False);
			Assert.That(((ISelectionBar)victim.Trait<AffectedByTemporal>()).GetValue(), Is.Zero);
		}

		[Test]
		public void RetargetWithinTheSameAttackActivityReleasesTheOriginalVictim()
		{
			var attacker = Create("chrono", new CPos(4, 4));
			var victim = Enemy(); StartBeam(attacker, victim);
			var attack = attacker.CurrentActivity.ActivitiesImplementing<OpenRA.Mods.Common.Activities.Attack>().First();
			typeof(OpenRA.Mods.Common.Activities.Attack).GetField("target", BindingFlags.Instance | BindingFlags.NonPublic)
				.SetValue(attack, Target.FromActor(Create("victim", new CPos(6, 5), victim.Owner)));
			Tick(1);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.False);
		}

		[Test]
		public void TurretStyleAttackCancellationReleasesTemporalChannel()
		{
			var attacker = Create("chronofollow", new CPos(4, 4));
			var victim = Enemy(); StartBeam(attacker, victim); Tick(3);
			attacker.CancelActivity(); Tick(2);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.False);
		}

		[Test]
		public void ElevatedTeleportIncludesVerticalDistanceInPhaseIn()
		{
			var unit = Create("chrono", new CPos(4, 4));
			var portable = unit.TraitsImplementing<IAttackDisabled>().Single(t => t.GetType().Name == "PortableChrono");
			portable.GetType().GetMethod("ResetChargeTime").Invoke(portable,
				new object[] { new WPos(0, 0, 0), new WPos(3072, 0, 4096) });
			Assert.That(portable.AttackDisabled, Is.True);
			Tick(25); Assert.That(portable.AttackDisabled, Is.True);
			Tick(1); Assert.That(portable.AttackDisabled, Is.False);
		}

		[Test]
		public void ActualTeleportRetainsAllTwentyOnePhaseInTicksForFourCells()
		{
			var unit = Create("chrono", new CPos(4, 4));
			TeleportOrder(unit, new CPos(8, 4), false);
			Tick(1); Assert.That(unit.Generation, Is.EqualTo(1));
			Tick(20); Assert.That(unit.Trait<Mobile>().IsTraitPaused, Is.True);
			Tick(1); Assert.That(unit.Trait<Mobile>().IsTraitPaused, Is.False);
		}

		[Test]
		public void InjuredTargetsStillRequireMaximumStrengthTimesTen()
		{
			var attacker = Create("chrono", new CPos(4, 4));
			var victim = Enemy();
			victim.InflictDamage(attacker, new Damage(100));
			StartBeam(attacker, victim); Tick(156);
			Assert.That(victim.IsDead, Is.False);
			Assert.That(victim.Trait<Health>().HP, Is.EqualTo(25));
			Tick(1); Assert.That(victim.IsDead, Is.True);
		}

		[Test]
		public void BeamEffectPersistsWithoutAccumulatingAndDisappearsWhenStopped()
		{
			var attacker = Create("chrono", new CPos(4, 4));
			var victim = Create("building", new CPos(6, 4), world.Players.First(p => p.InternalName == "Enemy"));
			StartBeam(attacker, victim); Tick(130);
			var effects = (System.Collections.IEnumerable)typeof(World).GetField("effects", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(world);
			Assert.That(effects.Cast<object>().Count(e => e is OpenRA.Mods.RA2.Projectiles.RadBeam), Is.EqualTo(1));
			attacker.CancelActivity(); Tick(2);
			Assert.That(effects.Cast<object>().Count(e => e is OpenRA.Mods.RA2.Projectiles.RadBeam), Is.Zero);
		}



		[Test]
		public void QueuedFollowAttackUsesTheNewControllerAfterModeChange()
		{
			var attacker = Create("dual-follower", new CPos(4, 4));
			Tick(1);
			var active = attacker.TraitsImplementing<AttackFollow>().Single(t => !t.IsTraitDisabled);
			var victim = Enemy();
			attacker.QueueActivity(false, new Wait(2));
			active.AttackTarget(Target.FromActor(victim), AttackSource.Default, true, true);
			attacker.GrantCondition("inactive-attack");
			Tick(12);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.True);
		}

		[Test]
		public void ConditionalFollowAttacksKeepTheControllerThatCreatedTheirActivity()
		{
			var attacker = Create("dual-follower", new CPos(4, 4));
			Tick(1);
			var active = attacker.TraitsImplementing<AttackFollow>().Single(t => !t.IsTraitDisabled);
			var victim = Enemy();
			Assert.DoesNotThrow(() => attacker.QueueActivity(false,
				active.GetAttackActivity(attacker, AttackSource.Default, Target.FromActor(victim), true, false)));
			Tick(10);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.True);
		}

		[Test]
		public void ExplicitTurretTargetTakesPrecedenceOverPreviousOpportunityBeam()
		{
			var attacker = Create("chronofollow", new CPos(4, 4));
			var victim = Enemy();
			var follow = attacker.Trait<AttackFollow>();
			follow.SetRequestedTarget(Target.FromActor(victim));
			follow.ClearRequestedTarget();
			Tick(3); Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.True);
			var next = Create("victim", new CPos(6, 5), victim.Owner);
			follow.SetRequestedTarget(Target.FromActor(next));
			Tick(1);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.False);
		}

		[Test]
		public void ConcurrentTemporalStrengthsAddEachTick()
		{
			var a = Create("chrono", new CPos(4, 4));
			var b = Create("chronoelite", new CPos(4, 5));
			var victim = Enemy(); StartBeam(a, victim); StartBeam(b, victim);
			var bar = (ISelectionBar)victim.Trait<AffectedByTemporal>();
			var initial = bar.GetValue(); Tick(10);
			Assert.That(bar.GetValue() - initial, Is.EqualTo(240f / 1250).Within(0.00001));
		}

		[Test]
		public void StoppingDuringProductionDelayStillCompletesThePhysicalExit()
		{
			var unit = world.CreateActor("chrono", new TypeDictionary { new OwnerInit(owner),
				new LocationInit(new CPos(4, 4)), new CenterPositionInit(world.Map.CenterOfCell(new CPos(3, 4))),
				new CreationActivityDelayInit(10), new RallyPointInit(new[] { new CPos(12, 4) }) });
			Tick(1); unit.CancelActivity(); Tick(30);
			Assert.That(unit.Location, Is.EqualTo(new CPos(4, 4)));
			Assert.That(unit.CenterPosition, Is.EqualTo(world.Map.CenterOfCell(unit.Location)));
		}

		Actor LoadPassenger(Actor carrier, string type)
		{
			Tick(1);
			var passenger = Create(type, new CPos(4, 5));
			Assert.That(carrier.Trait<Cargo>().Load(carrier, passenger), Is.True);
			world.Remove(passenger);
			Assert.That(passenger.IsInWorld, Is.False);
			return passenger;
		}

		[Test]
		public void CargoChronoWeaponErasesWhilePassengerIsOutsideWorld()
		{
			var carrier = Create("carrier", new CPos(4, 4));
			var passenger = LoadPassenger(carrier, "chronopassenger");
			var victim = Enemy();
			Attack(carrier, victim);
			for (var i = 0; i < 10 && victim.Trait<AffectedByTemporal>().ChannelTokenFor(passenger) == 0; i++) Tick(1);
			Tick(156);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.True);
			Assert.That(victim.IsDead, Is.False);
			Tick(1); Assert.That(victim.IsDead, Is.True);
		}

		[TestCase("stop")]
		[TestCase("move")]
		[TestCase("death")]
		[TestCase("capture")]
		[TestCase("passenger-capture")]
		[TestCase("unload")]
		[TestCase("retarget")]
		[TestCase("freeze")]
		public void CargoTemporalChannelFollowsCarrierLifecycle(string reason)
		{
			var carrier = Create("carrier", new CPos(4, 4));
			var passenger = LoadPassenger(carrier, "chronopassenger");
			var victim = Enemy(); Attack(carrier, victim);
			for (var i = 0; i < 10 && victim.Trait<AffectedByTemporal>().ChannelTokenFor(passenger) == 0; i++) Tick(1);
			Tick(3); Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.True);
			if (reason == "stop") carrier.CancelActivity();
			else if (reason == "move") carrier.Trait<Mobile>().SetPosition(carrier, new CPos(5, 4));
			else if (reason == "death") carrier.Kill(victim);
			else if (reason == "capture") carrier.ChangeOwner(victim.Owner);
			else if (reason == "passenger-capture") passenger.ChangeOwner(victim.Owner);
			else if (reason == "unload")
			{
				carrier.Trait<Cargo>().Unload(carrier, passenger);
				world.Add(passenger);
				Assert.That(passenger.Trait<Armament>().AttackController, Is.Null);
			}
			else if (reason == "retarget") Attack(carrier, Create("victim", new CPos(6, 5), victim.Owner));
			else
			{
				var enemy = Create("chrono", new CPos(6, 5), victim.Owner);
				Attack(enemy, carrier);
				carrier.Trait<AffectedByTemporal>().AddDamage(8, enemy, default);
			}
			Tick(2);
			Assert.That(victim.Trait<AffectedByTemporal>().IsFrozen, Is.False);
			Assert.That(((ISelectionBar)victim.Trait<AffectedByTemporal>()).GetValue(), Is.Zero);
		}

		[TestCase("normal", 124)]
		[TestCase("frozen-before-shot", 125)]
		[TestCase("frozen-after-shot", 125)]
		[TestCase("unloaded-after-shot", 125)]
		public void PassengerDelayedProjectileRespectsCarrierFreezeAndUnload(string scenario, int hp)
		{
			var carrier = Create("carrier", new CPos(4, 4));
			var passenger = LoadPassenger(carrier, "slowpassenger");
			var enemy = Create("chrono", new CPos(6, 4), world.Players.First(p => p.InternalName == "Enemy"));
			if (scenario == "frozen-before-shot")
			{
				Attack(enemy, carrier);
				carrier.Trait<AffectedByTemporal>().AddDamage(8, enemy, default);
			}
			carrier.Trait<AttackOpenTopped>().DoAttack(carrier, Target.FromActor(enemy));
			if (scenario == "frozen-after-shot")
			{
				Attack(enemy, carrier);
				carrier.Trait<AffectedByTemporal>().AddDamage(8, enemy, default);
			}
			else if (scenario == "unloaded-after-shot")
			{
				carrier.Trait<Cargo>().Unload(carrier, passenger);
				world.Add(passenger);
			}
			Tick(6);
			Assert.That(enemy.Trait<Health>().HP, Is.EqualTo(hp));
		}

	}
}
