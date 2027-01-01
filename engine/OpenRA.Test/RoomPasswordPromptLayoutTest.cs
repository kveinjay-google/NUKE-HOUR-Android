using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
 [TestFixture]
 public class RoomPasswordPromptLayoutTest
 {
  [TestCase(568,320)]
  [TestCase(844,390)]
  [TestCase(1180,820)]
  [TestCase(1440,900)]
  public void RoomIdentityInputErrorAndActionsHaveSeparateUsableBounds(int width,int height)
  {
   var size=new Size(width,height);
   var layout=new RoomPasswordPromptLayout(new IosScreenSnapshot(size,size,default));
   Assert.That(layout.Panel.X,Is.GreaterThanOrEqualTo(0));
   Assert.That(layout.Panel.Right,Is.LessThanOrEqualTo(width));
   Assert.That(layout.Panel.Bottom,Is.LessThanOrEqualTo(height));
   Assert.That(layout.Title.Bottom,Is.LessThanOrEqualTo(layout.Room.Y));
   Assert.That(layout.Room.Bottom,Is.LessThanOrEqualTo(layout.Password.Y));
   Assert.That(layout.Password.Bottom,Is.LessThanOrEqualTo(layout.Error.Y));
   Assert.That(layout.Error.Bottom,Is.LessThanOrEqualTo(layout.Cancel.Y));
   Assert.That(layout.Cancel.Right,Is.LessThan(layout.Join.X));
   Assert.That(layout.Cancel.Width,Is.EqualTo(layout.Join.Width));
   Assert.That(layout.Join.Height,Is.GreaterThanOrEqualTo(44));
   Assert.That(layout.Join.Right,Is.LessThan(layout.Panel.Width));
   Assert.That(layout.Password.Width-layout.LabelWidth,Is.GreaterThan(180));
  }
 }
}
