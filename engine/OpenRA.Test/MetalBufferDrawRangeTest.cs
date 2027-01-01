using System;
using NUnit.Framework;
using OpenRA.Platforms.Default;

namespace OpenRA.Test
{
	[TestFixture]
	public class MetalBufferDrawRangeTest
	{
		[TestCase(0, 3, 1000, 3)]
		[TestCase(4, 3, 1000, 7)]
		[TestCase(1000, 0, 1000, 1000)]
		public void NonIndexedRangeRequiresOnlyTheReadPrefix(int first, int count, int capacity, int expected)
		{
			Assert.That(MetalResourceLimits.DrawVertexCount(first, count, capacity), Is.EqualTo(expected));
		}

		[TestCase(-1, 1, 10)]
		[TestCase(0, -1, 10)]
		[TestCase(9, 2, 10)]
		[TestCase(int.MaxValue, 1, int.MaxValue)]
		[TestCase(1, int.MaxValue, int.MaxValue)]
		public void InvalidNonIndexedRangeIsRejectedBeforeUpload(int first, int count, int capacity)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => MetalResourceLimits.DrawVertexCount(first, count, capacity));
		}

		[TestCase(0, 1, 10)]
		[TestCase(0, 3, 10)]
		[TestCase(4, 2, 5)]
		[TestCase(12, 2, 3)]
		public void IndexedRangeUsesItsMaximumIndexIncludingByteOffsets(int offset, int count, int expected)
		{
			var indices = new uint[] { 9, 1, 4, 2, 0 };
			var prefixMax = new uint[] { 9, 9, 9, 9, 9 };
			Assert.That(MetalResourceLimits.IndexedVertexCount(indices, prefixMax, offset, count, 16), Is.EqualTo(expected));
		}

		[TestCase(-4, 1, 16)]
		[TestCase(2, 1, 16)]
		[TestCase(0, -1, 16)]
		[TestCase(16, 2, 16)]
		[TestCase(int.MaxValue - 3, 2, 16)]
		[TestCase(0, int.MaxValue, 16)]
		[TestCase(0, 1, 9)]
		public void InvalidIndexedRangeIsRejectedBeforeUpload(int offset, int count, int capacity)
		{
			var indices = new uint[] { 9, 1, 4, 2, 0 };
			var prefixMax = new uint[] { 9, 9, 9, 9, 9 };
			Assert.Throws<ArgumentOutOfRangeException>(() => MetalResourceLimits.IndexedVertexCount(indices, prefixMax, offset, count, capacity));
		}

		[Test]
		public void ExtremeUnsignedIndexCannotWrapTheRequiredVertexCount()
		{
			var indices = new uint[] { uint.MaxValue };
			Assert.Throws<ArgumentOutOfRangeException>(() => MetalResourceLimits.IndexedVertexCount(indices, indices, 0, 1, int.MaxValue));
		}

		[Test]
		public void IndexZeroRequiresOneVertex()
		{
			var indices = new uint[] { 0 };
			Assert.That(MetalResourceLimits.IndexedVertexCount(indices, indices, 0, 1, 1), Is.EqualTo(1));
		}
	}
}
