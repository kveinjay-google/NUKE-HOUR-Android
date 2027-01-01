using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public class MatchRatingTest
	{
		[TestCase(800,24,1,758)]
		[TestCase(390,44,2,326)]
		[TestCase(40,44,2,1)]
		public void ResultValuesStayInsideScrollableContent(int width,int scrollbar,int border,int expected) =>
			Assert.That(MatchRating.ContentWidth(width,scrollbar,border),Is.EqualTo(expected));

		[TestCase(false, false, false)]
		[TestCase(false, true, true)]
		[TestCase(true, false, true)]
		public void LiveStatisticsNeverExposeOpponents(bool finished, bool local, bool expected) =>
			Assert.That(MatchRating.CanShowPlayer(finished, local), Is.EqualTo(expected));

		[TestCase(0, 0, 100, 0)]
		[TestCase(-1, 10, 100, 0)]
		[TestCase(5, 10, 100, 50)]
		[TestCase(20, 10, 100, 100)]
		[TestCase(int.MaxValue, int.MaxValue, 1000, 1000)]
		public void ChartWidthsAreBoundedAndOverflowSafe(int value, int maximum, int width, int expected) =>
			Assert.That(MatchRating.ChartWidth(value, maximum, width), Is.EqualTo(expected));

		[Test]
		public void RatingsStayBoundedAcrossManyBattleSnapshots()
		{
			var random = new System.Random(1234);
			for (var i = 0; i < 10000; i++)
				Assert.That(MatchRating.Calculate(i % 2 == 0, random.Next(), random.Next(), random.Next(), random.Next()),
					Is.InRange(0, 1000));
		}

		[Test]
		public void IdlePlayersCannotEarnCombatOrEconomyPoints()
		{
			Assert.That(MatchRating.Calculate(false, 0, 0, 0, 0), Is.Zero);
			Assert.That(MatchRating.Calculate(true, 0, 0, 0, 0), Is.EqualTo(400));
		}

		[Test]
		public void RatingRewardsVictoryEfficiencyAndResourceUse()
		{
			Assert.That(MatchRating.Calculate(true, 1000, 1000, 1000, 500), Is.EqualTo(700));
			Assert.That(MatchRating.Calculate(false, 1000, 1000, 1000, 500), Is.EqualTo(300));
			Assert.That(MatchRating.Calculate(true, 1000, 0, 1000, 1000), Is.EqualTo(1000));
		}

		[Test]
		public void RatingBoundsInvalidAndExtremeInputsWithoutOverflow()
		{
			Assert.That(MatchRating.Calculate(false, -1, -1, -1, -1), Is.Zero);
			Assert.That(MatchRating.Calculate(true, int.MaxValue, int.MaxValue, 1, int.MaxValue), Is.EqualTo(800));
		}
	}
}
