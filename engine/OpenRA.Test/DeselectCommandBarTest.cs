using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Widgets;
namespace OpenRA.Test
{
	[TestFixture]
	public class DeselectCommandBarTest
	{
		[Test]
		public void DeselectIsDefaultAndMigratesToRightWithoutDuplicates()
		{
			Assert.That(CommandBarCatalog.DefaultVisibleIds().Last(), Is.EqualTo("DESELECT"));
			var migrated = CommandBarLayoutPolicy.NormalizeVisibleOrder(new[] { "STOP", "CYCLE_BASE" }, true, 11).ToArray();
			Assert.That(migrated.Last(), Is.EqualTo("DESELECT"));
			Assert.That(CommandBarLayoutPolicy.NormalizeVisibleOrder(migrated, true, 11).Count(id => id == "DESELECT"), Is.EqualTo(1));
		}
	}
}
