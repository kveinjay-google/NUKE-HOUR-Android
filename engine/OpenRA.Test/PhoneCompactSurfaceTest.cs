using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class PhoneCompactSurfaceTest
	{
		[TestCase(956, 440, 956, 440, 62, 62, 21)]
		[TestCase(1558, 720, 844, 390, 59, 0, 21)]
		[TestCase(1558, 720, 844, 390, 0, 59, 21)]
		[TestCase(2436, 1125, 812, 375, 44, 44, 21)]
		[TestCase(844, 390, 844, 390, 59, 0, 34)]
		[TestCase(667, 375, 667, 375, 0, 0, 0)]
		public void PhoneMenusKeepWallpaperFullBleedAndActionsInsideSafeArea(
			int width, int height, int nativeWidth, int nativeHeight, int left, int right, int bottom)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(nativeWidth, nativeHeight),
				new IosSafeAreaInsets(left, 0, right, bottom));
			var safe = screen.SafeBounds;
			var viewport = new Rectangle(0, 0, width, height);
			var policy = IosMenuLayoutPolicy.Create(true, screen);
			var home = IosMainMenuLayout.Create(policy);
			Assert.That(home.Panel.ToRectangle(), Is.EqualTo(viewport));
			foreach (var control in home.Controls)
				Assert.That(safe.Contains(control.ToRectangle()), Is.True);
			Assert.That(home.Controls[2].Bottom, Is.LessThanOrEqualTo(home.Controls[3].Top));

			foreach (var theme in new[] { MenuThemeMode.SovietMetal, MenuThemeMode.TacticalRounded })
			{
				var settings = IosSettingsLayout.ForSnapshot(true, screen, theme);
				Assert.That(settings.Window, Is.EqualTo(viewport));
				foreach (var box in new[] { settings.NavigationFrame, settings.ContentFrame, settings.ContentBody, settings.Reset, settings.Back })
					Assert.That(safe.Contains(box), Is.True);
				for (var tab = 0; tab < 6; tab++)
					Assert.That(safe.Contains(settings.TabBounds(tab)), Is.True);
				Assert.That(settings.Back.Bottom, Is.LessThanOrEqualTo(safe.Bottom - screen.LogicalPoints(2)));
				Assert.That(settings.Content.Bottom, Is.LessThanOrEqualTo(settings.Footer.Top));
			}

			var commands = new IngameCommandLayout(screen);
			foreach (var box in new[] { commands.Header, commands.Navigation, commands.Information, commands.Content })
				Assert.That(safe.Contains(box.ToRectangle()), Is.True);
		}

		[TestCase(844, 390, 59, 0)]
		[TestCase(844, 390, 0, 59)]
		[TestCase(956, 440, 62, 62)]
		[TestCase(951, 669, 0, 0)]
		public void PhoneConfigurationUsesSafeScreenExactlyOnceInsideAnOffsetPoster(
			int width, int height, int left, int right)
		{
			var screen = new IosScreenSnapshot(new Size(2 * width, 2 * height), new Size(width, height),
				new IosSafeAreaInsets(left, 0, right, 21));
			var poster = MultiplayerScreenLayout.PhoneSurfaceBounds(screen, screen.LogicalPoints(28));
			var local = new WidgetBounds(0, 0, poster.Width, poster.Height);
			var origin = new int2(poster.X, poster.Y);
			var root = MultiplayerScreenLayout.ConfigurationBounds(screen, true, local, origin);
			var safe = screen.SafeBounds;
			Assert.That(new Rectangle(root.X + origin.X, root.Y + origin.Y, root.Width, root.Height), Is.EqualTo(safe));
			var layout = new LobbyConfigurationLayout(root.Width, root.Height, screen.IsCompactPhone,
				LobbyConfigurationLayout.IsExpandedPhone(screen, true));
			var bounds = new Rectangle(0, 0, safe.Width, safe.Height);
			Assert.That(layout.Box.ToRectangle(), Is.EqualTo(bounds));
			for (var i = 0; i < 4; i++)
				Assert.That(bounds.Contains(layout.Panel(i).ToRectangle()), Is.True);
			for (var i = 0; i < 3; i++)
				Assert.That(bounds.Contains(layout.FooterAction(i).ToRectangle()), Is.True);
			Assert.That(MultiplayerScreenLayout.ConfigurationBounds(screen, false, local, origin), Is.EqualTo(local));
		}

		[TestCase(956, 440, true)]
		[TestCase(1180, 820, false)]
		public void CompactContentExpandsOnlyPhoneSafeArea(int width, int height, bool phone)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var compact = MultiplayerScreenLayout.ContentBounds(screen, compactPhone: true, phoneFrameInset: 2);
			var original = MultiplayerScreenLayout.ContentBounds(screen);
			Assert.That(compact.X, Is.EqualTo(phone ? 2 : original.X));
			Assert.That(compact.Width, Is.EqualTo(phone ? width - 4 : original.Width));
			if (!phone)
				Assert.That(MultiplayerScreenLayout.ConfigurationBounds(screen, true, compact, new int2(0, 0)), Is.EqualTo(compact));
		}
	}
}
