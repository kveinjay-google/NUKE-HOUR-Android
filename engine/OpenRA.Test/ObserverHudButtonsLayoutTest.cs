using NUnit.Framework;
using OpenRA.Mods.RA2.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class ObserverHudButtonsLayoutTest
	{
		[TestCase(844, 390, 844, 390)]
		[TestCase(1688, 780, 844, 390)]
		[TestCase(1180, 820, 1180, 820)]
		public void TouchObserverButtonsAreComfortableAndAtBottomRight(int width, int height, int nativeWidth, int nativeHeight)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(nativeWidth, nativeHeight),
				new IosSafeAreaInsets(0, 20, 24, 20));
			var layout = new ObserverHudButtonsLayout(screen, true);
			foreach (var button in new[] { layout.Options, layout.Information })
			{
				Assert.That(button.Height / screen.LogicalPerPoint, Is.GreaterThanOrEqualTo(44));
				Assert.That(button.Top, Is.GreaterThan(screen.SafeBounds.Top + screen.SafeBounds.Height / 2));
				Assert.That(button.Left, Is.GreaterThanOrEqualTo(screen.SafeBounds.Left));
				Assert.That(button.Right, Is.LessThanOrEqualTo(screen.SafeBounds.Right));
				Assert.That(button.Bottom, Is.LessThanOrEqualTo(screen.SafeBounds.Bottom));
			}
			Assert.That(layout.Options.Right, Is.LessThan(layout.Information.Left));
			Assert.That(layout.Options.Top, Is.EqualTo(layout.Information.Top));
			Assert.That(screen.SafeBounds.Right - layout.Information.Right, Is.InRange(0, screen.LogicalPoints(12)));
			Assert.That(screen.SafeBounds.Bottom - layout.Information.Bottom, Is.InRange(0, screen.LogicalPoints(12)));
		}

		[TestCase(375, 55)]
		[TestCase(320, 103)]
		public void ShortObserverScreensKeepRadarAndReplayControlsAboveFooter(int height, int controlsHeight)
		{
			var screen = new IosScreenSnapshot(new Size(568, height), new Size(568, height), default);
			var layout = new ObserverHudButtonsLayout(screen, true, controlsHeight);
			Assert.That(layout.Radar.Bottom, Is.LessThan(layout.ObserverControls.Top));
			Assert.That(layout.ObserverControls.Bottom, Is.LessThan(layout.Options.Top));
			Assert.That(layout.ObserverControls.Height, Is.EqualTo(controlsHeight));
			Assert.That(layout.Radar.Height, Is.EqualTo(layout.Radar.Width));
			Assert.That(layout.Radar.Top, Is.GreaterThanOrEqualTo(screen.SafeBounds.Top));
		}

		[Test]
		public void DesktopObserverButtonsUseDesktopScaleAtBottomRight()
		{
			var screen = new IosScreenSnapshot(new Size(1440, 900), new Size(1440, 900), default);
			var layout = new ObserverHudButtonsLayout(screen, false);
			Assert.That(layout.Options.Height, Is.InRange(32, 40));
			Assert.That(layout.Information.Height, Is.EqualTo(layout.Options.Height));
			Assert.That(layout.Information.Right, Is.GreaterThan(1400));
			Assert.That(layout.Information.Bottom, Is.GreaterThan(860));
			Assert.That(layout.Options.Right, Is.LessThan(layout.Information.Left));
		}
	}
}
