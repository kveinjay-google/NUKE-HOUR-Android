using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
 [TestFixture]
 public class TacticalMapTest
 {
  [TestCase(202, 157, 1f)]
  [TestCase(157, 202, 1f)]
  [TestCase(404, 314, 2f)]
  [TestCase(12, 8, 1f)]
  public void MagnifierIsAnchoredInsidePreviewBottomRight(int width, int height, float scale)
  {
   var preview = new Rectangle(500, 80, width, height);
   var origin = new int2(400, 20);
   var button = TacticalHudLayout.MinimapExpandButton(preview, origin, scale);
   Assert.That(button.Width, Is.EqualTo(button.Height));
   Assert.That(button.X + origin.X, Is.GreaterThanOrEqualTo(preview.Left));
   Assert.That(button.Y + origin.Y, Is.GreaterThanOrEqualTo(preview.Top));
   var rightGap = preview.Right - button.Right - origin.X;
   var bottomGap = preview.Bottom - button.Bottom - origin.Y;
   Assert.That(rightGap, Is.EqualTo(bottomGap));
   Assert.That(rightGap, Is.InRange(0, (int)(4 * scale)));
  }

  [TestCase(-2, 25, 10, 25)]
  [TestCase(15, -4, 15, 20)]
  [TestCase(100, 100, 39, 59)]
  [TestCase(25, 30, 25, 30)]
  public void FullOutsideShroudSpritesSampleNearestPlayableEdge(int u, int v, int x, int y)
  {
   var bounds = new Rectangle(10, 20, 30, 40);
   Assert.That(ShroudRenderer.MapEdgeRenderSample(bounds, new PPos(u, v), true), Is.EqualTo(new PPos(x, y)));
   Assert.That(ShroudRenderer.MapEdgeRenderSample(bounds, new PPos(u, v), false), Is.EqualTo(new PPos(u, v)));
  }

  [TestCase(1)]
  [TestCase(2)]
  public void RadarRoundtripsElevatedCellSpaceAndOddRows(int cellWidth)
  {
   var geometry = new RadarMapProjection(new Rectangle(100, 80, 900, 600), new Rectangle(10 * cellWidth, 7, 60 * cellWidth, 90), cellWidth);
   foreach (var v in new[] { 8, 9, 20, 21, 94 })
    foreach (var u in new[] { 12, 25, 68 })
    {
     var cell = new MPos(u, v);
     Assert.That(geometry.CellAt(geometry.PixelAt(cell)), Is.EqualTo(cell));
    }
  }

  [Test]
  public void RadarOriginMoveAndResizeDoNotLeaveStaleHitTargets()
  {
   var a = new RadarMapProjection(new Rectangle(0, 0, 400, 300), new Rectangle(20, 7, 100, 80), 2);
   var b = new RadarMapProjection(new Rectangle(100, 200, 800, 600), new Rectangle(20, 7, 100, 80), 2);
   var p = new MPos(30, 40);
   Assert.That(b.CellAt(b.PixelAt(p)), Is.EqualTo(p));
   Assert.That(b.PixelAt(p), Is.Not.EqualTo(a.PixelAt(p)));
   Assert.That(b.MapRect.Left, Is.GreaterThanOrEqualTo(100));
   Assert.That(b.MapRect.Bottom, Is.LessThanOrEqualTo(800));
  }

  [TestCase(false, false, false, true, true, true)]
  [TestCase(true, false, false, true, true, false)]
  [TestCase(false, true, false, true, true, false)]
  [TestCase(false, false, true, true, true, false)]
  [TestCase(false, false, false, false, true, false)]
  [TestCase(false, false, false, true, false, false)]
  public void TacticalCommandsRespectMatchAndSelectionState(bool replay, bool paused, bool over, bool player, bool selection, bool expected)
   => Assert.That(Ra2TacticalHudLogic.CanCommand(replay, paused, over, player, selection), Is.EqualTo(expected));

  [TestCase(852, 393)]
  [TestCase(393, 852)]
  [TestCase(1260, 900)]
  public void TenGroupButtonsAreCenteredBelowMapWithCloseAbove(int width, int height)
  {
   var layout = TacticalHudLayout.Create(new Size(width, height), 0, 0, 0, 0, 1);
   Assert.That(layout.Button(10, 1).Bottom, Is.LessThanOrEqualTo(layout.Map.Top));
   Assert.That(layout.Button(0, 1).Top, Is.GreaterThanOrEqualTo(layout.Map.Bottom));
   for (var i = 0; i < 10; i++)
   {
    var button = layout.Button(i, 1);
    Assert.That(button.Left, Is.GreaterThanOrEqualTo(layout.Footer.Left));
    Assert.That(button.Right, Is.LessThanOrEqualTo(layout.Footer.Right));
    Assert.That(button.Bottom, Is.LessThanOrEqualTo(layout.Footer.Bottom));
    Assert.That(button.Height, Is.GreaterThanOrEqualTo(44));
    for (var j = 0; j < i; j++)
     Assert.That(button.IntersectsWith(layout.Button(j, 1)), Is.False);
   }
   var first = layout.Button(0, 1);
   Assert.That(first.Top + layout.Button(9, 1).Bottom,
    Is.EqualTo(layout.Footer.Top + layout.Footer.Bottom).Within(1));
   Assert.That(first.Top, Is.GreaterThan(layout.Footer.Top));
   var lastInRow = layout.Button(layout.Footer.Width < 600 ? 4 : 9, 1);
   Assert.That(first.Left + lastInRow.Right, Is.EqualTo(layout.Footer.Left + layout.Footer.Right).Within(1));
  }

  [TestCase(852, 393, 48, 20)]
  [TestCase(1260, 900, 0, 24)]
  [TestCase(393, 852, 0, 34)]
  [TestCase(1920, 1080, 0, 0)]
  public void TacticalControlsRemainInsideSafeContentWithoutCollisions(int w, int h, int side, int bottom)
  {
   var l = TacticalHudLayout.Create(new Size(w, h), side, side, 10, bottom, 1);
   Assert.That(l.Map.Top, Is.GreaterThanOrEqualTo(l.Header.Bottom));
   Assert.That(l.Map.Bottom, Is.LessThanOrEqualTo(l.Footer.Top));
   Assert.That(l.Header.Left, Is.GreaterThanOrEqualTo(side));
   Assert.That(l.Footer.Bottom, Is.LessThanOrEqualTo(h - bottom));
   Assert.That(l.Map.Height, Is.GreaterThan(50));
   Assert.That(l.Header.Height, Is.GreaterThanOrEqualTo(44));
  }
 }
}
