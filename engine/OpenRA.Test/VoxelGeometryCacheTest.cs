using System;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Primitives;
using CncUtil = OpenRA.Mods.Cnc.Util;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class VoxelGeometryCacheTest
	{
		static readonly float[][] LimbBounds = { new float[] { -2, 3, 4, 6, 15, 20 }, new float[] { 1, -4, 2, 10, 2, 17 } };
		static readonly byte[][] LimbSizes = { new byte[] { 4, 6, 8 }, new byte[] { 3, 2, 5 } };
		static readonly float[] LimbScales = { .5f, 1.25f };

		[Test]
		public void CachedGeometryMatchesOriginalMathThroughEvictionAndCallerMutation()
		{
			var voxel = Create(193, out var transforms);
			for (uint pass = 0; pass < 2; pass++)
				for (uint frame = 0; frame < 193; frame++)
				{
					Assert.That(voxel.Bounds(frame), Is.EqualTo(BaselineBounds(transforms, frame)));
					voxel.Bounds(frame)[0] = 123456;
					for (uint limb = 0; limb < 2; limb++)
					{
						Assert.That(voxel.TransformationMatrix(limb, frame), Is.EqualTo(BaselineMatrix(transforms, limb, frame)));
						voxel.TransformationMatrix(limb, frame)[12] = 123456;
					}
				}
			foreach (var field in typeof(Voxel).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
				if (field.GetValue(voxel) is IDictionary cache)
					Assert.That(cache.Count, Is.LessThanOrEqualTo(128), field.Name);
		}

		[Test]
		public void InvalidIndicesFailBeforeGeometryWork()
		{
			var voxel = Create(2, out _);
			Assert.That(Assert.Throws<ArgumentOutOfRangeException>(() => voxel.Bounds(uint.MaxValue)).ParamName, Is.EqualTo("frame"));
			Assert.That(Assert.Throws<ArgumentOutOfRangeException>(() => voxel.TransformationMatrix(0, 2)).ParamName, Is.EqualTo("frame"));
			Assert.That(Assert.Throws<ArgumentOutOfRangeException>(() => voxel.TransformationMatrix(uint.MaxValue, 0)).ParamName, Is.EqualTo("limb"));
		}

		[Test]
		public void WarmGeometryReturnsDefensiveArraysWithLessAllocationThanOriginalMath()
		{
			var voxel = Create(2, out var transforms);
			voxel.Bounds(0);
			voxel.TransformationMatrix(0, 0);
			BaselineBounds(transforms, 0);
			const int iterations = 2000;
			var checksum = 0f;
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < iterations; i++)
				checksum += BaselineBounds(transforms, 0)[0] + BaselineMatrix(transforms, 0, 0)[0];
			var before = GC.GetAllocatedBytesForCurrentThread() - start;
			start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < iterations; i++)
				checksum += voxel.Bounds(0)[0] + voxel.TransformationMatrix(0, 0)[0];
			var after = GC.GetAllocatedBytesForCurrentThread() - start;
			TestContext.Progress.WriteLine($"Voxel immutable geometry, 2 limbs, {iterations} bounds+matrix calls: baseline={before} B; cached={after} B; checksum={checksum}.");
			Assert.That(after, Is.LessThan(before / 2));
		}

		[TestCase(1U)]
		[TestCase(2U)]
		[TestCase(193U)]
		public void AggregateBoundsMatchEveryCornerAndStayLocalToEachModel(uint frames)
		{
			var first = Create(frames, out var transforms);
			var second = Create(frames, out var alternate);
			// Give the second model an extreme pose before either cache is populated.
			// For long clips neither the first nor the last frame defines its radius.
			var peak = frames / 2;
			alternate[(peak * 2 + 1) * 16 + 12] = -256.25f;
			var expected = BaselineAggregateBounds(transforms, frames);
			var other = BaselineAggregateBounds(alternate, frames);
			Assert.That(other, Is.Not.EqualTo(expected));

			first.Bounds(0)[0] = 123456;
			second.TransformationMatrix(1, peak)[12] = 123456;
			Assert.That(first.AggregateBounds, Is.EqualTo(expected));
			Assert.That(second.AggregateBounds, Is.EqualTo(other));

			// 193 frames exceed both bounded caches, including two transforms per frame.
			for (uint frame = 0; frame < frames; frame++)
			{
				first.Bounds(frame)[3] = 123456;
				second.Bounds(frame)[0] = -123456;
				first.TransformationMatrix(0, frame)[12] = 123456;
				second.TransformationMatrix(1, frame)[12] = -123456;
			}

			Assert.That(first.AggregateBounds, Is.EqualTo(expected));
			Assert.That(second.AggregateBounds, Is.EqualTo(other));
			Assert.That(first.Bounds(0), Is.EqualTo(BaselineBounds(transforms, 0)));
			Assert.That(second.TransformationMatrix(1, peak), Is.EqualTo(BaselineMatrix(alternate, 1, peak)));
		}

		[TestCase(1U)]
		[TestCase(2U)]
		[TestCase(193U)]
		public void WarmAggregateBoundsQueriesAllocateNothing(uint frames)
		{
			var voxel = Create(frames, out var transforms);
			var expected = BaselineAggregateBounds(transforms, frames);
			Assert.That(voxel.AggregateBounds, Is.EqualTo(expected));
			const int iterations = 32;
			var checksum = 0;
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < iterations; i++)
				checksum += voxel.AggregateBounds.Width;
			var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
			TestContext.Progress.WriteLine($"Voxel aggregate bounds, {frames} frames, {iterations} warm calls: {allocated} B.");
			Assert.That(checksum, Is.EqualTo(iterations * expected.Width));
			Assert.That(allocated, Is.Zero);
		}

		static Rectangle BaselineAggregateBounds(float[] transforms, uint frames)
		{
			var rSquared = 0f;
			for (uint frame = 0; frame < frames; frame++)
			{
				var bounds = BaselineBounds(transforms, frame);
				for (var corner = 0; corner < 8; corner++)
				{
					var x = bounds[(corner & 4) == 0 ? 0 : 3];
					var y = bounds[(corner & 2) == 0 ? 1 : 4];
					var z = bounds[(corner & 1) == 0 ? 2 : 5];
					rSquared = Math.Max(rSquared, x * x + y * y + z * z);
				}
			}

			var radius = (int)Math.Sqrt(rSquared) + 1;
			return Rectangle.FromLTRB(-radius, -radius, radius, radius);
		}

		static Voxel Create(uint frames, out float[] transforms)
		{
			var voxel = (Voxel)FormatterServices.GetUninitializedObject(typeof(Voxel));
			var limbType = typeof(Voxel).Assembly.GetType("OpenRA.Mods.Cnc.Graphics.Limb");
			var limbs = Array.CreateInstance(limbType, 2);
			for (var i = 0; i < 2; i++)
			{
				var limb = Activator.CreateInstance(limbType);
				limbType.GetField("Bounds").SetValue(limb, LimbBounds[i]);
				limbType.GetField("Size").SetValue(limb, LimbSizes[i]);
				limbType.GetField("Scale").SetValue(limb, LimbScales[i]);
				limbs.SetValue(limb, i);
			}
			transforms = new float[frames * 2 * 16];
			for (uint frame = 0; frame < frames; frame++)
				for (uint limb = 0; limb < 2; limb++)
				{
					var offset = (frame * 2 + limb) * 16;
					var matrix = CncUtil.IdentityMatrix();
					matrix[0] = .75f + limb; matrix[5] = 1.5f; matrix[10] = .9f;
					matrix[12] = frame * .25f; matrix[13] = -3 + limb; matrix[14] = 4;
					Array.Copy(matrix, 0, transforms, offset, 16);
				}
			Set(voxel, "limbData", limbs); Set(voxel, "transforms", transforms);
			Set(voxel, "frames", frames); Set(voxel, "limbs", 2U);
			// Initialize collection fields bypassed by this CPU-only geometry fixture.
			foreach (var field in typeof(Voxel).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
				if (typeof(IDictionary).IsAssignableFrom(field.FieldType))
					field.SetValue(voxel, Activator.CreateInstance(field.FieldType));
			return voxel;
		}

		static void Set(object target, string name, object value) => typeof(Voxel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

		static float[] BaselineMatrix(float[] transforms, uint limb, uint frame)
		{
			var bounds = LimbBounds[limb]; var size = LimbSizes[limb]; var scale = LimbScales[limb];
			var matrix = new float[16];
			Array.Copy(transforms, 16 * (2 * frame + limb), matrix, 0, 16);
			matrix[12] *= scale * (bounds[3] - bounds[0]) / size[0];
			matrix[13] *= scale * (bounds[4] - bounds[1]) / size[1];
			matrix[14] *= scale * (bounds[5] - bounds[2]) / size[2];
			matrix = CncUtil.MatrixMultiply(matrix, CncUtil.TranslationMatrix(bounds[0], bounds[1], bounds[2]));
			return CncUtil.MatrixMultiply(CncUtil.ScaleMatrix(scale, -scale, scale), matrix);
		}

		static float[] BaselineBounds(float[] transforms, uint frame)
		{
			var result = new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue };
			for (uint limb = 0; limb < 2; limb++)
			{
				var bounds = LimbBounds[limb];
				var bb = CncUtil.MatrixAABBMultiply(BaselineMatrix(transforms, limb, frame), new[] { 0f, 0f, 0f, bounds[3] - bounds[0], bounds[4] - bounds[1], bounds[5] - bounds[2] });
				for (var i = 0; i < 3; i++)
				{
					result[i] = Math.Min(result[i], bb[i]);
					result[i + 3] = Math.Max(result[i + 3], bb[i + 3]);
				}
			}
			return result;
		}
	}
}
