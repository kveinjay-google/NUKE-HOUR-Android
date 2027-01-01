#region Copyright & License Information
/*
 * This file is part of OpenRA, which is free software. It is made
 * available under the terms of the GNU General Public License, version 3
 * or any later version. For more information, see COPYING.
 */
#endregion

using System.Collections.Generic;
using NUnit.Framework;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SovietHomeLayoutTest
	{
		[TestCase(568, 320, 0, 0, 0, 1, true)]
		[TestCase(667, 375, 0, 0, 0, 2, true)]
		[TestCase(812, 375, 44, 44, 21, 2, true)]
		[TestCase(852, 393, 59, 0, 21, 3, true)]
		[TestCase(852, 393, 0, 59, 21, 3, true)]
		[TestCase(932, 430, 59, 59, 21, 1, true)]
		[TestCase(1024, 768, 0, 0, 20, 1, true)]
		[TestCase(1180, 820, 0, 0, 20, 2, true)]
		[TestCase(1366, 1024, 0, 0, 0, 1, true)]
		[TestCase(1024, 576, 0, 0, 0, 1, false)]
		[TestCase(1440, 900, 0, 0, 0, 1, false)]
		[TestCase(3440, 1440, 0, 0, 0, 1, false)]
		public void AllControlsHaveDistinctSafeHitRegions(int width, int height, int left, int right, int bottom, int scale, bool touch)
		{
			var screen = new IosScreenSnapshot(new Size(width * scale, height * scale),
				new Size(width, height), new IosSafeAreaInsets(left, 0, right, bottom));
			var layout = new SovietHomeLayout(screen, touch);
			var buttons = new List<WidgetBounds>(layout.Routes);
			buttons.AddRange(layout.Footer);
			buttons.AddRange(new[] { layout.Audio, layout.Language, layout.Previous, layout.Next });
			if (!touch)
				buttons.Add(layout.Exit);
			else
				Assert.That(layout.Exit.Width, Is.Zero);

			Assert.That(layout.Routes.Length, Is.EqualTo(4));
			foreach (var route in layout.Routes)
				Assert.That(route.Height, Is.GreaterThanOrEqualTo(touch ? screen.LogicalPoints(48) : 40));
			if (touch && height >= 768)
			{
				Assert.That(layout.Routes[0].Top - layout.Brand.Bottom, Is.GreaterThanOrEqualTo(screen.SafeBounds.Height / 16));
				Assert.That(layout.Footer[0].Top - layout.Routes[3].Bottom, Is.GreaterThanOrEqualTo(screen.SafeBounds.Height / 10));
			}
			Assert.That(layout.Footer.Length, Is.EqualTo(4));
			var safe = screen.SafeBounds;
			var minHeight = touch && height <= 320 ? 36 * scale : touch ? 42 * scale : 36;
			for (var i = 0; i < buttons.Count; i++)
			{
				var box = buttons[i].ToRectangle();
				Assert.That(box.Left, Is.GreaterThanOrEqualTo(safe.Left));
				Assert.That(box.Top, Is.GreaterThanOrEqualTo(safe.Top));
				Assert.That(box.Right, Is.LessThanOrEqualTo(safe.Right));
				Assert.That(box.Bottom, Is.LessThanOrEqualTo(safe.Bottom));
				Assert.That(box.Width, Is.GreaterThanOrEqualTo(minHeight));
				Assert.That(box.Height, Is.GreaterThanOrEqualTo(minHeight));
				Assert.That(box.IntersectsWith(layout.Brand.ToRectangle()), Is.False);
				Assert.That(box.IntersectsWith(layout.SceneTitle.ToRectangle()), Is.False);
				for (var j = i + 1; j < buttons.Count; j++)
					Assert.That(box.IntersectsWith(buttons[j].ToRectangle()), Is.False, $"Controls {i}, {j}");
			}
		}

		[Test]
		public void BothSceneArrowsWrapAcrossTheThreeWallpapers()
		{
			Assert.That(SovietHomeWidget.StepScene(0, false), Is.EqualTo(2));
			Assert.That(SovietHomeWidget.StepScene(2, true), Is.Zero);
			for (var i = 0; i < 3; i++)
				Assert.That(SovietHomeWidget.StepScene(SovietHomeWidget.StepScene(i, true), false), Is.EqualTo(i));
		}
	}
}
