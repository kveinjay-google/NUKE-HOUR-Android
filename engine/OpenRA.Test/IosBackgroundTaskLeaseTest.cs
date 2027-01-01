using System;
using NUnit.Framework;
using OpenRA.iOS;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class IosBackgroundTaskLeaseTest
	{
		[Test]
		public void RepeatedBeginAndEndAcquireAndReleaseOnlyOnce()
		{
			var begins = 0;
			var ends = 0;
			var lease = new IosBackgroundTaskLease(-1, _ => { begins++; return 7; }, id => { Assert.That(id, Is.EqualTo((nint)7)); ends++; }, () => { });
			lease.Begin(); lease.Begin(); lease.End(); lease.End();
			Assert.That(begins, Is.EqualTo(1));
			Assert.That(ends, Is.EqualTo(1));
		}

		[Test]
		public void ExpirationEndsLeaseAndStaleCallbackCannotEndNextLease()
		{
			Action callback = null;
			var ends = 0;
			var expirations = 0;
			var lease = new IosBackgroundTaskLease(-1, action => { callback = action; return 7; }, _ => ends++, () => expirations++);
			lease.Begin();
			var stale = callback;
			callback();
			lease.Begin();
			stale();
			Assert.That(ends, Is.EqualTo(1));
			Assert.That(expirations, Is.EqualTo(1));
			lease.End();
			Assert.That(ends, Is.EqualTo(2));
		}

		[Test]
		public void DeniedBackgroundTimeHasNoInvalidEndCall()
		{
			var lease = new IosBackgroundTaskLease(-1, _ => -1, _ => Assert.Fail("Invalid task must not be ended."), () => { });
			lease.Begin(); lease.End();
		}

		[Test]
		public void ImmediateExpirationStillEndsReturnedTask()
		{
			var ends = 0;
			var lease = new IosBackgroundTaskLease(-1, callback => { callback(); return 7; }, _ => ends++, () => { });
			lease.Begin(); lease.End();
			Assert.That(ends, Is.EqualTo(1));
		}

		[Test]
		public void ExpirationFailureStillReleasesLease()
		{
			Action expire = null;
			var ends = 0;
			var lease = new IosBackgroundTaskLease(-1, callback => { expire = callback; return 7; }, _ => ends++, () => throw new InvalidOperationException());
			lease.Begin();
			Assert.Throws<InvalidOperationException>(() => expire());
			lease.End();
			Assert.That(ends, Is.EqualTo(1));
		}
	}
}
