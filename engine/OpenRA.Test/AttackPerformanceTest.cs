// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class AttackPerformanceTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value, Type declaring = null) =>
			(declaring ?? target.GetType()).GetField(name, Fields).SetValue(target, value);

		sealed class Position : IOccupySpace, ITargetable
		{
			public WPos CenterPosition { get; set; }
			public CPos TopLeft => CPos.Zero;
			public (CPos Cell, SubCell SubCell)[] OccupiedCells() => Array.Empty<(CPos, SubCell)>();
			public BitSet<TargetableType> TargetTypes => new BitSet<TargetableType>("Ground");
			public bool RequiresForceFire => false;
			public bool TargetableBy(Actor self, Actor viewer) => true;
		}

		sealed class Probe : Armament
		{
			public Action OnFire;
			public int Reads;
			public Probe(Actor actor, ArmamentInfo info) : base(actor, info) { }
			public override WDist MaxRange()
			{
				Reads++;
				return Weapon.Range;
			}

			public override bool CheckFire(Actor self, IFacing facing, in Target target)
			{
				OnFire?.Invoke();
				return true;
			}
		}

		Actor attacker;
		AttackFrontal trait;
		Target target;

		[SetUp]
		public void Setup()
		{
			var world = Empty<World>();
			var dict = typeof(World).GetField("TraitDict", Fields);
			dict.SetValue(world, Activator.CreateInstance(dict.FieldType, true));
			var owner = Empty<Player>();
			Actor Make(uint id)
			{
				var actor = Empty<Actor>();
				var position = new Position { CenterPosition = new WPos((int)id * 100, 0, 0) };
				Set(actor, "World", world);
				Set(actor, "ActorID", id);
				Set(actor, "<Owner>k__BackingField", owner);
				Set(actor, "<IsInWorld>k__BackingField", true);
				Set(actor, "<OccupiesSpace>k__BackingField", position);
				Set(actor, "<Targetables>k__BackingField", new ITargetable[] { position });
				Set(actor, "<EnabledTargetablePositions>k__BackingField", Array.Empty<ITargetablePositions>());
				return actor;
			}

			attacker = Make(1);
			target = Target.FromActor(Make(2));
			trait = new AttackFrontal(attacker, new AttackFrontalInfo());
		}

		Probe Arm(int min, int max, bool paused = false)
		{
			var weapon = new WeaponInfo();
			Set(weapon, "MinRange", new WDist(min));
			Set(weapon, "Range", new WDist(max));
			var info = new ArmamentInfo();
			Set(info, "<WeaponInfo>k__BackingField", weapon);
			Set(info, "TargetRelationships", PlayerRelationship.Ally);
			var probe = new Probe(attacker, info);
			Set(probe, "<IsTraitPaused>k__BackingField", paused, typeof(PausableConditionalTrait<ArmamentInfo>));
			return probe;
		}

		void Weapons(Func<IEnumerable<Armament>> get) => Set(trait, "getArmaments", get, typeof(AttackBase));

		string Run(out int min, out int max)
		{
			var activity = Empty<Attack>();
			Set(activity, "target", target);
			var result = typeof(Attack).GetMethod("TickAttack", Fields).Invoke(activity, new object[] { attacker, trait });
			int Range(string field) => ((WDist)typeof(Attack).GetField(field, Fields).GetValue(activity)).Length;
			min = Range("minRange");
			max = Range("maxRange");
			return result.ToString();
		}

		[TestCase(false, 30, 140)]
		[TestCase(true, 0, 500)]
		public void PausedWeaponsAndNestedShotsPreserveSelection(bool allPaused, int min, int max)
		{
			var events = new List<int>();
			var first = Arm(10, 200, allPaused);
			var second = Arm(90, 500, true);
			var third = Arm(30, 140, allPaused);
			var nested = Arm(0, 100);
			var arms = new[] { first, second, third };
			Weapons(() => arms);
			first.OnFire = () =>
			{
				events.Add(1);
				arms[1] = nested;
				Weapons(() => new[] { nested });
				Assert.That(Run(out _, out _), Is.EqualTo("Attacking"));
			};
			second.OnFire = () => events.Add(2);
			third.OnFire = () => events.Add(3);
			nested.OnFire = () => events.Add(4);
			Assert.That(Run(out var lower, out var upper), Is.EqualTo("Attacking"));
			Assert.That((lower, upper), Is.EqualTo((min, max)));
			Assert.That(events, Is.EqualTo(new[] { 1, 4, 2, 3 }));
			Assert.That(second.Reads, Is.EqualTo(allPaused ? 1 : 0));
			Assert.That(first.Reads, Is.EqualTo(1));
			Assert.That(third.Reads, Is.EqualTo(1));
		}

		[Test]
		public void FailedDynamicSelectionIsDisposedAndLeavesNoStaleWeapons()
		{
			var disposed = false;
			IEnumerable<Armament> Dynamic()
			{
				try
				{
					yield return Arm(0, 100);
					throw new InvalidOperationException();
				}
				finally
				{
					disposed = true;
				}
			}

			Weapons(Dynamic);
			var error = Assert.Throws<TargetInvocationException>(() => Run(out _, out _));
			Assert.That(error.InnerException, Is.TypeOf<InvalidOperationException>());
			Assert.That(disposed, Is.True);
			Weapons(() => Array.Empty<Armament>());
			Assert.That(Run(out _, out _), Is.EqualTo("UnableToAttack"));
		}

		[Test]
		public void FilterMatchesOriginalForArraysAndLazyWeapons()
		{
			var arms = new[] { Arm(1, 2), Arm(0, 100), Arm(0, 200, true) };
			Set(arms[0], "<IsTraitDisabled>k__BackingField", true, typeof(ConditionalTrait<ArmamentInfo>));
			var selected = new List<Armament>();
			foreach (var lazy in new[] { false, true })
			foreach (var force in new[] { false, true })
			{
				Weapons(() => lazy ? arms.Select(a => a) : arms);
				selected.Clear();
				trait.CollectArmaments(target, force, selected);
				Assert.That(selected, Is.EqualTo(trait.ChooseArmamentsForTarget(target, force)));
				Assert.That(selected, Is.EqualTo(arms.Skip(1)));
			}
		}

		Attack Activity(IEnumerable<AttackFrontal> attacks)
		{
			Set(attacker.Owner, "IsBot", true);
			var activity = Empty<Attack>();
			Set(activity, "target", target);
			Set(activity, "attackTraits", attacks);
			Set(activity, "moveCooldownHelper", new MoveCooldownHelper(attacker.World, null));
			return activity;
		}

		[TestCase(false)]
		[TestCase(true)]
		public void AttackRechecksTraitsAtEveryPhase(bool local)
		{
			var second = new AttackFrontal(attacker, new AttackFrontalInfo());
			var firstArms = new[] { Arm(0, 200) };
			var secondArms = new[] { Arm(0, 140) };
			Weapons(() => firstArms);
			Set(second, "getArmaments", (Func<IEnumerable<Armament>>)(() => secondArms), typeof(AttackBase));
			var visits = new List<AttackFrontal>();
			var enabled = true;
			bool Include(AttackFrontal attack)
			{
				visits.Add(attack);
				return attack != second || enabled;
			}

			var traits = new[] { trait, second };
			var query = local ? SnapshotQuery.Where(traits, Include) : traits.Where(Include);
			Assert.That(query.Any(), Is.True);
			visits.Clear();
			var activity = Activity(query);
			var range = typeof(Attack).GetField("lastVisibleMaximumRange", Fields);
			firstArms[0].OnFire = () => enabled = !enabled;
			Assert.That(activity.Tick(attacker), Is.False);
			Assert.That(range.GetValue(activity), Is.EqualTo(new WDist(140)));
			Assert.That(trait.IsAiming, Is.True);
			Assert.That(second.IsAiming, Is.False);
			Assert.That(visits, Is.EqualTo(new[] { trait, trait, second, trait, second }));

			visits.Clear();
			Assert.That(activity.Tick(attacker), Is.False);
			Assert.That(range.GetValue(activity), Is.EqualTo(new WDist(200)));
			Assert.That(second.IsAiming, Is.True);
			Assert.That(visits, Is.EqualTo(new[] { trait, trait, second, trait, second }));
		}

		[Test]
		public void EmptyRangeAfterSuccessfulProbeStillThrows()
		{
			var visits = 0;
			var query = SnapshotQuery.Where(new[] { trait }, _ => ++visits <= 2);
			Assert.That(query.Any(), Is.True);
			var activity = Activity(query);
			Assert.Throws<InvalidOperationException>(() => activity.Tick(attacker));
			Assert.That(visits, Is.EqualTo(3));
		}

		[Test]
		public void FilterCursorsAreLocalLiveAndAllocationFreeAfterRestore()
		{
			var state = SnapshotQueryTest.Create(0);
			Assert.That(SnapshotQuery.TryOpenFilter(state.Filter, out _), Is.False);
			using (var active = state.Filter.GetEnumerator())
			{
				Assert.That(active.MoveNext(), Is.True);
				Assert.That(SnapshotQuery.TryOpenFilter(state.Filter, out _), Is.False);
				Assert.That(active.Current, Is.SameAs(state.Items[0]));
			}

			state = SnapshotQueryTest.Restore(state);
			var projection = SnapshotQuery.Select(state.Items, item => item);
			Assert.That(projection.Any(), Is.True);
			Assert.That(SnapshotQuery.TryOpenFilter(projection, out _), Is.False);
			Assert.That(SnapshotQuery.TryOpenFilter(state.Items.Where(state.Include), out _), Is.False);
			Assert.That(SnapshotQuery.TryOpenFilter(state.Filter, out var cursor), Is.True);
			var copy = cursor;
			Assert.That(cursor.TryNext(out var first), Is.True);
			Assert.That(first, Is.SameAs(state.Items[0]));
			state.Items[1].Enabled = false;
			Assert.That(cursor.TryNext(out var third), Is.True);
			Assert.That(third, Is.SameAs(state.Items[2]));
			Assert.That(copy.TryNext(out var again), Is.True);
			Assert.That(again, Is.SameAs(first));

			var sum = 0;
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 1000; i++)
				if (SnapshotQuery.TryOpenFilter(state.Filter, out var filtered))
					while (filtered.TryNext(out var item))
						sum += item.Value;
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(sum, Is.EqualTo(13000));
			Assert.That(allocated, Is.Zero);
		}

		[Test]
		public void DisposedFilterReducesAllocationsInCompleteAttackTicks()
		{
			var arms = new[] { Arm(0, 200) };
			Weapons(() => arms);
			var query = SnapshotQuery.Where(new[] { trait }, t => !t.IsTraitDisabled);
			var activity = Activity(query);
			const int Iterations = 1000;
			long MeasureTicks()
			{
				for (var i = 0; i < 10; i++)
					activity.Tick(attacker);
				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < Iterations; i++)
					activity.Tick(attacker);
				return GC.GetAllocatedBytesForCurrentThread() - before;
			}

			// Holding a cursor forces the original clone-based path. Disposing it
			// enables local traversal on the same activity, actors and weapons.
			long original;
			using (var active = query.GetEnumerator())
			{
				Assert.That(active.MoveNext(), Is.True);
				original = MeasureTicks();
				Assert.That(active.Current, Is.SameAs(trait));
			}

			var local = MeasureTicks();
			TestContext.WriteLine($"Attack.Tick bytes per tick {original / Iterations} -> {local / Iterations}");
			Assert.That(local, Is.LessThan(original));
			Assert.That(trait.IsAiming, Is.True);
		}
	}
}
