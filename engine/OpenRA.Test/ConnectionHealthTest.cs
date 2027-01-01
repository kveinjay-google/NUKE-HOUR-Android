using NUnit.Framework;
using OpenRA.Server;

namespace OpenRA.Test
{
	[TestFixture]
	public class ConnectionHealthTest
	{
		[TestCase(true, true, 10, 3, 15000)]
		[TestCase(false, true, 10, 3, 60000)]
		[TestCase(true, false, 10, 3, 60000)]
		[TestCase(true, true, 3, 3, 60000)]
		public void FasterSilenceDetectionRequiresAnEstablishedReconnectGame(bool reconnect, bool started, int frame, int latency, int expected)
		{
			Assert.That(ConnectionHealth.ResponseTimeout(reconnect, started, frame, latency), Is.EqualTo(expected));
		}

		[Test]
		public void LobbyMeasurementsDoNotConsumeGameplayWarningCooldown()
		{
			var health = new ConnectionHealth();
			Assert.That(health.Observe(new[] { 400 }, 0, false), Is.False);
			Assert.That(health.Observe(new[] { 400 }, 5000, false), Is.False);
			Assert.That(health.Observe(new[] { 400 }, 6000, true), Is.True);
		}

		[Test]
		public void SustainedHighLatencyWarnsWithCooldownAndRecoveryHysteresis()
		{
			var health = new ConnectionHealth();
			Assert.That(health.Observe(new[] { 400 }, 0), Is.False);
			Assert.That(health.Observe(new[] { 400 }, 2000), Is.False);
			Assert.That(health.Observe(new[] { 400 }, 5000), Is.True);
			Assert.That(health.Observe(new[] { 400 }, 10000), Is.False);
			for (var now = 11000; now <= 65000; now += 1000)
				Assert.That(health.Observe(new[] { 400 }, now), Is.EqualTo(now == 65000));
			Assert.That(health.Observe(new[] { 40 }, 66000), Is.False);
			Assert.That(health.Observe(new[] { 400 }, 67000), Is.False);
		}

		[Test]
		public void AShortSpikeOrMissingMeasurementsDoesNotWarn()
		{
			var health = new ConnectionHealth();
			Assert.That(health.Observe(new[] { 500 }, 0), Is.False);
			Assert.That(health.Observe(new[] { 40 }, 1000), Is.False);
			Assert.That(health.Observe(new[] { 500 }, 6000), Is.False);
			Assert.That(health.Observe(new[] { 500 }, 12000), Is.False);
			Assert.That(health.Observe(null, 20000), Is.False);
		}

		[Test]
		public void JitterPenalizesControllerScoreAndInvalidSamplesAreIgnored()
		{
			var steady = new ConnectionHealth(); var unstable = new ConnectionHealth();
			steady.Observe(new[] { 60, 60, 60 }, 1000);
			unstable.Observe(new[] { 20, 60, 100 }, 1000);
			Assert.That(unstable.Score, Is.GreaterThan(steady.Score));
			steady.Observe(new[] { -1 }, 2000);
			Assert.That(steady.SampledAt, Is.EqualTo(1000));
		}
	}
}
