using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Projectiles;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ActorBeamImpactTest
	{
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object obj, string field, object value) => obj.GetType().GetField(field,
			BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(obj, value);
		sealed class Position : IOccupySpace
		{
			public WPos CenterPosition => new(1024, 1024, 0);
			public CPos TopLeft => new(1, 1);
			public (CPos Cell, SubCell SubCell)[] OccupiedCells() => Array.Empty<(CPos, SubCell)>();
		}
		sealed class Targetable : ITargetable
		{
			public BitSet<TargetableType> TargetTypes => new("Ground");
			public bool TargetableBy(Actor self, Actor byActor) => true;
			public bool RequiresForceFire => false;
		}
		sealed class Recorder : Warhead
		{
			public readonly List<Target> Hits = new();
			public override void DoImpact(in Target target, WarheadArgs args) => Hits.Add(target);
		}

		[TestCase(false, true, false)]
		[TestCase(true, true, false)]
		[TestCase(false, false, false)]
		[TestCase(true, false, false)]
		[TestCase(false, true, true)]
		[TestCase(true, true, true)]
		public void BeamPreservesOptInActorButNotStaleTargets(bool laser, bool direct, bool stale)
		{
			var world = Empty<World>();
			Set(world, "frameEndActions", new Queue<Action<World>>());
			var source = Empty<Actor>();
			Set(source, "World", world);
			var victim = Empty<Actor>();
			Set(victim, "<IsInWorld>k__BackingField", true);
			Set(victim, "<OccupiesSpace>k__BackingField", new Position());
			Set(victim, "<Targetables>k__BackingField", new ITargetable[] { new Targetable() });
			var weapon = new WeaponInfo();
			Set(weapon, "TargetActorCenter", true);
			var recorder = new Recorder();
			weapon.Warheads.Add(recorder);
			var args = new ProjectileArgs { SourceActor = source, Weapon = weapon,
				GuidedTarget = Target.FromActor(victim), PassiveTarget = victim.CenterPosition,
				CurrentSource = () => WPos.Zero, CurrentMuzzleFacing = () => WAngle.Zero };
			if (stale)
				victim.Generation++;
			IProjectileInfo info = laser ? new LaserZapInfo() : new RadBeamInfo();
			// Reflection keeps this regression executable before the new opt-in field exists.
			var option = info.GetType().GetField("HitTargetActor");
			if (option != null)
				option.SetValue(info, direct);
			var projectile = info.Create(args);
			projectile.Tick(world);
			Assert.That(recorder.Hits.Count, Is.EqualTo(1));
			Assert.That(recorder.Hits[0].Type, Is.EqualTo(direct && !stale ? TargetType.Actor : TargetType.Terrain));
			if (direct && !stale)
				Assert.That(recorder.Hits[0].Actor, Is.SameAs(victim));
			projectile.Tick(world);
			Assert.That(recorder.Hits.Count, Is.EqualTo(1), "Visual lifetime must not multiply damage or airstrikes.");
		}
	}
}
