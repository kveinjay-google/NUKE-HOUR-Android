using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
 [TestFixture]
 public class LobbyMapDeploymentLayoutTest
 {
  [TestCase(675, 312, 47, 21, 1)]
  [TestCase(956, 440, 62, 21, 3)]
  [TestCase(951, 669, 0, 34, 1)]
  [TestCase(951, 669, 0, 34, 2)]
  [TestCase(1180, 820, 0, 21, 1)]
  public void SovietDeploymentAlignsMapAndActionsInsideSafeArea(int width, int height, int side, int bottom, int scale)
  {
   var screen = new IosScreenSnapshot(new Size(width * scale, height * scale),
    new Size(width, height), new IosSafeAreaInsets(side, 0, side, bottom));
   var layout = new LobbyMapDeploymentLayout(screen);
   foreach (var box in new[] { layout.Title, layout.Map, layout.Count, layout.Random, layout.Back })
    Assert.That(screen.SafeBounds.Contains(box.ToRectangle()), Is.True);
   Assert.That(layout.Title.X, Is.EqualTo(layout.Map.X));
   Assert.That(layout.Title.Right, Is.EqualTo(layout.Map.Right));
   Assert.That(layout.Map.Y - layout.Title.Bottom, Is.GreaterThanOrEqualTo(8 * scale));
   Assert.That(layout.Map.Height, Is.GreaterThan(screen.SafeBounds.Height * 55 / 100));
   Assert.That(layout.Back.Y - layout.Map.Bottom, Is.GreaterThanOrEqualTo(8 * scale));
   Assert.That(layout.Count.X, Is.EqualTo(layout.Map.X));
   Assert.That(layout.Count.Right, Is.LessThan(layout.Random.X));
   Assert.That(layout.Random.Right, Is.LessThan(layout.Back.X));
   Assert.That(layout.Back.Right, Is.EqualTo(layout.Map.Right));
   foreach (var action in new[] { layout.Random, layout.Back })
   {
    Assert.That(action.Y, Is.EqualTo(layout.Count.Y));
    Assert.That(action.Height, Is.GreaterThanOrEqualTo(48 * scale));
    Assert.That(action.Width, Is.GreaterThanOrEqualTo(100 * scale));
   }
  }

  [TestCase(675,312)] [TestCase(740,360)] [TestCase(844,390)] [TestCase(1194,834)] [TestCase(1440,900)]
  public void CenteredPointEditorKeepsPlayersAndTeamsSideBySide(int width, int height)
  {
   var safe = new Rectangle(47, 0, width - 94, height - 21);
   for (var count = 1; count <= 8; count++)
   {
    var box = LobbyMapDeploymentLayout.PointMenu(safe, safe.Location, count);
    Assert.That(box, Is.EqualTo(LobbyMapDeploymentLayout.PointMenu(safe, new int2(safe.Right, safe.Bottom), count)));
    Assert.That(box.X + box.Width / 2, Is.EqualTo(safe.X + safe.Width / 2).Within(1));
    Assert.That(box.Y + box.Height / 2, Is.EqualTo(safe.Y + safe.Height / 2).Within(1));
    Assert.That(box.Bottom, Is.LessThan(safe.Bottom));
    var players = LobbyMapDeploymentLayout.MenuPlayers(box);
    var teams = LobbyMapDeploymentLayout.MenuTeams(box);
    Assert.That(players.Right, Is.LessThan(teams.X));
    Assert.That(players.Y, Is.EqualTo(teams.Y));
    Assert.That(players.Height, Is.EqualTo(teams.Height));
    for (var i = 0; i < count; i++)
    {
     var cell = LobbyMapDeploymentLayout.MenuCell(players, i, count);
     Assert.That(cell.Bottom, Is.LessThanOrEqualTo(players.Bottom));
     Assert.That(cell.Height, Is.GreaterThanOrEqualTo(30));
    }
    var teamCount = count > 4 ? 8 : 4;
    var columns = teamCount > 4 ? 4 : 2;
    var last = LobbyMapDeploymentLayout.MenuCell(teams, teamCount, teamCount + columns, columns);
    Assert.That(last.Bottom, Is.LessThanOrEqualTo(teams.Bottom));
    Assert.That(last.Height, Is.GreaterThanOrEqualTo(44));
   }
  }

  [TestCase(675,312)] [TestCase(844,390)] [TestCase(1194,834)] [TestCase(1440,900)]
  public void MapKeepsIndependentFooterActionClearance(int width, int height)
  {
   var safe = new Rectangle(47, 0, width - 94, height - 21);
   var layout = new LobbyMapDeploymentLayout(safe, 8);
   Assert.That(layout.Back.Bottom, Is.EqualTo(safe.Bottom - 12));
   Assert.That(layout.Map.Height, Is.GreaterThan(safe.Height - 130));
   Assert.That(layout.Random.Y, Is.EqualTo(layout.Back.Y));
   Assert.That(layout.Random.Right, Is.LessThan(layout.Back.X));
   Assert.That(layout.Back.Right, Is.LessThan(layout.Map.Right));
   Assert.That(layout.Back.Y - layout.Map.Bottom, Is.GreaterThanOrEqualTo(16));
   Assert.That(layout.Title.X + (layout.Count.Right - layout.Title.X) / 2, Is.EqualTo(safe.X + safe.Width / 2).Within(1));
  }
 }
}
