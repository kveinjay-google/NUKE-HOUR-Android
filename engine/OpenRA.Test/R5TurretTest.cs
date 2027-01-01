// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class R5TurretTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
		static void Set(object obj, string name, object value) => obj.GetType().GetField(name, Fields).SetValue(obj, value);

		sealed class Position : IOccupySpace
		{
			public WPos CenterPosition => WPos.Zero;
			public CPos TopLeft => CPos.Zero;
			public (CPos Cell, SubCell SubCell)[] OccupiedCells() => Array.Empty<(CPos, SubCell)>();
		}

		sealed class Aim : AttackTurreted
		{
			public Aim() : base(null, null) { }
			public override WPos GetTargetPosition(WPos pos, in Target target) => target.CenterPosition;
		}

		sealed class OverrideTurret : Turreted
		{
			public OverrideTurret() : base(null, null) { }
			public int Calls;
			public override bool HasAchievedDesiredFacing
			{
				get
				{
					Calls++;
					return false;
				}
			}
		}

		sealed class BodyProbe : IFacing
		{
			public int Reads;
			public WAngle TurnSpeed => WAngle.Zero;
			public WAngle Facing { get; set; }
			public WRot Orientation => ++Reads == 1 ? WRot.None : WRot.FromYaw(new WAngle(99));
		}

		static Actor Install(Turreted turret, IFacing facing)
		{
			var actor = Empty<Actor>();
			Set(actor, "<OccupiesSpace>k__BackingField", new Position());
			var info = new TurretedInfo();
			Set(info, "TurnSpeed", new WAngle(31));
			var body = Empty<BodyOrientation>();
			Set(body, "quantizedFacings", new Lazy<int>(() => 8));
			Set(turret, "Info", info);
			void SetTurret(string field, object value) => typeof(Turreted).GetField(field, Fields).SetValue(turret, value);
			SetTurret("body", body);
			SetTurret("attack", Empty<Aim>());
			SetTurret("facing", facing);
			SetTurret("<LocalOrientation>k__BackingField", WRot.None);
			return actor;
		}

		[TestCase(false, false)]
		[TestCase(true, false)]
		[TestCase(true, true)]
		public void FacingMatchesLiveEvaluationOverRepeatedTurns(bool hasMobile, bool slope)
		{
			var mobile = hasMobile ? Empty<Mobile>() : null;
			var turret = Empty<Turreted>();
			var actor = Install(turret, mobile);
			var direction = typeof(Turreted).GetField("desiredDirection", Fields);
			foreach (var yaw in new[] { 0, 480, 1015 })
			{
				if (mobile != null)
				{
					Set(mobile, "orientation", WRot.FromYaw(new WAngle(yaw)));
					Set(mobile, "terrainRampOrientation", slope ? new WRot(new WAngle(11), new WAngle(16), WAngle.Zero) : WRot.None);
				}

				foreach (var pos in new[] { new WPos(834, 541, 78), WPos.Zero, new WPos(-896, 7, 349) })
				{
					var target = Target.FromPos(pos);
					for (var tick = 0; tick < 20; tick++)
					{
						var previous = turret.LocalOrientation.Yaw;
						var aligned = turret.FaceTarget(actor, target);
						Assert.That(aligned, Is.EqualTo(turret.HasAchievedDesiredFacing));
						var movedIntoAlignment = aligned && previous != turret.LocalOrientation.Yaw;
						Assert.That(direction.GetValue(turret), Is.EqualTo(movedIntoAlignment ? WVec.Zero : pos - WPos.Zero));
						if (tick == 19)
							Assert.That(aligned, Is.True);
					}
				}
			}

			Assert.That(turret.FaceTarget(actor, Target.Invalid), Is.False);
			Assert.That(direction.GetValue(turret), Is.EqualTo(WVec.Zero));
		}

		[Test]
		public void SubclassAndCustomFacingAreReevaluated()
		{
			var turret = Empty<OverrideTurret>();
			var actor = Install(turret, null);
			Assert.That(turret.FaceTarget(actor, Target.FromPos(WPos.Zero)), Is.False);
			Assert.That(turret.Calls, Is.EqualTo(1));

			var probe = new BodyProbe();
			var regular = Empty<Turreted>();
			actor = Install(regular, probe);
			var north = Target.FromPos(new WPos(0, -1024, 0));
			Assert.That(regular.FaceTarget(actor, north), Is.False);
			Assert.That(probe.Reads, Is.EqualTo(2));
		}

		[Test]
		public void EmptyQueueStillCoolsDownAndNewActionsRunInTickOrder()
		{
			var weapon = Empty<WeaponInfo>();
			Set(weapon, "ReloadDelay", 4);
			var info = new ArmamentInfo();
			Set(info, "<WeaponInfo>k__BackingField", weapon);
			var arm = new Armament(null, info) { Recoil = new WDist(22) };
			Set(arm, "<FireDelay>k__BackingField", 3);
			var queue = (List<(int Ticks, int Burst, Action<int> Func)>)typeof(Armament).GetField("delayedActions", Fields).GetValue(arm);
			var callbacks = new List<int>();
			void Tick() => ((ITick)arm).Tick(null);
			Tick();
			Assert.That(arm.Recoil.Length, Is.EqualTo(13));
			Assert.That(arm.FireDelay, Is.EqualTo(2));
			queue.Add((2, 10, b =>
			{
				callbacks.Add(b);
				queue.Add((1, 40, callbacks.Add));
			}));
			queue.Add((3, 20, callbacks.Add));
			queue.Add((2, 30, callbacks.Add));
			Tick();
			Assert.That(queue.Count, Is.EqualTo(3));
			Assert.That(callbacks, Is.Empty);
			Tick();
			Assert.That(arm.FireDelay, Is.Zero);
			Assert.That(arm.Recoil.Length, Is.Zero);
			Assert.That(callbacks, Is.EqualTo(new[] { 10, 30, 40 }));
			Assert.That(queue.Count, Is.EqualTo(1));
			Tick();
			Tick();
			Assert.That(callbacks, Is.EqualTo(new[] { 10, 30, 40, 20 }));
			Assert.That(queue, Is.Empty);
			Assert.That(typeof(Armament).GetField("ticksSinceLastShot", Fields).GetValue(arm), Is.EqualTo(4));
		}
	}
}
