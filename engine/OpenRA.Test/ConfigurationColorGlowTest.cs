using System;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class ConfigurationColorGlowTest
	{
		[TestCase(32, 42)]
		[TestCase(54, 40)]
		[TestCase(80, 80)]
		[TestCase(104, 116)]
		public void SelectionReboundsInsideTheOriginalCell(int width, int height)
		{
			var target = new Rectangle(9, 13, width, height);
			var size = Math.Min(width, height);
			var idle = ColorSwatchButtonWidget.ConfigurationFrame(size, -1);
			var peak = ColorSwatchButtonWidget.ConfigurationFrame(size, 160);
			var rebound = ColorSwatchButtonWidget.ConfigurationFrame(size, 290);
			var settled = ColorSwatchButtonWidget.ConfigurationFrame(size, 390);
			Assert.That(idle.Glow, Is.Zero);
			Assert.That(peak.Inset, Is.LessThan(settled.Inset));
			Assert.That(rebound.Inset, Is.GreaterThan(settled.Inset));
			Assert.That(settled.Inset, Is.LessThan(idle.Inset));

			for (var ms = 0; ms <= 390; ms += 10)
			{
				var frame = ColorSwatchButtonWidget.ConfigurationFrame(size, ms);
				var bounds = ColorSwatchButtonWidget.CircleBounds(target, frame.Inset);
				Assert.That(frame.Inset, Is.GreaterThan(0));
				Assert.That(bounds.Width, Is.InRange(1, size));
				Assert.That(bounds.Height, Is.EqualTo(bounds.Width));
				Assert.That(Math.Abs(target.X * 2 + width - bounds.X * 2 - bounds.Width), Is.LessThanOrEqualTo(1));
				Assert.That(Math.Abs(target.Y * 2 + height - bounds.Y * 2 - bounds.Height), Is.LessThanOrEqualTo(1));
			}
		}

		[Test]
		public void EveryPhoneAndTabletDiameterHasAVisibleRebound()
		{
			for (var size = 20; size <= 130; size++)
			{
				var peak = ColorSwatchButtonWidget.ConfigurationFrame(size, 160).Inset;
				var rebound = ColorSwatchButtonWidget.ConfigurationFrame(size, 290).Inset;
				var settled = ColorSwatchButtonWidget.ConfigurationFrame(size, 390).Inset;
				Assert.That(peak, Is.GreaterThan(0), $"Peak exceeds the {size}px cell.");
				Assert.That(settled - peak, Is.GreaterThanOrEqualTo(1), $"Missing overshoot at {size}px.");
				Assert.That(rebound - settled, Is.GreaterThanOrEqualTo(1), $"Missing rebound at {size}px.");
			}
		}

		[Test]
		public void SettledSelectionOnlyPulsesLightAndNeverFadesOut()
		{
			var dim = ColorSwatchButtonWidget.ConfigurationFrame(48, 1275);
			var bright = ColorSwatchButtonWidget.ConfigurationFrame(48, 2550);
			Assert.That(dim.Inset, Is.EqualTo(bright.Inset));
			Assert.That(dim.Glow, Is.GreaterThan(0));
			Assert.That(bright.Glow, Is.InRange(dim.Glow + 1, 255));
			Assert.That(ColorSwatchButtonWidget.ConfigurationFrame(48, 5100), Is.EqualTo(bright));
		}
	}
}
