using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
 [TestFixture]
 public class LobbyPosterLayoutTest
 {
  [TestCase(581, 291, 1)]
  [TestCase(832, 419, 3)]
  [TestCase(951, 635, 1)]
  [TestCase(951, 635, 2)]
  [TestCase(1180, 820, 1)]
  public void SovietAiStepperPreservesOuterRimAndFullHeightTargets(int width, int height, int scale)
  {
   var layout = new LobbyPosterLayout(width * scale, height * scale, scale, sovietConsole: true);
   var box = layout.AiCountControl;
   foreach (var caption in new[] { 70 * scale, 134 * scale })
   {
    var minus = LobbyPosterLayout.ConsoleStepper(box.Width, box.Height, false, caption);
    var plus = LobbyPosterLayout.ConsoleStepper(box.Width, box.Height, true, caption);
    Assert.That(minus.Hit.X, Is.Zero);
    Assert.That(plus.Hit.Right, Is.EqualTo(box.Width));
    Assert.That(minus.Hit.Width, Is.EqualTo(plus.Hit.Width));
    Assert.That(plus.Hit.X - minus.Hit.Right, Is.GreaterThanOrEqualTo(caption + 24));
    Assert.That(minus.Face.X, Is.EqualTo(box.Width - plus.Face.Right));
    foreach (var step in new[] { minus, plus })
    {
     Assert.That(step.Hit.Width, Is.GreaterThanOrEqualTo(44 * scale));
     Assert.That(step.Hit.Height, Is.EqualTo(box.Height));
     Assert.That(step.Hit.Height, Is.GreaterThanOrEqualTo(44 * scale));
     Assert.That(step.Face.Y, Is.GreaterThanOrEqualTo(5 * scale));
     Assert.That(step.Face.X - step.Hit.X, Is.EqualTo(step.Face.Y));
     Assert.That(step.Hit.Right - step.Face.Right, Is.EqualTo(step.Face.Y));
     Assert.That(box.Height - step.Face.Bottom, Is.EqualTo(step.Face.Y));
    }
   }
  }

  [TestCase(951, 669)]
  [TestCase(1024, 720)]
  [TestCase(1902, 1338)]
  public void ExpandedPhoneConfigurationUsesSafeHeightAndKeepsAllChoicesVisible(int width, int height)
  {
   var screen = new IosScreenSnapshot(new Primitives.Size(width, height), new Primitives.Size(951, 669),
    new IosSafeAreaInsets(0, 0, 0, 34));
   var safe = screen.SafeBounds;
   Assert.That(LobbyConfigurationLayout.IsExpandedPhone(screen, true), Is.True);
   Assert.That(LobbyConfigurationLayout.IsExpandedPhone(screen, false), Is.False);
   var l = new LobbyConfigurationLayout(safe.Width, safe.Height, expandedPhone: true);
   Assert.That(l.Box.Height, Is.EqualTo(height - screen.LogicalPoints(34)));
   Assert.That(l.Box.Width, Is.EqualTo(width));
   AssertThreeColumnSurface(l);
   Assert.That(l.FooterAction(2).Bottom, Is.LessThan(safe.Bottom));
   Assert.That(l.Body(3).Width, Is.GreaterThanOrEqualTo(screen.LogicalPoints(300)));
   Assert.That(l.Body(3).Height, Is.GreaterThanOrEqualTo(screen.LogicalPoints(400)));
   Assert.That(l.FooterHeight, Is.GreaterThanOrEqualTo(screen.LogicalPoints(44)));
   var swatches = Enumerable.Range(0, 9).Select(i => l.Cell(1, i, 3, 3)).ToArray();
   Assert.That(swatches.Min(c => c.Width), Is.GreaterThanOrEqualTo(screen.LogicalPoints(44)));
   Assert.That(swatches.Min(c => c.Height), Is.GreaterThanOrEqualTo(screen.LogicalPoints(44)));
  }

  [TestCase(844, 390, 59, 0, 1)]
  [TestCase(844, 390, 0, 59, 2)]
  [TestCase(956, 440, 62, 62, 2)]
  [TestCase(874, 402, 62, 62, 3)]
  public void BarPhoneConfigurationKeepsAllControlsInsideCameraAndGestureInsets(
   int width, int height, int left, int right, int scale)
  {
   var screen = new IosScreenSnapshot(new Primitives.Size(width * scale, height * scale),
    new Primitives.Size(width, height), new IosSafeAreaInsets(left, 0, right, 21));
   var poster = MultiplayerScreenLayout.PhoneSurfaceBounds(screen, screen.LogicalPoints(28));
   var root = MultiplayerScreenLayout.ConfigurationBounds(screen, true,
    new OpenRA.Widgets.WidgetBounds(0, 0, poster.Width, poster.Height), new int2(poster.X, poster.Y));
   var l = new LobbyConfigurationLayout(root.Width, root.Height, fullScreen: true);
   AssertThreeColumnSurface(l);
   var x = poster.X + root.X + l.Box.X;
   var y = poster.Y + root.Y + l.Box.Y;
   Assert.That(new Primitives.Rectangle(x, y, l.Box.Width, l.Box.Height), Is.EqualTo(screen.SafeBounds));
   Assert.That(x + l.Panel(0).Left, Is.GreaterThan(screen.SafeBounds.Left));
   Assert.That(x + l.Panel(3).Right, Is.LessThan(screen.SafeBounds.Right));
   Assert.That(y + l.FooterAction(2).Bottom, Is.LessThan(screen.SafeBounds.Bottom));
  }

  [TestCase(844, 390)]
  [TestCase(956, 440)]
  [TestCase(1024, 768)]
  [TestCase(1180, 820)]
  public void ExpandedPhoneDoesNotReplaceBarPhoneOrTabletGeometry(int width, int height)
  {
   var size = new Primitives.Size(width, height);
   Assert.That(LobbyConfigurationLayout.IsExpandedPhone(new IosScreenSnapshot(size, size, default), true), Is.False);
  }

  [TestCase(844,390,1f)] [TestCase(1440,660,1.5f)] [TestCase(1180,820,1f)]
  public void AllLobbyModulesStayInsideOuterMetalRail(int width,int height,float scale)
  {
   foreach(var count in new[]{3,4,5,8})
   {
    var l=new LobbyPosterLayout(width,height,scale,true,count);
    Assert.That(l.OuterInset,Is.GreaterThan(l.Gap));
    var boxes=new[]{l.Header,l.Footer,l.Map,l.Start,l.AiCountControl};
    foreach(var b in boxes)
    {
     Assert.That(b.X,Is.GreaterThanOrEqualTo(l.OuterInset));
     Assert.That(b.Y,Is.GreaterThanOrEqualTo(l.OuterInset));
     Assert.That(b.Right,Is.LessThanOrEqualTo(width-l.OuterInset));
     Assert.That(b.Bottom,Is.LessThanOrEqualTo(height-l.OuterInset));
    }
    for(var n=0;n<l.VisibleCapacity;n++)
    {
     Assert.That(l.Card(n).X,Is.GreaterThanOrEqualTo(l.OuterInset));
     Assert.That(l.Card(n).Bottom,Is.LessThan(l.Footer.Y));
    }
   }
  }
  [TestCase("america")] [TestCase("england")] [TestCase("france")] [TestCase("germany")] [TestCase("korea")]
  [TestCase("russia")] [TestCase("cuba")] [TestCase("libya")] [TestCase("iraq")]
  public void CountryPortraitsAreDistinctFromGenericFactionArt(string country)
  {
   Assert.That(LobbyPosterPolicy.Portrait(country,"Allies",null,null),Is.EqualTo("country-"+country));
  }
  [Test]
  public void CountryPortraitHonorsRepublicOverrideAndUnknownFactionFallback()
  {
   Assert.That(LobbyPosterPolicy.Portrait("cuba","Soviets","republic","china"),Is.EqualTo("country-china"));
   Assert.That(LobbyPosterPolicy.Portrait("custom","Soviets",null,"custom"),Is.EqualTo("soviet"));
   Assert.That(LobbyPosterPolicy.Portrait("Random","Allies",null,null),Is.EqualTo("allies"));
   Assert.That(LobbyPosterPolicy.Portrait("yuri","Yuri",null,null),Is.EqualTo("yuri"));
  }
  [TestCase(740, 360)]
  [TestCase(1180, 820)]
  [TestCase(1194, 834)]
  [TestCase(1440, 900)]
  [TestCase(1920, 1080)]
  public void ConfigurationModulesAndFooterShareAlignedBoundsInsideOuterRail(int width, int height)
  {
   var l = new LobbyConfigurationLayout(width, height);
   Assert.That(l.Box.X, Is.EqualTo((width - l.Box.Width) / 2));
   Assert.That(l.Box.Y, Is.EqualTo((height - l.Box.Height) / 2));
   Assert.That(l.Box.Right, Is.LessThanOrEqualTo(width));
   Assert.That(l.Box.Bottom, Is.LessThanOrEqualTo(height));
   AssertThreeColumnSurface(l);
  }

  [TestCase(832, 419, 1, false)]
  [TestCase(832, 419, 3, false)]
  [TestCase(951, 635, 1, true)]
  [TestCase(951, 635, 2, true)]
  public void SovietTeamAndRandomButtonsKeepTheirPhysicalSize(int width, int height, int scale, bool expanded)
  {
   var l = new LobbyConfigurationLayout(width * scale, height * scale, true, expanded,
    sovietConsole: true, touchTarget: 44 * scale);
   Assert.That(l.RandomRowHeight, Is.GreaterThanOrEqualTo(44 * scale));
   for (var i = 0; i < 8; i++)
    Assert.That(l.TeamCell(i, 8).Width, Is.GreaterThanOrEqualTo(44 * scale));
  }

  [TestCase(740, 360, true, false)]
  [TestCase(832, 419, true, false)]
  [TestCase(951, 635, true, true)]
  [TestCase(1180, 820, false, false)]
  [TestCase(1440, 900, false, false)]
  public void SovietConfigurationKeepsFlagsTeamsSpawnsAndActionsVisible(int width, int height, bool fullScreen, bool expanded)
  {
   foreach (var bot in new[] { false, true })
   {
    var l = new LobbyConfigurationLayout(width, height, fullScreen, expanded, sovietConsole: true, manageSlot: bot);
    var country = l.Panel(0);
    var colors = l.Panel(1);
    var teams = l.Panel(2);
    var map = l.Panel(3);
    var done = l.FooterAction(2);
    var content = new Primitives.Rectangle(0, 0, l.Box.Width, l.Box.Height);
    var boxes = Enumerable.Range(0, 4).Select(l.Panel)
     .Concat(Enumerable.Range(bot ? 0 : 2, bot ? 3 : 1).Select(l.FooterAction))
     .Select(b => b.ToRectangle()).ToArray();
    for (var i = 0; i < boxes.Length; i++)
    {
     Assert.That(content.Contains(boxes[i]), Is.True);
     for (var j = 0; j < i; j++)
      Assert.That(boxes[i].IntersectsWith(boxes[j]), Is.False);
    }

    Assert.That(done.Left, Is.EqualTo(map.Left));
    Assert.That(done.Right, Is.EqualTo(map.Right));
    Assert.That(done.Bottom, Is.EqualTo(l.Box.Height - l.OuterInset));
    Assert.That(country.Bottom, Is.EqualTo(bot ? l.FooterTop - l.Gap : done.Bottom));
    if (expanded || !fullScreen)
    {
     Assert.That(country.Right + l.Gap, Is.EqualTo(map.Left));
     Assert.That(map.Bottom + l.Gap, Is.EqualTo(colors.Top));
     Assert.That(colors.Top, Is.EqualTo(teams.Top));
     Assert.That(colors.Right + l.Gap, Is.EqualTo(teams.Left));
     Assert.That(teams.Bottom + l.Gap, Is.EqualTo(done.Top));
    }
    else
    {
     Assert.That(country.Right + l.Gap, Is.EqualTo(colors.Left));
     Assert.That(colors.Bottom + l.Gap, Is.EqualTo(teams.Top));
     Assert.That(teams.Right + l.Gap, Is.EqualTo(map.Left));
     Assert.That(teams.Bottom, Is.EqualTo(country.Bottom));
     Assert.That(map.Bottom + l.Gap, Is.EqualTo(done.Top));
    }

    var gridHeight = l.CountryGridHeight(4, true);
    var flags = Enumerable.Range(0, 16).Select(i => l.CountryCell(i, 4, 4, -1, 3).ToRectangle()).ToArray();
    AssertGrid(flags, new Primitives.Rectangle(0, 0, l.Body(0).Width, gridHeight), 4, 4);
    Assert.That(flags.Min(c => c.Height), Is.GreaterThanOrEqualTo(44));
    var random = Enumerable.Range(0, 3).Select(i => l.CountryCell(-1, 4, 4, i, 3).ToRectangle()).ToArray();
    AssertGrid(random, new Primitives.Rectangle(0, gridHeight + l.Gap, l.Body(0).Width, l.RandomRowHeight), 3, 1);
    Assert.That(random.Last().Bottom, Is.EqualTo(l.Body(0).Height));
    Assert.That(l.RandomRowHeight, Is.GreaterThanOrEqualTo(44));

    var swatches = Enumerable.Range(0, 9).Select(i => l.Cell(1, i, 3, 3).ToRectangle()).ToArray();
    AssertGrid(swatches, l.Body(1).ToRectangle(), 3, 3);
    Assert.That(swatches.Min(c => c.Height), Is.GreaterThanOrEqualTo(35));
    foreach (var count in new[] { 4, 8 })
    {
     var cells = Enumerable.Range(0, count).Select(i => l.TeamCell(i, count).ToRectangle()).ToArray();
     AssertGrid(cells, l.Body(2).ToRectangle(), count / 2, 2);
     Assert.That(cells.Min(c => c.Width), Is.GreaterThanOrEqualTo(count == 4 ? 44 : 28));
     Assert.That(cells.Min(c => c.Height), Is.GreaterThanOrEqualTo(36));
    }
   }
  }

  [TestCase(740, 360)]
  [TestCase(832, 419)]
  [TestCase(951, 635)]
  [TestCase(1180, 820)]
  [TestCase(1440, 900)]
  public void SovietRoomKeepsPlayerCardsBesideMapAndStartButton(int width, int height)
  {
   foreach (var seats in new[] { 4, 8 })
   {
    var l = new LobbyPosterLayout(width, height, 1, playerCount: seats, sovietConsole: true);
    Assert.That(l.VisibleCapacity, Is.EqualTo(seats));
    Assert.That(l.Map.Left, Is.EqualTo(l.Start.Left));
    Assert.That(l.Map.Right, Is.EqualTo(l.Start.Right));
    Assert.That(l.Map.Bottom + l.Gap, Is.EqualTo(l.Start.Top));
    for (var i = 0; i < seats; i++)
    {
     var card = l.Card(i);
     Assert.That(card.Top, Is.GreaterThan(l.Header.Bottom));
     Assert.That(card.Bottom, Is.LessThan(l.Footer.Top));
     Assert.That(card.Right, Is.LessThan(l.Map.Left));
     for (var j = 0; j < i; j++)
      Assert.That(card.ToRectangle().IntersectsWith(l.Card(j).ToRectangle()), Is.False);
    }
   }
  }

  static void AssertThreeColumnSurface(LobbyConfigurationLayout l)
  {
   var country = l.Panel(0);
   var colors = l.Panel(1);
   var teams = l.Panel(2);
   var map = l.Panel(3);
   Assert.That(l.Gap, Is.GreaterThan(0));
   Assert.That(l.OuterInset, Is.GreaterThan(l.Gap));
   Assert.That(l.ContentTop, Is.EqualTo(l.OuterInset));
   Assert.That(l.TitleHeight, Is.GreaterThanOrEqualTo(28));
   Assert.That(l.CountryColumns, Is.EqualTo(4));
   Assert.That(country.Left, Is.EqualTo(l.OuterInset));
   Assert.That(country.Top, Is.EqualTo(l.ContentTop));
   Assert.That(country.Right + l.Gap, Is.EqualTo(colors.Left));
   Assert.That(colors.Top, Is.EqualTo(country.Top));
   Assert.That(colors.Bottom + l.Gap, Is.EqualTo(teams.Top));
   Assert.That(teams.Left, Is.EqualTo(colors.Left));
   Assert.That(teams.Right, Is.EqualTo(colors.Right));
   Assert.That(teams.Bottom, Is.EqualTo(country.Bottom));
   Assert.That(colors.Right + l.Gap, Is.EqualTo(map.Left));
   Assert.That(map.Top, Is.EqualTo(country.Top));
   Assert.That(map.Bottom, Is.EqualTo(country.Bottom));
   Assert.That(map.Right, Is.EqualTo(l.Box.Width - l.OuterInset));
   Assert.That(map.Bottom + l.Gap, Is.EqualTo(l.FooterTop));
   Assert.That(map.Width / (double)(map.Right - country.Left), Is.InRange(.34, .41));
   for (var i = 0; i < 4; i++)
   {
    var body = l.Body(i);
    Assert.That(body.Left, Is.GreaterThan(0));
    Assert.That(body.Top, Is.GreaterThan(l.TitleHeight));
    Assert.That(body.Right, Is.LessThan(l.Panel(i).Width));
    Assert.That(body.Bottom, Is.LessThan(l.Panel(i).Height));
   }

   var swatches = Enumerable.Range(0, 9).Select(i => l.Cell(1, i, 3, 3).ToRectangle()).ToArray();
   AssertGrid(swatches, l.Body(1).ToRectangle(), 3, 3);
   var actions = Enumerable.Range(0, 3).Select(l.FooterAction).ToArray();
   for (var i = 0; i < actions.Length; i++)
   {
    Assert.That(actions[i].Top, Is.EqualTo(l.FooterTop));
    Assert.That(actions[i].Bottom, Is.EqualTo(l.Box.Height - l.OuterInset));
    Assert.That(actions[i].Width, Is.GreaterThan(0));
    Assert.That(actions[i].Height, Is.GreaterThanOrEqualTo(44));
    if (i > 0) Assert.That(actions[i].Left, Is.GreaterThan(actions[i - 1].Right));
   }
   Assert.That(actions[2].Right, Is.EqualTo(map.Right));
   Assert.That(actions[2].Width, Is.EqualTo((map.Right - country.Left) * 35 / 100).Within(1));
   Assert.That(actions[2].Height, Is.InRange(44, 106));
   Assert.That(actions[2].Height, Is.EqualTo(System.Math.Clamp(l.Box.Height * .105, 44, 106)).Within(1));
  }

  static void AssertGrid(Primitives.Rectangle[] cells, Primitives.Rectangle body, int columns, int rows)
  {
   Assert.That(cells.Length, Is.EqualTo(rows * columns));
   Assert.That(cells.Select(c => c.X).Distinct().Count(), Is.EqualTo(columns));
   Assert.That(cells.Select(c => c.Y).Distinct().Count(), Is.EqualTo(rows));
   Assert.That(cells.First().TopLeft, Is.EqualTo(body.TopLeft));
   Assert.That(cells.Last().BottomRight, Is.EqualTo(body.BottomRight));
   Assert.That(cells.Max(c => c.Height) - cells.Min(c => c.Height), Is.LessThanOrEqualTo(1));
   Assert.That(cells.Max(c => c.Width) - cells.Min(c => c.Width), Is.LessThanOrEqualTo(1));
   for (var i = 0; i < cells.Length; i++)
   {
    var cell = cells[i];
    Assert.That(body.Contains(cell), Is.True);
    Assert.That(cell.Width, Is.GreaterThan(0));
    Assert.That(cell.Height, Is.GreaterThan(0));
    if (i % columns > 0) Assert.That(cell.Left, Is.GreaterThan(cells[i - 1].Right));
    if (i >= columns) Assert.That(cell.Top, Is.GreaterThan(cells[i - columns].Bottom));
   }
  }

  [TestCase(1,0,4)] [TestCase(4,0,4)] [TestCase(5,0,8)] [TestCase(8,0,8)]
  [TestCase(3,7,8)] [TestCase(4,4,4)]
  public void ConfigurationTeamChoicesUseLivePlayersAndKeepExistingHigherTeamsVisible(int players, int highestTeam, int expected)
  {
   Assert.That(LobbyConfigurationLayout.TeamChoiceCount(players, highestTeam), Is.EqualTo(expected));
  }

  [TestCase(740, 360, true, false)]
  [TestCase(832, 419, true, false)]
  [TestCase(951, 635, true, true)]
  [TestCase(1180, 820, false, false)]
  [TestCase(1440, 900, false, false)]
  public void ConfigurationTeamsFillTwoRowsAsRosterChanges(int width, int height, bool fullScreen, bool expanded)
  {
   var l = new LobbyConfigurationLayout(width, height, fullScreen, expanded);
   foreach (var teams in new[] { 4, 8 })
   {
    var cells = Enumerable.Range(0, teams).Select(i => l.TeamCell(i, teams).ToRectangle()).ToArray();
    AssertGrid(cells, l.Body(2).ToRectangle(), teams / 2, 2);
    Assert.That(cells.Min(c => c.Width), Is.GreaterThanOrEqualTo(teams == 4 ? 44 : 28));
    Assert.That(cells.Min(c => c.Height), Is.GreaterThanOrEqualTo(36));
   }
  }

  [TestCase(0,1,1)] [TestCase(1,1,0)] [TestCase(8,8,0)] [TestCase(2,4,4)]
  public void RepeatingSelectedTeamClearsIt(int current, int selected, int expected)
  {
   Assert.That(LobbyConfigurationLayout.ToggleTeam(current, selected), Is.EqualTo(expected));
  }

  [TestCase("america")] [TestCase("korea")] [TestCase("france")] [TestCase("germany")]
  [TestCase("england")] [TestCase("russia")] [TestCase("cuba")] [TestCase("libya")]
  [TestCase("iraq")] [TestCase("yuri")] [TestCase("Random")]
  [TestCase("random-allies")] [TestCase("random-soviets")]
  public void CountrySelectorMatchesPlayerCardArtworkAtEverySize(string country)
  {
   Assert.That(LobbyPosterPolicy.SelectionFlag(country,null,null),Is.EqualTo(LobbyPosterPolicy.Flag(country,null,null)));
  }
  [TestCase(false)] [TestCase(true)]
  public void RandomCountryIsLastWithoutDroppingChoices(bool custom)
  {
   var ids=new[]{"Random","random-allies","america","russia","random-soviets","cuba"};
   var result=LobbyPosterPolicy.SelectionCountries(ids,custom);
   Assert.That(result.Skip(result.Length-3),Is.EqualTo(new[]{"random-allies","random-soviets","Random"}));
   Assert.That(result,Is.EquivalentTo(ids));
   Assert.That(LobbyPosterPolicy.SelectionFlag("cuba","republic","china"),Is.EqualTo(LobbyPosterPolicy.Flag("cuba","republic","china")));
  }
  [TestCase(740, 360, true, false)]
  [TestCase(844, 390, true, false)]
  [TestCase(951, 635, true, true)]
  [TestCase(1180, 820, false, false)]
  [TestCase(1440, 900, false, false)]
  public void FrontiersFormOneRowWithoutShrinkingExistingControls(int width, int height, bool fullScreen, bool expanded)
  {
   var previous = new[] { "america", "korea", "france", "germany", "england", "russia", "cuba", "libya", "iraq", "yuri", "china", "japan" };
   var frontiers = new[] { "vietnam", "india", "mongolia", "turkey" };
   var random = new[] { "random-allies", "random-soviets", "Random" };
   var available = random.Reverse().Concat(frontiers.Reverse()).Concat(previous);
   var selected = LobbyPosterPolicy.SelectionCountries(available, false);
   var regular = selected.Except(random).ToArray();
   Assert.That(selected, Is.EqualTo(previous.Concat(frontiers).Concat(random)));
   var layout = new LobbyConfigurationLayout(width, height, fullScreen, expanded);
   var columns = layout.CountryColumnsFor(regular, false);
   Assert.That(columns, Is.EqualTo(4));
   Assert.That(regular.Skip(3 * columns), Is.EqualTo(frontiers));
   var country = layout.Body(0);
   foreach (var count in new[] { previous.Length, regular.Length })
   {
    var rows = count / columns;
    var gridHeight = layout.CountryGridHeight(rows, true);
    var flags = Enumerable.Range(0, count).Select(i => layout.CountryCell(i, columns, rows, -1, random.Length).ToRectangle()).ToArray();
    AssertGrid(flags, new Primitives.Rectangle(0, 0, country.Width, gridHeight), columns, rows);
    Assert.That(flags.Min(c => c.Width), Is.GreaterThanOrEqualTo(52));
    Assert.That(flags.Min(c => c.Height), Is.GreaterThanOrEqualTo(44));
    var randomCells = Enumerable.Range(0, random.Length).Select(i => layout.CountryCell(-1, columns, rows, i, random.Length).ToRectangle()).ToArray();
    AssertGrid(randomCells, new Primitives.Rectangle(0, gridHeight + layout.Gap, country.Width, layout.RandomRowHeight), 3, 1);
    Assert.That(randomCells.First().Top, Is.EqualTo(flags.Last().Bottom + layout.Gap));
    Assert.That(randomCells.Last().Bottom, Is.EqualTo(country.Height));
    Assert.That(layout.RandomRowHeight, Is.LessThan(flags.Min(c => c.Height)));
   }

   Assert.That(layout.CountryColumnsFor(previous, false), Is.EqualTo(layout.CountryColumns));
   Assert.That(layout.CountryColumnsFor(regular, true), Is.EqualTo(layout.CountryColumns));
   Assert.That(LobbyPosterPolicy.SelectionCountries(available, true),
    Is.EqualTo(frontiers.Reverse().Concat(previous).Concat(random)));
   Assert.That(LobbyPosterPolicy.SelectionCountries(new[] { "india", "custom", "turkey" }, false),
    Is.EquivalentTo(new[] { "india", "custom", "turkey" }));
  }

  [TestCase(0)]
  [TestCase(3)]
  public void CustomFactionGridCanScrollWithoutClippingOrOverlappingTheLastRow(int randomCount)
  {
   var layout = new LobbyConfigurationLayout(740, 360, fullScreen: true);
   var body = layout.Body(0);
   const int rows = 8;
   var height = layout.CountryGridHeight(rows, randomCount > 0);
   var cells = Enumerable.Range(0, 4 * rows).Select(i => layout.CountryCell(i, 4, rows, -1, randomCount).ToRectangle()).ToArray();
   AssertGrid(cells, new Primitives.Rectangle(0, 0, body.Width, height), 4, rows);
   Assert.That(height, Is.GreaterThan(body.Height));
   Assert.That(cells.Min(c => c.Height), Is.GreaterThanOrEqualTo(44));
   if (randomCount > 0)
   {
    var last = layout.CountryCell(-1, 4, rows, randomCount - 1, randomCount);
    Assert.That(last.Top, Is.EqualTo(height + layout.Gap));
    Assert.That(last.Right, Is.EqualTo(body.Width));
    Assert.That(last.Bottom, Is.EqualTo(height + layout.Gap + layout.RandomRowHeight));
   }
  }

  [TestCase(170,7)] [TestCase(400,5)]
  public void CountryGridGivesCompactPhoneEmblemsMoreHeight(int height,int columns)
  {
   Assert.That(LobbyPosterPolicy.CountryColumns(height),Is.EqualTo(columns));
  }
  [TestCase(true)] [TestCase(false)]
  public void FooterActionsDoNotDuplicateHeaderNavigation(bool skirmish)
  {
   var actions=LobbyPosterPolicy.FooterActions(skirmish);
   Assert.That(actions,Is.EqualTo(skirmish?new[]{"ai-count","back"}:new[]{"back","chat","mods"}));
   Assert.That(actions.Distinct().Count(),Is.EqualTo(actions.Length));
   var l=new LobbyPosterLayout(844,390,1,true,4);
   for(var i=0;i<actions.Length;i++)
   {
    var box=l.Setting(i,actions.Length);
    if(i>0) Assert.That(box.X-l.Setting(i-1,actions.Length).Right,Is.EqualTo(l.Gap));
    Assert.That(box.Width,Is.InRange(l.Setting(0,actions.Length).Width-1,l.Setting(0,actions.Length).Width+1));
   }
   Assert.That(l.Setting(actions.Length-1,actions.Length).Right,Is.EqualTo(l.Setting(3).Right));
  }
  [TestCase(200,46)] [TestCase(300,52)] [TestCase(416,156)] [TestCase(520,180)]
  public void PlayerSlotContentHasBalancedMarginsAndCenteredIcons(int width,int height)
  {
   var l=new LobbyPlayerBadgeLayout(width,height);
   Assert.That(l.Portrait.X,Is.GreaterThanOrEqualTo(width/20));
   Assert.That(width-l.Color.Right,Is.EqualTo(l.Portrait.X));
   var boxes=new[]{l.Portrait,l.Identity,l.Faction,l.Team,l.Spawn,l.Color};
   for(var i=0;i<boxes.Length;i++)
   {
    Assert.That(boxes[i].Y*2+boxes[i].Height,Is.InRange(height-1,height));
    Assert.That(boxes[i].Y,Is.GreaterThanOrEqualTo(4));
    if(i>0) Assert.That(boxes[i].X-boxes[i-1].Right,Is.GreaterThanOrEqualTo(3));
   }
  }
  [TestCase(144,224)] [TestCase(294,224)] [TestCase(205,638)] [TestCase(250,706)]
  public void VerticalCardsKeepPassiveMetadataCompactBelowName(int width,int height)
  {
   var l=new LobbyPlayerBadgeLayout(width,height,true);
   Assert.That(l.Portrait.X,Is.GreaterThanOrEqualTo(6));
   Assert.That(l.Identity.Bottom,Is.LessThan(l.Faction.Y));
   foreach(var chip in new[]{l.Faction,l.Team,l.Spawn,l.Color})
   {
    Assert.That(chip.Width,Is.InRange(12,26));
    Assert.That(chip.Height,Is.EqualTo(chip.Width));
    Assert.That(chip.Y,Is.EqualTo(l.Faction.Y));
    Assert.That(chip.Bottom,Is.LessThan(l.Portrait.Bottom));
   }
  }
  [TestCase(844,390,2,4,4)] [TestCase(844,390,3,4,4)] [TestCase(844,390,5,8,2)]
  [TestCase(1180,820,2,4,4)] [TestCase(1180,820,4,4,4)] [TestCase(1180,820,8,8,2)]
  [TestCase(1440,900,1,4,4)] [TestCase(1440,900,4,4,4)] [TestCase(1440,900,6,8,2)]
  public void PlayerCountSelectsBalancedCardGrid(int width,int height,int players,int capacity,int columns)
  {
   var l=new LobbyPosterLayout(width,height,1,true,players);
   Assert.That(l.VisibleCapacity,Is.EqualTo(capacity));
   for(var i=0;i<capacity;i++)
   {
    var c=l.Card(i);
    Assert.That(c.Y,Is.GreaterThan(l.Header.Bottom));
    Assert.That(c.Bottom,Is.LessThan(l.Footer.Y));
    Assert.That(c.Right,Is.LessThan(l.Map.X));
    if(l.VisibleCapacity<=4)
    {
     Assert.That(c.Y,Is.EqualTo(l.Map.Y));
     Assert.That(c.Bottom,Is.EqualTo(l.Map.Bottom));
    }
    if(i>=columns) Assert.That(c.Y,Is.GreaterThan(l.Card(i-columns).Bottom));
    for(var j=0;j<i;j++) Assert.That(c.ToRectangle().IntersectsWith(l.Card(j).ToRectangle()),Is.False);
   }
   Assert.That(l.Card(capacity-1).Right,Is.EqualTo(l.Setting(3).Right));
  }
  [TestCase(1,4)] [TestCase(2,4)] [TestCase(3,4)] [TestCase(4,4)]
  [TestCase(5,8)] [TestCase(8,8)]
  public void ChangingAiCountSelectsMatchingCardCapacity(int count,int expected)
  {
   var occupied=Enumerable.Range(0,8).Select(i=>i<count).ToArray();
   var seats=LobbyPosterPolicy.VisibleSeats(occupied,new bool[8]);
   Assert.That(seats.Length,Is.EqualTo(expected));
   Assert.That(seats.Count(i=>occupied[i]),Is.EqualTo(count));
   Assert.That(new LobbyPosterLayout(844,390,1,true,count).VisibleCapacity,Is.EqualTo(expected));
  }
  [Test]
  public void AdaptiveSeatsKeepOccupiedSparseSlotsAndFillWithOpenSlots()
  {
   var seats=LobbyPosterPolicy.VisibleSeats(new[]{false,false,false,false,false,false,false,true},new[]{false,false,false,false,false,false,false,true});
   Assert.That(seats,Is.EqualTo(new[]{7,0,1,2}));
   Assert.That(LobbyPosterPolicy.VisibleSeats(new[]{true,true,true,false,false,false,false,false},new bool[8]),Is.EqualTo(new[]{0,1,2,3}));
  }
  [TestCase(1)] [TestCase(2)] [TestCase(3)]
  public void SmallMapsUseOnlyLegalCardColumns(int capacity)
  {
   var layout=new LobbyPosterLayout(844,390,1,true,1,capacity);
   Assert.That(layout.VisibleCapacity,Is.EqualTo(capacity));
   Assert.That(layout.Card(capacity-1).Right,Is.EqualTo(layout.Setting(3).Right));
   Assert.That(layout.Card(0).Bottom,Is.EqualTo(layout.Map.Bottom));
  }
  [TestCase(844,390)] [TestCase(1194,834)] [TestCase(1440,900)]
  public void UnifiedAiControlKeepsSeparateHitAreasAndAlignedBack(int width,int height)
  {
   var layout=new LobbyPosterLayout(width,height,1,true,4);
   var control=layout.AiCountControl;
   var minus=LobbyPosterLayout.StepperHitArea(control.Width,control.Height,false);
   var plus=LobbyPosterLayout.StepperHitArea(control.Width,control.Height,true);
   Assert.That(minus.X,Is.GreaterThanOrEqualTo(0));
   Assert.That(control.Width-plus.Right,Is.InRange(minus.X,minus.X+1));
   Assert.That(plus.X-minus.Right,Is.LessThanOrEqualTo(System.Math.Max(120,control.Height*2)));
   Assert.That(minus.Width,Is.GreaterThanOrEqualTo(44));
   Assert.That(plus.X,Is.GreaterThan(minus.Right));
   Assert.That(control.Right+layout.Gap,Is.EqualTo(layout.Setting(3).X));
  }
  [TestCase(40,25)] [TestCase(54,34)]
  public void TeamNumberHasLargeCenteredInkArea(int width,int height)
  {
   var area=LobbyPosterPolicy.TeamNumberArea(new OpenRA.Widgets.WidgetBounds(0,0,width,height));
   Assert.That(area.Width,Is.GreaterThanOrEqualTo(width/2));
   Assert.That(area.Height,Is.GreaterThanOrEqualTo(height*2/3));
   Assert.That(area.X*2+area.Width,Is.InRange(width-1,width));
   Assert.That(area.Y*2+area.Height,Is.InRange(height-1,height));
  }
  [TestCase("Random")] [TestCase("random-allies")] [TestCase("random-soviets")]
  public void RandomFactionsUseDedicatedGeneratedEmblems(string faction)
  {
   Assert.That(LobbyPosterPolicy.Flag(faction,null,null),Is.EqualTo(("flags-hd",faction)));
  }
  [TestCase(1,4,8,10)] [TestCase(-1,3,7,11)] [TestCase(0,7,10,2)]
  public void BadgeCentersActualInkRatherThanFontLineHeight(int x,int y,int width,int height)
  {
   var area=new OpenRA.Widgets.WidgetBounds(100,50,30,20);
   var glyph=new OpenRA.Primitives.Rectangle(x,y,width,height);
   var origin=LobbyPosterPolicy.BadgeTextOrigin(area,glyph);
   Assert.That(origin.X+x+width/2,Is.InRange(area.X+area.Width/2-1,area.X+area.Width/2));
   Assert.That(origin.Y+y+height/2,Is.InRange(area.Y+area.Height/2-1,area.Y+area.Height/2));
  }
  [TestCase(200,46)] [TestCase(290,60)] [TestCase(440,140)] [TestCase(540,180)]
  public void MilitaryCardBadgesStaySeparateAndKeepIdentityReadable(int width,int height)
  {
   var l=new LobbyPlayerBadgeLayout(width,height);
   Assert.That(l.Identity.Width,Is.GreaterThanOrEqualTo(48));
   Assert.That(l.Identity.Right,Is.LessThanOrEqualTo(l.Team.X));
   Assert.That(l.Team.Right,Is.LessThanOrEqualTo(l.Spawn.X));
   Assert.That(l.Spawn.Right,Is.LessThanOrEqualTo(l.Color.X));
   Assert.That(l.Color.Right,Is.LessThanOrEqualTo(width));
   Assert.That(l.Team.Width,Is.EqualTo(l.Team.Height));
   Assert.That(l.Faction.Width,Is.EqualTo(l.Team.Width));
   Assert.That(l.Color.Width,Is.EqualTo(l.Team.Width));
   Assert.That(l.Spawn.Width,Is.EqualTo(l.Spawn.Height));
  }
  [TestCase(852,393)] [TestCase(1180,820)] [TestCase(1440,900)]
  public void ShortModLibraryFitsContentAndStaysCentered(int width,int height)
  {
   var l=new LobbyPosterLayout(width,height,1);
   var row=System.Math.Max(44,l.Header.Height);
   var box=l.ModLibrary(2);
   var columns=l.Modal.Width>=540?2:1;
   var rows=(2+columns-1)/columns;
   Assert.That(box.Height,Is.EqualTo(System.Math.Min(l.Modal.Height,rows*(System.Math.Max(90,row*2)+l.Gap)+2*row+5*l.Gap)));
   Assert.That(box.Y*2+box.Height,Is.InRange(height-1,height+1));
   Assert.That(l.ModLibrary(100).Height,Is.EqualTo(l.Modal.Height));
  }
  [TestCase(568,320)] [TestCase(750,354)] [TestCase(852,393)]
  [TestCase(1180,820)] [TestCase(1366,1024)] [TestCase(1024,600)]
  public void EightSeatsStayInsideTheirOwnRegion(int width,int height)
  {
   var l = new LobbyPosterLayout(width,height,1);
   for(var i=0;i<8;i++)
   {
    var c=l.Card(i);
    Assert.That(c.X,Is.GreaterThanOrEqualTo(0));
    Assert.That(c.Right,Is.LessThan(l.Map.X));
    if(l.VisibleCapacity<=4)
    {
     Assert.That(c.Y,Is.EqualTo(l.Map.Y));
     Assert.That(c.Bottom,Is.EqualTo(l.Map.Bottom));
    }
    Assert.That(c.Y,Is.GreaterThanOrEqualTo(l.Header.Bottom));
    Assert.That(c.Bottom,Is.LessThan(l.Footer.Y));
    for(var j=0;j<i;j++) Assert.That(c.ToRectangle().IntersectsWith(l.Card(j).ToRectangle()),Is.False);
   }
   Assert.That(l.Modal.Right,Is.LessThanOrEqualTo(width));
   Assert.That(l.Modal.Bottom,Is.LessThanOrEqualTo(height));
   Assert.That(l.Choice(9).Width,Is.EqualTo(l.Choice(0).Width));
   Assert.That(l.Choice(9).X,Is.EqualTo(l.Choice(0).X));
  }
  [TestCase(568,320)] [TestCase(853,393)] [TestCase(1180,820)] [TestCase(1366,1024)]
  public void FooterControlsAlignExactlyWithPlayerAndMapColumns(int width,int height)
  {
   var l=new LobbyPosterLayout(width,height,1);
   Assert.That(l.Start.X,Is.EqualTo(l.Map.X));
   Assert.That(l.Start.Right,Is.EqualTo(l.Map.Right));
   Assert.That(l.Setting(0).X,Is.EqualTo(l.Card(0).X));
   Assert.That(l.Setting(3).Right,Is.EqualTo(l.Card(1).Right));
   for(var i=1;i<4;i++)
    Assert.That(l.Setting(i).X,Is.EqualTo(l.Setting(i-1).Right+l.Gap));
  }
  [TestCase(568,320)] [TestCase(852,393)] [TestCase(1180,820)]
  public void SovietRosterHasTwoColumnsAndFourVisibleRows(int width,int height)
  {
   var l=new LobbyPosterLayout(width,height,1,true);
   Assert.That(l.Card(0).Y,Is.EqualTo(l.Card(1).Y));
   Assert.That(l.Card(2).X,Is.EqualTo(l.Card(0).X));
   Assert.That(l.Card(2).Y,Is.GreaterThan(l.Card(0).Bottom));
   Assert.That(l.Card(7).Bottom,Is.LessThan(l.Footer.Y));
   Assert.That(l.Setting(0).X,Is.EqualTo(l.Card(0).X));
   Assert.That(l.Setting(3).Right,Is.EqualTo(l.Card(1).Right));
   for(var i=0;i<8;i++)
    for(var j=0;j<i;j++) Assert.That(l.Card(i).ToRectangle().IntersectsWith(l.Card(j).ToRectangle()),Is.False);
  }
  [TestCase(852,393)] [TestCase(1180,820)] [TestCase(1440,900)]
  public void DefaultRosterMatchesHorizontalReferenceCards(int width,int height)
  {
   var l=new LobbyPosterLayout(width,height,1);
   Assert.That(l.Card(0).Y,Is.EqualTo(l.Card(1).Y));
   Assert.That(l.Card(2).X,Is.EqualTo(l.Card(0).X));
   Assert.That(l.Card(2).Y,Is.GreaterThan(l.Card(0).Bottom));
   Assert.That(l.Card(0).Width,Is.GreaterThan(l.Card(0).Height));
   Assert.That(l.Card(7).Bottom,Is.LessThan(l.Footer.Y));
  }
  [TestCase("Position","Random",80,"Random")]
  [TestCase("Position","A",80,"Position A")]
  [TestCase("位置","随机",80,"位置 随机")]
  [TestCase("Team","8",30,"8")]
  public void CompactMetadataKeepsValueInsteadOfEllipsizingIt(string label,string value,int width,string expected)
  {
   Assert.That(LobbyPosterPolicy.CardMetadata(label,value,width,t=>t.Length*8),Is.EqualTo(expected));
  }
  [Test, NonParallelizable]
  public void DedicatedFlagsHonorExplicitProfileIcons()
  {
   using var flags = new RealFlagCatalog();
   Assert.That(LobbyPosterPolicy.Flag("yuri",null,null),Is.EqualTo(("flags-yuri-hd","yuri")));
   Assert.That(LobbyPosterPolicy.Flag("russia","legacy","yuri"),Is.EqualTo(("flags-yuri-hd","yuri")));
   Assert.That(LobbyPosterPolicy.Flag("yuri","legacy","russia"),Is.EqualTo(("flags-russia-hd","russia")));
   Assert.That(LobbyPosterPolicy.Flag("yuri","legacy","america"),Is.EqualTo(("flags","america")));
   Assert.That(LobbyPosterPolicy.Flag("russia",null,null),Is.EqualTo(("flags-russia-hd","russia")));
   Assert.That(LobbyPosterPolicy.Flag("cuba","republic","china"),Is.EqualTo(("flags-china-hd","china")));
   Assert.That(LobbyPosterPolicy.Portrait("Soviets"),Is.EqualTo("soviet"));
   Assert.That(LobbyPosterPolicy.Portrait("Yuri"),Is.EqualTo("yuri"));
  }
  [TestCase(320,320,100,50)] [TestCase(45,21,100,80)] [TestCase(320,215,24,12)]
  public void FlagFitPreservesAspectRatioAndStaysInsideBounds(int sw,int sh,int w,int h)
  {
   var box=new OpenRA.Widgets.WidgetBounds(4,9,w,h);
   var fit=LobbyPosterPolicy.Fit(sw,sh,box);
   Assert.That(fit.X,Is.GreaterThanOrEqualTo(box.X));
   Assert.That(fit.Y,Is.GreaterThanOrEqualTo(box.Y));
   Assert.That(fit.Right,Is.LessThanOrEqualTo(box.Right));
   Assert.That(fit.Bottom,Is.LessThanOrEqualTo(box.Bottom));
   Assert.That(System.Math.Abs((double)fit.Width/fit.Height-(double)sw/sh),Is.LessThan(0.2));
  }
  [Test]
  public void RetailFlagsHaveNineOriginalSourcesAndRejectUnexpectedFrameGeometry()
  {
   Assert.That(LobbyCountryFlags.Sources.Count,Is.EqualTo(9));
   Assert.That(LobbyCountryFlags.Sources["england"],Is.EqualTo("ls640ukingdom.shp"));
   Assert.That(LobbyCountryFlags.Sources.ContainsKey("yuri"),Is.False);
   Assert.That(LobbyCountryFlags.HasFlagRegion(640,480),Is.True);
   Assert.That(LobbyCountryFlags.HasFlagRegion(800,600),Is.False);
   Assert.That(LobbyCountryFlags.HasFlagRegion(0,0),Is.False);
  }
  [TestCase(190,140)] [TestCase(280,380)] [TestCase(360,520)]
  public void MapTransferImageStatusAndProgressDoNotOverlap(int width,int height)
  {
   var l=new LobbyMapTransferLayout(width,height,6);
   Assert.That(l.Image.Bottom,Is.LessThanOrEqualTo(l.Status.Y));
   Assert.That(l.Status.Bottom,Is.LessThanOrEqualTo(l.Progress.Y));
   Assert.That(l.Progress.Bottom,Is.LessThanOrEqualTo(l.Action.Y));
   Assert.That(l.Action.Bottom,Is.LessThanOrEqualTo(height));
   Assert.That(l.Image.Width,Is.GreaterThan(0));
   Assert.That(l.Image.Height,Is.GreaterThanOrEqualTo(height/2));
   Assert.That(l.Action.Height,Is.EqualTo(0));
  }
  [TestCase(750,354)] [TestCase(844,390)] [TestCase(1180,820)] [TestCase(1440,900)]
  public void MapDownloadPageKeepsEveryStageAndActionInsideScreen(int width,int height)
  {
   var l=new RoomMapDownloadLayout(width,height);
   Assert.That(l.Title.Bottom,Is.LessThan(l.Info.Y));
   Assert.That(l.Info.Bottom,Is.LessThan(l.Row(0).Y));
   for(var n=0;n<2;n++) Assert.That(l.Row(n).Bottom,Is.LessThan(l.Row(n+1).Y));
   Assert.That(l.Row(2).Bottom,Is.LessThan(l.Hint.Y));
   Assert.That(l.Hint.Bottom,Is.LessThan(l.Cancel.Y));
   Assert.That(l.Cancel.Height,Is.GreaterThanOrEqualTo(44));
   Assert.That(l.Cancel.Right,Is.LessThan(l.Back.X));
   Assert.That(l.Back.Right,Is.LessThanOrEqualTo(width));
   Assert.That(l.Back.Bottom,Is.LessThanOrEqualTo(height));
  }
  [Test]
  public void OriginalCountryFilterHasExactlyTenUnchangedIds()
  {
   var ids = LobbyPosterPolicy.Countries(new[]{"Random","america","korea","france","germany","england","russia","cuba","libya","iraq","yuri","japan","italy"},false);
   Assert.That(ids.Length,Is.EqualTo(10));
   Assert.That(ids.Contains("japan")||ids.Contains("italy")||ids.Contains("Random"),Is.False);
   Assert.That(LobbyPosterPolicy.Countries(new[]{"china","custom","Random"},true),Is.EqualTo(new[]{"china","custom","Random"}));
  }
 }
}
