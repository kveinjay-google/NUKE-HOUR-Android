using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.HitShapes;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class UnitPerformanceStage1Test
	{
		const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value, Type declaring = null) =>
			(declaring ?? target.GetType()).GetField(name, Fields).SetValue(target, value);
		delegate Target Choose(Actor self, AttackBase attack, PlayerRelationship relationships, WDist range, bool move, bool turn);

		sealed class Position : IOccupySpace
		{
			public WPos CenterPosition { get; set; }
			public CPos TopLeft => CPos.Zero;
			public (CPos Cell, SubCell SubCell)[] OccupiedCells() => Array.Empty<(CPos, SubCell)>();
		}

		sealed class Visible : IDefaultVisibility
		{
			public bool IsVisible(Actor self, Player player) => true;
		}

		sealed class StubTargetable : ITargetable
		{
			public BitSet<TargetableType> TargetTypes { get; set; }
			public bool RequiresForceFire { get; set; }
			public bool TargetableBy(Actor self, Actor viewer) => true;
		}

		sealed class Gate : IDisableEnemyAutoTarget
		{
			readonly Func<Actor, Actor, bool> check;
			public Gate(Func<Actor, Actor, bool> check) { this.check = check; }
			bool IDisableEnemyAutoTarget.DisableEnemyAutoTarget(Actor self, Actor attacker) => check(self, attacker);
		}

		// Only the broad-phase box query is used by the production ChooseTarget scan.
		sealed class Candidates : IActorMap
		{
			public Actor[] Actors = Array.Empty<Actor>();
			public IEnumerable<Actor> ActorsInBox(WPos a, WPos b) => Actors;
			public IEnumerable<Actor> AllActors() => Actors;
			public IEnumerable<Actor> GetActorsAt(CPos a) => throw new NotSupportedException();
			public IEnumerable<Actor> GetActorsAt(CPos a, SubCell sub) => throw new NotSupportedException();
			public bool HasFreeSubCell(CPos a, bool checkTransient = true) => throw new NotSupportedException();
			public SubCell FreeSubCell(CPos a, SubCell preferredSubCell = SubCell.Any, bool checkTransient = true) => throw new NotSupportedException();
			public SubCell FreeSubCell(CPos a, SubCell sub, Func<Actor, bool> check) => throw new NotSupportedException();
			public bool AnyActorsAt(CPos a) => throw new NotSupportedException();
			public bool AnyActorsAt(CPos a, SubCell sub, bool checkTransient = true) => throw new NotSupportedException();
			public bool AnyActorsAt(CPos a, SubCell sub, Func<Actor, bool> check) => throw new NotSupportedException();
			public void AddInfluence(Actor a, IOccupySpace space) => throw new NotSupportedException();
			public void RemoveInfluence(Actor a, IOccupySpace space) => throw new NotSupportedException();
			public int AddCellTrigger(CPos[] cells, Action<Actor> enter, Action<Actor> exit) => throw new NotSupportedException();
			public IEnumerable<CPos> TriggerPositions() => throw new NotSupportedException();
			public void RemoveCellTrigger(int id) => throw new NotSupportedException();
			public int AddProximityTrigger(WPos p, WDist r, WDist v, Action<Actor> enter, Action<Actor> exit) => throw new NotSupportedException();
			public void RemoveProximityTrigger(int id) => throw new NotSupportedException();
			public void UpdateProximityTrigger(int id, WPos p, WDist r, WDist v) => throw new NotSupportedException();
			public void AddPosition(Actor a, IOccupySpace space) => throw new NotSupportedException();
			public void RemovePosition(Actor a, IOccupySpace space) => throw new NotSupportedException();
			public void UpdatePosition(Actor a, IOccupySpace space) => throw new NotSupportedException();
			public WDist LargestActorRadius => WDist.Zero;
			public WDist LargestBlockingActorRadius => WDist.Zero;
			public void UpdateOccupiedCells(IOccupySpace space) => throw new NotSupportedException();
			public event Action<CPos> CellUpdated { add { } remove { } }
		}

		sealed class Scan
		{
			public readonly World World = Empty<World>();
			public readonly Candidates Map = new Candidates();
			public readonly Player Owner = Empty<Player>();
			public readonly AutoTarget Auto = Empty<AutoTarget>();
			public readonly Actor Self;
			public readonly AttackOmni Attack;
			public readonly Choose Select;
			uint nextId;

			public Scan(params AutoTargetPriorityInfo[] priorities)
			{
				Set(World, "ActorMap", Map);
				Set(World, "SharedRandom", new MersenneTwister(123));
				var traits = typeof(World).GetField("TraitDict", Fields);
				traits.SetValue(World, Activator.CreateInstance(traits.FieldType, true));
				Self = Actor(0);
				Attack = new AttackOmni(Self, new AttackOmniInfo());
				var weapon = new WeaponInfo();
				Set(weapon, "Range", new WDist(100000));
				var info = new ArmamentInfo();
				Set(info, "<WeaponInfo>k__BackingField", weapon);
				Set(info, "TargetRelationships", PlayerRelationship.Ally);
				var arm = new Armament(Self, info);
				Set(arm, "rangeModifiers", Array.Empty<int>());
				Set(Attack, "getArmaments", new Func<IEnumerable<Armament>>(() => new[] { arm }), typeof(AttackBase));
				Set(Auto, "activeTargetPriorities", priorities);
				Select = (Choose)typeof(AutoTarget).GetMethod("ChooseTarget", Fields).CreateDelegate(typeof(Choose), Auto);
			}

			public Actor Actor(int distance, string type = "Ground")
			{
				var actor = Empty<Actor>();
				Set(actor, "World", World);
				Set(actor, "ActorID", ++nextId);
				Set(actor, "<Owner>k__BackingField", Owner);
				Set(actor, "Info", new ActorInfo("unit"));
				Set(actor, "<IsInWorld>k__BackingField", true);
				Set(actor, "<OccupiesSpace>k__BackingField", new Position { CenterPosition = new WPos(distance, 0, 0) });
				Set(actor, "<Targetables>k__BackingField", new ITargetable[] { new StubTargetable { TargetTypes = new BitSet<TargetableType>(type) } });
				Set(actor, "<EnabledTargetablePositions>k__BackingField", Array.Empty<ITargetablePositions>());
				Set(actor, "visibilityModifiers", Array.Empty<IVisibilityModifier>());
				Set(actor, "defaultVisibility", new Visible());
				return actor;
			}

			public Target Run() => Select(Self, Attack, PlayerRelationship.Ally, new WDist(100000), false, true);
		}

		[Test]
		public void InactiveBotsDoNotCaptureIncomingDamage()
		{
			var bot = Empty<ModularBot>();
			INotifyDamage listener = bot;
			var victim = Empty<Actor>();
			var attack = new AttackInfo();
			for (var i = 0; i < 64; i++)
				listener.Damaged(victim, attack);

			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 2048; i++)
				listener.Damaged(victim, attack);

			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(allocated, Is.LessThan(1024));
			Assert.That(bot.IsEnabled, Is.False);
		}

		[Test]
		public void ProneDamageAppliesLiveModifiersWithOneFinalTruncation()
		{
			var info = new TakeCoverInfo();
			info.DamageModifiers.Add("Prone30Percent", 33);
			info.DamageModifiers.Add("Prone50Percent", 50);
			info.DamageModifiers.Add("Prone300Percent", 200);
			info.DamageModifiers.Add("Prone600Percent", 0);
			var cover = Empty<TakeCover>();
			Set(cover, "info", info);
			IDamageModifier modifier = cover;
			var damage = new Damage(1, new BitSet<DamageType>("Prone300Percent", "Prone30Percent", "Prone50Percent"));
			Assert.That(modifier.GetDamageModifier(null, damage), Is.EqualTo(100));
			Set(cover, "isProne", true);
			Assert.That(modifier.GetDamageModifier(null, null), Is.EqualTo(100));
			Assert.That(modifier.GetDamageModifier(null, new Damage(1)), Is.EqualTo(100));
			Assert.That(modifier.GetDamageModifier(null, damage), Is.EqualTo(33));
			info.DamageModifiers["Prone300Percent"] = -199;
			Assert.That(modifier.GetDamageModifier(null, damage), Is.EqualTo(-32));

			for (var i = 0; i < 64; i++)
				modifier.GetDamageModifier(null, damage);

			var sum = 0;
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 2048; i++)
				sum += modifier.GetDamageModifier(null, damage);

			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(sum, Is.EqualTo(-32 * 2048));
			Assert.That(allocated, Is.LessThan(1024));
			info.DamageModifiers.Clear();
			Assert.That(modifier.GetDamageModifier(null, damage), Is.EqualTo(100));
		}

		[Test]
		public void ImpactSearchSkipsDisabledShapesAndLooksPastInvalidActors()
		{
			var scan = new Scan(Priority(1));
			var invalid = scan.Actor(0, "Air");
			var valid = scan.Actor(0);
			var missing = scan.Actor(0);
			HitShape AddShape(Actor actor)
			{
				if (actor.TraitOrDefault<BodyOrientation>() == null)
					actor.AddTrait(Empty<BodyOrientation>());

				var info = new HitShapeInfo();
				Set(info, "Type", new CircleShape(new WDist(1)));
				var shape = new HitShape(actor, info);
				actor.AddTrait(shape);
				return shape;
			}

			var probe = (Func<World, WPos, Actor, ImpactActorType>)typeof(CreateEffectWarhead)
				.GetMethod("ActorTypeAtImpact", Fields).CreateDelegate(
					typeof(Func<World, WPos, Actor, ImpactActorType>), new CreateEffectWarhead());
			ImpactActorType Check() => probe(scan.World, WPos.Zero, scan.Self);

			AddShape(scan.Self);
			var disabled = typeof(ConditionalTrait<HitShapeInfo>).GetProperty(nameof(IDisabledTrait.IsTraitDisabled));
			disabled.SetValue(AddShape(valid), true);
			scan.Map.Actors = new[] { scan.Self, missing, valid };
			Assert.That(Check(), Is.EqualTo(ImpactActorType.None));
			AddShape(invalid);
			scan.Map.Actors = new[] { scan.Self, invalid, missing, valid };
			Assert.That(Check(), Is.EqualTo(ImpactActorType.Invalid));
			var second = AddShape(valid);
			Assert.That(Check(), Is.EqualTo(ImpactActorType.Valid));
			disabled.SetValue(second, true);
			Assert.That(Check(), Is.EqualTo(ImpactActorType.Invalid));
		}

		[Test]
		public void ImpactSearchAllocationsDoNotScaleWithCandidateCount()
		{
			var scan = new Scan(Priority(1));
			var probe = (Func<World, WPos, Actor, ImpactActorType>)typeof(CreateEffectWarhead)
				.GetMethod("ActorTypeAtImpact", Fields).CreateDelegate(
					typeof(Func<World, WPos, Actor, ImpactActorType>), new CreateEffectWarhead());
			var actors = Enumerable.Range(0, 64).Select(_ => scan.Actor(0)).ToArray();
			var disabled = typeof(ConditionalTrait<HitShapeInfo>).GetProperty(nameof(IDisabledTrait.IsTraitDisabled));
			foreach (var actor in actors)
			{
				actor.AddTrait(Empty<BodyOrientation>());
				var info = new HitShapeInfo();
				Set(info, "Type", new CircleShape(new WDist(1)));
				var shape = new HitShape(actor, info);
				disabled.SetValue(shape, true);
				actor.AddTrait(shape);
			}

			long Measure(Actor[] candidates)
			{
				scan.Map.Actors = candidates;
				for (var i = 0; i < 64; i++)
					probe(scan.World, WPos.Zero, scan.Self);

				var misses = 0;
				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 128; i++)
					if (probe(scan.World, WPos.Zero, scan.Self) == ImpactActorType.None)
						misses++;

				var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
				Assert.That(misses, Is.EqualTo(128));
				return bytes;
			}

			// The outer spatial query has a fixed cost. Only compare the extra candidates.
			var single = Measure(new[] { actors[0] });
			Assert.That(Measure(actors) - single, Is.LessThan(1024));
			disabled.SetValue(actors[63].Trait<HitShape>(), false);
			Assert.That(probe(scan.World, WPos.Zero, scan.Self), Is.EqualTo(ImpactActorType.Valid));
		}

		sealed class DamageSink : IHealth
		{
			public int? LastDamage;
			public int HP => 1000;
			public int MaxHP => HP;
			public int DisplayHP => HP;
			public bool IsDead => false;
			public DamageState DamageState => DamageState.Undamaged;
			public void Kill(Actor self, Actor attacker, BitSet<DamageType> damageTypes) => throw new NotSupportedException();
			public void InflictDamage(Actor self, Actor attacker, Damage damage, bool ignoreModifiers) => LastDamage = damage.Value;
		}

		sealed class SpreadProbe : SpreadDamageWarhead
		{
			public readonly List<(Actor Victim, HitShape Shape, WarheadArgs Args)> Hits = new();

			protected override void InflictDamage(Actor victim, Actor firedBy, HitShape shape, WarheadArgs args)
			{
				Hits.Add((victim, shape, args));
				base.InflictDamage(victim, firedBy, shape, args);
			}
		}

		[TestCase(DamageCalculationType.HitShape)]
		[TestCase(DamageCalculationType.CenterPosition)]
		[TestCase(DamageCalculationType.ClosestTargetablePosition)]
		public void SpreadDamagePreservesShapeSelectionAndIndependentModifiers(DamageCalculationType calculation)
		{
			var scan = new Scan(Priority(1));
			Set(scan.World, "WorldActor", scan.Self);
			(Actor Actor, HitShape[] Shapes, DamageSink Sink) Victim(int x, params int[] radii)
			{
				var actor = scan.Actor(x);
				var sink = new DamageSink();
				Set(actor, "Info", new ActorInfo("unit", new HealthInfo()));
				Set(actor, "health", sink);
				var body = Empty<BodyOrientation>();
				Set(body, "info", new BodyOrientationInfo());
				Set(body, "quantizedFacings", new Lazy<int>(() => 0));
				actor.AddTrait(body);
				var shapes = radii.Select(radius =>
				{
					var info = new HitShapeInfo();
					Set(info, "Type", new CircleShape(new WDist(radius)));
					var shape = new HitShape(actor, info);
					actor.AddTrait(shape);
					return shape;
				}).ToArray();
				typeof(Actor).GetMethod("RestoreSnapshotDerivedCaches", Fields).Invoke(actor, null);
				return (actor, shapes, sink);
			}

			var single = Victim(10, 10);
			var toggled = Victim(40, 20);
			var multi = Victim(75, 5, 25, 25);
			scan.Map.Actors = new[] { single.Actor, toggled.Actor, multi.Actor };
			var disabled = typeof(ConditionalTrait<HitShapeInfo>).GetProperty(nameof(IDisabledTrait.IsTraitDisabled));
			disabled.SetValue(toggled.Shapes[0], true);
			var probe = new SpreadProbe();
			Set(probe, "Damage", 101);
			Set(probe, "Spread", new WDist(100));
			Set(probe, "Falloff", new[] { 100, 0 });
			Set(probe, "DamageCalculationType", calculation);
			((IRulesetLoaded<WeaponInfo>)probe).RulesetLoaded(null, null);
			var args = new WarheadArgs
			{
				SourceActor = scan.Self,
				DamageModifiers = new[] { 80, 125 },
				ImpactPosition = WPos.Zero,
				ImpactOrientation = WRot.FromYaw(new WAngle(123)),
			};

			var edge = calculation == DamageCalculationType.HitShape;
			probe.DoImpact(Target.FromPos(WPos.Zero), args);
			Assert.That(probe.Hits.Select(h => h.Victim), Is.EqualTo(new[] { single.Actor, multi.Actor }));
			Assert.That(probe.Hits[0].Shape, Is.SameAs(single.Shapes[0]));
			Assert.That(probe.Hits[1].Shape, Is.SameAs(multi.Shapes[1]));
			var first = probe.Hits[0].Args;
			var second = probe.Hits[1].Args;
			Assert.That(first, Is.Not.SameAs(second));
			Assert.That(first.DamageModifiers, Is.Not.SameAs(second.DamageModifiers));
			Assert.That(first.DamageModifiers, Is.EqualTo(new[] { 80, 125, edge ? 100 : 90 }));
			Assert.That(single.Sink.LastDamage, Is.EqualTo(edge ? 101 : 90));
			Assert.That(toggled.Sink.LastDamage, Is.Null);
			Assert.That(multi.Sink.LastDamage, Is.EqualTo(edge ? 50 : 25));
			if (edge)
				Assert.That(first.ImpactOrientation, Is.EqualTo(args.ImpactOrientation));

			Assert.That(second.ImpactOrientation, Is.Not.EqualTo(args.ImpactOrientation));
			disabled.SetValue(single.Shapes[0], true);
			disabled.SetValue(toggled.Shapes[0], false);
			disabled.SetValue(multi.Shapes[1], true);
			disabled.SetValue(multi.Shapes[2], true);
			probe.Hits.Clear();
			probe.DoImpact(Target.FromPos(WPos.Zero), args);
			Assert.That(probe.Hits.Select(h => h.Victim), Is.EqualTo(new[] { toggled.Actor, multi.Actor }));
			Assert.That(probe.Hits[1].Shape, Is.SameAs(multi.Shapes[0]));
			Assert.That(toggled.Sink.LastDamage, Is.EqualTo(edge ? 80 : 60));
			Assert.That(multi.Sink.LastDamage, Is.EqualTo(edge ? 30 : 25));
			Assert.That(probe.Hits[1].Args.DamageModifiers, Is.Not.SameAs(second.DamageModifiers));
			Assert.That(second.DamageModifiers, Is.EqualTo(new[] { 80, 125, edge ? 50 : 25 }));
			Assert.That(args.DamageModifiers, Is.EqualTo(new[] { 80, 125 }));
		}

		sealed class Barrier : IBlocksProjectiles, IDisabledTrait
		{
			public bool IsTraitDisabled { get; set; }
			public int Height = 12;
			public PlayerRelationship Relationships = PlayerRelationship.Ally;
			public Action ReadHeight;
			public Action ReadRelationships;

			WDist IBlocksProjectiles.BlockingHeight
			{
				get
				{
					ReadHeight?.Invoke();
					return new WDist(Height);
				}
			}

			PlayerRelationship IBlocksProjectiles.ValidRelationships
			{
				get
				{
					ReadRelationships?.Invoke();
					return Relationships;
				}
			}
		}

		sealed class Ray
		{
			public readonly Scan Units = new Scan(Priority(1));

			public Ray()
			{
				var map = Empty<Map>();
				Set(map, "Grid", new MapGrid(new MiniYaml(null)));
				Set(Units.World, "Map", map);
			}

			public WPos? Fire(int end = 512)
			{
				return BlocksProjectiles.AnyBlockingActorsBetween(Units.World, Units.Owner,
					new WPos(0, 0, 10), new WPos(end, 0, 10), WDist.Zero, out var hit) ? hit : (WPos?)null;
			}
		}

		static Ray IndexedRay(params int[] positions)
		{
			var ray = new Ray();
			var world = ray.Units.World;
			var map = world.Map;
			Set(map, "<MapSize>k__BackingField", new int2(32, 32));
			var shape = new HitShapeInfo();
			Set(shape, "Type", new CircleShape());
			var rules = Empty<Ruleset>();
			Set(rules, "Actors", new ActorInfoDictionary(new Dictionary<string, ActorInfo>
			{
				{ "unit", new ActorInfo("unit", shape) }
			}));
			Set(map, "<Rules>k__BackingField", rules);
			var index = new ActorMap(world, new ActorMapInfo());
			Set(world, "ActorMap", index);
			ray.Units.Map.Actors = positions.Select(x => ray.Units.Actor(x)).ToArray();
			foreach (var actor in ray.Units.Map.Actors)
				index.AddPosition(actor, actor.OccupiesSpace);

			((ITick)index).Tick(null);
			return ray;
		}

		[Test]
		public void ProjectileSeesGatesAndBatchedWallChangesWithoutAdvancingWorld()
		{
			var ray = IndexedRay(170, 320);
			var world = ray.Units.World;
			var wall = ray.Units.Map.Actors[0];
			var other = ray.Units.Map.Actors[1];
			Assert.That(world.HasActorsWithTrait<IBlocksProjectiles>(), Is.False);
			Assert.That(ray.Fire(), Is.Null);
			var gate = new Barrier();
			wall.AddTrait(gate);
			Assert.That(ray.Fire(), Is.EqualTo(new WPos(170, 0, 10)));
			gate.Height = 0;
			Assert.That(ray.Fire(), Is.Null);
			gate.Height = 12;
			gate.IsTraitDisabled = true;
			Assert.That(world.HasActorsWithTrait<IBlocksProjectiles>(), Is.True);
			Assert.That(ray.Fire(), Is.Null);
			gate.IsTraitDisabled = false;
			Assert.That(ray.Fire(), Is.EqualTo(new WPos(170, 0, 10)));
			other.AddTrait(new Barrier());
			var traits = typeof(World).GetField("TraitDict", Fields).GetValue(world);
			void Call(string method, params object[] args) => traits.GetType().GetMethod(method, Fields).Invoke(traits, args);
			Call("BeginActorRemovalBatch");
			try
			{
				// Remove the lower ID first so the dictionary has two pending ranges.
				Call("RemoveActor", wall);
				Call("RemoveActor", other);
				Assert.That(world.HasActorsWithTrait<IBlocksProjectiles>(), Is.False);
				Assert.That(ray.Fire(), Is.Null);
				other.AddTrait(new Barrier());
				Assert.That(ray.Fire(), Is.EqualTo(new WPos(320, 0, 10)));
			}
			finally
			{
				Call("EndActorRemovalBatch");
			}

			Assert.That(ray.Fire(), Is.EqualTo(new WPos(320, 0, 10)));
		}

		[Test]
		public void CustomProjectileMapCanSupplyBlockersFromAnotherRegistry()
		{
			var ray = new Ray();
			var foreign = new Scan(Priority(1)).Actor(180);
			Set(foreign, "<Owner>k__BackingField", ray.Units.Owner);
			foreign.AddTrait(new Barrier());
			ray.Units.Map.Actors = new[] { foreign };
			Assert.That(ray.Units.World.HasActorsWithTrait<IBlocksProjectiles>(), Is.False);
			Assert.That(ray.Fire(), Is.EqualTo(new WPos(180, 0, 10)));
		}

		[Test]
		public void UnblockedShotsSkipAllocationsWithoutChangingLineQuery()
		{
			var ray = IndexedRay(Enumerable.Range(1, 128).ToArray());
			var world = ray.Units.World;
			var start = new WPos(0, 0, 10);
			var end = new WPos(512, 0, 10);
			Assert.That(world.FindBlockingActorsOnLine(start, end, WDist.Zero).Count(), Is.EqualTo(128));
			Assert.That(BlocksProjectiles.AnyBlockingActorsBetween(world, ray.Units.Owner, start, end, WDist.Zero, out var hit), Is.False);
			Assert.That(hit, Is.EqualTo(WPos.Zero));
			for (var i = 0; i < 50; i++)
				ray.Fire();

			var before = GC.GetAllocatedBytesForCurrentThread();
			var hits = 0;
			for (var i = 0; i < 1024; i++)
				if (ray.Fire().HasValue)
					hits++;

			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(hits, Is.Zero);
			Assert.That(allocated, Is.LessThan(1024));
			var distant = ray.Units.Actor(18000);
			distant.AddTrait(new Barrier());
			world.ActorMap.AddPosition(distant, distant.OccupiesSpace);
			((ITick)world.ActorMap).Tick(null);
			Assert.That(ray.Fire(), Is.Null);
			Assert.That(ray.Fire(19000), Is.EqualTo(new WPos(18000, 0, 10)));
		}

		[TestCase(0, 11, true)]
		[TestCase(1, 10, false)]
		[TestCase(256, 11, true)]
		[TestCase(511, 15, true)]
		[TestCase(512, 15, false)]
		public void ProjectileChecksLiveHeightAndExcludesEndpoint(int x, int height, bool blocks)
		{
			var ray = new Ray();
			var a = ray.Units.Actor(x);
			ray.Units.Map.Actors = new[] { a };
			Assert.That(ray.Fire(), Is.Null);
			var gate = new Barrier { Height = height };
			a.AddTrait(gate);
			Assert.That(ray.Fire(), Is.EqualTo(blocks ? new WPos(x, 0, 10) : (WPos?)null));
			gate.Height = 0;
			Assert.That(ray.Fire(), Is.Null);
			gate.Height = 12;
			gate.IsTraitDisabled = true;
			Assert.That(ray.Fire(), Is.Null);
			gate.IsTraitDisabled = false;
			gate.Relationships = PlayerRelationship.Enemy;
			Assert.That(ray.Fire(), Is.Null);
			gate.Relationships = PlayerRelationship.Ally;
			Assert.That(ray.Fire(0), Is.Null);
			Assert.That(ray.Fire(600), Is.EqualTo(new WPos(x, 0, 10)));
		}

		[Test]
		public void ProjectilePreservesMapOrderAndEvaluatesEligibleHeightsAfterFiltering()
		{
			var ray = new Ray();
			var far = ray.Units.Actor(300);
			var near = ray.Units.Actor(100);
			ray.Units.Map.Actors = new[] { ray.Units.Actor(30), far, near };
			var calls = new List<string>();
			far.AddTrait(new Barrier { IsTraitDisabled = true, ReadRelationships = () => Assert.Fail("disabled") });
			far.AddTrait(new Barrier { Relationships = PlayerRelationship.Enemy, ReadHeight = () => Assert.Fail("wrong owner") });
			far.AddTrait(new Barrier { Height = 10, ReadRelationships = () => calls.Add("a"), ReadHeight = () => calls.Add("1") });
			var gate = new Barrier { ReadRelationships = () => calls.Add("b"), ReadHeight = () => calls.Add("2") };
			far.AddTrait(gate);
			far.AddTrait(new Barrier { Height = 1, ReadRelationships = () => calls.Add("c"), ReadHeight = () => calls.Add("3") });
			var other = new Barrier();
			near.AddTrait(other);
			Assert.That(ray.Fire(), Is.EqualTo(new WPos(300, 0, 10)));
			Assert.That(calls, Is.EqualTo(new[] { "a", "b", "c", "1", "2" }));
			gate.Height = 0;
			Assert.That(ray.Fire(), Is.EqualTo(new WPos(100, 0, 10)));
			other.Height = 0;
			Assert.That(ray.Fire(), Is.Null);
		}

		[Test]
		public void ProjectileRetainsOuterBlockersDuringNestedCheck()
		{
			var ray = new Ray();
			var wall = ray.Units.Actor(170);
			var gate = ray.Units.Actor(60);
			ray.Units.Map.Actors = new[] { wall };
			gate.AddTrait(new Barrier { Height = 2 });
			wall.AddTrait(new Barrier
			{
				Height = 5,
				ReadHeight = () =>
				{
					ray.Units.Map.Actors = new[] { gate };
					Assert.That(ray.Fire(), Is.Null);
				}
			});
			wall.AddTrait(new Barrier());
			Assert.That(ray.Fire(), Is.EqualTo(new WPos(170, 0, 10)));
		}

		[Test]
		public void ProjectilePlainUnitsDoNotAllocatePerUnitBlockerLists()
		{
			var ray = new Ray();
			ray.Units.Map.Actors = Enumerable.Range(1, 128).Select(x => ray.Units.Actor(x)).ToArray();
			for (var i = 0; i < 50; i++)
				ray.Fire();

			var start = GC.GetAllocatedBytesForCurrentThread();
			var hits = 0;
			for (var i = 0; i < 100; i++)
				if (ray.Fire().HasValue)
					hits++;

			var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
			TestContext.WriteLine($"128 units: {bytes / 100} bytes per ray");
			Assert.That(hits, Is.Zero);
			// The broad phase still materializes the list of actors on the ray.
			Assert.That(bytes, Is.LessThan(100L * 4096));
		}

		static AutoTargetPriorityInfo Priority(int value, string valid = "Ground", string invalid = null)
		{
			var info = new AutoTargetPriorityInfo();
			Set(info, "Priority", value);
			Set(info, "ValidTargets", new BitSet<TargetableType>(valid));
			if (invalid != null)
				Set(info, "InvalidTargets", new BitSet<TargetableType>(invalid));
			return info;
		}

		[Test]
		public void ScanPreservesPriorityNearestAndFirstEqualDistanceRules()
		{
			var scan = new Scan(Priority(10, "Water"), Priority(2));
			var near = scan.Actor(10);
			var far = scan.Actor(100);
			var first = scan.Actor(80, "Water");
			var tied = scan.Actor(80, "Water");
			var closer = scan.Actor(60, "Water");
			scan.Map.Actors = new[] { far, near, first, tied };
			Assert.That(scan.Run().Actor, Is.SameAs(first));
			scan.Map.Actors = new[] { far, near, first, tied, closer };
			Assert.That(scan.Run().Actor, Is.SameAs(closer));
		}

		[Test]
		public void ScanFiltersBeforeWeaponEvaluationAndResetsPrioritiesForEachCandidate()
		{
			var priority = Priority(1);
			var scan = new Scan(priority);
			var first = scan.Actor(100);
			var second = scan.Actor(10);
			var calls = 0;
			var original = (Func<IEnumerable<Armament>>)typeof(AttackBase).GetField("getArmaments", Fields).GetValue(scan.Attack);
			Set(scan.Attack, "getArmaments", new Func<IEnumerable<Armament>>(() =>
			{
				calls++;
				// The current candidate must already have been eagerly filtered.
				Set(priority, "InvalidTargets", new BitSet<TargetableType>("Ground"));
				return original();
			}), typeof(AttackBase));
			scan.Map.Actors = new[] { first, second };
			Assert.That(scan.Run().Actor, Is.SameAs(first));
			Assert.That(calls, Is.EqualTo(1));
		}

		[Test]
		public void NestedScanCannotOverwriteTheOuterCandidatePriorities()
		{
			var scan = new Scan(Priority(10), Priority(1, "Water"));
			var outer = scan.Actor(100);
			var lowerPriority = scan.Actor(10, "Water");
			var inner = scan.Actor(20, "Water");
			scan.Map.Actors = new[] { outer, lowerPriority };
			var entered = false;
			var original = (Func<IEnumerable<Armament>>)typeof(AttackBase).GetField("getArmaments", Fields).GetValue(scan.Attack);
			Set(scan.Attack, "getArmaments", new Func<IEnumerable<Armament>>(() =>
			{
				if (!entered)
				{
					entered = true;
					var previous = scan.Map.Actors;
					scan.Map.Actors = new[] { inner };
					Assert.That(scan.Run().Actor, Is.SameAs(inner));
					scan.Map.Actors = previous;
				}

				return original();
			}), typeof(AttackBase));
			Assert.That(scan.Run().Actor, Is.SameAs(outer));
		}

		[Test]
		public void ScanChecksTraitsInOrderAndStopsAtFirstVetoAcrossNestedScans()
		{
			var scan = new Scan(Priority(1));
			var blocked = scan.Actor(10);
			var allowed = scan.Actor(50);
			var calls = new List<string>();
			blocked.AddTrait(new Gate((target, attacker) =>
			{
				calls.Add("first");
				Assert.That(target, Is.SameAs(blocked));
				Assert.That(attacker, Is.SameAs(scan.Self));
				var previous = scan.Map.Actors;
				scan.Map.Actors = new[] { allowed };
				Assert.That(scan.Run().Actor, Is.SameAs(allowed));
				scan.Map.Actors = previous;
				return false;
			}));
			blocked.AddTrait(new Gate((target, attacker) =>
			{
				calls.Add("veto");
				return true;
			}));
			blocked.AddTrait(new Gate((target, attacker) => throw new InvalidOperationException("Veto ignored")));
			allowed.AddTrait(new Gate((target, attacker) =>
			{
				calls.Add("allowed");
				Assert.That(target, Is.SameAs(allowed));
				return false;
			}));

			scan.Map.Actors = new[] { blocked, allowed };
			Assert.That(scan.Run().Actor, Is.SameAs(allowed));
			Assert.That(calls, Is.EqualTo(new[] { "first", "allowed", "veto", "allowed" }));
		}

		[Test]
		public void PrioritiesAreMaterializedOncePerScanAndRandomSequenceIsUntouched()
		{
			var scan = new Scan();
			var enumerations = 0;
			IEnumerable<AutoTargetPriorityInfo> Active()
			{
				enumerations++;
				yield return Priority(1);
			}

			Set(scan.Auto, "activeTargetPriorities", Active());
			scan.Map.Actors = new[] { scan.Actor(50), scan.Actor(20) };
			Assert.That(scan.Run().Actor, Is.SameAs(scan.Map.Actors[1]));
			Assert.That(enumerations, Is.EqualTo(1));
			Assert.That(scan.World.SharedRandom.Next(), Is.EqualTo(new MersenneTwister(123).Next()));
			scan.Run();
			Assert.That(enumerations, Is.EqualTo(2));
		}

		[Test]
		public void ScanIntervalConsumesExactlyOneRandomDrawAndForcedScanConsumesNone()
		{
			var scan = new Scan(Priority(1));
			Set(scan.Auto, "Info", new AutoTargetInfo(), typeof(ConditionalTrait<AutoTargetInfo>));
			Set(scan.Auto, "ActiveAttackBases", new[] { scan.Attack });
			Set(scan.Auto, "overrideAutoTarget", Array.Empty<IOverrideAutoTarget>());
			scan.Map.Actors = new[] { scan.Actor(50), scan.Actor(20) };
			var expectedRandom = new MersenneTwister(123);
			var expectedInterval = expectedRandom.Next(3, 8);
			Assert.That(scan.Auto.ScanForTarget(scan.Self, false, true).Actor, Is.SameAs(scan.Map.Actors[1]));
			Assert.That(typeof(AutoTarget).GetField("nextScanTime", Fields).GetValue(scan.Auto), Is.EqualTo(expectedInterval));
			Assert.That(scan.World.SharedRandom.TotalCount, Is.EqualTo(expectedRandom.TotalCount));
			Assert.That(scan.Auto.ScanForTarget(scan.Self, false, true).Type, Is.EqualTo(TargetType.Invalid));
			Assert.That(scan.Auto.ScanForTarget(scan.Self, false, true, true).Actor, Is.SameAs(scan.Map.Actors[1]));
			Assert.That(scan.World.SharedRandom.Next(), Is.EqualTo(expectedRandom.Next()));
		}

		[TestCase(100)]
		[TestCase(300)]
		[TestCase(512)]
		[TestCase(600)]
		[TestCase(1000)]
		[TestCase(1200)]
		public void RejectedCandidatesDoNotAllocateASeparatePriorityList(int count)
		{
			var scan = new Scan(Priority(1));
			scan.Map.Actors = Enumerable.Range(1, count).Select(i => scan.Actor(i, "Air")).ToArray();
			for (var i = 0; i < 20; i++)
				scan.Run();
			var start = GC.GetAllocatedBytesForCurrentThread();
			var timer = Stopwatch.StartNew();
			for (var i = 0; i < 100; i++)
				AssertTargetInvalid(scan.Run());
			timer.Stop();
			var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
			TestContext.WriteLine($"AutoTarget rejected candidates: {bytes / 100} bytes/scan, {timer.Elapsed.TotalMilliseconds:F3} ms/100 scans, candidates={count}");
			// Rejections should allocate only the fixed per-scan buffers and query.
			Assert.That(bytes / 100, Is.LessThan(2048));
		}

		[TestCase(9, false)]
		[TestCase(10, false)]
		[TestCase(11, true)]
		[TestCase(100, true)]
		[TestCase(101, false)]
		public void StationaryScanPreservesMinimumAndMaximumRangeBoundaries(int distance, bool expected)
		{
			var scan = new Scan(Priority(1));
			var arms = (Func<IEnumerable<Armament>>)typeof(AttackBase).GetField("getArmaments", Fields).GetValue(scan.Attack);
			var weapon = arms().First().Weapon;
			Set(weapon, "Range", new WDist(100));
			Set(weapon, "MinRange", new WDist(10));
			scan.Map.Actors = new[] { scan.Actor(distance) };
			Assert.That(scan.Run().Type == TargetType.Actor, Is.EqualTo(expected));
		}

		[Test]
		public void AutomaticWeaponCheckPreservesFireModeRelationshipAndRangeRules()
		{
			var scan = new Scan(Priority(1));
			var victim = scan.Actor(50);
			var target = Target.FromActor(victim);
			var arm = scan.Attack.Armaments.Single();
			void Check(bool allowMove, bool expected)
			{
				var selected = scan.Attack.ChooseArmamentsForTarget(target, false).Any(a => allowMove ||
					(target.IsInRange(scan.Self.CenterPosition, a.MaxRange()) &&
						!target.IsInRange(scan.Self.CenterPosition, a.Weapon.MinRange)));
				Assert.That(selected, Is.EqualTo(expected));
				Assert.That(scan.Attack.CanAutoTarget(scan.Self, target, allowMove), Is.EqualTo(selected));
			}

			Check(false, true);
			Set(arm.Weapon, "Range", new WDist(10));
			Check(false, false);
			Check(true, true);
			Set(arm.Weapon, "Range", new WDist(100));
			Set(arm.Weapon, "MinRange", new WDist(50));
			Check(false, false);
			Check(true, true);
			Set(arm.Weapon, "MinRange", WDist.Zero);
			Set(arm.Info, "TargetRelationships", PlayerRelationship.Enemy);
			Check(true, false);
			Set(arm.Info, "TargetRelationships", PlayerRelationship.Ally);
			Set(arm.Info, "ForceFireOnly", true);
			Check(true, false);
			Assert.That(scan.Attack.ChooseArmamentsForTarget(target, true).Single(), Is.SameAs(arm));
			Set(arm.Info, "ForceFireOnly", false);
			Check(false, true);
			Set(arm, "<IsTraitDisabled>k__BackingField", true, typeof(ConditionalTrait<ArmamentInfo>));
			Check(true, false);
		}

		[Test]
		public void AutomaticWeaponCheckRejectsInvalidTerrainAndForceFireBeforeRequestingWeapons()
		{
			var scan = new Scan(Priority(1));
			var victim = scan.Actor(50);
			((StubTargetable)victim.Targetables.Single()).RequiresForceFire = true;
			Set(scan.Attack, "getArmaments", new Func<IEnumerable<Armament>>(
				() => throw new InvalidOperationException("Invalid target requested weapons")), typeof(AttackBase));

			foreach (var target in new[] { Target.Invalid, Target.FromPos(victim.CenterPosition), Target.FromActor(victim) })
			{
				Assert.That(scan.Attack.ChooseArmamentsForTarget(target, false), Is.Empty);
				Assert.That(scan.Attack.CanAutoTarget(scan.Self, target, true), Is.False);
			}
		}

		[Test]
		public void AutomaticWeaponCheckUsesFrozenOwnershipAndRecordedPositions()
		{
			var scan = new Scan(Priority(1));
			var victim = scan.Actor(100);
			var frozen = Empty<FrozenActor>();
			Set(frozen, "actor", victim);
			Set(frozen, "<Owner>k__BackingField", scan.Owner);
			Set(frozen, "<TargetTypes>k__BackingField", victim.GetEnabledTargetTypes());
			Set(frozen, "targetablePositions", new List<WPos> { new WPos(30, 0, 0) });
			var target = Target.FromFrozenActor(frozen);
			var arm = scan.Attack.Armaments.Single();
			Set(arm.Weapon, "Range", new WDist(40));
			Assert.That(scan.Attack.CanAutoTarget(scan.Self, target, false), Is.True);
			Set(arm.Info, "TargetRelationships", PlayerRelationship.Enemy);
			Assert.That(scan.Attack.CanAutoTarget(scan.Self, target, true), Is.False);
		}

		[Test]
		public void ScanSkipsEmptyArmaments()
		{
			var scan = new Scan(Priority(1));
			Set(scan.Attack, "getArmaments", new Func<IEnumerable<Armament>>(() => Array.Empty<Armament>()), typeof(AttackBase));
			scan.Map.Actors = new[] { scan.Actor(50) };
			AssertTargetInvalid(scan.Run());
		}

		[Test]
		public void ScanTriesLaterArmamentsAndStopsAtFirstInRangeWeapon()
		{
			var scan = new Scan(Priority(1));
			var original = (Func<IEnumerable<Armament>>)typeof(AttackBase).GetField("getArmaments", Fields).GetValue(scan.Attack);
			var shortArm = original().First();
			Set(shortArm.Weapon, "Range", new WDist(20));
			var weapon = new WeaponInfo();
			Set(weapon, "Range", new WDist(100));
			var info = new ArmamentInfo();
			Set(info, "<WeaponInfo>k__BackingField", weapon);
			Set(info, "TargetRelationships", PlayerRelationship.Ally);
			var longArm = new Armament(scan.Self, info);
			Set(longArm, "rangeModifiers", Array.Empty<int>());
			IEnumerable<Armament> Arms()
			{
				yield return shortArm;
				yield return longArm;
				throw new InvalidOperationException("Must stop after the first valid weapon");
			}

			Set(scan.Attack, "getArmaments", new Func<IEnumerable<Armament>>(Arms), typeof(AttackBase));
			scan.Map.Actors = new[] { scan.Actor(50) };
			Assert.That(scan.Run().Actor, Is.SameAs(scan.Map.Actors[0]));
		}

		[TestCase(100)]
		[TestCase(1000)]
		[TestCase(1200)]
		public void EligibleCandidateAllocationBenchmark(int count)
		{
			var scan = new Scan(Priority(1));
			scan.Map.Actors = Enumerable.Range(1, count).Select(i => scan.Actor(i)).ToArray();
			for (var i = 0; i < 20; i++) scan.Run();
			var timer = Stopwatch.StartNew();
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 100; i++)
				if (scan.Run().Actor != scan.Map.Actors[0]) throw new InvalidOperationException("Target order changed");
			var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
			timer.Stop();
			TestContext.WriteLine($"AutoTarget eligible candidates: {bytes / 100} bytes/scan, {timer.Elapsed.TotalMilliseconds:F3} ms/100 scans, candidates={count}");
			// The fake weapon provider returns an array on each request. The two
			// range checks still enumerate target positions independently.
			Assert.That(bytes / 100, Is.LessThan(count * 250 + 2048));
		}

		[TestCase(-1, 0, 0, 1)]
		[TestCase(0, 0, 0, 1)]
		[TestCase(3, 2, 0, 1)]
		[TestCase(3, 2, 1, 1)]
		[TestCase(3, 2, 2, 1)]
		[TestCase(3, 3, 0, 0)]
		[TestCase(3, 4, 1, 0)]
		public void UnitBuilderChecksOnlyLiveUnitsWhenLimitCanApply(int maximum, int living, int dead, int expectedTicks)
		{
			var info = new UnitBuilderBotModuleInfo();
			Set(info, "MaximumUnitCount", maximum);
			var module = Empty<UnitBuilderBotModule>();
			Set(module, "Info", info, typeof(ConditionalTrait<UnitBuilderBotModuleInfo>));
			Set(module, "player", Empty<Player>());
			var resources = Empty<PlayerResources>();
			resources.Cash = 1000;
			Set(module, "playerResources", resources);
			Set(module, "requestPause", Array.Empty<IBotRequestPauseUnitProduction>());
			// For unlimited builders deliberately leave the index unset to catch any access.
			if (maximum > 0)
			{
				var scan = new Scan();
				var actors = new HashSet<Actor>();
				for (var i = 0; i < living + dead; i++)
				{
					var actor = scan.Actor(i);
					if (i >= living)
						Set(actor, "<Disposed>k__BackingField", true);
					actors.Add(actor);
				}

				var index = Empty<ActorIndex.OwnerAndNames>();
				Set(index, "actors", actors, typeof(ActorIndex));
				Set(module, "unitsToBuild", index);
			}

			((IBotTick)module).BotTick(null);
			Assert.That(typeof(UnitBuilderBotModule).GetField("ticks", Fields).GetValue(module), Is.EqualTo(expectedTicks));
		}

		static void AssertTargetInvalid(Target target)
		{
			if (target.Type != TargetType.Invalid)
				throw new InvalidOperationException("Unexpected target");
		}

		sealed class Files : IReadOnlyFileSystem
		{
			public byte[] Contents = Array.Empty<byte>();
			public int OpenCount;
			public Action<int> BeforeOpen;
			public Stream Open(string filename)
			{
				BeforeOpen?.Invoke(OpenCount);
				OpenCount++;
				return new MemoryStream(Contents);
			}
			public bool TryOpen(string filename, out Stream stream) { stream = filename == "missing" ? null : Open(filename); return stream != null; }
			public bool Exists(string filename) => filename != "missing";
			public bool IsExternalFile(string filename) => false;
			public bool TryGetPackageContaining(string path, out IReadOnlyPackage package, out string filename) { package = null; filename = path; return false; }
		}

		sealed class Frame : ISpriteFrame
		{
			public SpriteFrameType Type => SpriteFrameType.Indexed8;
			public Size Size => Data == null ? default : new Size(Data.Length, 1);
			public Size FrameSize => Size;
			public float2 Offset { get; set; }
			public byte[] Data { get; set; }
			public bool DisableExportPadding => false;
		}

		sealed class Loader : ISpriteLoader
		{
			public Func<string, ISpriteFrame[]> Decode = _ => new ISpriteFrame[] { new Frame() };
			public bool TryParseSprite(Stream s, string filename, out ISpriteFrame[] frames, out TypeDictionary metadata)
			{ frames = Decode(filename); metadata = null; return true; }
		}

		static SpriteCache Cache() => new SpriteCache(new Files(), new ISpriteLoader[] { new Loader() }, 16, 16);
		static readonly MiniYamlNode.SourceLocation Location = new MiniYamlNode.SourceLocation("stage1-test.yaml", 7);

		[TestCase("ra2|bits/eastasia-pack/")]
		[TestCase("ra2|bits/longmen/")]
		[TestCase("bits/longmen/")]
		[TestCase("ra2|uibits/frontiers/")]
		[TestCase("uibits/frontiers/")]
		public void ExpansionPacksBeforeNextGroupAndPreservesFrameIdentity(string prefix)
		{
			var path = prefix + "test.shp";
			var loader = new Loader();
			using var cache = new SpriteCache(new Files(), new ISpriteLoader[] { loader }, 16, 16);
			var icon = cache.ReserveSprites("last.png", null, Location);
			var first = cache.ReserveSprites(path, null, Location);
			var subset = cache.ReserveSprites(path, new[] { 1 }, Location);
			var adjusted = cache.ReserveSprites(path, null, Location, (f, i, total) => f);
			var premultiplied = cache.ReserveSprites(path, null, Location, premultiplied: true);
			var missing = cache.ReserveSprites("missing", null, Location);
			var calls = 0;
			loader.Decode = name =>
			{
				if (name == "last.png")
				{
					Assert.That(cache.SheetBuilders[SheetType.Indexed].Current.GetData(), Does.Contain((byte)77));
					return new ISpriteFrame[] { new Frame() };
				}

				calls++;
				return new ISpriteFrame[]
				{
					new Frame { Data = new byte[] { 77 } }, new Frame { Data = new byte[] { 77 } },
					new Frame { Data = new byte[] { 78 } }, new Frame { Data = new byte[] { 77 }, Offset = new float2(1, 0) },
					new Frame()
				};
			};

			cache.LoadReservations(Empty<ModData>(), false, false);
			var frames = cache.ResolveSprites(first);
			Assert.That(calls, Is.EqualTo(1));
			Assert.That(frames.Length, Is.EqualTo(5));
			Assert.That(frames[1], Is.SameAs(frames[0]));
			Assert.That(frames[2], Is.Not.SameAs(frames[0]));
			Assert.That(frames[3].Offset.X, Is.EqualTo(1));
			Assert.That(frames[4].Bounds, Is.EqualTo(Rectangle.Empty));
			Assert.That(cache.ResolveSprites(subset)[1], Is.SameAs(frames[0]));
			var separate = cache.ResolveSprites(adjusted);
			Assert.That(separate[0], Is.Not.SameAs(separate[1]));
			Assert.That(cache.ResolveSprites(premultiplied)[0], Is.Not.SameAs(frames[0]));
			Assert.That(cache.ResolveSprites(icon).Length, Is.EqualTo(1));
			Assert.Throws<FileNotFoundException>(() => cache.ResolveSprites(missing));
		}

		[TestCase("ra2|bits/eastasia-pack/")]
		[TestCase("ra2|bits/longmen/")]
		[TestCase("bits/longmen/")]
		[TestCase("ra2|uibits/frontiers/")]
		[TestCase("uibits/frontiers/")]
		public void ExpansionKeepsDepthSamplesClearOfAdjacentSprites(string prefix)
		{
			var loader = new Loader
			{
				Decode = name => new ISpriteFrame[]
				{
					new Frame { Data = name == "isodepth.shp" ? new byte[] { 77, 80 } : new byte[] { 31 } }
				}
			};
			using var cache = new SpriteCache(new Files(), new ISpriteLoader[] { loader }, 16, 16);
			var before = cache.ReserveSprites("before.shp", null, Location);
			var depth = cache.ReserveSprites("isodepth.shp", null, Location);
			var after = cache.ReserveSprites(prefix + "after.shp", null, Location);
			cache.LoadReservations(Empty<ModData>(), false, false);

			var mask = cache.ResolveSprites(depth)[0];
			Assert.That(mask.Bounds, Is.EqualTo(new Rectangle(7, 8, 2, 1)));
			Assert.That(mask.Channel, Is.EqualTo(TextureChannel.Green));
			Assert.That(cache.ResolveSprites(before)[0].Channel, Is.EqualTo(TextureChannel.Red));
			Assert.That(cache.ResolveSprites(after)[0].Channel, Is.EqualTo(TextureChannel.Blue));
			var pixels = mask.Sheet.GetData();
			for (var y = 0; y < 16; y++)
				for (var x = 0; x < 16; x++)
					Assert.That(pixels[4 * (y * 16 + x) + 1], Is.EqualTo(x < 8 ? 77 : 80));
		}

		[TestCase("ra2|uibits/eastasia/zh/building.png", true, true)]
		[TestCase("uibits/classic-remaster/soviets/tank.png", true, true)]
		[TestCase("uibits/frontiers/zh/tank.png", true, true)]
		[TestCase("uibits/production-cameos-en/tank.png", true, true)]
		[TestCase("uibits/production-cameos-en/tank.png", false, false)]
		[TestCase("uibits/frontiers/vehicles/tank.png", true, false)]
		[NonParallelizable]
		public void OnlyLowMemoryProductionIconsUseSmallerPixels(string filename, bool low, bool reduced)
		{
			var session = typeof(IosMemoryPolicy).GetProperty(nameof(IosMemoryPolicy.Current));
			var previous = IosMemoryPolicy.Current;
			try
			{
				IosMemoryPolicy.StartSession(true, low ? IosMemoryMode.Low : IosMemoryMode.Standard);
				// The PNG writer expects a four-byte backing store, but encodes RGB rows at a three-byte stride.
				var source = new byte[432 * 256 * 4];
				source[0] = 20;
				source[3] = 40;
				source[432 * 3] = 80;
				source[432 * 3 + 3] = 100;
				source[1] = 80;
				var png = new OpenRA.FileFormats.Png(source, SpriteFrameType.Rgb24, 432, 256);
				using var stream = new MemoryStream(png.Save());
				var decoder = new OpenRA.Mods.Common.SpriteLoaders.PngSheetLoader();
				Assert.That(decoder.TryParseSprite(stream, filename, out var frames, out _), Is.True);
				var image = frames.Single();
				Assert.That(image.Size, Is.EqualTo(reduced ? new Size(216, 128) : new Size(432, 256)));
				Assert.That(image.Data.Length, Is.EqualTo(image.Size.Width * image.Size.Height * 3));
				Assert.That(image.Data[0], Is.EqualTo(reduced ? 60 : 20));
				Assert.That(image.Data[1], Is.EqualTo(reduced ? 20 : 80));
				Assert.That(image.Data[2], Is.Zero);
			}
			finally
			{
				session.SetValue(null, previous);
			}
		}

		[Test]
		[NonParallelizable]
		public void MobileExpansionReusesRawFramesOnlyAfterPackingAndPreservesMixedPages()
		{
			const int Count = 64;
			const int Bytes = 256 * 256;
			const int FileCount = 12;
			var platform = typeof(Platform).GetField("hostPlatformOverride", BindingFlags.NonPublic | BindingFlags.Static);
			var previous = platform.GetValue(null);
			var policy = IosMemoryPolicy.Current;
			try
			{
				Platform.OverrideHostPlatform(PlatformType.iOS);
				IosMemoryPolicy.StartSession(true, IosMemoryMode.Low);
				using var input = new MemoryStream();
				using var writer = new BinaryWriter(input);
				foreach (var value in new short[] { 0, 256, 256, Count })
					writer.Write(value);
				for (var i = 0; i < Count; i++)
				{
					writer.Write(0);
					writer.Write((short)256);
					writer.Write((short)256);
					writer.Write(new byte[12]);
					writer.Write(8 + Count * 24 + Bytes * i);
				}

				for (var i = 0; i < Count; i++)
				{
					var pixels = new byte[Bytes];
					pixels[0] = (byte)(i % 2 + 11);
					pixels[Bytes - 1] = (byte)(i % 2 + 21);
					writer.Write(pixels);
				}

				var files = new Files { Contents = input.ToArray() };
				files.BeforeOpen = file =>
				{
					for (var i = 0; i < Count; i++)
					{
						var start = 8 + Count * 24 + Bytes * i;
						files.Contents[start] = (byte)(file + i % 2 + 11);
						files.Contents[start + Bytes - 1] = (byte)(file + i % 2 + 21);
					}
				};
				var loader = new OpenRA.Mods.Common.SpriteLoaders.ShpTSLoader();
				using var cache = new SpriteCache(files, new ISpriteLoader[] { loader }, 16, 1024);
				var firstPage = cache.SheetBuilders[SheetType.Indexed].Current;
				firstPage.GetData();
				var tokens = Enumerable.Range(0, FileCount)
					.Select(i => cache.ReserveSprites("ra2|bits/longmen/" + i + ".shp", null, Location)).ToArray();
				var before = GC.GetAllocatedBytesForCurrentThread();
				cache.LoadReservations(Empty<ModData>(), false, false);
				var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
				for (var file = 0; file < tokens.Length; file++)
				{
					var sprites = cache.ResolveSprites(tokens[file]);
					Assert.That(sprites[0].Sheet, Is.SameAs(firstPage));
					Assert.That(sprites[1], Is.Not.SameAs(sprites[0]));
					Assert.That(sprites[62], Is.SameAs(sprites[0]));
					Assert.That(sprites[63], Is.SameAs(sprites[1]));
					for (var n = 0; n < 2; n++)
					{
						var sprite = sprites[n];
						var data = firstPage.GetData();
						var channel = new[] { 2, 1, 0, 3 }[(int)sprite.Channel];
						var start = (sprite.Bounds.Top * 1024 + sprite.Bounds.Left) * 4 + channel;
						Assert.That(data[start], Is.EqualTo(file + 11 + n));
						Assert.That(data[start + 255 * 1025 * 4], Is.EqualTo(file + 21 + n));
					}
				}

				Assert.That(files.OpenCount, Is.EqualTo(FileCount));
				// 48 MiB of raw frames. Allow one 16 MiB batch plus bookkeeping.
				Assert.That(allocated, Is.LessThan(24L * 1024 * 1024));
				files.BeforeOpen = null;
				var uncached = cache.LoadFramesUncached("ra2|bits/longmen/0.shp");
				Assert.That(uncached[0].Data.Length, Is.EqualTo(Bytes));
				Assert.That(uncached[63].Data[Bytes - 1], Is.EqualTo(FileCount - 1 + 22));
			}
			finally
			{
				typeof(IosMemoryPolicy).GetProperty(nameof(IosMemoryPolicy.Current)).SetValue(null, policy);
				platform.SetValue(null, previous);
			}
		}

		[Test]
		[NonParallelizable]
		public void MobileRawExpansionStorageReadsPixelsOnlyOnFirstUseAndReleasesUnusedPages()
		{
			var platform = typeof(Platform).GetField("hostPlatformOverride", BindingFlags.NonPublic | BindingFlags.Static);
			var previous = platform.GetValue(null);
			try
			{
				Platform.OverrideHostPlatform(PlatformType.iOS);
				var file = new Files();
				using var original = new MemoryStream();
				using var writer = new BinaryWriter(original);
				foreach (var value in new short[] { 0, 2, 2, 2 })
					writer.Write(value);
				for (var i = 0; i < 2; i++)
				{
					writer.Write(0);
					writer.Write((short)2);
					writer.Write((short)2);
					writer.Write(new byte[12]);
					writer.Write(56 + 4 * i);
				}

				writer.Write(new byte[] { 11, 21, 31, 41, 51, 61, 71, 81 });
				file.Contents = original.ToArray();
				using var cache = new SpriteCache(file, new ISpriteLoader[] { new OpenRA.Mods.Common.SpriteLoaders.ShpTSLoader() }, 16, 16);
				var token = cache.ReserveSprites("ra2|bits/longmen/building.shp", null, Location);
				cache.LoadReservations(Empty<ModData>(), false, false);
				var sprites = cache.ResolveSprites(token);
				var sheet = sprites[0].Sheet;
				Assert.That(file.OpenCount, Is.EqualTo(1));
				Assert.That(typeof(Sheet).GetField("data", Fields).GetValue(sheet), Is.Null);
				sheet.ReleaseBuffer();
				Assert.That(file.OpenCount, Is.EqualTo(1));
				Assert.That(sheet.GetData(), Does.Contain((byte)11));
				Assert.That(sheet.GetData(), Does.Contain((byte)81));
				Assert.That(file.OpenCount, Is.EqualTo(2));
				Assert.That(sprites[1].Sheet, Is.SameAs(sheet));
				cache.Dispose();
				Assert.Throws<ObjectDisposedException>(() => sheet.GetData());
				Assert.That(file.OpenCount, Is.EqualTo(2));
			}
			finally
			{
				platform.SetValue(null, previous);
			}
		}

		[Test]
		public void SpriteReservationsResolveOnceAndAllowLaterBatches()
		{
			using var cache = Cache();
			var first = cache.ReserveSprites("unit", null, Location);
			var second = cache.ReserveSprites("unit", new[] { 0 }, Location);
			cache.LoadReservations(Empty<ModData>());
			var firstSprites = cache.ResolveSprites(first);
			var later = cache.ReserveSprites("later", null, Location);
			cache.LoadReservations(Empty<ModData>());
			Assert.That(cache.ResolveSprites(second)[0], Is.SameAs(firstSprites[0]));
			Assert.That(cache.ResolveSprites(later).Length, Is.EqualTo(1));
			Assert.Throws<InvalidOperationException>(() => cache.ResolveSprites(first));
			Assert.Throws<InvalidOperationException>(() => cache.ResolveSprites(9999));
		}

		[Test]
		public void MissingSpriteKeepsFilenameAndLocationAndConsumesReservation()
		{
			using var cache = Cache();
			var token = cache.ReserveSprites("missing", null, Location);
			cache.LoadReservations(Empty<ModData>());
			var error = Assert.Throws<FileNotFoundException>(() => cache.ResolveSprites(token));
			Assert.That(error.FileName, Is.EqualTo("missing"));
			StringAssert.Contains("stage1-test.yaml:7", error.Message);
			Assert.That(cache.MissingFiles.Single().Filename, Is.EqualTo("missing"));
			Assert.Throws<InvalidOperationException>(() => cache.ResolveSprites(token));
		}

		[Test]
		public void ResolvingSpriteBatchDoesNotAllocateDictionaryRebuilds()
		{
			using var cache = Cache();
			const int count = 4096;
			var tokens = Enumerable.Range(0, count).Select(_ => cache.ReserveSprites("unit", null, Location)).ToArray();
			cache.LoadReservations(Empty<ModData>());
			var resolved = (Dictionary<int, Sprite[]>)typeof(SpriteCache).GetField("resolvedSprites", Fields).GetValue(cache);
			var initialCapacity = resolved.EnsureCapacity(0);
			// Warm up the resolver without disturbing the measured batch.
			cache.ResolveSprites(tokens[0]);
			var start = GC.GetAllocatedBytesForCurrentThread();
			var timer = Stopwatch.StartNew();
			for (var i = 1; i < tokens.Length - 1; i++)
				cache.ResolveSprites(tokens[i]);
			var capacityBeforeLastToken = resolved.EnsureCapacity(0);
			cache.ResolveSprites(tokens[tokens.Length - 1]);
			timer.Stop();
			var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
			TestContext.WriteLine($"SpriteCache resolve: {bytes} bytes/batch, {timer.Elapsed.TotalMilliseconds:F3} ms/batch, tokens={count - 1}");
			Assert.That(bytes, Is.LessThan(1024));
			Assert.That(capacityBeforeLastToken, Is.EqualTo(initialCapacity), "Pending tokens must retain their existing capacity.");
			Assert.That(resolved.Count, Is.Zero);
			Assert.That(resolved.EnsureCapacity(0), Is.LessThan(initialCapacity), "The final token releases batch capacity.");
		}
	}
}
