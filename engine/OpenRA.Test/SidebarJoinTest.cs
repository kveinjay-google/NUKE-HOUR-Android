using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class SidebarJoinTest
	{
		[TestCase(303, 275, 275, 28)]
		[TestCase(275, 275, 275, 0)]
		[TestCase(230, 275, 230, 0)]
		public void ClassicBackdropReachesProductionJoinWithoutStretchingRadar(int shellHeight, int nativeHeight, int expectedY, int expectedHeight)
		{
			var method = typeof(HdSidebarLayout).GetMethod("ClassicBackingExtension", BindingFlags.Public | BindingFlags.Static);
			Assert.That(method, Is.Not.Null, "The enlarged phone control strip needs opaque backing below the native 275px top sprite.");
			var rect = (Rectangle)method.Invoke(null, new object[] { 234, shellHeight, nativeHeight });
			Assert.That(rect, Is.EqualTo(new Rectangle(0, expectedY, 234, expectedHeight)));
			Assert.That(rect.Bottom, Is.EqualTo(shellHeight));
		}
	}
}
