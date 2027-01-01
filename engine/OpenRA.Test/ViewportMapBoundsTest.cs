using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class ViewportMapBoundsTest
	{
		static Viewport MakeViewport(WorldType type)
		{
			var world = (World)FormatterServices.GetUninitializedObject(typeof(World));
			typeof(World).GetField("Type").SetValue(world, type);
			var renderer = (WorldRenderer)FormatterServices.GetUninitializedObject(typeof(WorldRenderer));
			typeof(WorldRenderer).GetField("World").SetValue(renderer, world);
			var viewport = (Viewport)FormatterServices.GetUninitializedObject(typeof(Viewport));
			void Set(string field, object value) => typeof(Viewport).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(viewport, value);
			Set("worldRenderer", renderer);
			Set("mapBounds", new Rectangle(100, 50, 2000, 1200));
			Set("viewportSize", new int2(400, 300));
			Set("zoom", 1f);
			return viewport;
		}

		[Test]
		public void SceneryScissorIncludesWholeCameraExtent()
		{
			var viewport = MakeViewport(WorldType.Regular);
			var sizes = new WorldViewportSizes();
			typeof(WorldViewportSizes).GetField("MapEdgeScrollMargin").SetValue(sizes, new int2(60, 120));
			typeof(Viewport).GetField("viewportSizes", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(viewport, sizes);
			viewport.Scroll(new float2(-10000, -10000), false);
			Assert.That(viewport.RenderMapEdgeScenery, Is.True);
			Assert.That(viewport.GetScissorBounds(true), Is.EqualTo(new Rectangle(0, 0, 2000, 1200)));
		}

		[Test]
		public void RenderMarginShowsRaisedEdgeObjectsWithinStoredTerrain()
		{
			var playable = Rectangle.FromLTRB(120, 270, 4019, 2310);
			var terrain = Rectangle.FromLTRB(60, 30, 4140, 2460);
			var bounds = Viewport.ExpandScrollBounds(playable, terrain, new int2(60, 120));
			Assert.That(bounds, Is.EqualTo(Rectangle.FromLTRB(60, 150, 4079, 2430)));
			Assert.That(playable.Top, Is.EqualTo(270));
		}

		[TestCase(0, 2115)]
		[TestCase(6, 2025)]
		public void TerrainBufferBottomAccountsForRaisedDiamondCoverage(byte height, int expected)
		{
			var heights = new CellLayer<byte>(MapGridType.RectangularIsometric, new Size(60, 142));
			heights.Clear(height);
			Assert.That(Viewport.TerrainCoverageBottom(heights, 30, new Rectangle(120, 120, 3300, 1950), 60), Is.EqualTo(expected));
		}

		[Test]
		public void IsolatedRaisedLastCellDoesNotDiscardLowerTerrainInEarlierRows()
		{
			var heights = new CellLayer<byte>(MapGridType.RectangularIsometric, new Size(60, 142));
			heights.Clear(6);
			heights[new MPos(30, 141)] = 10;
			Assert.That(Viewport.TerrainCoverageBottom(heights, 30, new Rectangle(120, 120, 3300, 1950), 60), Is.EqualTo(2010));
		}

		[Test]
		public void RenderMarginNeverExceedsTerrainOrAcceptsNegativePadding()
		{
			var playable = new Rectangle(120, 270, 3900, 2040);
			var terrain = new Rectangle(60, 30, 4080, 2430);
			Assert.That(Viewport.ExpandScrollBounds(playable, terrain, new int2(int.MaxValue, int.MaxValue)), Is.EqualTo(terrain));
			Assert.That(Viewport.ExpandScrollBounds(playable, terrain, new int2(-1, -100)), Is.EqualTo(playable));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ActualGameplayScrollAndScreenShakeCannotEscapeMap(bool ignoreBorders)
		{
			var viewport = MakeViewport(WorldType.Regular);
			viewport.Scroll(new float2(-10000, -10000), ignoreBorders);
			Assert.That(viewport.TopLeft, Is.EqualTo(new int2(100, 50)));
			Assert.That(viewport.GetBlockedDirections(), Is.EqualTo(ScrollDirection.Up | ScrollDirection.Left));
			viewport.Scroll(new float2(20000, 20000), ignoreBorders);
			Assert.That(viewport.BottomRight, Is.EqualTo(new int2(2100, 1250)));
			Assert.That(viewport.GetBlockedDirections(), Is.EqualTo(ScrollDirection.Down | ScrollDirection.Right));
		}

		[TestCase(0, 100)]
		[TestCase(100, 0)]
		public void SidebarCannotHideMapEdgeUnits(int left, int right)
		{
			var viewport = MakeViewport(WorldType.Regular);
			// These are world-pixel margins after converting the HUD's logical size.
			typeof(Viewport).GetField("obscuredLeft", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(viewport, left);
			typeof(Viewport).GetField("obscuredRight", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(viewport, right);
			viewport.Scroll(new float2(-10000, 0), false);
			Assert.That(viewport.TopLeft.X + left, Is.EqualTo(100));
			viewport.Scroll(new float2(20000, 0), false);
			Assert.That(viewport.BottomRight.X - right, Is.EqualTo(2100));
		}

		[Test]
		public void EditorRetainsAccessBeyondPlayableBounds()
		{
			var viewport = MakeViewport(WorldType.Editor);
			viewport.Scroll(new float2(-10000, -10000), true);
			Assert.That(viewport.CenterLocation.X, Is.LessThan(100));
		}

		[TestCase(-100, -100, 300, 200)]
		[TestCase(9999, 9999, 1900, 1100)]
		public void ClampKeepsWholeVisibleRectangleInsideMap(int x, int y, int expectedX, int expectedY)
		{
			var center = Viewport.ClampCenterToMap(new int2(x, y), new Rectangle(100, 50, 2000, 1200), new int2(400, 300));
			Assert.That(center, Is.EqualTo(new int2(expectedX, expectedY)));
		}

		[Test]
		public void OddViewportDoesNotLeakOnePixelAtRightOrBottom()
		{
			var bounds = new Rectangle(10, 20, 1000, 800);
			var size = new int2(401, 301);
			var center = Viewport.ClampCenterToMap(new int2(9999, 9999), bounds, size);
			var topLeft = center - size / 2;
			Assert.That(topLeft.X + size.X, Is.EqualTo(bounds.Right));
			Assert.That(topLeft.Y + size.Y, Is.EqualTo(bounds.Bottom));
		}

		[Test]
		public void TinyMapRaisesZoomFloorToFitWidePhoneAndFoldedScreens()
		{
			var bounds = new Rectangle(0, 0, 800, 600);
			Assert.That(Viewport.MapFitZoom(bounds, new Size(2400, 1080)), Is.EqualTo(3f));
			Assert.That(Viewport.MapFitZoom(bounds, new Size(1800, 2200)), Is.EqualTo(2200f / 600f));
		}

		[Test]
		public void OversizedFallbackIsStableAndCentered()
		{
			Assert.That(Viewport.ClampCenterToMap(new int2(-999, 9999), new Rectangle(100, 200, 200, 100), new int2(800, 600)),
				Is.EqualTo(new int2(200, 250)));
		}

		[Test]
		public void AllEdgesRemainInsideAcrossResizeAndZoomSizes()
		{
			var bounds = new Rectangle(100, 50, 2000, 1200);
			foreach (var size in new[] { new int2(400, 300), new int2(1901, 1101), new int2(2000, 1200) })
				foreach (var point in new[] { new int2(-999, -999), new int2(9999, 9999), new int2(1000, 600) })
				{
					var center = Viewport.ClampCenterToMap(point, bounds, size);
					var tl = center - size / 2;
					Assert.That(tl.X, Is.GreaterThanOrEqualTo(bounds.Left));
					Assert.That(tl.Y, Is.GreaterThanOrEqualTo(bounds.Top));
					Assert.That(tl.X + size.X, Is.LessThanOrEqualTo(bounds.Right));
					Assert.That(tl.Y + size.Y, Is.LessThanOrEqualTo(bounds.Bottom));
				}
		}
	}
}
