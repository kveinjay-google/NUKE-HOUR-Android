using System.IO;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class LobbyDifficultyGridTest
	{
		[TestCase(1366, 1024, 7, 4)]
		[TestCase(844, 390, 7, 4)]
		[TestCase(320, 568, 7, 2)]
		[TestCase(844, 390, 40, 4)]
		public void DifficultyCellsFitSafeBoundsAndKeepTouchSize(int width, int height, int count, int columns)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var grid = new LobbyRosterPickerLayout(screen, count, false, difficultyGrid: true);
			Assert.That(grid.Columns, Is.EqualTo(columns));
			Assert.That(grid.Width, Is.LessThanOrEqualTo(screen.SafeBounds.Width));
			Assert.That(grid.Height, Is.LessThanOrEqualTo(screen.SafeBounds.Height));
			Assert.That(grid.CellHeight / screen.LogicalPerPoint, Is.GreaterThanOrEqualTo(48));
			Assert.That(grid.Rows * grid.Columns, Is.GreaterThanOrEqualTo(count));
			Assert.That(grid.NeedsScrolling, Is.EqualTo(grid.ContentHeight > grid.Height));
		}

		[Test]
		public void SlotDifficultyPickerUsesTheCenteredDetailsDialog()
		{
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "ios")))
				root = root.Parent;
			Assert.That(root, Is.Not.Null);
			var source = File.ReadAllText(Path.Combine(root.FullName,
				"engine/OpenRA.Mods.Common/Widgets/Logic/Lobby/LobbyUtils.cs"));
			var start = source.IndexOf("public static void ShowSlotDropDown(");
			var end = source.IndexOf("public static void ShowPlayerActionDropDown(", start);
			var slotPicker = source.Substring(start, end - start);
			Assert.That(slotPicker, Does.Contain("AiDifficultyPicker.Show"));
			Assert.That(slotPicker, Does.Contain("var choices = bots.Select"),
				"Slot state belongs on the configuration page.");
		}
	}
}
