using System;
using NUnit.Framework;
using OpenRA.Mods.Cnc.Graphics;
namespace OpenRA.Test
{
	[TestFixture] public class RetailRigidVoxelTransformTest
	{
		[Test] public void OriginalSharedBodyTransformIsAppliedToEveryRigidSection()
		{
			var source = new float[32]; source[12] = 7; source[28] = 9;
			var result = Voxel.ExpandStaticTransform(source, 2, 1, 2);
			Assert.That(new[] {result[12], result[28], result[44], result[60]}, Is.EqualTo(new[] {7f,7f,9f,9f}));
		}
		[Test] public void MultiPartAnimatedMismatchStaysRejected()
			=> Assert.Throws<InvalidOperationException>(() => Voxel.ExpandStaticTransform(new float[32],1,2,3));
		[TestCase(0u)][TestCase(33u)][TestCase(uint.MaxValue)]
		public void InvalidLimbCountIsRejectedBeforeAllocation(uint count)
			=> Assert.Throws<InvalidOperationException>(() => Voxel.ExpandStaticTransform(new float[16],1,1,count));
	}
}
