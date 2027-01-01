using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class AboutPanelLayoutTest
	{
		[TestCase(667, 320)]
		[TestCase(844, 390)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void TacticalArtworkPreservesPortraitAndLeavesTextAndActionsClear(int width, int height)
		{
			var size = new Size(width, height);
			var layout = new AboutPanelLayout(new IosScreenSnapshot(size, size, default), true);
			Assert.That(layout.Hero.Width, Is.GreaterThan(0));
			Assert.That(layout.Hero.Right, Is.LessThan(layout.Scroll.X));
			Assert.That(layout.Hero.Y, Is.GreaterThanOrEqualTo(layout.Scroll.Y));
			Assert.That(layout.Hero.Bottom, Is.LessThanOrEqualTo(layout.Scroll.Bottom));
			Assert.That(layout.Hero.Height * 4, Is.InRange(layout.Hero.Width * 5 - 4, layout.Hero.Width * 5));
			Assert.That(layout.Scroll.Width, Is.GreaterThan(200));
			Assert.That(layout.Hero.Bottom, Is.LessThan(layout.Website.Y));
		}

		[TestCase(667, 320)]
		[TestCase(812, 375)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		[TestCase(2560, 1440)]
		public void FullscreenAboutKeepsContentAndFixedActionsSeparate(int width, int height)
		{
			var size = new Size(width, height);
			var layout = new AboutPanelLayout(new IosScreenSnapshot(size, size, default));
			Assert.That(layout.Title.Bottom, Is.LessThan(layout.Scroll.Y));
			Assert.That(layout.Scroll.Bottom, Is.LessThan(layout.Website.Y));
			Assert.That(layout.Website.Right, Is.LessThan(layout.Back.X));
			Assert.That(layout.Back.Bottom, Is.LessThan(height));
			var screen = new IosScreenSnapshot(size, size, default);
			var requiredBottomClearance = screen.LogicalPoints(screen.IsCompactPhone ? 32 : 24);
			Assert.That(height - layout.Back.Bottom, Is.GreaterThanOrEqualTo(requiredBottomClearance));
			Assert.That(layout.Back.Height, Is.GreaterThanOrEqualTo(56));
			Assert.That(layout.Scroll.Height, Is.GreaterThan(40));
			Assert.That(layout.Scroll.Width, Is.LessThanOrEqualTo(1120));
		}
	}
}
