using NUnit.Framework;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SpecialThanksLayoutTest
	{
		[Test]
		public void DesktopStaysDesktopAtUltrawideAspect()
		{
			var size = new Size(3440, 1440);
			var snapshot = new IosScreenSnapshot(size, size, default);
			Assert.That(SpecialThanksPanelWidget.ProfileFor(false, snapshot), Is.EqualTo("desktop"));
		}

		[TestCase(932, 430, "phone")]
		[TestCase(1194, 834, "tablet")]
		public void IosUsesNativeDeviceClass(int width, int height, string expected)
		{
			var size = new Size(width, height);
			var snapshot = new IosScreenSnapshot(size, size, default);
			Assert.That(SpecialThanksPanelWidget.ProfileFor(true, snapshot), Is.EqualTo(expected));
		}

		[TestCase(60)]
		[TestCase(120)]
		[TestCase(240)]
		public void AutomaticRollRetainsSubpixelMovementAtEveryRefreshRate(int fps)
		{
			var offset = 0d;
			for (var frame = 0; frame < fps; frame++)
				offset = SupporterRollMetrics.Advance(offset, 10, 320, 1d / fps);
			Assert.That(offset, Is.EqualTo(18).Within(.00001));
		}

		[TestCase(1)]
		[TestCase(2)]
		[TestCase(3)]
		[TestCase(4)]
		[TestCase(10)]
		public void HonorRollContainsEachRowOnlyOnce(int count)
		{
			Assert.That(SupporterRollMetrics.RepeatedRowCount(count), Is.EqualTo(count));
		}

		[Test]
		public void EmptyAndCollapsedRollsStayStill()
		{
			Assert.That(SupporterRollMetrics.RepeatedRowCount(0), Is.Zero);
			Assert.That(SupporterRollMetrics.Advance(30, 0, 320, 1), Is.Zero);
			Assert.That(SupporterRollMetrics.Advance(30, 10, 0, 1), Is.Zero);
		}

		[Test]
		public void ResizePreservesTheVisibleSupporterAndFractionalRow()
		{
			Assert.That(SupporterRollMetrics.ResizeOffset(125.5, 320, 640, 10), Is.EqualTo(125.5));
			Assert.That(SupporterRollMetrics.ResizeOffset(125.5, 320, 320, 10), Is.EqualTo(125.5));
			Assert.That(SupporterRollMetrics.WrapOffset(-1, 10, 320), Is.EqualTo(639));
			Assert.That(SupporterRollMetrics.WrapOffset(double.NaN, 10, 320), Is.Zero);
		}

		[Test]
		public void UnlaidOutArtworkHasNoDrawableRoll()
		{
			Assert.That(SpecialThanksPanelWidget.SupporterRollBoundsFor("phone", new Size(0, 0)),
				Is.EqualTo(Rectangle.Empty));
			Assert.That(SpecialThanksPanelWidget.MapRegion(new Size(0, 0), new Size(932, 430), .31, .3, .38, .2),
				Is.EqualTo(Rectangle.Empty));
		}

		[TestCase(1484, 1060, 1180, 820)]
		[TestCase(1484, 1060, 2732, 2048)]
		[TestCase(1672, 941, 1920, 1080)]
		[TestCase(1848, 851, 2868, 1320)]
		public void ClothRemainsCenteredAndInsideViewport(int sw, int sh, int tw, int th)
		{
			var rect = SpecialThanksPanelWidget.MapRegion(new Size(sw, sh), new Size(tw, th), .31, .31, .38, .18);
			Assert.That(new Rectangle(0, 0, tw, th).Contains(rect), Is.True);
			Assert.That(System.Math.Abs(rect.Left + rect.Right - tw), Is.LessThanOrEqualTo(2));
		}

		[TestCase("phone", 932, 430)]
		[TestCase("tablet", 1180, 820)]
		[TestCase("tablet", 1366, 1024)]
		[TestCase("desktop", 1920, 1080)]
		[TestCase("desktop", 3440, 1440)]
		public void HonorWallUsesTheScreenAndKeepsActionsClear(string profile, int width, int height)
		{
			var size = new Size(width, height);
			var screen = new Rectangle(0, 0, width, height);
			var roll = SpecialThanksPanelWidget.SupporterRollBoundsFor(profile, size);
			var title = SpecialThanksPanelWidget.TitleBoundsFor(profile, size);
			Assert.That(roll.Width, Is.GreaterThan(width * .85));
			Assert.That(roll.Height, Is.GreaterThan(height * .5));
			Assert.That(screen.Contains(roll), Is.True);
			Assert.That(title.Bottom, Is.LessThan(roll.Top));
			if (profile == "tablet") Assert.That(SupporterRollMetrics.VisibleRows(roll.Height), Is.GreaterThanOrEqualTo(9));
			for (var i = 0; i < 3; i++)
			{
				var button = SpecialThanksPanelWidget.ActionButtonBoundsFor(profile, size, i);
				Assert.That(screen.Contains(button), Is.True);
				Assert.That(button.Top, Is.GreaterThan(roll.Bottom + 24));
				Assert.That(button.Height, Is.GreaterThanOrEqualTo(48));
				if (i > 0) Assert.That(button.Left, Is.GreaterThan(SpecialThanksPanelWidget.ActionButtonBoundsFor(profile, size, i - 1).Right));
			}
		}
	}
}
