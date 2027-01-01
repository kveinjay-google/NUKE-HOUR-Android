#region Copyright & License Information
/* Copyright (c) The OpenRA Developers and Contributors. GPL version 3 or later. */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRA.Mods.Common.Network;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class NetworkLatencyTest
	{
		[Test]
		public void TelemetryAcceptsOnlyLocalServerSamplesAndExpiresThem()
		{
			var telemetry = new LatencyTelemetry();
			telemetry.Receive("Latency@2: 45\n", 7, 2, false, 100);
			Assert.That(telemetry.Read(true, 100).State, Is.EqualTo(LatencyState.Unavailable));
			telemetry.Receive("Latency@2: 45\n", 0, 2, true, 100);
			Assert.That(telemetry.Read(true, 100).State, Is.EqualTo(LatencyState.Unavailable));
			telemetry.Receive("Latency@3: 20\nLatency@2: 45\n", 0, 2, false, 100);
			Assert.That(telemetry.Read(true, 101).Milliseconds, Is.EqualTo(45));
			Assert.That(telemetry.Read(true, 15101).State, Is.EqualTo(LatencyState.Stale));
			Assert.That(telemetry.Read(false, 101).State, Is.EqualTo(LatencyState.Hidden));
			telemetry.Receive("Latency@2: -1\n", 0, 2, false, 200);
			Assert.That(telemetry.Read(true, 201).Milliseconds, Is.EqualTo(45));
		}

		[Test]
		public void OptionalMetadataOmitsExpiredSamplesAndLegacyQualityStillParses()
		{
			var nodes = new List<MiniYamlNode> { new("ConnectionQuality@2", "Good") };
			LatencyTelemetry.AppendSample(nodes, 2, 48, 100, 200);
			LatencyTelemetry.AppendSample(nodes, 3, 50, 0, 16000);
			Assert.That(nodes.Select(n => n.Key), Is.EqualTo(new[] { "ConnectionQuality@2", "Latency@2" }));
			var legacy = nodes.Where(n => n.Key.Split('@')[0] == "ConnectionQuality").Single();
			Assert.That(FieldLoader.GetValue<Session.ConnectionQuality>("ConnectionQuality", legacy.Value.Value),
				Is.EqualTo(Session.ConnectionQuality.Good));
		}


		[Test]
		public void ExistingImmediateOrderParserIgnoresOptionalNumericNodes()
		{
			using var manager = new OrderManager(new EchoConnection());
			manager.LobbyInfo.Clients.Add(new Session.Client { Index = 2 });
			manager.ReceiveImmediateOrders(0, new OrderPacket(new[]
			{
				Order.FromTargetString("SyncConnectionQuality", "ConnectionQuality@2: Good\nLatency@2: 48\n", true)
			}));
			Assert.That(manager.LobbyInfo.ClientWithIndex(2).ConnectionQuality, Is.EqualTo(Session.ConnectionQuality.Good));
		}

		[Test]
		public async Task BrowserBoundsDeduplicatesCachesAndCancelsWithoutLatePublication()
		{
			long now = 0;
			var calls = 0;
			var active = 0;
			var peak = 0;
			var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			using var probe = new ServerLatencyProbe(async (_, token) =>
			{
				Interlocked.Increment(ref calls);
				var count = Interlocked.Increment(ref active);
				lock (release) peak = Math.Max(peak, count);
				try { await release.Task.WaitAsync(token); return 27; }
				finally { Interlocked.Decrement(ref active); }
			}, () => now);
			var addresses = Enumerable.Range(1, 300).Select(i => $"server{i}.example:1234").ToArray();
			probe.Refresh(addresses.Concat(addresses));
			Assert.That(probe.Count, Is.EqualTo(ServerLatencyProbe.MaximumEndpoints));
			Assert.That(probe.Read(addresses[0]).State, Is.EqualTo(LatencyState.Pending));
			release.SetResult(true);
			await probe.Completion.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(peak, Is.LessThanOrEqualTo(4));
			Assert.That(calls, Is.EqualTo(ServerLatencyProbe.MaximumEndpoints));
			Assert.That(probe.Read(addresses[0]).Milliseconds, Is.EqualTo(27));
			probe.Refresh(addresses);
			await probe.Completion.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(calls, Is.EqualTo(ServerLatencyProbe.MaximumEndpoints));
			now = 31000;
			Assert.That(probe.Read(addresses[0]).State, Is.EqualTo(LatencyState.Stale));
			probe.Refresh(Array.Empty<string>());
			await probe.Completion.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(probe.Read(addresses[0]).State, Is.EqualTo(LatencyState.Unavailable));
		}


		[Test]
		public void InvalidAndMissingTelemetryNeverInventZeroLatency()
		{
			var telemetry = new LatencyTelemetry();
			foreach (var value in new[] { "-1", "60001", "2147483648", "garbage", "1.5" })
				telemetry.Receive("Latency@2: " + value, 0, 2, false, 0);
			telemetry.Receive("ConnectionQuality@2: Good", 0, 2, false, 0);
			Assert.That(telemetry.Read(true, 1).State, Is.EqualTo(LatencyState.Unavailable));
			telemetry.Receive("Latency@2: 0", 0, 2, false, 10);
			Assert.That(telemetry.Read(true, 11).State, Is.EqualTo(LatencyState.Available));
			Assert.That(telemetry.Read(true, 11).Milliseconds, Is.Zero);
			Assert.That(telemetry.Read(true, 11, false).State, Is.EqualTo(LatencyState.Unavailable));
			Assert.That(new LatencyTelemetry().Read(true, 11).State, Is.EqualTo(LatencyState.Unavailable));
		}

		[TestCase("example.org:1234", true)]
		[TestCase("[::1]:1234", true)]
		[TestCase("example.org:65536", false)]
		[TestCase("example.org:-1", false)]
		[TestCase("nearby:service", false)]
		[TestCase("https://example.org:1234", false)]
		public void EndpointValidation(string address, bool expected)
		{
			Assert.That(ServerLatencyProbe.TryEndpoint(address, out _, out _), Is.EqualTo(expected));
		}

		[Test]
		public async Task FailedProbesAreCachedAndRetryOnlyAfterExpiry()
		{
			long now = 0;
			var calls = 0;
			using var probe = new ServerLatencyProbe((_, _) =>
			{
				calls++;
				return Task.FromResult<int?>(null);
			}, () => now);
			probe.Refresh(new[] { "localhost:1234", "localhost:1234" });
			await probe.Completion.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(probe.Read("localhost:1234").State, Is.EqualTo(LatencyState.Unavailable));
			probe.Refresh(new[] { "localhost:1234" });
			await probe.Completion.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(calls, Is.EqualTo(1));
			now = 31000;
			probe.Refresh(new[] { "localhost:1234" });
			await probe.Completion.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(calls, Is.EqualTo(2));
		}



		[Test]
		public async Task ReplacementWaitsForCancelledWorkAndCannotPublishRemovedEndpoint()
		{
			var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			using var probe = new ServerLatencyProbe(async (address, _) =>
			{
				if (address == "old.example:1234")
				{
					entered.TrySetResult(true);
					await release.Task;
					return 91;
				}
				return 14;
			});
			probe.Refresh(new[] { "old.example:1234" });
			await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
			probe.Refresh(new[] { "new.example:1234" });
			Assert.That(probe.Read("new.example:1234").State, Is.EqualTo(LatencyState.Pending));
			release.TrySetResult(true);
			await probe.Completion.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(probe.Read("old.example:1234").State, Is.EqualTo(LatencyState.Unavailable));
			Assert.That(probe.Read("new.example:1234").Milliseconds, Is.EqualTo(14));
		}

		[Test]
		public async Task RealTcpProbeClosesWithoutSendingAnyGameHandshake()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			try
			{
				using var probe = new ServerLatencyProbe();
				var endpoint = (IPEndPoint)listener.LocalEndpoint;
				probe.Refresh(new[] { "127.0.0.1:" + endpoint.Port });
				using var accepted = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
				using var timeout = new CancellationTokenSource(5000);
				Assert.That(await accepted.GetStream().ReadAsync(new byte[16], timeout.Token), Is.Zero);
				await probe.Completion.WaitAsync(TimeSpan.FromSeconds(5));
				Assert.That(probe.Read("127.0.0.1:" + endpoint.Port).State, Is.EqualTo(LatencyState.Available));
			}
			finally { listener.Stop(); }
		}

		[Test]
		public async Task RepeatedDirectoryPollingDoesNotCancelOrStarvePendingEndpoints()
		{
			var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			var calls = 0;
			using var probe = new ServerLatencyProbe(async (_, token) =>
			{
				Interlocked.Increment(ref calls);
				entered.TrySetResult(true);
				await release.Task.WaitAsync(token);
				return 12;
			});
			var addresses = Enumerable.Range(1, 12).Select(i => $"server{i}.example:1234").ToArray();
			probe.Refresh(addresses);
			await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
			var batch = probe.Completion;
			probe.Refresh(addresses);
			Assert.That(probe.Completion, Is.SameAs(batch));
			release.TrySetResult(true);
			await batch.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(calls, Is.EqualTo(12));
			Assert.That(probe.Read(addresses[^1]).Milliseconds, Is.EqualTo(12));
		}

		[Test]
		public async Task BrowserDisposalCancelsActiveWorkAndRejectsLateResults()
		{
			var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			var probe = new ServerLatencyProbe(async (_, token) =>
			{
				entered.TrySetResult(true);
				await Task.Delay(Timeout.Infinite, token);
				return 12;
			});
			probe.Refresh(new[] { "localhost:1234" });
			await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
			probe.Dispose();
			await probe.Completion.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.That(probe.Count, Is.Zero);
			Assert.That(probe.Read("localhost:1234").State, Is.EqualTo(LatencyState.Unavailable));
		}
	}
}
