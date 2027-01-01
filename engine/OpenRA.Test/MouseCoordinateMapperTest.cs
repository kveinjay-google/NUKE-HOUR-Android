#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using NUnit.Framework;
using OpenRA.Platforms.Default;

namespace OpenRA.Test
{
	[TestFixture]
	public class MouseCoordinateMapperTest
	{
		[TestCase(PlatformType.iOS, 2f, 2f, 400, 240, 400, 240)]
		[TestCase(PlatformType.iOS, 3f, 3f, 400, 240, 400, 240)]
		[TestCase(PlatformType.iOS, 2f, 4f, 400, 240, 200, 120)]
		[TestCase(PlatformType.iOS, 3f, 1.5f, 400, 240, 800, 480)]
		[TestCase(PlatformType.OSX, 2f, 2f, 400, 240, 400, 240)]
		[TestCase(PlatformType.OSX, 2f, 4f, 400, 240, 200, 120)]
		[TestCase(PlatformType.Windows, 2f, 2f, 400, 240, 200, 120)]
		[TestCase(PlatformType.Linux, 1f, 1f, 400, 240, 400, 240)]
		[TestCase(PlatformType.iOS, 2f, 4f, 0, -1, 0, -1)]
		[TestCase(PlatformType.iOS, 2f, 4f, -1, 1, -1, 1)]
		public void ConvertsEachAxisInItsOwnCoordinateSpace(PlatformType platform, float native, float effective,
			int x, int y, int expectedX, int expectedY)
		{
			Assert.That(MouseCoordinateMapper.ToEffective(platform, new int2(x, y), native, effective),
				Is.EqualTo(new int2(expectedX, expectedY)));
		}

		[TestCase(2f, 1f)]
		[TestCase(3f, 1f)]
		[TestCase(2f, 2f)]
		public void RetinaMouseMatchesTouchAcrossWholeWindow(float retina, float uiScale)
		{
			// Far-edge samples catch Retina scaling errors that grow away from the origin.
			foreach (var point in new[] { new int2(0, 0), new int2(200, 150), new int2(1000, 700) })
			{
				var mouse = MouseCoordinateMapper.ToEffective(PlatformType.iOS, point, retina, retina * uiScale);
				Assert.That(mouse, Is.EqualTo(new int2((int)(point.X / uiScale), (int)(point.Y / uiScale))));
			}
		}

		[TestCase(2f, 1f)]
		[TestCase(3f, 1f)]
		[TestCase(2f, 1.5f)]
		public void DragEndpointsAgreeWithNormalizedTouchAndRenderedPosition(float retina, float uiScale)
		{
			var start = MouseCoordinateMapper.ToEffective(PlatformType.iOS, new int2(200, 150), retina, retina * uiScale);
			var end = MouseCoordinateMapper.ToEffective(PlatformType.iOS, new int2(800, 600), retina, retina * uiScale);
			Assert.That(start, Is.EqualTo(new int2((int)System.Math.Round(200 / uiScale), (int)System.Math.Round(150 / uiScale))));
			Assert.That(end, Is.EqualTo(new int2((int)System.Math.Round(800 / uiScale), (int)System.Math.Round(600 / uiScale))));
		}
	}
}
