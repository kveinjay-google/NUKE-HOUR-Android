using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class MapPreviewSpawnNameTest
	{
		[TestCase(0, 0)]
		[TestCase(400, 0)]
		[TestCase(0, 200)]
		[TestCase(400, 200)]
		public void EntireMarkerHasInnerClearance(int x, int y)
		{
			var position = MapPreviewWidget.ConstrainSpawnPosition(new int2(x, y), new Rectangle(0, 0, 400, 200), 27);
			Assert.That(position.X, Is.InRange(35, 365));
			Assert.That(position.Y, Is.InRange(35, 165));
		}

		[TestCase(10, 200)]
		[TestCase(200, 10)]
		[TestCase(1, 1)]
		public void TinyAndNarrowMapsHaveValidInsetRanges(int width, int height)
		{
			var position = MapPreviewWidget.ConstrainSpawnPosition(new int2(-100, 500), new Rectangle(0, 0, width, height), 27);
			Assert.That(position.X, Is.InRange(0, width));
			Assert.That(position.Y, Is.InRange(0, height));
		}

		[TestCase(10, 10)]
		[TestCase(200, 10)]
		[TestCase(10, 120)]
		[TestCase(200, 120)]
		public void NamesStayInsideMapAtEveryEdge(int x, int y)
		{
			var area = new Rectangle(10, 10, 190, 110);
			var label = MapPreviewWidget.GetSpawnNameBounds(new int2(x, y), new Size(100, 24), area, 18);
			Assert.That(label.Left, Is.GreaterThanOrEqualTo(area.Left));
			Assert.That(label.Top, Is.GreaterThanOrEqualTo(area.Top));
			Assert.That(label.Right, Is.LessThanOrEqualTo(area.Right));
			Assert.That(label.Bottom, Is.LessThanOrEqualTo(area.Bottom));
		}

		[Test]
		public void NamesSitBesideMarkersAndMoveLeftAtRightEdge()
		{
			var area = new Rectangle(0, 0, 400, 200);
			var right = MapPreviewWidget.GetSpawnNameBounds(new int2(80, 100), new Size(100, 24), area, 18);
			Assert.That(right.Left, Is.EqualTo(98));
			Assert.That(right.Top + right.Height / 2, Is.EqualTo(100));
			var left = MapPreviewWidget.GetSpawnNameBounds(new int2(350, 100), new Size(100, 24), area, 18);
			Assert.That(left.Right, Is.EqualTo(332));
			Assert.That(left.Top, Is.EqualTo(right.Top));
		}

		[Test]
		public void NamesAvoidAdjacentMarkersAndEarlierLabels()
		{
			var area = new Rectangle(0, 0, 400, 200);
			var blocked = new[] { new Rectangle(110, 60, 100, 58), new Rectangle(0, 80, 65, 38) };
			var label = MapPreviewWidget.GetSpawnNameBounds(new int2(80, 100), new Size(100, 24), area, 18, blocked);
			foreach (var obstacle in blocked)
				Assert.That(label.IntersectsWith(obstacle), Is.False);
		}

		[Test]
		public void NameMovesAboveBottomMarkerAndFitsNarrowMaps()
		{
			var area = new Rectangle(10, 10, 80, 110);
			var label = MapPreviewWidget.GetSpawnNameBounds(new int2(50, 105), new Size(200, 24), area, 18);
			Assert.That(label.Width, Is.EqualTo(80));
			Assert.That(label.Bottom, Is.LessThan(105 - 17));
		}
	}
}
