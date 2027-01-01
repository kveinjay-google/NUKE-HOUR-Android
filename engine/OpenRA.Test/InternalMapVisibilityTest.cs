using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public class InternalMapVisibilityTest
	{
		[TestCase("NUKE HOUR Crates Lab")]
		[TestCase("NUKE HOUR Infantry Lab")]
		[TestCase("NUKE HOUR Vehicles Lab")]
		[TestCase("NUKE HOUR Hidden Heroes Test Field")]
		public void HidesOnlyKnownInternalMaps(string title)
		{
			Assert.That(MapChooserLogic.IsInternalTestMap(title, "NUKE HOUR"), Is.True);
			Assert.That(MapChooserLogic.IsInternalTestMap(title, "Another author"), Is.False);
		}

		[Test]
		public void PreservesOtherMaps()
		{
			Assert.That(MapChooserLogic.IsInternalTestMap("NUKE HOUR Starter Battlefield", "NUKE HOUR"), Is.False);
			Assert.That(MapChooserLogic.IsInternalTestMap(null, "NUKE HOUR"), Is.False);
		}
	}
}
