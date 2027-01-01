using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public class LiveObservationEntryTest
	{
		[TestCase("https://example.test/feed#ticket=secret&epoch=match", true)]
		[TestCase("http://localhost/feed#ticket=secret&epoch=match", true)]
		[TestCase("ftp://example.test/feed", true)]
		[TestCase("invalid#ticket=secret", true)]
		[TestCase("192.168.0.1", false)]
		[TestCase("::1", false)]
		[TestCase("localhost", false)]
		public void ObservationInputsNeverEnterPersistedServerAddressPath(string input, bool observation)
		{
			Assert.That(DirectConnectLogic.IsObservationInput(input), Is.EqualTo(observation));
		}

		[TestCase(true, false, 200, 0, "label-observation-stopped")]
		[TestCase(false, true, 200, 200, "label-observation-completed")]
		[TestCase(false, true, 200, 0, "label-observation-catching-up")]
		[TestCase(false, false, 200, 0, "label-observation-catching-up")]
		[TestCase(false, false, 200, 190, "label-observation-live")]
		public void LiveStateDistinguishesStoppedFinishedAndCatchingUp(bool error, bool completed, int latest, int current, string expected)
		{
			Assert.That(GameTimerLogic.LiveObservationStatusKey(error, completed, latest, current), Is.EqualTo(expected));
		}
	}
}
