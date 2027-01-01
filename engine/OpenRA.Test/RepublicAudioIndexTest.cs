using System;
using System.IO;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class RepublicAudioIndexTest
	{
		static MemoryStream Index(int count, uint offset = 0, uint length = 4)
		{
			var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, true);
			writer.Write(0x41424147); writer.Write(2); writer.Write(count);
			if (count == 1) { writer.Write(new byte[] { 97, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }); writer.Write(offset); writer.Write(length); writer.Write(22050u); writer.Write(2u); writer.Write(0u); }
			stream.Position = 0; return stream;
		}
		[Test] public void ValidIndexResetsForLoader()
		{
			using var stream = Index(1); RepublicAudioIndex.Validate(stream, 4); Assert.That(stream.Position, Is.Zero);
		}
		[TestCase(-1)] [TestCase(int.MaxValue)] [TestCase(65537)]
		public void InvalidCountsFailBeforeAnySampleAllocation(int count)
		{
			using var stream = Index(count); Assert.Throws<InvalidDataException>(() => RepublicAudioIndex.Validate(stream, 4));
		}
		[Test] public void SamplesCannotEscapeAudioPackage()
		{
			using var stream = Index(1, uint.MaxValue, uint.MaxValue); Assert.Throws<InvalidDataException>(() => RepublicAudioIndex.Validate(stream, 4));
		}
	}
}
