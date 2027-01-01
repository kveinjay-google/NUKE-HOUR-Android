using NUnit.Framework;
namespace OpenRA.Test
{
	[TestFixture]
	public class ExternalMousePolicyTest
	{
		[TestCase(0, false, false)]
		[TestCase(0, true, true)]
		[TestCase(1, true, false)]
		[TestCase(2, false, true)]
		[TestCase(-1, true, true)]
		public void ConnectionAndManualMode(int mode, bool connected, bool expected)
			=> Assert.That(ExternalMousePolicy.Resolve(mode, connected), Is.EqualTo(expected));
		[Test]
		public void RemappingPreservesSideButtonsAndRejectsInvalidValues()
		{
			var settings = new GameSettings { ExternalMouseLeft = 3, ExternalMouseRight = 1, ExternalMouseMiddle = -1 };
			Assert.That(ExternalMousePolicy.Button(1, settings), Is.EqualTo(3));
			Assert.That(ExternalMousePolicy.Button(3, settings), Is.EqualTo(1));
			Assert.That(ExternalMousePolicy.Button(2, settings), Is.EqualTo(2));
			Assert.That(ExternalMousePolicy.Button(4, settings), Is.EqualTo(4));
			Assert.That(ExternalMousePolicy.Button(5, settings), Is.EqualTo(5));
		}
	}
}
