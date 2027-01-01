// Copyright (c) NUKE HOUR contributors. Licensed under GPL-3.0-or-later.
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SovietFrontEndTest
	{
		[TestCase("nh-tab", "Tab")]
		[TestCase("soviet-console-primary", "Primary")]
		[TestCase("soviet-console-card", "Row")]
		[TestCase("lobby-metal-control", "Row")]
		[TestCase("cc-gamesave-control-gallery-action", "Row")]
		[TestCase("settings-v2-panel", "Panel")]
		[TestCase("nh-front-inner", "Scene")]
		[TestCase("soviet-console-header", "Header")]
		[TestCase("settings-approved-slider-fill", "Fill")]
		[TestCase("tactical-theme-cc-mp-control", "Original")]
		[TestCase("flags-hd", "Original")]
		[TestCase("joystick", "Original")]
		[TestCase("production-icon", "Original")]
		[TestCase("soviet-console-header-detail", "Original")]
		public void VariantsKeepTheirRole(string key, string expected)
		{
			foreach (var selector in new[] { "", "-highlighted" })
				foreach (var state in new[] { "", "-hover", "-pressed", "-focused", "-disabled" })
					Assert.That(SovietFrontEnd.Resolve(key + selector + state).ToString(), Is.EqualTo(expected));
		}

		[TestCase(568, 320)]
		[TestCase(812, 375)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void BrowserModeButtonsAndTitleStaySeparate(int width, int height)
		{
			var policy = IosMenuLayoutPolicy.Create(true, width, height);
			var layout = IosMultiplayerBrowserLayout.Create(width, height, policy, true);
			var top = layout.SovietHeader(policy);
			Assert.That(top.Title.Width, Is.GreaterThanOrEqualTo(3 * policy.MinimumTarget));
			Assert.That(top.Local.Width, Is.GreaterThanOrEqualTo(policy.MinimumTarget));
			Assert.That(top.Online.Width, Is.EqualTo(top.Local.Width));
			Assert.That(top.Title.Right + policy.Gap, Is.EqualTo(top.Local.Left));
			Assert.That(top.Local.Right + policy.Gap, Is.EqualTo(top.Online.Left));
			Assert.That(top.Online.Right, Is.EqualTo(width));
			Assert.That(top.Local.Bottom, Is.LessThan(layout.Table.Y));
		}
	}
}
