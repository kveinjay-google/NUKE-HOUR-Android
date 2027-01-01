// Copyright 2026 Nuke Hour contributors. GPL-3.0-or-later.
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class ReconnectPanelLayoutTest
	{
		[TestCase(568, 320, 568, 320)]
		[TestCase(1624, 750, 812, 375)]
		[TestCase(2360, 1640, 1180, 820)]
		[TestCase(1440, 900, 1440, 900)]
		public void RecoveryContentHasSeparatePaddedRegions(int width, int height, int pointsWidth, int pointsHeight)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(pointsWidth, pointsHeight), default);
			var layout = new ReconnectPanelLayout(screen);
			Assert.That(layout.Panel.X, Is.GreaterThanOrEqualTo(screen.SafeBounds.X));
			Assert.That(layout.Panel.Right, Is.LessThanOrEqualTo(screen.SafeBounds.Right));
			Assert.That(layout.Panel.Y, Is.GreaterThanOrEqualTo(screen.SafeBounds.Y));
			Assert.That(layout.Panel.Bottom, Is.LessThanOrEqualTo(screen.SafeBounds.Bottom));
			Assert.That(layout.Title.Bottom, Is.LessThan(layout.Emblem.Y));
			Assert.That(layout.Emblem.Bottom, Is.LessThan(layout.Status.Y));
			Assert.That(layout.Status.Bottom, Is.LessThan(layout.Help.Y));
			Assert.That(layout.Help.Bottom, Is.LessThan(layout.Panel.Height));
			Assert.That(layout.Emblem.X * 2 + layout.Emblem.Width, Is.EqualTo(layout.Panel.Width).Within(1));
			Assert.That(layout.Status.Width, Is.GreaterThan(screen.LogicalPoints(280)));
		}
	}
}
