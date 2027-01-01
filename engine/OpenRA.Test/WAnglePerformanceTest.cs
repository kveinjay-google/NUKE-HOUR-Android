// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class WAnglePerformanceTest
	{
		static readonly int[] Tangents = CreateTangents();

		static int[] CreateTangents()
		{
			var values = new int[256];
			for (var i = 0; i < values.Length; i++)
				values[i] = new WAngle(i).Tan();
			return values;
		}

		static WAngle Reference(int y, int x, int stride)
		{
			if (y == 0)
				return new WAngle(x >= 0 ? 0 : 512);
			if (x == 0)
				return new WAngle(Math.Sign(y) * 256);

			var ay = Math.Abs(y);
			var ax = Math.Abs(x);
			var error = long.MaxValue;
			var result = 0;
			for (var i = 0; i < 256; i += stride)
			{
				var delta = Math.Abs(unchecked(1024 * ay) - (long)ax * Tangents[i]);
				if (delta < error)
				{
					result = i;
					error = delta;
				}
			}

			if (x < 0)
				result = 512 - result;
			return new WAngle(y < 0 ? -result : result);
		}

		static void Check(int y, int x, int stride = 1)
		{
			var expected = Reference(y, x, stride);
			var actual = stride == 1 ? WAngle.ArcTan(y, x) : WAngle.ArcTan(y, x, stride);
			if (actual != expected)
				Assert.Fail($"ArcTan({y}, {x}, {stride}) expected {expected}, got {actual}");
		}

		[Test]
		public void AdjacentMidpointsPreserveFirstMatchInEachQuadrant()
		{
			for (var i = 0; i < 255; i++)
			{
				Assert.That(Tangents[i + 1], Is.GreaterThan(Tangents[i]));
				var sum = Tangents[i] + Tangents[i + 1];
				Assert.That(WAngle.ArcTan(sum, 2048).Angle, Is.EqualTo(i));
				for (var y = sum - 1; y <= sum + 1; y++)
				{
					Check(y, 2048);
					Check(-y, 2048);
					Check(y, -2048);
					Check(-y, -2048);
				}
			}
		}

		[Test]
		public void AxesAndExtremeCoordinatesMatchOldIntegerArithmetic()
		{
			var values = new[] { 0, 1, -1, 2048, -65536, 2097151, 2097152, -2097153, 4194304, int.MaxValue, -int.MaxValue };
			foreach (var x in values)
				foreach (var y in values)
					Check(y, x);

			Check(int.MinValue, 0);
			Check(0, int.MinValue);
			Assert.Throws<OverflowException>(() => WAngle.ArcTan(1, int.MinValue));
			Assert.Throws<OverflowException>(() => WAngle.ArcTan(int.MinValue, 1));
		}

		[Test]
		public void SeededMovementVectorsAndCoarseStridesMatchFullScan()
		{
			var rng = new Random(5613);
			foreach (var stride in new[] { 1, 2, 3, 4, 9, 128, 255, 256, int.MaxValue })
				for (var i = 0; i < (stride == 1 ? 65536 : 1024); i++)
					Check(rng.Next(-300000, 300001), rng.Next(-300000, 300001), stride);
		}
	}
}
