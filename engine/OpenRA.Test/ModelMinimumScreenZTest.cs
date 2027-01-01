// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using NUnit.Framework;
using OpenRA.Mods.Cnc.Graphics;
using CncUtil = OpenRA.Mods.Cnc.Util;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ModelMinimumScreenZTest
	{
		// Independent full projection matching the original Screen3DBounds path.
		static float Original(float minZ, float offsetZ, float[] camera, float[] scaledRotation, float[] bounds)
		{
			var screen = CncUtil.MatrixMultiply(camera, scaledRotation);
			var origin = new float2(271.25f, -385.5f) + new float3(-32f, 43f, offsetZ);
			foreach (var x in new[] { bounds[0], bounds[3] })
				foreach (var y in new[] { bounds[1], bounds[4] })
					foreach (var z in new[] { bounds[2], bounds[5] })
					{
						var corner = CncUtil.MatrixVectorMultiply(screen, new[] { x, y, z, 1f });
						minZ = Math.Min(minZ, origin.Z + corner[2]);
					}

			return minZ;
		}

		static void Compare(float expected, float actual)
		{
			Assert.That(BitConverter.SingleToInt32Bits(actual), Is.EqualTo(BitConverter.SingleToInt32Bits(expected)));
		}

		[Test]
		public void FullAndDepthOnlyProjectionsMatchAcrossMovingBodyTurretAndBarrel()
		{
			var bounds = new[] { -12.5f, -6.7f, -4.5f, 17.65f, 8.5f, 3.05f };
			for (var i = 0; i < 1024; i += 7)
			{
				var camera = CncUtil.MakeFloatMatrix(new WRot(WAngle.Zero, new WAngle(885 + i / 10), new WAngle(256)).AsMatrix());
				var scale = CncUtil.ScaleMatrix(1.17f, 1.17f, 1.17f);
				var expected = float.MaxValue;
				var actual = float.MaxValue;
				for (var part = 0; part < 3; part++)
				{
					var orientation = new WRot(new WAngle(i / 3), new WAngle(i / 5 + part * 41), new WAngle(i + part * 143));
					var scaled = CncUtil.MatrixMultiply(scale, CncUtil.MakeFloatMatrix(orientation.AsMatrix()));
					var offsetZ = part * (i - 512) * 30f / 1024;
					expected = Original(expected, offsetZ, camera, scaled, bounds);
					actual = ModelRenderable.MinimumScreenZ(actual, offsetZ, camera, scaled, bounds);
					Compare(expected, actual);
				}
			}
		}

		[Test]
		public void ZeroNegativeScaleAndNonfiniteDepthPreserveProjectionBits()
		{
			var camera = CncUtil.IdentityMatrix();
			camera[14] = -1.125f;
			var bounds = new[] { -0f, -0f, -0f, 0f, 0f, 0f };
			var matrix = CncUtil.ScaleMatrix(-2.5f, 0f, -1.5f);
			foreach (var z in new[] { -0f, 0f, float.NegativeInfinity, float.PositiveInfinity, float.MaxValue,
				BitConverter.Int32BitsToSingle(unchecked((int)0x7fc12345)) })
			{
				Compare(Original(float.MaxValue, z, camera, matrix, bounds), ModelRenderable.MinimumScreenZ(float.MaxValue, z, camera, matrix, bounds));
				var box = new[] { 1f, 9f, z, 11f, 12f, 2f };
				Compare(Original(-12.5f, 8f, camera, matrix, box), ModelRenderable.MinimumScreenZ(-12.5f, 8f, camera, matrix, box));
			}
		}

		[Test]
		public void ProjectingPreparedGeometryAllocatesNothingAndLeavesInputsUntouched()
		{
			var camera = CncUtil.MakeFloatMatrix(WRot.FromFacing(7).AsMatrix());
			var matrix = CncUtil.ScaleMatrix(2.75f, 2.75f, 2.75f);
			var bounds = new[] { -1f, -2f, -3f, 5f, 6f, 7f };
			var saved = new[] { (float[])camera.Clone(), (float[])matrix.Clone(), (float[])bounds.Clone() };
			for (var i = 0; i < 1000; i++)
				ModelRenderable.MinimumScreenZ(float.MaxValue, i, camera, matrix, bounds);
			var before = GC.GetAllocatedBytesForCurrentThread();
			var result = float.MaxValue;
			for (var i = 0; i < 10000; i++)
				result = ModelRenderable.MinimumScreenZ(result, i, camera, matrix, bounds);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Compare(Original(float.MaxValue, 0f, camera, matrix, bounds), result);
			Assert.That(allocated, Is.Zero);
			Assert.That(camera, Is.EqualTo(saved[0]));
			Assert.That(matrix, Is.EqualTo(saved[1]));
			Assert.That(bounds, Is.EqualTo(saved[2]));
		}
	}
}
