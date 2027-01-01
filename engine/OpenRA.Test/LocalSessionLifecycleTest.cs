using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class LocalSessionLifecycleTest
	{
		[Test]
		public void ForegroundTransportLossIsNotBackgroundTimeout()
		{
			var lifecycle = new LocalSessionLifecycle();
			lifecycle.TransportLost();
			lifecycle.Inactive();
			Assert.That(lifecycle.InterruptedByBackground, Is.False);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void LossDuringPauseOrRecoveryRetainsBackgroundReason(bool resume)
		{
			var lifecycle = new LocalSessionLifecycle();
			lifecycle.Inactive();
			if (resume) lifecycle.Activated();
			lifecycle.TransportLost();
			lifecycle.GameplayProgress();
			Assert.That(lifecycle.InterruptedByBackground, Is.True);
		}

		[Test]
		public void ActualGameplayProgressClearsPreviousPauseReason()
		{
			var lifecycle = new LocalSessionLifecycle();
			lifecycle.Inactive();
			lifecycle.Activated();
			lifecycle.GameplayProgress();
			lifecycle.TransportLost();
			Assert.That(lifecycle.InterruptedByBackground, Is.False);
		}

		[Test]
		public void QueuedProgressWhileInactiveDoesNotClaimRecovery()
		{
			var lifecycle = new LocalSessionLifecycle();
			lifecycle.Inactive();
			lifecycle.GameplayProgress();
			lifecycle.TransportLost();
			Assert.That(lifecycle.InterruptedByBackground, Is.True);
		}
	}
}
