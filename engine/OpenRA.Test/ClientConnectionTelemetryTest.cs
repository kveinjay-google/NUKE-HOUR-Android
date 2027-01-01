using System;
using System.Linq;
using NUnit.Framework;
using OpenRA.Server;

namespace OpenRA.Test
{
	[TestFixture]
	public class ClientConnectionTelemetryTest
	{
		[Test]
		public void DurationUsesMonotonicClockAndReconnectPreservesLogicalClient()
		{
			double now = 10;
			var utc = new DateTime(2026, 10, 13, 0, 0, 0, DateTimeKind.Utc);
			var tracker = new ClientConnectionTelemetry(() => utc, () => now);
			tracker.Connected(7, "Alice", "192.0.2.1", "1.2");
			now = 20;
			utc = utc.AddDays(-1);
			tracker.Disconnected(7, "bot");
			tracker.Disconnected(7, "bot");
			now = 100;
			tracker.Connected(7, "Alice", "192.0.2.2", "1.3");
			now = 105;
			var client = tracker.Snapshot().Single();
			Assert.That(client.ConnectedSeconds, Is.EqualTo(15));
			Assert.That(client.DisconnectCount, Is.EqualTo(1));
			Assert.That(client.ReconnectCount, Is.EqualTo(1));
			Assert.That(client.IpAddress, Is.EqualTo("192.0.2.2"));
			Assert.That(client.ClientVersion, Is.EqualTo("1.3"));
			Assert.That(client.Connected, Is.True);
		}

		[Test]
		public void UnknownStaleDisconnectedAndInvalidLatencyStayNull()
		{
			double now = 0;
			var tracker = new ClientConnectionTelemetry(monotonicSeconds: () => now);
			tracker.Connected(1, "Alice", "192.0.2.1", "1");
			Assert.That(tracker.Snapshot().Single().LatencyMs, Is.Null);
			tracker.ObserveLatency(1, 42);
			now = 2;
			Assert.That(tracker.Snapshot().Single().LatencySampleAgeSeconds, Is.EqualTo(2));
			Assert.That(tracker.Snapshot().Single().LatencyMs, Is.EqualTo(42));
			now = 31;
			Assert.That(tracker.Snapshot().Single().LatencyMs, Is.Null);
			tracker.ObserveLatency(1, double.NaN);
			tracker.ObserveLatency(1, -1);
			Assert.That(tracker.Snapshot().Single().LatencyMs, Is.Null);
			tracker.ObserveLatency(1, 0);
			tracker.Disconnected(1);
			Assert.That(tracker.Snapshot().Single().LatencyMs, Is.Null);
			tracker.Connected(1, "Alice", "192.0.2.1", "1");
			Assert.That(tracker.Snapshot().Single().LatencyMs, Is.Null);
		}

		[Test]
		public void BoundedHistoryEvictsDisconnectedRecordsAndNeverActiveClients()
		{
			var tracker = new ClientConnectionTelemetry(maxRecords: 2);
			tracker.Connected(1, "A", "192.0.2.1", "1");
			tracker.Connected(2, "B", "192.0.2.2", "1");
			tracker.Connected(3, "C", "192.0.2.3", "1");
			Assert.That(tracker.Snapshot().Select(c => c.ClientId), Is.EquivalentTo(new[] { 1, 2 }));
			tracker.Disconnected(1, "bot");
			tracker.Connected(3, "C", "192.0.2.3", "1");
			Assert.That(tracker.Snapshot().Select(c => c.ClientId), Is.EquivalentTo(new[] { 2, 3 }));
			Assert.Throws<ArgumentOutOfRangeException>(() => new ClientConnectionTelemetry(maxRecords: int.MaxValue));
		}
	}
}
