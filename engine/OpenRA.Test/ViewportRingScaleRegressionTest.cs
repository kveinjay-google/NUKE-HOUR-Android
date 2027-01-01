using System;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Test
{
 [TestFixture]
 public class ViewportRingScaleRegressionTest
 {
  [TestCase(1065, 667, 1)]
  [TestCase(1065, 668, 1)]
  [TestCase(2130, 1335, 2)]
  public void RestoringIPadWindowClearsAnObstacleInitiallyTouchingOnlyTheRing(int width, int height, int scale)
  {
   var small = new IosScreenSnapshot(new Size(width, height), new Size(1065, 668), new IosSafeAreaInsets(0, 10, 0, 10));
   var full = new IosScreenSnapshot(new Size(1210 * scale, 834 * scale), new Size(1210, 834), new IosSafeAreaInsets(0, 0, 0, 20));
   var safe = small.SafeBounds;
   var previousFooter = Rectangle.FromLTRB(safe.Left, safe.Bottom - small.LogicalPoints(80), safe.Right, safe.Bottom);
   foreach (var leftHanded in new[] { false, true })
   foreach (var size in new[] { 128, 112, 144 })
   {
    var layout = IosViewportControlsLayout.Create(full, size, previousFooter, leftHanded);
    var gap = full.LogicalPoints(8);
    var limit = previousFooter.Top - gap;
    // The 112pt left-handed stick sits entirely to the right of the old
    // narrower footer. In that case only the ring needs to clear its top.
    var lowest = layout.JoystickBounds.Left < previousFooter.Right + gap ? layout.JoystickBounds.Bottom : 0;
    Assert.That(full.SafeBounds.Contains(layout.JoystickBounds), Is.True);
    foreach (var button in layout.ActionBounds)
    {
     if (button.Left < previousFooter.Right + gap)
      lowest = Math.Max(lowest, button.Bottom);
     Assert.That(full.SafeBounds.Contains(button), Is.True);
    }

    Assert.That(lowest, Is.EqualTo(limit), $"size={size}, leftHanded={leftHanded}");
   }
  }

  [Test]
  public void UnusableTransientGeometryYieldsNoPartialLayout()
  {
   var tiny = new IosScreenSnapshot(new Size(1, 1), new Size(1, 1), default);
   var normal = new IosScreenSnapshot(new Size(1210, 834), new Size(1210, 834), default);
   Assert.That(IosViewportControlsLayout.TryCreate(tiny, 128, Rectangle.Empty, false, out var layout), Is.False);
   Assert.That(layout, Is.Null);
   Assert.That(IosViewportControlsLayout.TryCreate(normal, 128, normal.SafeBounds, false, out layout), Is.False);
   Assert.That(layout, Is.Null);
   Assert.That(IosViewportControlsLayout.TryCreate(normal, 128, Rectangle.Empty, false, out layout), Is.True);
   Assert.That(layout, Is.Not.Null);
  }

  [TestCase(112)]
  [TestCase(128)]
  [TestCase(144)]
  public void FractionalScalesPreserveInteractionGapWithoutCrashing(int requested)
  {
   for (var percent = 50; percent <= 400; percent++)
   {
    var snapshot = new IosScreenSnapshot(new Size(12 * percent, 8 * percent), new Size(1200, 800), default);
    var layout = IosViewportControlsLayout.Create(snapshot, requested, Rectangle.Empty);
    var joy = layout.JoystickBounds;
    var cx = joy.X + joy.Width / 2;
    var cy = joy.Y + joy.Height / 2;
    foreach (var button in layout.ActionBounds)
    {
     var dx = Math.Max(button.Left - cx, Math.Max(0, cx - button.Right));
     var dy = Math.Max(button.Top - cy, Math.Max(0, cy - button.Bottom));
     var gap = Math.Sqrt((double)dx * dx + (double)dy * dy) - joy.Width / 2.0;
     Assert.That(gap, Is.GreaterThanOrEqualTo(snapshot.LogicalPoints(8)), $"scale={percent}, size={requested}");
     Assert.That(snapshot.SafeBounds.Contains(button), Is.True);
    }
   }
  }
 }
}
