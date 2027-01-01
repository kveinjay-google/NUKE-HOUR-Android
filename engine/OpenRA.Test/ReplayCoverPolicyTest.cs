using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
namespace OpenRA.Test
{
	[TestFixture]
	public class ReplayCoverPolicyTest
	{
		[TestCase("SNOW", "", "snow")]
		[TestCase("DESERT", "", "desert")]
		[TestCase("NEWURBAN", "", "city")]
		[TestCase("TEMPERATE", "", "grass")]
		[TestCase("TEMPERATE", "海岛争霸", "island")]
		[TestCase(null, null, "generic")]
		[TestCase("UNKNOWN", "任意地图", "generic")]
		[TestCase("snow", "island", "snow")]
		public void SelectsOnlyFixedCovers(string tileset, string title, string expected)
		{
			Assert.That(ReplayCoverPolicy.Select(tileset, title), Is.EqualTo(expected));
		}
	}
}
