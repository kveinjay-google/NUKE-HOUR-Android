using System;
using NUnit.Framework;
using OpenRA.Mods.RA2.Projectiles;
namespace OpenRA.Test
{
	[TestFixture]
	public class AttachedBombFuseTest
	{
		[Test]
		public void MovingAndTeleportingTargetCarriesBombToItsFinalPosition()
		{
			var fuse = new AttachedBombFuse(3, new WPos(100, 100, 0));
			Assert.That(fuse.Tick(true, new WPos(200, 100, 0)), Is.False);
			Assert.That(fuse.Tick(true, new WPos(9000, 8000, 0)), Is.False);
			Assert.That(fuse.Tick(true, new WPos(9100, 8000, 0)), Is.True);
			Assert.That(fuse.Position, Is.EqualTo(new WPos(9100, 8000, 0)));
			Assert.That(fuse.Tick(true, new WPos(0, 0, 0)), Is.False, "Only one detonation");
		}
		[Test]
		public void DeadOrRemovedTargetCancelsWithoutGhostExplosion()
		{
			var fuse = new AttachedBombFuse(1, WPos.Zero);
			Assert.That(fuse.Tick(false, new WPos(123, 456, 0)), Is.False);
			Assert.That(fuse.Finished, Is.True);
			Assert.That(fuse.Tick(true, WPos.Zero), Is.False);
		}
		[Test]
		public void OriginalHundredTickFuseDetonatesExactlyOnce()
		{
			var fuse = new AttachedBombFuse(100, WPos.Zero);
			for (var i=0; i<99; i++) Assert.That(fuse.Tick(true, WPos.Zero), Is.False);
			Assert.That(fuse.Tick(true, WPos.Zero), Is.True);
			Assert.That(fuse.Remaining, Is.Zero);
		}
		[TestCase(0)]
		[TestCase(-1)]
		public void InvalidFuseIsRejected(int ticks) => Assert.Throws<ArgumentOutOfRangeException>(() => new AttachedBombFuse(ticks, WPos.Zero));
	}
}
