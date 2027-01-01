using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public class MapSearchTest
	{
		[TestCase("拯救行动", "全民拯救行动", true)]
		[TestCase("拯救行动", "qmzjxd", true)]
		[TestCase("全民拯救行动", "zjxd", true)]
		[TestCase("全民拯救行动", "QMZJXD", true)]
		[TestCase("全民拯救行动", "全民拯救行动", true)]
		[TestCase("全民拯救行动", "救援", false)]
		[TestCase("Rescue Operation", "rescue", true)]
		public void MatchesNamesAndPinyinInitials(string name, string search, bool expected)
			=> Assert.That(MapSearch.Matches(name, search), Is.EqualTo(expected));
	}
}
