using System.IO;
using NUnit.Framework;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SegmentStreamArchiveReplacementTest
	{
		[Test]
		public void ReplacedArchiveKeepsOriginalBytesAndIndependentNestedReaders()
		{
			var directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, Path.GetRandomFileName());
			Directory.CreateDirectory(directory);
			try
			{
				var path = Path.Combine(directory, "archive.mix");
				File.WriteAllBytes(path, new byte[] { 10, 11, 12, 13, 14, 15 });
				using var original = File.OpenRead(path);
				using var first = SegmentStream.CreateWithoutOwningStream(original, 1, 4);
				File.Move(path, path + ".old");
				File.WriteAllBytes(path, new byte[] { 99, 98 });
				using var after = SegmentStream.CreateWithoutOwningStream(original, 1, 4);
				Assert.That(after.ReadByte(), Is.EqualTo(11));
				// A cloned reader is flattened to the root file, which also contains
				// bytes outside its parent entry. Only [0, 4) belongs to this entry.
				Assert.Throws<System.ArgumentOutOfRangeException>(() => SegmentStream.CreateWithoutOwningStream(first, -1, 1));
				Assert.Throws<System.ArgumentOutOfRangeException>(() => SegmentStream.CreateWithoutOwningStream(first, 0, -1));
				Assert.Throws<InvalidDataException>(() => SegmentStream.CreateWithoutOwningStream(first, 3, 2));
				Assert.Throws<InvalidDataException>(() => SegmentStream.CreateWithoutOwningStream(first, long.MaxValue, 1));
				using var empty = SegmentStream.CreateWithoutOwningStream(first, 4, 0);
				Assert.That(empty.ReadByte(), Is.EqualTo(-1));
				Assert.That(first.Position, Is.Zero);
				using var nested = SegmentStream.CreateWithoutOwningStream(first, 1, 2);
				original.Dispose();
				first.Dispose();
				File.Delete(path);
				using var surviving = SegmentStream.CreateWithoutOwningStream(nested, 1, 1);
				Assert.That(nested.ReadByte(), Is.EqualTo(12));
				Assert.That(surviving.ReadByte(), Is.EqualTo(13));
				Assert.That(nested.ReadByte(), Is.EqualTo(13));
				Assert.That(surviving.ReadByte(), Is.EqualTo(-1));
			}
			finally { Directory.Delete(directory, true); }
		}
	}
}
