using System.Reflection;
using NUnit.Framework;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class ObserverFrameBufferBudgetTest
	{
		static Size Buffer(Size requested, Size surface, bool depth, bool ios)
		{
			var method = typeof(Renderer).GetMethod("CalculateWorldBufferSize", BindingFlags.Public | BindingFlags.Static);
			Assert.That(method, Is.Not.Null, "Observer buffers must have a bounded allocation policy even with depth enabled.");
			return (Size)method!.Invoke(null, new object[] { requested, surface, depth, ios });
		}

		[Test]
		public void IpadObserverDepthBufferDoesNotQuadrupleItsAllocation()
		{
			var surface = new Size(2360, 1640);
			var player = Buffer(new Size(2950, 2050), surface, true, true);
			var observer = Buffer(new Size(5900, 4100), surface, true, true);
			Assert.That(player, Is.EqualTo(new Size(4096, 4096)));
			Assert.That(observer, Is.EqualTo(player));
		}

		[TestCase(1, 1, 1, 1)]
		[TestCase(2048, 1024, 2048, 1024)]
		[TestCase(int.MaxValue, int.MaxValue, 4096, 4096)]
		public void IosDepthRequestsStayPositivePowerOfTwoAndWithinBudget(int width, int height, int expectedWidth, int expectedHeight)
		{
			Assert.That(Buffer(new Size(width, height), new Size(2360, 1640), true, true), Is.EqualTo(new Size(expectedWidth, expectedHeight)));
		}

		[Test]
		public void DesktopDepthAndNonDepthPoliciesRemainUnchanged()
		{
			Assert.That(Buffer(new Size(5900, 4100), new Size(2360, 1640), true, false), Is.EqualTo(new Size(8192, 8192)));
			Assert.That(Buffer(new Size(5900, 4100), new Size(1000, 700), false, false), Is.EqualTo(new Size(2048, 2048)));
		}
	}
}
