using System;
using NUnit.Framework;
using OpenRA.Server;
namespace OpenRA.Test
{
	[TestFixture]
	public class ReconnectSessionRegistryTest
	{
		long now;
		[SetUp] public void ResetClock() => now = 0;
		ReconnectSessionRegistry Create() => new(() => now, 180000, 4);
		[Test]
		public void ResumeRequiresCorrectIdentityScopeAndAnActuallyDisconnectedSlot()
		{
			var r = Create(); var ticket = r.Register(2, "identity", "epoch", "core", "map");
			Assert.That(r.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 20, out _), Is.False);
			r.Disconnect(2);
			foreach (var wrong in new[] { ("other", "epoch", "core", "map"), ("identity", "other", "core", "map"), ("identity", "epoch", "other", "map"), ("identity", "epoch", "core", "other") })
				Assert.That(r.TryClaim(ticket.Token, wrong.Item1, wrong.Item2, wrong.Item3, wrong.Item4, 20, out _), Is.False);
			Assert.That(r.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 20, out var claimed), Is.True);
			Assert.That(claimed.PlayerId, Is.EqualTo(2));
			Assert.That(r.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 21, out _), Is.False);
		}
		[Test]
		public void CatchupCannotIssueOrdersAndOnlyMatchingSyncProofRestoresControl()
		{
			var r = Create(); var ticket = r.Register(2, "identity", "epoch", "core", "map"); r.Disconnect(2);
			Assert.That(r.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 20, out _), Is.True);
			Assert.That(r.CanIssueOrders(2, 20), Is.False);
			Assert.That(r.Confirm(2, 20, 30, 123, 30, 124, out _), Is.False);
			Assert.That(r.Confirm(2, 20, 29, 123, 30, 123, out _), Is.False);
			Assert.That(r.Confirm(2, 20, 30, 123, 30, 123, out var resumed), Is.True);
			Assert.That(r.CanIssueOrders(2, 20), Is.True);
			Assert.That(r.CanIssueOrders(2, 2), Is.False);
			Assert.That(resumed.Token, Is.Not.EqualTo(ticket.Token));
			r.Disconnect(2);
			Assert.That(r.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 21, out _), Is.False);
		}
		[Test]
		public void ExplicitRemovalAndTimeoutCannotBeResumed()
		{
			var r = Create(); var ticket = r.Register(2, "identity", "epoch", "core", "map"); r.Disconnect(2); now = 180000;
			Assert.That(r.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 20, out _), Is.False);
			now = 0; ticket = r.Register(3, "identity", "epoch", "core", "map"); r.Remove(3);
			Assert.That(r.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 20, out _), Is.False);
		}
		[Test]
		public void RetryAfterCatchupSocketLossPreservesTheOriginalGraceDeadline()
		{
			var r = Create(); var ticket = r.Register(2, "identity", "epoch", "core", "map"); r.Disconnect(2); now = 170000;
			Assert.That(r.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 20, out _), Is.True); r.Disconnect(2);
			now = 290000; Assert.That(r.TryClaim(ticket.Token, "identity", "epoch", "core", "map", 21, out _), Is.False);
		}
		[Test]
		public void LimitsAndMalformedCredentialsNeverCreateUnboundedSlots()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new ReconnectSessionRegistry(() => 0, -1, 4));
			Assert.Throws<ArgumentOutOfRangeException>(() => new ReconnectSessionRegistry(() => 0, 180000, 99999));
			var r = Create(); for (var i = 1; i <= 4; i++) r.Register(i, "id", "epoch", "core", "map");
			Assert.Throws<InvalidOperationException>(() => r.Register(5, "id", "epoch", "core", "map"));
			Assert.That(r.TryClaim(new string('x', 10000), "id", "epoch", "core", "map", 100, out _), Is.False);
		}
		[Test]
		public void LostActivationMessageAllowsOriginalTokenRetryWithoutExtendingGrace()
		{
			var r = Create(); var original = r.Register(2, "id", "epoch", "core", "map"); r.Disconnect(2);
			Assert.That(r.TryClaim(original.Token, "id", "epoch", "core", "map", 20, out _), Is.True);
			Assert.That(r.StageConfirm(2, 20, 30, 123, 30, 123, out var pending), Is.True);
			Assert.That(r.CanIssueOrders(2, 20), Is.False);
			Assert.That(r.TryClaim(original.Token, "id", "epoch", "core", "map", 21, out _), Is.False);
			r.Disconnect(2); now = 110000;
			Assert.That(r.TryClaim(original.Token, "id", "epoch", "core", "map", 21, out _), Is.True);
			Assert.That(r.TryClaim(pending.Token, "id", "epoch", "core", "map", 22, out _), Is.False);
			r.Disconnect(2); now = 120000;
			Assert.That(r.TryClaim(original.Token, "id", "epoch", "core", "map", 22, out _), Is.False);
		}
		[Test]
		public void DeliveredPendingTokenCanRetryAndCommitInvalidatesPreviousCapability()
		{
			var r = Create(); var original = r.Register(2, "id", "epoch", "core", "map"); r.Disconnect(2);
			Assert.That(r.TryClaim(original.Token, "id", "epoch", "core", "map", 20, out _), Is.True);
			Assert.That(r.StageConfirm(2, 20, 30, 123, 30, 123, out var pending), Is.True); r.Disconnect(2);
			Assert.That(r.TryClaim(pending.Token, "id", "epoch", "core", "map", 21, out _), Is.True);
			Assert.That(r.StageConfirm(2, 21, 31, 124, 31, 124, out var activated), Is.True);
			Assert.That(r.CommitActivation(2, 20), Is.False);
			Assert.That(r.CommitActivation(2, 21), Is.True);
			Assert.That(r.CanIssueOrders(2, 21), Is.True); r.Disconnect(2);
			Assert.That(r.TryClaim(original.Token, "id", "epoch", "core", "map", 22, out _), Is.False);
			Assert.That(r.TryClaim(pending.Token, "id", "epoch", "core", "map", 22, out _), Is.False);
			Assert.That(r.TryClaim(activated.Token, "id", "epoch", "core", "map", 22, out _), Is.True);
		}

		[TestCase(29999, true)]
		[TestCase(30000, false)]
		public void DefaultEntryDeadlineIsExactlyThirtySeconds(int elapsed, bool allowed)
		{
			var r = new ReconnectSessionRegistry(() => now);
			var ticket = r.Register(2, "id", "epoch", "core", "map"); r.Disconnect(2); now = elapsed;
			Assert.That(r.TryClaim(ticket.Token, "id", "epoch", "core", "map", 20, out _), Is.EqualTo(allowed));
		}

		[Test]
		public void MigrationAuthorizationRequiresCapabilityAndIdentityWithoutMutatingLiveLease()
		{
			var r = Create(); var ticket = r.Register(2, "id", "epoch", "core", "map");
			foreach (var wrong in new[] { ("other", "epoch", "core", "map"), ("id", "other", "core", "map"), ("id", "epoch", "other", "map"), ("id", "epoch", "core", "other") })
				Assert.That(r.TryAuthorizeTransportReplacement(ticket.Token, wrong.Item1, wrong.Item2, wrong.Item3, wrong.Item4, out _), Is.False);
			Assert.That(r.TryAuthorizeTransportReplacement(new string('0', 64), "id", "epoch", "core", "map", out _), Is.False);
			Assert.That(r.TryAuthorizeTransportReplacement(ticket.Token, "id", "epoch", "core", "map", out var player), Is.True);
			Assert.That(player, Is.EqualTo(2)); Assert.That(r.CanIssueOrders(2, 2), Is.True);
			r.Disconnect(2); Assert.That(r.TryClaim(ticket.Token, "id", "epoch", "core", "map", 20, out _), Is.True);
			Assert.That(r.StageConfirm(2, 20, 30, 123, 30, 123, out var pending), Is.True);
			Assert.That(r.TryAuthorizeTransportReplacement(pending.Token, "id", "epoch", "core", "map", out _), Is.True);
			r.Disconnect(2); Assert.That(r.TryClaim(pending.Token, "id", "epoch", "core", "map", 21, out _), Is.True);
			Assert.That(r.Confirm(2, 21, 31, 124, 31, 124, out var final), Is.True);
			Assert.That(r.CanIssueOrders(2, 20), Is.False);
			Assert.That(r.TryAuthorizeTransportReplacement(ticket.Token, "id", "epoch", "core", "map", out _), Is.False);
			Assert.That(r.TryAuthorizeTransportReplacement(pending.Token, "id", "epoch", "core", "map", out _), Is.False);
			r.Disconnect(2); now = 180000;
			Assert.That(r.TryAuthorizeTransportReplacement(final.Token, "id", "epoch", "core", "map", out _), Is.False);
		}

	}
}
