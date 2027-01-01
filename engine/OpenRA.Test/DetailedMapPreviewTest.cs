using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class DetailedMapPreviewTest
	{
		[Test]
		public void MapRetainsPublishedSavedCallbackContainer()
		{
			Assert.That(typeof(Map).GetNestedType("<>c__DisplayClass118_0",
				System.Reflection.BindingFlags.NonPublic), Is.Not.Null);
		}

		[Test]
		public void SpriteCachePreservesSavedResourceConstructionOverload()
		{
			var original = typeof(SpriteCache).GetMethod("LoadReservations",
				System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
				null, new[] { typeof(ModData), typeof(bool) }, null);
			Assert.That(original, Is.Not.Null);
			var preview = typeof(SpriteCache).GetMethod("LoadReservations",
				new[] { typeof(ModData), typeof(bool), typeof(bool) });
			Assert.That(preview, Is.Not.Null);
			Assert.That(preview.GetParameters()[2].IsOptional, Is.False);
		}

		sealed class Frame : ISpriteFrame
		{
			public SpriteFrameType Type => SpriteFrameType.Indexed8;
			public Size Size => new(2, 2);
			public Size FrameSize => Size;
			public float2 Offset => new(1, 0);
			public byte[] Data => new byte[] { 0, 1, 1, 0 };
			public bool DisableExportPadding => false;
		}

		[TestCase(10000, 5000, 2048, 1024)]
		[TestCase(5000, 10000, 1024, 2048)]
		[TestCase(120, 60, 120, 60)]
		public void RasterIsBoundedAndPreservesAspect(int width, int height, int expectedWidth, int expectedHeight)
		{
			var raster = new MapPreviewRaster(new Rectangle(0, 0, width, height), 2048);
			Assert.That(raster.Size, Is.EqualTo(new Size(expectedWidth, expectedHeight)));
			Assert.That(raster.Pixels.Length, Is.EqualTo(expectedWidth * expectedHeight * 4));
		}

		[Test]
		public void IndexedFrameUsesPaletteTransparencyAndSpriteOffset()
		{
			var raster = new MapPreviewRaster(new Rectangle(10, 20, 8, 8), 2048);
			var colors = new uint[256];
			colors[1] = 0xffff0000;
			raster.DrawFrame(new Frame(), new ImmutablePalette(colors), new float2(13, 23));
			Assert.That(raster.Pixels[(2 * 8 + 4) * 4 + 2], Is.EqualTo(255));
			Assert.That(raster.Pixels[(2 * 8 + 4) * 4 + 3], Is.EqualTo(255));
			Assert.That(raster.Pixels[(2 * 8 + 3) * 4 + 3], Is.Zero);
		}

		[Test]
		public void DrawingOutsideImageIsClipped()
		{
			var raster = new MapPreviewRaster(new Rectangle(0, 0, 8, 8), 2048);
			Assert.DoesNotThrow(() => raster.DrawFrame(new Frame(), new ImmutablePalette(new uint[256]), new float2(-100, -100)));
			Assert.That(raster.Pixels, Is.All.Zero);
		}
	}
}
