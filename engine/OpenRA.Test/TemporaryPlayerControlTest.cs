using NUnit.Framework;
using OpenRA;

namespace OpenRA.Test
{
	[TestFixture]
	public class TemporaryPlayerControlTest
	{
		[TestCase("7 2 ai", true)]
		[TestCase("7 7 human", true)]
		[TestCase("7 -1 expired", true)]
		[TestCase("07 2 ai", false)]
		[TestCase("7 2 human", false)]
		[TestCase("7 2 expired", false)]
		[TestCase("7  2 ai", false)]
		[TestCase("7 2 bot", false)]
		public void RequiresCanonicalServerSyncedControl(string payload, bool expected)
		{
			Assert.That(TemporaryPlayerControl.TryParse(0, false, payload, out _, out _, out _), Is.EqualTo(expected));
			Assert.That(TemporaryPlayerControl.TryParse(2, false, payload, out _, out _, out _), Is.False);
			Assert.That(TemporaryPlayerControl.TryParse(0, true, payload, out _, out _, out _), Is.False);
		}

		[TestCase("Sell", false)]
		[TestCase("Surrender", false)]
		[TestCase("DeleteBase", false)]
		[TestCase("Attack", true)]
		[TestCase("Repair", true)]
		[TestCase("StartProduction", true)]
		public void OnlyDesignatedControllerMayIssueSafeOrders(string order, bool safe)
		{
			Assert.That(TemporaryPlayerControl.AllowsOrder(7, 2, 2, order), Is.EqualTo(safe));
			Assert.That(TemporaryPlayerControl.AllowsOrder(7, 2, 7, order), Is.False);
			Assert.That(TemporaryPlayerControl.AllowsOrder(7, null, 2, order), Is.False);
			Assert.That(TemporaryPlayerControl.AllowsOrder(7, null, 7, order), Is.True);
		}
	}
}
