using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public class TouchTrailOverlayTest
	{
		[Test]
		public void FingersKeepSeparatePathsAndStationaryTouchesStayVisible()
		{
			var overlay = new TouchTrailOverlay();
			overlay.Begin(10, new int2(1, 2), 0);
			overlay.Begin(20, new int2(30, 40), 0);
			overlay.Move(10, new int2(5, 6), 10);
			Assert.That(overlay.Trails[10].Position, Is.EqualTo(new int2(5, 6)));
			Assert.That(overlay.Trails[20].Position, Is.EqualTo(new int2(30, 40)));
			overlay.Prune(10 + TouchTrailOverlay.Lifetime);
			Assert.That(overlay.Trails.Count, Is.EqualTo(2));
			Assert.That(overlay.Trails[10].Points, Is.Empty);
		}

		[Test]
		public void ReleaseFadesThenExpiresAndCancelClearsEverything()
		{
			var overlay = new TouchTrailOverlay();
			overlay.Begin(1, int2.Zero, 0);
			overlay.End(1, new int2(2, 3), 100);
			overlay.Prune(100 + TouchTrailOverlay.Lifetime - 1);
			Assert.That(overlay.Trails[1].Active, Is.False);
			overlay.Prune(100 + TouchTrailOverlay.Lifetime);
			Assert.That(overlay.Trails, Is.Empty);
			overlay.Begin(2, int2.Zero, 701);
			overlay.Clear();
			Assert.That(overlay.Trails, Is.Empty);
		}

		[Test]
		public void StorageIsBoundedAndReleasedSlotsCanBeReused()
		{
			var overlay = new TouchTrailOverlay();
			for (var i = 0; i < 20; i++) overlay.Begin(i, int2.Zero, 0);
			Assert.That(overlay.Trails.Count, Is.EqualTo(TouchTrailOverlay.MaxTouches));
			for (var i = 0; i < 200; i++) overlay.Move(0, new int2(i, i), i);
			Assert.That(overlay.Trails[0].Points.Count, Is.EqualTo(TouchTrailOverlay.MaxPoints));
			overlay.End(0, int2.Zero, 201);
			overlay.Begin(30, int2.Zero, 202);
			Assert.That(overlay.Trails.ContainsKey(30), Is.True);
			overlay.Move(99, int2.Zero, 203);
			Assert.That(overlay.Trails.Count, Is.EqualTo(TouchTrailOverlay.MaxTouches));
		}

		[Test]
		public void RecordingTrailRemainsVisibleAfterSixHundredMilliseconds()
		{
			var overlay = new TouchTrailOverlay();
			overlay.Begin(1, int2.Zero, 0);
			overlay.Move(1, new int2(100, 100), 100);
			overlay.End(1, new int2(120, 120), 200);
			overlay.Prune(850);
			Assert.That(overlay.Trails.ContainsKey(1), Is.True);
			Assert.That(overlay.Trails[1].Points.Count, Is.GreaterThanOrEqualTo(2));
			overlay.Prune(200 + TouchTrailOverlay.Lifetime);
			Assert.That(overlay.Trails, Is.Empty);
		}

		[Test]
		public void PressOriginAndFingerColorSurviveDraggingAndResetOnClear()
		{
			var overlay = new TouchTrailOverlay();
			overlay.Begin(1, new int2(10, 20), 50);
			overlay.Begin(2, int2.Zero, 60);
			overlay.Move(1, new int2(200, 300), 90);
			Assert.That(overlay.Trails[1].Origin, Is.EqualTo(new int2(10, 20)));
			Assert.That(overlay.Trails[1].Started, Is.EqualTo(50));
			Assert.That(overlay.Trails[1].ColorIndex, Is.Not.EqualTo(overlay.Trails[2].ColorIndex));
			overlay.Clear();
			overlay.Begin(1, int2.Zero, 100);
			Assert.That(overlay.Trails[1].ColorIndex, Is.Zero);
		}

		[Test]
		public void DisabledByDefault() => Assert.That(new GameSettings().ShowTouchTrails, Is.False);
	}
}
