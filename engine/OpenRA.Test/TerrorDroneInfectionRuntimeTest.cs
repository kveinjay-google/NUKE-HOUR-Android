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
using OpenRA.Support;
namespace OpenRA.Test
{
	// Exercise the real parasite damage/lifecycle/render modifier without licensed graphics.
	[TestFixture, NonParallelizable]
	public class TerrorDroneInfectionRuntimeTest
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
			public ISoundEngine CreateSound(string device) => new RecordingSoundEngine();
			public IHapticEngine CreateHaptics() => new NullHapticEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		sealed class Clip : ISoundSource
		{
			public readonly string Name;
			public Clip(string name) { Name = name; }
			public void Dispose() { }
		}

		sealed class PlayingClip : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0;
			public bool Complete { get; set; }
			public WPos Position;
			public void SetPosition(WPos position) { Position = position; }
		}

		sealed class RecordingSoundEngine : ISoundEngine
		{
			public readonly List<string> Played = new();
			public readonly List<ISound> Stopped = new();
			public PlayingClip Current;
			public bool Dummy => true;
			public float Volume { get; set; }
			public SoundDevice[] AvailableDevices() => Array.Empty<SoundDevice>();
			public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int bits, int rate) => new Clip("pcm");
			public ISound Play2D(ISoundSource source, bool loop, bool relative, WPos pos, float volume, bool attenuate)
			{
				Played.Add(((Clip)source).Name);
				return Current = new PlayingClip { Position = pos, Volume = volume };
			}
			public ISound Play2DStream(Stream stream, int channels, int bits, int rate, bool loop, bool relative, WPos pos, float volume) => null;
			public void StopSound(ISound sound) { Stopped.Add(sound); }
			public void PauseSound(ISound sound, bool paused) { }
			public void SetAllSoundsPaused(bool paused) { }
			public void StopAllSounds() { }
			public void SetListenerPosition(WPos pos) { }
			public void SetSoundVolume(float volume, ISound music, ISound video) { }
			public void SetSoundLooping(bool loop, ISound sound) { }
			public void SetSoundPosition(ISound sound, WPos pos) { sound.SetPosition(pos); }
			public void Dispose() { }
		}

		[SetUp]
		public void SetUp()
		{
			world = null; mod = null;
			Game.InitializeSettings(Arguments.Empty);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData; oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound);
			directory = Path.Combine(Path.GetTempPath(), "infection-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "infection-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.Cnc.Activities.Teleport).Assembly, typeof(AffectedByTemporalInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Terror drone infection test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$infection-test: test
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
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("NUKEHOUR_TEST_REPO") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var defaults = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/defaults.yaml"));
			var infectable = defaults.Single(n => n.Key == "^AffectedByTerrorDrone").Value.Nodes.Single(n => n.Key == "Infectable");
			var soviets = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/soviet-vehicles.yaml"));
			var attack = soviets.Single(n => n.Key == "dron").Value.Nodes.Single(n => n.Key == "AttackInfect");
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), @"World:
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
		QuantizedFacings: 1
	HitShape:
	Health:
		HP: 10000
	Targetable:
		TargetTypes: Ground, Vehicle
	Mobile:
		Locomotor: foot
		Speed: 10
	Armament:
		Weapon: Gun
	AttackFrontal:
		FacingTolerance: 512
victim:
	Inherits: ^Unit
" + new[] { new MiniYamlNode("victim", new MiniYaml(null, new[] { infectable })) }.WriteToString() + @"
drone:
	Inherits: ^Unit
	-AttackFrontal:
" + new[] { new MiniYamlNode("drone", new MiniYaml(null, new[] { attack })) }.WriteToString() + @"
audio-drone:
	Inherits: ^Unit
	RetailMovementSounds:
		StartSounds: attack1, attack2
		LoopSounds: sustain
		StopSounds: decay

");
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), @"Gun:
	TargetActorCenter: true
	ReloadDelay: 5
	Range: 5c0
	ValidTargets: Ground
	Projectile: InstantHit
	Warhead@Damage: TargetDamage
		Damage: 1
		ValidTargets: Ground
