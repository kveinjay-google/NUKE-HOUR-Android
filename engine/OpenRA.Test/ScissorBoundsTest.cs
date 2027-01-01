using NUnit.Framework;
using OpenRA.Platforms.Default;

namespace OpenRA.Test
{
 [TestFixture]
 public class ScissorBoundsTest
 {
  [TestCase(1.25f)] [TestCase(1.5f)] [TestCase(2f)] [TestCase(2.5f)] [TestCase(3f)]
  public void AdjacentRoundedClipStripsShareExactPhysicalEdges(float scale)
  {
   for (var origin = -15; origin <= 15; origin++)
   {
    var whole = ScissorBounds.Scale(origin, origin, 28, 28, scale);
    var sum = 0;
    for (var offset = 0; offset < 28; offset++)
    {
     var strip = ScissorBounds.Scale(origin, origin + offset, 28, 1, scale);
     var next = ScissorBounds.Scale(origin, origin + offset + 1, 28, 1, scale);
     Assert.That(strip.Bottom, Is.EqualTo(next.Top));
     var column = ScissorBounds.Scale(origin + offset, origin, 1, 28, scale);
     var nextColumn = ScissorBounds.Scale(origin + offset + 1, origin, 1, 28, scale);
     Assert.That(column.Right, Is.EqualTo(nextColumn.Left));
     sum += strip.Height;
    }
    Assert.That(sum, Is.EqualTo(whole.Height));
   }
  }

  [TestCase(0)] [TestCase(-1)] [TestCase(-100)]
  public void EmptyDimensionsStayEmptyAtFractionalScale(int extent)
  {
   var rect = ScissorBounds.Scale(3, 3, extent, extent, 2.5f);
   Assert.That(rect.Width, Is.Zero);
   Assert.That(rect.Height, Is.Zero);
  }
 }
}
