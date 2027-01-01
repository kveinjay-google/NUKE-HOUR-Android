using System;
using System.IO;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class ThirdPartyMapCompressionPaddingTest
	{
		static byte[] TilePack => new byte[] { 8, 0, 4, 0, 21, 65, 66, 67, 68, 17, 0, 0 };
		[Test]
		public void TileConsumerAcceptsExactlyFourAbsentOptionalFooterBytes()
		{
			var output = new byte[8];
			ThirdPartyMapCompression.Unpack(TilePack, output, true, optionalZeroPadding: 4);
			Assert.That(output, Is.EqualTo(new byte[] { 65, 66, 67, 68, 0, 0, 0, 0 }));
		}
		[Test]
		public void ExplicitZeroTerminalHeaderIsAlsoAcceptedOnlyAfterCompleteCellData()
		{
			var source = new byte[TilePack.Length + 4]; Array.Copy(TilePack, source, TilePack.Length);
			Assert.DoesNotThrow(() => ThirdPartyMapCompression.Unpack(source, new byte[8], true, optionalZeroPadding: 4));
		}
		[Test]
		public void StrictOverlayAndActualTruncationRemainRejected()
		{
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.Unpack(TilePack, new byte[8], true));
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.Unpack(TilePack, new byte[9], true, optionalZeroPadding: 4));
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.Unpack(TilePack[..^1], new byte[8], true, optionalZeroPadding: 4));
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.Unpack(TilePack, new byte[8], false, optionalZeroPadding: 4));
		}
		[TestCase(-1)][TestCase(1)][TestCase(5)][TestCase(int.MaxValue)]
		public void UnsupportedPaddingBudgetsAreRejected(int padding) =>
			Assert.Throws<InvalidDataException>(() => ThirdPartyMapCompression.Unpack(TilePack, new byte[8], true, optionalZeroPadding: padding));
	}
}
