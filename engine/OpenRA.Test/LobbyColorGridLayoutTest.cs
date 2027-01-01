using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
namespace OpenRA.Test
{
	[TestFixture]
	public class LobbyColorGridLayoutTest
	{
		[TestCase(1560, 720, 932, 430)]
		[TestCase(1366, 1024, 1366, 1024)]
		[TestCase(844, 390, 844, 390)]
		public void GridMatchesFactionWidthAndKeepsNineTouchTargetsInside(int w, int h, int nw, int nh)
		{
			var screen = new IosScreenSnapshot(new Size(w, h), new Size(nw, nh), default);
			var layout = new LobbyColorGridLayout(screen);
			Assert.That(layout.Width, Is.EqualTo(new LobbyRosterPickerLayout(screen, 10, true).Width));
			Assert.That(layout.Height, Is.LessThanOrEqualTo(screen.SafeBounds.Height));
			for (var i = 0; i < 9; i++)
			{
				var cell = layout.Cell(i);
				Assert.That(cell.Width / screen.LogicalPerPoint, Is.GreaterThanOrEqualTo(48));
				Assert.That(cell.Height / screen.LogicalPerPoint, Is.GreaterThanOrEqualTo(48));
				Assert.That(new Rectangle(0, 0, layout.Width, layout.Height).Contains(cell.ToRectangle()), Is.True);
			}
		}
	}
}
