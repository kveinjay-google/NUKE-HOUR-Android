using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
 [TestFixture]
 public class HandedControlsTest
 {
  [Test]
  public void ExistingPreferencesDefaultToRightHandedAndCanReset()
  {
   var settings = new GameSettings();
   Assert.That(settings.LeftHandedMode, Is.False);
   InputSettingsLogic.SelectHandedMode(settings, true);
   Assert.That(settings.LeftHandedMode, Is.True);
   InputSettingsLogic.ResetHandedMode(settings);
   Assert.That(settings.LeftHandedMode, Is.False);
  }

  [Test]
  public void HandedModePersistsAndSidebarUsesSafeLeftEdge()
  {
   var settings = new GameSettings { LeftHandedMode = true };
   var restored = new GameSettings();
   FieldLoader.Load(restored, FieldSaver.SaveDifferences(settings, new GameSettings()));
   Assert.That(restored.LeftHandedMode, Is.True);
   Assert.That(HandedControlsLayout.SidebarX(1558, 240, 70, true), Is.EqualTo(70));
   Assert.That(HandedControlsLayout.SidebarX(1558, 240, 70, false), Is.EqualTo(1318));
  }

  [TestCase(1558,720,844,390,55,39)]
  [TestCase(1558,720,844,390,39,55)]
  [TestCase(1260,900,1260,900,0,0)]
  [TestCase(1133,744,1133,744,0,0)]
  public void JoystickAndActionsChangeSidesInsideAsymmetricSafeArea(int w,int h,int nw,int nh,int left,int right)
  {
   var snapshot = new IosScreenSnapshot(new Size(w,h),new Size(nw,nh),new IosSafeAreaInsets(left,0,right,21));
   var normal = IosViewportControlsLayout.Create(snapshot,128,Rectangle.Empty);
   var reversed = IosViewportControlsLayout.Create(snapshot,128,Rectangle.Empty,true);
   var safe = snapshot.SafeBounds;
   Assert.That(reversed.JoystickBounds.Left, Is.GreaterThan(normal.JoystickBounds.Right));
   Assert.That(reversed.JoystickBounds, Is.EqualTo(HandedControlsLayout.Reflect(normal.JoystickBounds,safe,true)));
   Assert.That(safe.Contains(reversed.JoystickBounds), Is.True);
   for(var i=0;i<normal.ActionBounds.Count;i++)
   {
    Assert.That(reversed.ActionBounds[i],Is.EqualTo(HandedControlsLayout.Reflect(normal.ActionBounds[i],safe,true)));
    Assert.That(safe.Contains(reversed.ActionBounds[i]),Is.True);
   }
  }

  [Test]
  public void PresentationTransformPreservesDimensionsAndRoundtripsCustomPositions()
  {
   var safe=new Rectangle(70,10,1400,680);
   var original=new Rectangle(130,400,78,64);
   var mirrored=HandedControlsLayout.Reflect(original,safe,true);
   Assert.That(mirrored.Size,Is.EqualTo(original.Size));
   Assert.That(HandedControlsLayout.Reflect(mirrored,safe,true),Is.EqualTo(original));
   Assert.That(HandedControlsLayout.Reflect(original,safe,false),Is.EqualTo(original));
   var pos=new int2(2157,4312);
   Assert.That(HandedControlsLayout.ReflectNormalized(HandedControlsLayout.ReflectNormalized(pos,true),true),Is.EqualTo(pos));
  }
 }
}
