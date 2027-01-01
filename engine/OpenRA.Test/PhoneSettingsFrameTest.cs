using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class PhoneSettingsFrameTest
	{
		[TestCase(844, 390)]
		[TestCase(956, 440)]
		public void PhoneCommandTitleAndNavigationStayWithinSharedFrame(int width, int height)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var layout = new IngameCommandLayout(screen, touch: true);
			Assert.That(layout.Header.Height, Is.EqualTo(screen.LogicalPoints(44)));
			Assert.That(layout.Navigation.Y, Is.GreaterThan(layout.Header.Bottom));
			Assert.That(layout.Information.Y, Is.GreaterThan(layout.Header.Bottom));
			var frame = MultiplayerScreenLayout.ContentBounds(screen, compactPhone: true);
			var inset = screen.LogicalPoints(12);
			Assert.That(layout.Content, Is.EqualTo(new OpenRA.Widgets.WidgetBounds(frame.X + inset, frame.Y + inset,
				frame.Width - 2 * inset, frame.Height - 2 * inset)));
			Assert.That(layout.Content.Y, Is.GreaterThanOrEqualTo(screen.LogicalPoints(20)));
		}
	}
}
