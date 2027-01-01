using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public class EconomyOptionsTest
	{
		[Test]
		public void DefaultsAndInvalidNetworkOptionsUseReviewedValues()
		{
			var settings = new Session.Global();
			var rules = new Ra2EconomyRules(settings);
			Assert.That(rules.OilIncome, Is.EqualTo(200));
			Assert.That(rules.ResourceRate("Ore"), Is.EqualTo(130));
			Assert.That(rules.ResourceRate("Gems"), Is.EqualTo(130));
			Assert.That(rules.ResourceRate("Other"), Is.EqualTo(100));
			Assert.That(Ra2EconomyRules.ParseRate("-1", 130), Is.EqualTo(130));
			Assert.That(Ra2EconomyRules.ParseRate("9999999999", 200), Is.EqualTo(200));
			Assert.That(Ra2EconomyRules.ParseRate("300", 130), Is.EqualTo(300));
		}

		[TestCase(100, 100)]
		[TestCase(130, 130)]
		[TestCase(200, 200)]
		[TestCase(400, 400)]
		public void FractionalGrowthHasExactLongTermRate(int rate, int expected)
		{
			var remaining = 2300;
			var count = 0;
			for (var tick = 0; tick < 2300; tick++)
				if (ResourceSeedClock.Advance(ref remaining, 23, rate))
					count++;
			Assert.That(count, Is.EqualTo(expected));
		}
	}
}
