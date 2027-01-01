using System;
using System.Threading;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ResponsiveImportWorkTest
	{
		[Test, Timeout(5000)]
		public void ConversionRunsOffCallerWhileCallerServicesLifecycleAndProgress()
		{
			var caller = Environment.CurrentManagedThreadId;
			using var release = new ManualResetEventSlim();
			var worker = caller;
			var progress = 0;
			ResponsiveImportWork.Run(() =>
			{
				worker = Environment.CurrentManagedThreadId;
				if (!release.Wait(2000)) throw new TimeoutException();
			}, () =>
			{
				Assert.That(Environment.CurrentManagedThreadId, Is.EqualTo(caller));
				progress++;
			}, () => { release.Set(); Thread.Sleep(1); }, () => true);
			Assert.That(worker, Is.Not.EqualTo(caller));
			Assert.That(progress, Is.GreaterThan(0));
		}

		[Test, Timeout(5000)]
		public void CompletionWaitsForForegroundAndPropagatesOriginalFailure()
		{
			var active = false;
			var pumps = 0;
			var failure = new InvalidOperationException("conversion failed");
			var thrown = Assert.Throws<InvalidOperationException>(() => ResponsiveImportWork.Run(
				() => throw failure,
				() => Assert.That(active, Is.True),
				() => { active = ++pumps > 2; Thread.Sleep(1); }, () => active));
			Assert.That(thrown, Is.SameAs(failure));
			Assert.That(pumps, Is.GreaterThan(2));
		}
	}
}
