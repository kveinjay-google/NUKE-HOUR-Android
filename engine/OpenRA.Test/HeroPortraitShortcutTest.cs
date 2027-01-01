using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic.Ingame;
using OpenRA.Primitives;

namespace OpenRA.Test
{
 [TestFixture]
 public class HeroPortraitShortcutTest
 {
  [TestCase("arnd.skirmish", "arnd")]
  [TestCase("republic-tany", "tany")]
  [TestCase("BORIS", "boris")]
  [TestCase("yuripr", "yuripr")]
  [TestCase("ggi", null)]
  [TestCase("e1", null)]
  public void OnlyNamedHeroesReceiveShortcuts(string actor, string expected)
   => Assert.That(HeroPortraitCatalog.Identity(actor), Is.EqualTo(expected));

  [Test]
  public void HeaderChangesInvalidateLayoutEvenWhenTotalIconCountIsUnchanged()
  {
   var snapshot = new IosScreenSnapshot(new Size(844,390),new Size(844,390),default);
   var first = new IosSupportPowerLayoutSignature(snapshot.EffectiveSize,snapshot,6,default,3);
   var next = new IosSupportPowerLayoutSignature(snapshot.EffectiveSize,snapshot,6,default,2);
   Assert.That(first, Is.Not.EqualTo(next));
  }

  [TestCase(844,390)]
  [TestCase(844,390,6)]
  [TestCase(932,430)]
  [TestCase(1133,744)]
  public void HeroesSitAbovePowersOnLeftWithoutCoveringGameControls(int w, int h, int heroes = 4)
  {
   var snapshot = new IosScreenSnapshot(new Size(w,h),new Size(w,h),new IosSafeAreaInsets(40,0,30,20));
   var obstacles = new IosSupportPowerObstacles(
    new IosSupportPowerObstacle(new Rectangle(w-180,0,180,h),true),
    new IosSupportPowerObstacle(new Rectangle(0,h-65,w-180,65),true),
    new IosSupportPowerObstacle(new Rectangle(40,h-220,145,145),true),default);
   var layout = SupportPowerHeroHeaderLayout.Create(true,snapshot,heroes,6,obstacles);
   Assert.That(layout.FitsAll, Is.True);
   Assert.That(layout.Cells.Count, Is.EqualTo(heroes+6));
   var standard = IosSupportPowerLayoutPolicy.Create(true,snapshot,0,obstacles);
   Assert.That(layout.CellSize, Is.EqualTo(standard.CellSize));
   Assert.That(layout.Cells.Take(heroes).Max(c=>c.Bottom), Is.LessThanOrEqualTo(layout.Cells.Skip(heroes).Min(c=>c.Top)));
   Assert.That(layout.Cells[0].Left, Is.LessThan(w/3));
   foreach(var cell in layout.Cells)
   {
    Assert.That(snapshot.SafeBounds.Contains(cell), Is.True);
    Assert.That(obstacles.Visible.Any(o=>o.Bounds.IntersectsWith(cell)), Is.False);
   }
   Assert.That(layout.Cells.SelectMany((a,i)=>layout.Cells.Skip(i+1).Where(b=>a.IntersectsWith(b))).Count(), Is.Zero);
  }
 }
}
