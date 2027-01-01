using System;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Cnc;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ModelShadowProjectionTest
	{
		static Func<float2, float2, float[], float[], float3[]> Projection()
		{
			var method = typeof(ModelRenderer).GetMethod("ProjectShadowCorners", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method, Is.Not.Null);
			return (Func<float2, float2, float[], float[], float3[]>)method.CreateDelegate(typeof(Func<float2, float2, float[], float[], float3[]>));
		}

		[Test]
		public void ProjectionMatchesOriginalCornerOrderAndMath()
		{
			var project = Projection();
			var random = new Random(1445);
			for (var i = 0; i < 300; i++)
			{
				var tl = new float2(-random.Next(1000) / 7f, -random.Next(1000) / 9f);
				var br = new float2(random.Next(1000) / 3f, random.Next(1000) / 11f);
				var normal = new[] { (float)random.NextDouble(), (float)random.NextDouble(), .01f + (float)random.NextDouble() };
				var transform = new float[16];
				for (var j = 0; j < transform.Length; j++) transform[j] = (float)random.NextDouble() * 4 - 2;
				SameBits(Baseline(tl, br, normal, transform), project(tl, br, normal, transform));
			}
		}

		[Test]
		public void ProjectionPreservesSignedZeroAndNonFiniteArithmetic()
		{
			var project = Projection();
			var matrix = Util.IdentityMatrix();
			var tl = new float2(-0f, -0f); var br = new float2(0f, 0f);
			foreach (var z in new[] { 1f, 0f, float.PositiveInfinity, float.NaN })
			{
				var normal = new[] { 0f, -0f, z };
				SameBits(Baseline(tl, br, normal, matrix), project(tl, br, normal, matrix));
			}
			matrix[0] = float.PositiveInfinity;
			matrix[6] = BitConverter.Int32BitsToSingle(unchecked((int)0xffc12345));
			var tilted = new[] { .2f, .3f, .7f };
			SameBits(Baseline(tl, br, tilted, matrix), project(tl, br, tilted, matrix));
		}

		static void SameBits(float3[] expected, float3[] actual)
		{
			for (var i = 0; i < expected.Length; i++)
			{
				Assert.That(BitConverter.SingleToInt32Bits(actual[i].X), Is.EqualTo(BitConverter.SingleToInt32Bits(expected[i].X)));
				Assert.That(BitConverter.SingleToInt32Bits(actual[i].Y), Is.EqualTo(BitConverter.SingleToInt32Bits(expected[i].Y)));
				Assert.That(BitConverter.SingleToInt32Bits(actual[i].Z), Is.EqualTo(BitConverter.SingleToInt32Bits(expected[i].Z)));
			}
		}

		[Test]
		public void OutputIsOwnedAndWarmProjectionAllocatesOnlyItsResult()
		{
			var project = Projection();
			var tl = new float2(-20, -15); var br = new float2(30, 40);
			var normal = new[] { .2f, .3f, 1f }; var matrix = Util.IdentityMatrix();
			var first = project(tl, br, normal, matrix); first[0] = new float3(999, 999, 999);
			Assert.That(project(tl, br, normal, matrix), Is.EqualTo(Baseline(tl, br, normal, matrix)));
			for (var i = 0; i < 200; i++) project(tl, br, normal, matrix);
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 2000; i++) Baseline(tl, br, normal, matrix);
			var baseline = GC.GetAllocatedBytesForCurrentThread() - start;
			start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 2000; i++) project(tl, br, normal, matrix);
			var optimized = GC.GetAllocatedBytesForCurrentThread() - start;
			TestContext.Progress.WriteLine($"Shadow corners 2000 calls: baseline={baseline} B optimized={optimized} B.");
			Assert.That(optimized, Is.LessThan(baseline / 2));
		}

		static float3[] Baseline(float2 tl, float2 br, float[] normal, float[] transform)
		{
			var corners = new[] { new[] { tl.X, tl.Y, 0, 1 }, new[] { br.X, br.Y, 0, 1 }, new[] { br.X, tl.Y, 0, 1 }, new[] { tl.X, br.Y, 0, 1 } };
			var result = new float3[4];
			for (var i = 0; i < 4; i++)
			{
				corners[i][2] = -(corners[i][1] * normal[1] / normal[2] + corners[i][0] * normal[0] / normal[2]);
				corners[i] = Util.MatrixVectorMultiply(transform, corners[i]);
				result[i] = new float3(corners[i][0], corners[i][1], 0);
			}
			return result;
		}
	}
}
