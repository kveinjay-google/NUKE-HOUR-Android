// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class TurretPerformanceTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);

		sealed class FacingProbe : IFacing
		{
			public WAngle TurnSpeed => WAngle.Zero;
			public WAngle Facing { get; set; }
			public int Reads;
			public WRot Orientation
			{
				get
				{
					Reads++;
					return new WRot(new WAngle(13), new WAngle(23), Facing);
				}
			}
		}

		[TestCase(0, true)]
		[TestCase(8, true)]
		[TestCase(32, false)]
		public void OffsetAndRecoilMatchFullRotationAcrossStateChanges(int facings, bool recoils)
		{
			var actor = Empty<Actor>();
			var facing = new FacingProbe();
			Set(actor, "facing", facing);
			var body = Empty<BodyOrientation>();
			var lazy = new Lazy<int>(() => facings);
			Set(body, "info", new BodyOrientationInfo());
			Set(body, "quantizedFacings", lazy);
			var turret = Empty<Turreted>();
			var info = new TurretedInfo();
			Set(turret, "Info", info);
			Set(turret, "body", body);
			Set(turret, "facing", facing);
			Set(turret, "<LocalOrientation>k__BackingField", WRot.FromYaw(new WAngle(95)));
			turret.QuantizedFacings = facings;

			var sprite = Empty<WithSpriteTurret>();
			var spriteInfo = new WithSpriteTurretInfo();
			Set(spriteInfo, "Recoils", recoils);
			Set(sprite, "Info", spriteInfo);
			Set(sprite, "body", body);
			Set(sprite, "t", turret);
			var arms = new[] { Empty<Armament>(), Empty<Armament>() };
			Set(sprite, "arms", arms);
			var offset = typeof(WithSpriteTurret).GetMethod("TurretOffset", Fields).CreateDelegate<Func<Actor, WVec>>(sprite);

			Assert.That(offset(actor), Is.EqualTo(WVec.Zero));
			Assert.That(lazy.IsValueCreated, Is.True);
			Assert.That(facing.Reads, Is.Zero);

			var mount = new WVec(78, -94, 15);
			Set(info, "Offset", mount);
			foreach (var yaw in new[] { 0, 127, 513, 990 })
			foreach (var local in new[] { WVec.Zero, -mount, new WVec(-33, 2, 7) })
			foreach (var recoil in new[] { 0, 27, 0 })
			{
				facing.Facing = new WAngle(yaw);
				Set(turret, "localOffset", local);
				arms[0].Recoil = new WDist(recoil);
				arms[1].Recoil = new WDist(recoil * 2);
				var position = body.LocalToWorld(turret.Offset.Rotate(body.QuantizeOrientation(actor.Orientation)));
				var expected = position;
				if (recoils)
					expected += body.LocalToWorld(new WVec(-3 * recoil, 0, 0).Rotate(turret.WorldOrientation));

				Assert.That(turret.Position(actor), Is.EqualTo(position));
				facing.Reads = 0;
				Assert.That(offset(actor), Is.EqualTo(expected));
				if (turret.Offset == WVec.Zero && (!recoils || recoil == 0))
					Assert.That(facing.Reads, Is.Zero);
			}
		}
	}
}
