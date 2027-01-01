using System;
using NUnit.Framework;
using OpenRA.Server;

namespace OpenRA.Test
{
	[TestFixture]
	public class ReconnectStreamStateTest
	{
		[Test]
		public void CanonicalEmptyFramesAreGapFreeBoundedAndNeverDuplicated()
		{
			var stream = new ReconnectStreamState(10);
			Assert.That(stream.FillThrough(13), Is.EqualTo(new[] { 11, 12, 13 }));
			Assert.That(stream.FillThrough(13), Is.Empty);
			Assert.That(stream.FillThrough(12), Is.Empty);
			Assert.Throws<InvalidOperationException>(() => stream.FillThrough(10000));
			Assert.That(stream.LastFrame, Is.EqualTo(13));
		}

		[Test]
		public void FutureCutoverStopsSyntheticPacketsAtExactBoundary()
		{
			var stream = new ReconnectStreamState(10) { ActivationFrame = 14 };
			Assert.That(stream.FillThrough(15), Is.EqualTo(new[] { 11, 12, 13 }));
			Assert.That(stream.LastFrame, Is.EqualTo(13));
		}

		[Test]
		public void InvalidInitialFramesDoNotAllocate()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new ReconnectStreamState(-1));
			Assert.Throws<ArgumentOutOfRangeException>(() => new ReconnectStreamState(int.MaxValue));
		}
	}
}
