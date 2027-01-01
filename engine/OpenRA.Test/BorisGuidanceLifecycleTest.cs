using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class BorisGuidanceLifecycleTest
	{
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object obj, string field, object value)
		{
			for (var type = obj.GetType(); type != null; type = type.BaseType)
			{
				var f = type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
				if (f == null) continue;
				f.SetValue(obj, value); return;
			}
			throw new InvalidOperationException(field);
		}
		sealed class Targetable : ITargetable
		{
			public BitSet<TargetableType> TargetTypes => new("Structure");
			public bool TargetableBy(Actor self, Actor by) => true;
			public bool RequiresForceFire => false;
		}
		[TestCase("active", true)]
		[TestCase("stop", false)]
		[TestCase("done", false)]
		[TestCase("removed", false)]
		[TestCase("dead", false)]
		[TestCase("captured", false)]
		[TestCase("target-changed-generation", false)]
		[TestCase("target-allied", false)]
		[TestCase("no-longer-in-range", false)]
		public void GuidanceRequiresLiveCurrentEnemyAttack(string change, bool expected)
		{
			var world = Empty<World>();
			Set(world, "<WorldTick>k__BackingField", 50);
			var owner = Empty<Player>(); var enemy = Empty<Player>();
			owner.EnemyPlayersMask = enemy.PlayerMask = new LongBitSet<PlayerBitMask>("enemy");
			var self = Empty<Actor>(); var target = Empty<Actor>();
			Set(self, "World", world);
			Set(self, "<Owner>k__BackingField", owner);
			Set(target, "<Owner>k__BackingField", enemy);
			Set(self, "<IsInWorld>k__BackingField", true);
			Set(target, "<IsInWorld>k__BackingField", true);
			Set(target, "<Targetables>k__BackingField", new ITargetable[] { new Targetable() });
			var activity = new Wait(100);
			Set(activity, "<State>k__BackingField", ActivityState.Active);
			var guide = new BorisAirstrike(self, new BorisAirstrikeInfo());
			Set(guide, "target", Target.FromActor(target)); Set(guide, "activity", activity);
			Set(guide, "guiding", true); Set(guide, "lastGuidanceTick", 50);
			switch (change)
			{
				case "stop": activity.Cancel(self); break;
				case "done": Set(activity, "<State>k__BackingField", ActivityState.Done); break;
				case "removed": Set(self, "<IsInWorld>k__BackingField", false); break;
				case "dead": Set(self, "<Disposed>k__BackingField", true); break;
				case "captured": Set(self, "<Owner>k__BackingField", enemy); break;
				case "target-changed-generation": target.Generation++; break;
				case "target-allied": Set(target, "<Owner>k__BackingField", owner); break;
				case "no-longer-in-range": Set(world, "<WorldTick>k__BackingField", 52); break;
			}
			Assert.That(guide.IsGuiding, Is.EqualTo(expected));
			Assert.That(guide.GuidedTarget.Type, Is.EqualTo(expected ? TargetType.Actor : TargetType.Invalid));
		}
	}
}