");
			using var manifestCheck = new Manifest("infection-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["infection-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 20, 12))
			{
				map.RequiresMod = "infection-test";
				map.SetBounds(new PPos(1, 1), new PPos(18, 10));
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: Random\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: Random\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: Random\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "infection-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var trait in world.WorldActor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
			typeof(Sound).GetField("sounds", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Game.Sound,
				new Cache<string, ISoundSource>(name => new Clip(name)));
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

		Actor Infest(Actor victim)
		{
			var drone = Create("drone", new CPos(6, 4));
			world.Remove(drone);
			var infection = victim.Trait<Infectable>();
			infection.Infector = drone;
			infection.AttackInfect = drone.Trait<AttackInfect>();
			infection.Ticks = infection.AttackInfect.InfectInfo.DamageInterval;
			infection.GrantCondition(victim);
			return drone;
		}

		OpenRA.Mods.Cnc.Graphics.ModelRenderable Render(Actor victim)
		{
			var model = new ModelAnimation(null, () => new WVec(0, 0, 128), () => WRot.None, null, () => 0, true);
			var renderable = new OpenRA.Mods.Cnc.Graphics.ModelRenderable(null, new[] { model }, victim.CenterPosition,
				0, WRot.None, 1, WRot.None, null, null, null, null, null);
			Assert.That(victim.Trait<Infectable>(), Is.InstanceOf<IRenderModifier>(), "infection must animate the victim");
			return (OpenRA.Mods.Cnc.Graphics.ModelRenderable)((IRenderModifier)victim.Trait<Infectable>()).ModifyRender(victim, null, new[] { renderable }).Single();
		}

		static ModelAnimation Model(OpenRA.Mods.Cnc.Graphics.ModelRenderable renderable) =>
			((IEnumerable<ModelAnimation>)typeof(OpenRA.Mods.Cnc.Graphics.ModelRenderable).GetField("models", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(renderable)).Single();

		int JumpCount(Actor drone) => ((Dictionary<string, int>)typeof(Actor)
			.GetField("conditionCache", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(drone))
			.TryGetValue("jumping", out var count) ? count : 0;

		[Test]
		public void RepeatedJumpGrantCanBeFullyRevoked()
		{
			var drone = Create("drone", new CPos(5, 4));
			var attack = drone.Trait<AttackInfect>();
			attack.GrantJoustCondition(drone);
			attack.GrantJoustCondition(drone);
			attack.RevokeJoustCondition(drone);
			Assert.That(JumpCount(drone), Is.Zero);
		}

		[Test]
		public void InterruptedPounceReleasesAnimationAndTargetReservation()
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Create("drone", new CPos(5, 4));
			var attack = drone.Trait<AttackInfect>();
			var activity = attack.GetAttackActivity(drone, AttackSource.Default, Target.FromActor(victim), true, false, null);
			Assert.That(victim.Trait<Infectable>().TryStartInfecting(victim, drone), Is.True);
			attack.GrantJoustCondition(drone);
			activity.GetType().GetField("isPlayingInfectAnimation", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(activity, true);
			activity.GetType().GetMethod("OnLastRun", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(activity, new object[] { drone });
			Assert.That(JumpCount(drone), Is.Zero);
			Assert.That(victim.Trait<Infectable>().TryStartInfecting(victim, drone), Is.True);
		}

		[Test]
		public void FailedReservationCannotStartEntering()
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Create("drone", new CPos(5, 4));
			var other = Create("drone", new CPos(7, 4));
			Assert.That(victim.Trait<Infectable>().TryStartInfecting(victim, other), Is.True);
			var attack = drone.Trait<AttackInfect>();
			var activity = attack.GetAttackActivity(drone, AttackSource.Default, Target.FromActor(victim), true, false, null);
			var result = activity.GetType().GetMethod("TryStartEnter", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(activity, new object[] { drone, victim });
			Assert.That(result, Is.False);
		}

		[Test]
		public void ReservationCanBeRetriedBySameDroneWhileWeaponReloads()
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Create("drone", new CPos(5, 4));
			var infection = victim.Trait<Infectable>();
			Assert.That(infection.TryStartInfecting(victim, drone), Is.True);
			Assert.That(infection.TryStartInfecting(victim, drone), Is.True);
		}

		[Test]
		public void TargetDeathDuringPounceRestoresInterruptibilityAndAnimation()
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Create("drone", new CPos(5, 4));
			var attack = drone.Trait<AttackInfect>();
			var target = Target.FromActor(victim);
			var activity = attack.GetAttackActivity(drone, AttackSource.Default, target, true, false, null);
			activity.GetType().GetMethod("TickInner", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(activity, new object[] { drone, target, false });
			Assert.That(JumpCount(drone), Is.EqualTo(1));
			Assert.That(activity.IsInterruptible, Is.False);
			victim.Kill(drone);
			activity.GetType().GetMethod("TickInner", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(activity, new object[] { drone, target, true });
			Assert.That(JumpCount(drone), Is.Zero);
			Assert.That(activity.IsInterruptible, Is.True);
			Assert.That(activity.State, Is.EqualTo(ActivityState.Done));
		}

		[Test]
		public void TargetLostBeforeFrameEndCannotLeavePounceOrInfectDeadHost()
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Create("drone", new CPos(5, 4));
			var attack = drone.Trait<AttackInfect>();
			var target = Target.FromActor(victim);
			var activity = attack.GetAttackActivity(drone, AttackSource.Default, target, true, false, null);
			activity.GetType().GetMethod("TickInner", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(activity, new object[] { drone, target, false });
			activity.GetType().GetMethod("OnEnterComplete", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(activity, new object[] { drone, victim });
			var infection = victim.Trait<Infectable>();
			victim.Kill(drone);
			Tick(1);
			Assert.That(JumpCount(drone), Is.Zero);
			Assert.That(drone.IsInWorld, Is.True);
			Assert.That(infection.Infector, Is.Null);
		}

		[Test]
		public void AutonomousMovementPlaysAttackSustainDecayAndStopsOnRemoval()
		{
			var drone = Create("audio-drone", new CPos(5, 4));
			Game.Sound.DisableWorldSounds = false;
			Game.Sound.DisableAllSounds = false;
			var audio = (ITickRender)drone.Trait<RetailMovementSounds>();
			var engine = (RecordingSoundEngine)typeof(Sound).GetField("soundEngine", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Game.Sound);
			Assert.That(drone.CanBeViewedByPlayer(world.RenderPlayer), Is.True);
			Assert.That(drone.Trait<RetailMovementSounds>().IsTraitDisabled, Is.False);
			Assert.That(drone.Info.TraitInfo<RetailMovementSoundsInfo>().StartSounds, Is.EqualTo(new[] { "attack1", "attack2" }));
			var mobile = drone.Trait<Mobile>();
			var sync = world.SyncHash();
			audio.TickRender(null, drone);
			Assert.That(engine.Played, Is.Empty);
			mobile.CurrentMovementTypes = MovementType.Horizontal;
			sync = world.SyncHash();
			audio.TickRender(null, drone);
			Assert.That(world.SyncHash(), Is.EqualTo(sync));
			Assert.That(engine.Played, Is.EqualTo(new[] { "attack1" }));
			audio.TickRender(null, drone);
			Assert.That(engine.Played.Count, Is.EqualTo(1));
			engine.Current.Complete = true;
			audio.TickRender(null, drone);
			engine.Current.Complete = true;
			audio.TickRender(null, drone);
			Assert.That(engine.Played, Is.EqualTo(new[] { "attack1", "attack2", "sustain" }));
			mobile.CurrentMovementTypes = MovementType.None;
			audio.TickRender(null, drone);
			Assert.That(engine.Played.Last(), Is.EqualTo("decay"));
			var decay = engine.Current;
			world.Remove(drone);
			Assert.That(engine.Stopped, Does.Contain(decay));
		}

		[Test]
		public void SuccessfulPounceAndHostExitRestoreNormalDroneState()
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Create("drone", new CPos(5, 4));
			var attack = drone.Trait<AttackInfect>();
			var target = Target.FromActor(victim);
			var activity = attack.GetAttackActivity(drone, AttackSource.Default, target, true, false, null);
			activity.GetType().GetMethod("TickInner", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(activity, new object[] { drone, target, false });
			Assert.That(JumpCount(drone), Is.EqualTo(1));
			activity.GetType().GetMethod("OnEnterComplete", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(activity, new object[] { drone, victim });
			Tick(1);
			Assert.That(drone.IsInWorld, Is.False);
			Assert.That(victim.Trait<Infectable>().Infector, Is.SameAs(drone));
			Assert.That(JumpCount(drone), Is.Zero);
			victim.Kill(drone, new BitSet<DamageType>("DroneSurvive"));
			Tick(1);
			Assert.That(drone.IsInWorld, Is.True);
			Assert.That(JumpCount(drone), Is.Zero);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void MovementAudioStopsOnDeathOrDisposal(bool kill)
		{
			Game.Sound.DisableWorldSounds = false;
			Game.Sound.DisableAllSounds = false;
			var drone = Create("audio-drone", new CPos(5, 4));
			drone.Trait<Mobile>().CurrentMovementTypes = MovementType.Horizontal;
			((ITickRender)drone.Trait<RetailMovementSounds>()).TickRender(null, drone);
			var engine = (RecordingSoundEngine)typeof(Sound).GetField("soundEngine", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Game.Sound);
			var playing = engine.Current;
			Assert.That(playing, Is.Not.Null);
			if (kill) drone.Kill(drone); else drone.Dispose();
			Tick(1);
			Assert.That(engine.Stopped, Does.Contain(playing));
			Assert.That(engine.Played, Does.Not.Contain("decay"));
		}

		[Test]
		public void DamageRepeatsWhileVictimCanStillMove()
		{
			var victim = Create("victim", new CPos(6, 4));
			Infest(victim);
			var hp = victim.Trait<Health>();
			Tick(20); Assert.That(hp.HP, Is.EqualTo(10000));
			Tick(1); Assert.That(hp.HP, Is.EqualTo(9975));
			Tick(21); Assert.That(hp.HP, Is.EqualTo(9950));
			Assert.That(victim.Trait<Mobile>().IsTraitPaused, Is.False);
		}

		[Test]
		public void RockingIsDeterministicAndNeverChangesWorldPositionOrFacing()
		{
			var victim = Create("victim", new CPos(6, 4));
			Infest(victim);
			var position = victim.CenterPosition;
			var orientation = victim.Orientation;
			var rotations = new HashSet<WRot>();
			for (var i = 0; i < 21; i++)
			{
				var before = world.SyncHash();
				var first = Model(Render(victim)).RotationFunc();
				Assert.That(Model(Render(victim)).RotationFunc(), Is.EqualTo(first));
				Assert.That(world.SyncHash(), Is.EqualTo(before));
				Assert.That(victim.CenterPosition, Is.EqualTo(position));
				Assert.That(victim.Orientation, Is.EqualTo(orientation));
				rotations.Add(first); Tick(1);
			}
			Assert.That(rotations.Count, Is.GreaterThan(2));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void RepairOrEjectionStopsDamageAndRockingImmediately(bool kill)
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Infest(victim);
			((IRemoveInfector)victim.Trait<Infectable>()).RemoveInfector(victim, kill, null);
			Assert.That(victim.Trait<Infectable>().Infector, Is.Null);
			Assert.That(Model(Render(victim)).RotationFunc(), Is.EqualTo(WRot.None));
			Tick(50);
			Assert.That(victim.Trait<Health>().HP, Is.EqualTo(10000));
			Assert.That(drone.IsDead, Is.EqualTo(kill));
		}

		[Test]
		public void DeadParasiteCannotKeepDamagingOrAnimatingVictim()
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Infest(victim);
			drone.Kill(victim);
			Tick(1);
			Assert.That(victim.Trait<Infectable>().Infector, Is.Null);
			Assert.That(Model(Render(victim)).RotationFunc(), Is.EqualTo(WRot.None));
			Tick(50); Assert.That(victim.Trait<Health>().HP, Is.EqualTo(10000));
		}

		[Test]
		public void RepairDamageKillsParasiteAndRepeatedRepairDoesNotReAddIt()
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Infest(victim);
			Tick(21);
			var repair = new Damage(-5, new BitSet<DamageType>("KillTerrorDrone"));
			victim.Trait<Health>().InflictDamage(victim, victim, repair, true);
			victim.Trait<Health>().InflictDamage(victim, victim, repair, true);
			Assert.That(victim.Trait<Infectable>().Infector, Is.Null);
			Assert.That(victim.Trait<Infectable>().Ticks, Is.Zero);
			Tick(50);
			Assert.That(drone.IsDead, Is.True);
			Assert.That(victim.Trait<Health>().HP, Is.EqualTo(9985));
		}

		[TestCase(true)]
		[TestCase(false)]
		public void HostDeathRespectsDroneSurvivalDamageTypeAndResetsVisuals(bool parasiteKilledHost)
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Infest(victim);
			var infection = victim.Trait<Infectable>();
			victim.Kill(drone, new BitSet<DamageType>(parasiteKilledHost ? "DroneSurvive" : "Explosion"));
			Assert.That(infection.Infector, Is.Null);
			Assert.That(infection.AttackInfect, Is.Null);
			Assert.That(infection.Ticks, Is.Zero);
			Assert.That(Model(Render(victim)).RotationFunc(), Is.EqualTo(WRot.None));
			Tick(1);
			Assert.That(drone.IsDead, Is.EqualTo(!parasiteKilledHost));
			if (parasiteKilledHost) Assert.That(drone.IsInWorld, Is.True);
		}

		[Test]
		public void CapturePreservesRealInfectionAndFreshActorHasNoCachedRocking()
		{
			var victim = Create("victim", new CPos(6, 4));
			var drone = Infest(victim);
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			victim.ChangeOwner(enemy); Tick(1);
			Assert.That(victim.Owner, Is.EqualTo(enemy));
			Assert.That(victim.Trait<Infectable>().Infector, Is.SameAs(drone));
			Assert.That(Model(Render(victim)).RotationFunc(), Is.Not.EqualTo(WRot.None));
			var fresh = Create("victim", new CPos(7, 4));
			Assert.That(Model(Render(fresh)).RotationFunc(), Is.EqualTo(WRot.None));
			Tick(20); Assert.That(victim.Trait<Health>().HP, Is.EqualTo(9975));
		}

		[Test]
		public void RockedModelKeepsTurretBarrelOffsetsTogetherAndPreservesSource()
		{
			var offset = new WVec(250, 0, 128);
			var facing = WRot.FromYaw(new WAngle(256));
			var original = new ModelAnimation(null, () => offset, () => facing, () => false, () => 3, true);
			var source = new OpenRA.Mods.Cnc.Graphics.ModelRenderable(null, new[] { original }, WPos.Zero,
				7, WRot.None, 1, WRot.None, null, null, null, null, null);
			var rock = new WRot(new WAngle(16), new WAngle(-8), WAngle.Zero);
			var rendered = source.WithRotation(rock);
			var model = Model(rendered);
			Assert.That(model.OffsetFunc(), Is.EqualTo(offset.Rotate(rock)));
			Assert.That(model.RotationFunc(), Is.EqualTo(facing.Rotate(rock)));
			Assert.That(model.FrameFunc(), Is.EqualTo(3));
			Assert.That(model.ShowShadow, Is.True);
			Assert.That(rendered.Pos, Is.EqualTo(source.Pos));
			Assert.That(rendered.ZOffset, Is.EqualTo(7));
			Assert.That(Model(source).OffsetFunc(), Is.EqualTo(offset));
			Assert.That(Model(source).RotationFunc(), Is.EqualTo(facing));
		}

		[Test]
		public void VehicleSmokeIncludesLiveInfectionBeforeHeavyDamage()
		{
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("NUKEHOUR_TEST_REPO") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var vehicle = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/defaults.yaml")).Single(n => n.Key == "^Vehicle");
			var emitter = vehicle.Value.Nodes.Single(n => n.Key == "FloatingSpriteEmitter@DAMAGE_SMOKE");
			var expression = new BooleanExpression(emitter.Value.Nodes.Single(n => n.Key == "RequiresCondition").Value.Value);
			Assert.That(expression.Evaluate(new Dictionary<string, int> { ["infected"] = 1, ["heavy-damage"] = 0 }), Is.True);
			Assert.That(expression.Evaluate(new Dictionary<string, int> { ["infected"] = 0, ["heavy-damage"] = 0 }), Is.False);
		}
	}
}
