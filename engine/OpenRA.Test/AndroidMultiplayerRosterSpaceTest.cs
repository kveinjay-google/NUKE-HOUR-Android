using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
namespace OpenRA.Test
{
 [TestFixture]
 public class AndroidMultiplayerRosterSpaceTest
 {
  [TestCase(960, 432)]
  [TestCase(800, 360)]
  [TestCase(1180, 820)]
  public void RosterRetainsMostOfWidthEvenWhenMeasuredLabelsAreShort(int width, int height)
  {
   var policy = IosMenuLayoutPolicy.Create(true, new IosScreenSnapshot(new Size(width,height),new Size(width,height),default));
   var layout = IosLobbyLayout.Create(width,height,policy,false,false,true,true,false,
    new[] {96,48,82,60,70,48},true);
   Assert.That(layout.Players.Width, Is.GreaterThanOrEqualTo((width-policy.Gap)*(policy.IsPhone ? 0.74 : 0.66)));
   Assert.That(layout.Map.Right, Is.LessThanOrEqualTo(width));
   Assert.That(layout.Map.Width, Is.GreaterThanOrEqualTo(2*policy.MinimumTarget));
  }

  [TestCase(960, 432)]
  [TestCase(800, 360)]
  public void ShortLabelsKeepMeasuredWidthsWithBalancedSpacing(int width, int height)
  {
   var policy = IosMenuLayoutPolicy.Create(true, width, height);
   var preferred = new[] { 96, 48, 82, 60, 70, 48 };
   var layout = IosLobbyLayout.Create(width, height, policy, false,
    preferredColumnWidths: preferred, showPlayerScrollbar: true);
   var columns = new[] { layout.PlayerName, layout.PlayerColor, layout.PlayerFaction,
    layout.PlayerTeam, layout.PlayerSpawn, layout.PlayerReady };
   var firstGap = columns[1].X - columns[0].Right;
   Assert.That(firstGap, Is.Positive);
   for (var i = 0; i < columns.Length; i++)
   {
    Assert.That(columns[i].Width, Is.EqualTo(preferred[i]));
    if (i > 0)
     Assert.That(columns[i].X - columns[i - 1].Right, Is.EqualTo(firstGap).Within(1));
   }
   Assert.That(layout.PlayerName.X, Is.Zero);
   Assert.That(layout.PlayerReady.Right, Is.EqualTo(layout.PlayerRow.Width));
  }

  [TestCase(560, 320)]
  [TestCase(800, 360)]
  public void LongLabelsKeepTwoMapTargetsAndAllSixControls(int width, int height)
  {
   var policy = IosMenuLayoutPolicy.Create(true, width, height);
   var layout = IosLobbyLayout.Create(width, height, policy, false,
    preferredColumnWidths: new[] { 480, 48, 320, 60, 96, 48 }, showPlayerScrollbar: true);
   Assert.That(layout.Map.Width, Is.EqualTo(2 * policy.MinimumTarget));
   Assert.That(layout.Map.X, Is.EqualTo(layout.Players.Right + policy.Gap));
   Assert.That(layout.Map.Right, Is.EqualTo(width));
   var right = 0;
   foreach (var column in new[] { layout.PlayerName, layout.PlayerColor, layout.PlayerFaction,
    layout.PlayerTeam, layout.PlayerSpawn, layout.PlayerReady })
   {
    Assert.That(column.Width, Is.GreaterThanOrEqualTo(policy.MinimumTarget));
    Assert.That(column.X, Is.EqualTo(right));
    right = column.Right;
   }
   Assert.That(right, Is.EqualTo(layout.PlayerRow.Width));
  }
 }
}
