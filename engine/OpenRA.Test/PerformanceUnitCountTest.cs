// Copyright (c) The OpenRA Developers and Contributors
// Licensed under the GNU General Public License v3.
using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Primitives;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class PerformanceUnitCountTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);

		[Test]
		public void PerformanceTextIncludesCurrentTotalSeparatelyFromQueues()
		{
			var method = typeof(PerfDebugLogic).GetMethod("FormatPerformanceText");
			var args = new object[] { 60d, 5d, "100 MB", "20 MB", 1, 1d, 1, 1d, 1000, 500, 42 };
			if (method.GetParameters().Length == 10) Array.Resize(ref args, 10);
			Assert.That((string)method.Invoke(null, args), Does.Contain("当前单位总数：42"));
		}

		[Test]
		public void CurrentCountIncludesCargoAndBothOwnersButExcludesDisposedBuildingsAndEffects()
		{
			var world = Empty<World>();
			var traits = typeof(World).GetField("TraitDict", Fields);
			traits.SetValue(world, Activator.CreateInstance(traits.FieldType, true));
			var a = Empty<Player>(); var b = Empty<Player>(); var neutral = Empty<Player>();
			Set(neutral, "NonCombatant", true);
			uint id = 0;
			Actor Add(Player owner, bool counts = true)
			{
				var actor = Empty<Actor>(); Set(actor, "World", world); Set(actor, "ActorID", ++id);
				Set(actor, "<Owner>k__BackingField", owner);
				if (counts) actor.AddTrait(new Population());
				return actor;
			}

			Add(a); var cargo = Add(b); Set(cargo, "<IsInWorld>k__BackingField", false);
			var dead = Add(a); Set(dead, "<Disposed>k__BackingField", true);
			var transforming = Add(b); Set(transforming, "<WillDispose>k__BackingField", true);
			Add(a, false); Add(neutral);
			var count = typeof(PopulationLimits).GetMethod("CountCurrentUnits", BindingFlags.Public | BindingFlags.Static);
			Assert.That(count, Is.Not.Null, "Performance must have a queue-free live unit count.");
			Assert.That(count.Invoke(null, new object[] { world }), Is.EqualTo(2));
		}

		[Test]
		public void BothCountsFollowTheSamePlayerAndCargoRulesAsIndividualQueries()
		{
			var world = Empty<World>();
			var traits = typeof(World).GetField("TraitDict", Fields);
			traits.SetValue(world, Activator.CreateInstance(traits.FieldType, true));
			var local = Empty<Player>();
			var enemy = Empty<Player>();
			var ally = Empty<Player>();
			var observer = Empty<Player>();
			var civilian = Empty<Player>();
			Set(civilian, "NonCombatant", true);
			Set(observer, "spectating", true);
			local.EnemyPlayersMask = enemy.PlayerMask = observer.PlayerMask = civilian.PlayerMask =
				new LongBitSet<PlayerBitMask>("Multi2");
			local.AlliedPlayersMask = ally.PlayerMask = new LongBitSet<PlayerBitMask>("Multi3");
			uint id = 0;
			Actor Add(Player owner)
			{
				var actor = Empty<Actor>();
				Set(actor, "World", world);
				Set(actor, "ActorID", ++id);
				Set(actor, "<Owner>k__BackingField", owner);
				actor.AddTrait(new Population());
				return actor;
			}

			Add(local);
			Add(enemy).AddTrait(new Population());
			Add(ally);
			Add(Empty<Player>());
			Add(civilian);
			Add(observer);
			Set(Add(enemy), "<Disposed>k__BackingField", true);
			Set(Add(enemy), "<WillDispose>k__BackingField", true);
			var cargo = Add(enemy);
			Set(cargo, "<IsInWorld>k__BackingField", false);

			Assert.That(PerfDebugLogic.CountUnits(null, null), Is.EqualTo((0, 0)));
			Assert.That(PerfDebugLogic.CountUnits(world, local), Is.EqualTo((6, 2)));
			Assert.That(PerfDebugLogic.CountUnits(world, null), Is.EqualTo((6, 0)));
			foreach (var player in new[] { local, enemy, observer, null })
				Assert.That(PerfDebugLogic.CountUnits(world, player), Is.EqualTo((
					PopulationLimits.CountCurrentUnits(world), PopulationLimits.CountEnemyUnits(world, player))));
		}

		[Test]
		public void BothNumbersUseTheSameSnapshot()
		{
			var calls = 0;
			var cache = new PerformanceUnitCountCache(() => (++calls, calls * 2));
			Assert.That(cache.SampleBoth(0), Is.EqualTo((1, 2)));
			Assert.That(cache.SampleBoth(499), Is.EqualTo((1, 2)));
			Assert.That(cache.SampleBoth(500), Is.EqualTo((2, 4)));
			Assert.That(cache.SampleBoth(50), Is.EqualTo((3, 6)));
		}

		[Test]
		public void CountingIsLimitedToTwicePerSecondAndRefreshesWhenClockRestarts()
		{
			var type = typeof(PerfDebugLogic).Assembly.GetType("OpenRA.Mods.Common.Widgets.Logic.PerformanceUnitCountCache");
			Assert.That(type, Is.Not.Null, "Counting on every rendered frame would add avoidable world scans.");
			var calls = 0;
			var cache = Activator.CreateInstance(type, new object[] { (Func<int>)(() => ++calls) });
			var sample = type.GetMethod("Sample");
			Assert.That(sample.Invoke(cache, new object[] { 0L }), Is.EqualTo(1));
			for (var i = 1; i < 500; i++) Assert.That(sample.Invoke(cache, new object[] { (long)i }), Is.EqualTo(1));
			Assert.That(sample.Invoke(cache, new object[] { 500L }), Is.EqualTo(2));
			Assert.That(sample.Invoke(cache, new object[] { 100L }), Is.EqualTo(3));
		}
	}
}
