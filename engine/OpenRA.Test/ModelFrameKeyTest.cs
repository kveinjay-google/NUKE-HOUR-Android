// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Primitives;
using CncUtil = OpenRA.Mods.Cnc.Util;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ModelFrameKeyTest
	{
		static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
		readonly FixedModelTransformCache transforms = new();
		readonly WorldRenderer world = Empty<WorldRenderer>();
		readonly Voxel body = Empty<Voxel>(), turret = Empty<Voxel>();
		readonly PaletteReference player = new("player", 1, null, null);
		readonly PaletteReference normal = new("normal", 2, null, null);
		readonly PaletteReference shadow = new("shadow", 3, null, null);
		readonly float[] ambient = { 1, 1, 1 }, diffuse = { 0, 0, 0 };

		ModelAnimation Animation(Voxel model, int offset = 0, int angle = 0, uint frame = 1, bool shadows = true) =>
			new(model, () => new WVec(offset, 0, 0), () => new WRot(WAngle.Zero, new WAngle(angle), WAngle.Zero),
				null, () => frame, shadows);

		ModelFrameKey Key(Voxel model = null, int offset = 0, int angle = 0, uint frame = 1, bool shadows = true,
			bool reverse = false, bool hideTurret = false, float scale = 1, WorldRenderer renderer = null,
			float[] a = null, float[] d = null, PaletteReference color = null, PaletteReference normals = null, PaletteReference shade = null)
		{
			var parts = new List<ModelPartPose> { new(Animation(model ?? body, offset, angle, frame, shadows)) };
			if (!hideTurret)
				parts.Add(new ModelPartPose(Animation(turret)));
			if (reverse)
				parts.Reverse();

			return new ModelFrameKey(renderer ?? world, transforms.Get(WRot.None, scale, WRot.None, WRot.None), a ?? ambient,
				d ?? diffuse, color ?? player, normals ?? normal, shade ?? shadow, parts);
		}

		[Test]
		public void SharingRequiresTheSameOrderedVisiblePoseLightingAndPalettes()
		{
			var key = Key();
			Assert.That(Key(), Is.EqualTo(key));
			// WRot uses half-angles truncated to integers. Steps 0 and 1
			// produce the same matrix and must reuse the same sprite.
			Assert.That(Key(angle: 1), Is.EqualTo(key));
			Assert.That(Key().GetHashCode(), Is.EqualTo(key.GetHashCode()));
			foreach (var different in new[]
			{
				Key(model: Empty<Voxel>()), Key(offset: 1), Key(angle: 2), Key(frame: 2),
				Key(shadows: false), Key(reverse: true), Key(hideTurret: true), Key(scale: 1.001f),
				Key(renderer: Empty<WorldRenderer>()), Key(a: (float[])ambient.Clone()), Key(d: (float[])diffuse.Clone()),
				Key(color: shadow), Key(normals: player), Key(shade: normal)
			})
				Assert.That(different, Is.Not.EqualTo(key));
		}

		[Test]
		public void VisiblePoseHitsReuseStorageWithoutSharingACallbacksActiveList()
		{
			var renderer = Empty<ModelRenderer>();
			var proxy = new ModelRenderProxy(null, null, null, 0, 123);
			void Set(string field, object value) => typeof(ModelRenderer).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
				.SetValue(renderer, value);

			Set("isInFrame", true);
			Set("fixedTransforms", transforms);
			Set("frameCache", new Dictionary<ModelFrameKey, ModelRenderProxy> { [Key()] = proxy });
			var nested = new List<ModelAnimation> { Animation(body), Animation(turret) };
			ModelRenderProxy Hit(List<ModelAnimation> parts) => renderer.RenderPose(world, parts, WRot.None, 1,
				WRot.None, WRot.None, ambient, diffuse, player, normal, shadow, visibleOnly: true);

			var calls = 0;
			var components = new List<ModelAnimation>
			{
				Animation(body),
				new(turret, null, null, () => { calls++; Assert.That(Hit(nested), Is.SameAs(proxy)); return true; }, null, true),
				Animation(turret)
			};

			Assert.That(Hit(nested), Is.SameAs(proxy));
			Assert.That(Hit(components), Is.SameAs(proxy));
			Assert.That(calls, Is.EqualTo(1));
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 256; i++)
				Hit(nested);

			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine($"256 warmed visible pose hits allocated {allocated} bytes.");
			Assert.That(allocated, Is.LessThan(1024));
		}

		// Force misses through the actual queue without graphics hardware.
		sealed class BoundsOnlyModel : IModel
		{
			readonly float[] bounds = { -1, -2, -3, 1, 2, 3 };

			public uint Frames => 1;
			public uint Sections => 0;
			public float[] Bounds(uint frame) => bounds;
			public float[] Size => throw new NotSupportedException();
			public Rectangle AggregateBounds => throw new NotSupportedException();
			public float[] TransformationMatrix(uint section, uint frame) => throw new NotSupportedException();
			public ModelRenderData RenderData(uint section) => throw new NotSupportedException();
		}

		[TestCase(false)]
		[TestCase(true)]
		public void QueuedPartsKeepTheirProjectionAcrossLaterPosesAndSheetRollover(bool split)
		{
			const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
			var wr = Empty<WorldRenderer>();
			typeof(WorldRenderer).GetField("TileSize", Fields).SetValue(wr, new Size(60, 30));
			typeof(WorldRenderer).GetField("TileScale", Fields).SetValue(wr, 1024);
			var renderer = Empty<ModelRenderer>();
			void Set(string field, object value) => typeof(ModelRenderer).GetField(field, Fields).SetValue(renderer, value);

			var size = split ? 160 : 4096;
			using var sheets = new SheetBuilder(SheetType.BGRA, size);
			if (split)
				sheets.Allocate(new Size(159, 50));

			var pending = new List<(Sheet Sheet, Action Draw)>(256);
			Set("sheetBuilderForFrame", sheets);
			Set("sheetSize", size);
			Set("isInFrame", true);
			Set("doRender", pending);
			Set("fixedTransforms", transforms);

			var model = new BoundsOnlyModel();
			var offset = new WVec(1024, 0, 1024);
			var parts = new List<ModelAnimation>
			{
				new(model, () => WVec.Zero, () => WRot.None, null, () => 0, true),
				new(model, () => offset, () => WRot.None, null, () => 0, true)
			};
			ModelRenderProxy Queue() => renderer.RenderPose(wr, parts, WRot.None, 1, WRot.None, WRot.None,
				ambient, diffuse, player, normal, shadow, visibleOnly: true);

			var first = Queue();
			Assert.That(first.Sprite.Sheet != first.ShadowSprite.Sheet, Is.EqualTo(split));
			Assert.That(pending.Count, Is.EqualTo(split ? 2 : 1));
			Assert.That(pending[0].Sheet, Is.SameAs(first.Sprite.Sheet));
			Assert.That(pending[pending.Count - 1].Sheet, Is.SameAs(first.ShadowSprite.Sheet));

			offset = WVec.Zero;
			var second = Queue();
			Assert.That(second.Sprite.Bounds.Size, Is.EqualTo(new Size(6, 8)));
			Assert.That(second.ProjectedShadowBounds, Is.Not.SameAs(first.ProjectedShadowBounds));

			// The second part projects to (60, -30, 30). Include two pixels
			// on every side and twice the resolution for the shadow.
			Assert.That(first.Sprite.Bounds.Size, Is.EqualTo(new Size(66, 38)));
			Assert.That(first.ShadowSprite.Bounds.Size, Is.EqualTo(new Size(132, 76)));
			Assert.That(first.Sprite.Offset, Is.EqualTo(new float3(30, -15, 0)));
			Assert.That(first.ShadowSprite.Offset, Is.EqualTo(new float3(60, -30, 0)));
			Assert.That(first.MinimumScreenZ, Is.EqualTo(-3f));
			Assert.That(first.ProjectedShadowBounds, Is.EqualTo(new[]
			{
				new float3(-3, -34, 0), new float3(63, 4, 0),
				new float3(63, -34, 0), new float3(-3, 4, 0)
			}));

			if (!split)
			{
				offset = new WVec(1024, 0, 1024);
				for (var i = 0; i < 32; i++)
					Queue();

				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 128; i++)
					Queue();

				var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
				TestContext.WriteLine($"Two-part model queue miss: {bytes / 128.0} bytes.");
				Assert.That(bytes, Is.LessThan(1800L * 128));
			}

			// Even a model with no drawable sections goes through the part transforms.
			// The deferred pass should not allocate any intermediate matrices.
			pending[0].Draw();
			var drawStart = GC.GetAllocatedBytesForCurrentThread();
			foreach (var item in pending)
				item.Draw();

			Assert.That(GC.GetAllocatedBytesForCurrentThread() - drawStart, Is.LessThan(1024));
		}

		// Independent column-major reference for both a vector and a matrix.
		static float[] Product(float[] left, float[] right)
		{
			var result = new float[right.Length];
			for (var i = 0; i < result.Length; i++)
				for (var k = 0; k < 4; k++)
					result[i] += left[k * 4 + i % 4] * right[i / 4 * 4 + k];

			return result;
		}

		[Test]
		public void DeferredMatrixScratchRecoversAfterSingularSectionsAndKeepsUniformsIndependent()
		{
			Span<float> inverse = stackalloc float[16];
			Span<float> product = stackalloc float[16];
			var singular = new float[16];
			Assert.That(CncUtil.MatrixInverse(singular), Is.Null);
			Assert.That(CncUtil.TryMatrixInverse(singular, inverse), Is.False);

			var matrix = new[] { 2f, 0, 0, 0, 0, -4, 0, 0, 0, 0, 8, 0, 3, 5, -2, 1 };
			var expected = new[] { .5f, 0, 0, 0, 0, -.25f, 0, 0, 0, 0, .125f, 0, -1.5f, 1.25f, .25f, 1 };
			Assert.That(CncUtil.TryMatrixInverse(matrix, inverse), Is.True);
			Assert.That(inverse.ToArray(), Is.EqualTo(expected));
			CncUtil.MatrixMultiply(matrix, inverse, product);
			var body = CncUtil.MatrixMultiply(product, matrix);
			var shadow = CncUtil.MatrixMultiply(product, inverse);
			product.Fill(float.NaN);
			inverse.Fill(float.NaN);
			Assert.That(body, Is.EqualTo(matrix));
			Assert.That(shadow, Is.EqualTo(expected));
		}

		[Test]
		public void ReusedProjectionBuffersOverwriteEveryComponentAndPreserveFloatBits()
		{
			static void SameBits(float[] expected, float[] actual)
			{
				for (var i = 0; i < expected.Length; i++)
					Assert.That(BitConverter.SingleToInt32Bits(actual[i]), Is.EqualTo(BitConverter.SingleToInt32Bits(expected[i])));
			}

			var camera = CncUtil.MakeFloatMatrix(new WRot(new WAngle(11), new WAngle(350), new WAngle(88)).AsMatrix());
			var offset = new float[4];
			var translation = new float[16];
			var product = new float[16];
			var box = new float[6];
			var bounds = new[] { -3f, -2f, -1f, 2f, 3f, 5f };
			foreach (var z in new[] { -0f, 0f, -1.125f, float.PositiveInfinity,
				BitConverter.Int32BitsToSingle(unchecked((int)0xffc12345)), 10.25f })
			{
				var screen = new[] { 3.25f, -5.5f, z, 1f };
				CncUtil.MatrixVectorMultiply(camera, screen, offset);
				SameBits(Product(camera, screen), offset);
				Array.Fill(translation, float.NaN);
				CncUtil.TranslationMatrix(offset[0], offset[1], offset[2], translation);
				SameBits(new[] { 1f, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, offset[0], offset[1], offset[2], 1 }, translation);
				CncUtil.MatrixMultiply(translation, camera, product);
				SameBits(Product(translation, camera), product);
				CncUtil.MatrixAABBMultiply(product, bounds, box);
				SameBits(CncUtil.MatrixAABBMultiply(product, bounds), box);
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RenderUsesCachedPoseAndAlwaysReleasesItAtFrameEnd(bool fail)
		{
			var renderer = Empty<ModelRenderer>();
			void Set(string field, object value) => typeof(ModelRenderer).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
				.SetValue(renderer, value);

			var proxy = new ModelRenderProxy(null, null, null, 0, 123);
			var cache = new Dictionary<ModelFrameKey, ModelRenderProxy> { [Key()] = proxy };
			var pending = new List<(Sheet, Action)>();
			Set("isInFrame", true);
			Set("frameCache", cache);
			Set("fixedTransforms", transforms);
			Set("doRender", pending);
			var hit = renderer.RenderAsync(world, new[] { Animation(body), Animation(turret) },
				WRot.None, 1, WRot.None, WRot.None, ambient, diffuse, player, normal, shadow);
			Assert.That(hit, Is.SameAs(proxy));
			Assert.That(hit.MinimumScreenZ, Is.EqualTo(123));
			Assert.That(pending, Is.Empty);
			if (fail)
			{
				pending.Add((null, () => throw new InvalidOperationException("draw fixture")));
				Assert.Throws<InvalidOperationException>(() => renderer.EndFrame());
			}
			else
				renderer.EndFrame();

			Assert.That(cache, Is.Empty);
			Assert.That(pending, Is.Empty);
		}
	}
}
