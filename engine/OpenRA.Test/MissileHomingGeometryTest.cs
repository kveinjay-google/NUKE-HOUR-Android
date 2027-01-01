using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Projectiles;

namespace OpenRA.Test
{
	[TestFixture]
	public class MissileHomingGeometryTest
	{
		static void Set(object target, string field, object value) => typeof(Missile)
			.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

		[TestCase(48, 100, 156)] // h1=104: 104 * (96-104) = -832, reported by build 190.
		[TestCase(48, 100, 148)] // Exact upper circle boundary.
		[TestCase(48, 100, 124)] // Reachable point still follows the original arc.
		public void CliffDescentAboveTurningCircleDoesNotTakeNegativeSquareRoot(int radius, int missileZ, int cliffZ)
		{
			var missile = (Missile)FormatterServices.GetUninitializedObject(typeof(Missile));
			Set(missile, "info", new MissileInfo());
			Set(missile, "loopRadius", radius);
			Set(missile, "pos", new WPos(0, 0, missileZ));
			Set(missile, "targetPosition", WPos.Zero);
			var method = typeof(Missile).GetMethod("HomingInnerTick", BindingFlags.Instance | BindingFlags.NonPublic);
			var facing = 0;
			Assert.DoesNotThrow(() => facing = (int)method.Invoke(missile, new object[] { 0, -1, 140, 140, cliffZ, 0, 0, false }));
			Assert.That(facing, Is.InRange(0, 64), "Cliff avoidance must not reverse the missile into the terrain.");
		}
		[TestCase(48, -1, 0)]
		[TestCase(48, 97, 0)]
		[TestCase(48, 0, 0)]
		[TestCase(48, 96, 0)]
		[TestCase(48, 48, 48)]
		[TestCase(100000, 100000, 100000)]
		[TestCase(int.MaxValue, int.MaxValue, int.MaxValue)]
		public void TurningCircleIntersectionHandlesUnreachableHeightsAndWideProducts(int radius, int height, int expected)
		{
			var method = typeof(Missile).GetMethod("CircleHorizontalOffset", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method.Invoke(null, new object[] { radius, height }), Is.EqualTo(expected));
		}

	}
}
