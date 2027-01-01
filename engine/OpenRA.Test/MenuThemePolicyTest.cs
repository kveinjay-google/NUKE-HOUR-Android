using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;

namespace OpenRA.Test
{
 [TestFixture]
 public sealed class MenuThemePolicyTest
 {
  [TestCase(90, 28, false)]
  [TestCase(190, 24, false)]
  [TestCase(320, 48, true)]
  [TestCase(718, 186, true)]
  public void WordmarkFitsBothWordsAndLeavesOneVisibleSpace(int width, int height, bool centered)
  {
   var box = new OpenRA.Primitives.Rectangle(17, 23, width, height);
   var (x, y, scale) = SovietFrontEnd.BrandFit(box, centered);
   Assert.That(scale, Is.GreaterThan(0));
   Assert.That(SovietFrontEnd.WordBreak, Is.InRange(980, 1030));
   Assert.That((66 + SovietFrontEnd.WordSpace) / 376f, Is.InRange(.43f, .51f));
   Assert.That(x, Is.GreaterThanOrEqualTo(box.Left - .001f));
   Assert.That(y, Is.GreaterThanOrEqualTo(box.Top - .001f));
   Assert.That(x + (2108 + SovietFrontEnd.WordSpace) * scale, Is.LessThanOrEqualTo(box.Right + .001f));
   Assert.That(y + 376 * scale, Is.LessThanOrEqualTo(box.Bottom + .001f));
   if (!centered)
    Assert.That(x, Is.EqualTo((float)box.Left));
  }

  [Test]
  public void NewThemeIsDefaultAndOldChoicesSurviveRestart()
  {
   var path = System.IO.Path.GetTempFileName();
   try
   {
    Settings Open() => new Settings(path, new Arguments());
    Assert.That(Open().Game.MenuTheme, Is.EqualTo(MenuThemeMode.SovietMetal));
    System.IO.File.WriteAllText(path, "Game:\n\tMenuTheme: 999\n");
    Assert.That(Open().Game.MenuTheme, Is.EqualTo(MenuThemeMode.SovietMetal));
    System.IO.File.WriteAllText(path, "Game:\n\tMenuTheme: TacticalRounded\n");
    var settings = Open();
    Assert.That(settings.Game.MenuTheme, Is.EqualTo(MenuThemeMode.TacticalRounded));
    foreach (var theme in new[] { MenuThemeMode.ClassicSoviet, MenuThemeMode.TacticalRounded, MenuThemeMode.SovietMetal })
    {
     settings.Game.MenuTheme = theme;
     settings.Save();
     settings = Open();
     Assert.That(settings.Game.MenuTheme, Is.EqualTo(theme));
     Assert.That(LobbyPosterArt.UsesSovietRooms(theme), Is.EqualTo(theme != MenuThemeMode.TacticalRounded));
    }
    Assert.That(ChromeProvider.ResolveMenuCollection("cc-soviet-shell-tablet", MenuThemeMode.ClassicSoviet),
     Is.EqualTo("cc-soviet-shell-tablet"));
   }
   finally { System.IO.File.Delete(path); }
  }

  [TestCase("cc-soviet-shell-standard")]
  [TestCase("settings-v3-background")]
  [TestCase("button-hover")]
  [TestCase("textfield-focused")]
  [TestCase("dialog2")]
  public void GlobalMenuSurfacesResolveInBothThemes(string collection)
  {
   Assert.That(ChromeProvider.ResolveMenuCollection(collection, MenuThemeMode.TacticalRounded), Is.EqualTo("tactical-theme-" + collection));
   Assert.That(ChromeProvider.ResolveMenuCollection(collection, MenuThemeMode.SovietMetal), Is.EqualTo(collection));
  }

  [Test]
  public void ThemesResolveSeparatelyAndNeverChangeProductionArt()
  {
   Assert.That(ChromeProvider.ResolveMenuCollection("lobby-metal-control", MenuThemeMode.SovietMetal), Is.EqualTo("lobby-metal-control"));
   Assert.That(ChromeProvider.ResolveMenuCollection("lobby-metal-control", MenuThemeMode.TacticalRounded), Is.EqualTo("tactical-theme-lobby-metal-control"));
   Assert.That(ChromeProvider.ResolveMenuCollection("production-icons", MenuThemeMode.TacticalRounded), Is.EqualTo("production-icons"));
   Assert.That(ChromeProvider.ResolveMenuCollection("tactical-theme-lobby-metal-control", MenuThemeMode.TacticalRounded), Is.EqualTo("tactical-theme-lobby-metal-control"));
  }
  [TestCase("control")]
  [TestCase("setting")]
  [TestCase("primary")]
  public void MobileSovietPosterControlsRetainDedicatedMetalStates(string role)
  {
   var name="lobby-metal-"+role;
   foreach(var state in new[]{"-hover","-pressed","-disabled"})
    Assert.That(LobbyPosterArt.ResolveCollection(name+state,MenuThemeMode.SovietMetal,true),Is.EqualTo(name+state));
   Assert.That(LobbyPosterArt.ResolveCollection(name+"-highlighted",MenuThemeMode.SovietMetal,true),Is.EqualTo(name+"-highlighted"));
   Assert.That(LobbyPosterArt.ResolveCollection(name,MenuThemeMode.SovietMetal,true),Is.EqualTo(name));
  }

  [TestCase("lobby-metal-control")]
  [TestCase("lobby-metal-setting-disabled")]
  [TestCase("lobby-metal-panel")]
  [TestCase("lobby-metal-frame")]
  [TestCase("production-icons")]
  [TestCase("lobby-poster-allies")]
  public void MobileSovietOverridesNeverLeakIntoOtherThemesOrDesktop(string collection)
  {
   Assert.That(LobbyPosterArt.ResolveCollection(collection,MenuThemeMode.TacticalRounded,true),Is.EqualTo(collection));
   Assert.That(LobbyPosterArt.ResolveCollection(collection,MenuThemeMode.SovietMetal,false),Is.EqualTo(collection));
   if(!collection.StartsWith("lobby-metal-"))
    Assert.That(LobbyPosterArt.ResolveCollection(collection,MenuThemeMode.SovietMetal,true),Is.EqualTo(collection));
  }

  [TestCase("panel")]
  [TestCase("frame")]
  public void MobileSovietPanelsRetainDedicatedMetalCollections(string role)
  {
   Assert.That(LobbyPosterArt.ResolveCollection("lobby-metal-"+role,MenuThemeMode.SovietMetal,true),Is.EqualTo("lobby-metal-"+role));
  }

  [Test]
  public void BothThemesUseTheResponsiveRoomPresentation()
  {
   Assert.That(LobbyPosterArt.UsePosterLobby(MenuThemeMode.SovietMetal,true),Is.True);
   Assert.That(LobbyPosterArt.UsePosterLobby(MenuThemeMode.TacticalRounded,true),Is.True);
   Assert.That(LobbyPosterArt.UsePosterLobby(MenuThemeMode.SovietMetal,false),Is.True);
  }
 }
}
