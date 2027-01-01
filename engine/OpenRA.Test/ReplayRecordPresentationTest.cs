using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
namespace OpenRA.Test
{
	[TestFixture]
	public class ReplayRecordPresentationTest
	{
		static GameInformation Sample()
		{
			var info = new GameInformation { MapTitle = "冰天雪地" };
			info.Players.Add(new GameInformation.Player { Name = "Alice", Team = 1 });
			info.Players.Add(new GameInformation.Player { Name = "Bob", Team = 1 });
			info.Players.Add(new GameInformation.Player { Name = "Carol", Team = 2 });
			return info;
		}
		[Test]
		public void MatchupKeepsAlliesTogether() => Assert.That(ReplayRecordPresentation.Matchup(Sample(), p => p.Name), Is.EqualTo("Alice、Bob  vs  Carol"));
		[Test]
		public void UnteamedPlayersAreOpponents()
		{
			var info = Sample();
			foreach (var p in info.Players) p.Team = 0;
			Assert.That(ReplayRecordPresentation.Matchup(info, p => p.Name), Is.EqualTo("Alice  vs  Bob  vs  Carol"));
		}
		[Test]
		public void SearchAcceptsLocalizedAndOriginalMapNames()
		{
			var info = Sample(); info.MapTitle = "all01t";
			Assert.That(ReplayRecordPresentation.Matches("孤独", info, "record", p => p.Name, "孤独守卫"), Is.True);
			Assert.That(ReplayRecordPresentation.Matches("all01t", info, "record", p => p.Name, "孤独守卫"), Is.True);
		}
		[TestCase("冰天 alice", true)]
		[TestCase("决赛", true)]
		[TestCase("alice missing", false)]
		[TestCase("", true)]
		public void SearchMatchesMapPlayersAndRenamedRecord(string query, bool expected) =>
			Assert.That(ReplayRecordPresentation.Matches(query, Sample(), "周末决赛", p => p.Name), Is.EqualTo(expected));
	}
}
