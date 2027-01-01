using System.IO;
using System.Text;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.RA2.Missions;
namespace OpenRA.Test
{
 [TestFixture] public class LegacyMapPresentationTest
 {
  static IniFile Ini(string s)=>new(new MemoryStream(Encoding.UTF8.GetBytes(s)));
  [TestCase("", "", "beacon", 4)]
  [TestCase("", "[AudioVisual]\nDropZoneAnim=RA2Flare\nDropZoneRadius=6\n", "ra2flare", 6)]
  [TestCase("", "[General]\nDropZoneAnim=YRFlare\n[AudioVisual]\nDropZoneRadius=5\n", "yrflare", 5)]
  [TestCase("[AudioVisual]\nDropZoneAnim=MapFlare\nDropZoneRadius=0\n",
   "[General]\nDropZoneAnim=YRFlare\n[AudioVisual]\nDropZoneRadius=5\n", "mapflare", 0)]
  [TestCase("[AudioVisual]\nDropZoneRadius=-1\n", "", "beacon", 4)]
  public void DropZoneSettingsReadRetailDefaultsAndMapOverrides(string map, string rules, string animation, int radius)
  {
   Assert.That(LegacyMapPresentation.DropZoneSettings(Ini(map), Ini(rules)), Is.EqualTo((animation, radius)));
  }

  [TestCase(0, "FirstCue")]
  [TestCase(1, "SecondCue")]
  [TestCase(-1, null)]
  [TestCase(int.MaxValue, null)]
  public void TeamSoundIndexUsesOriginalSoundListOrder(int index, string cue)
  {
   var sounds = Ini("[SoundList]\n1=FirstCue\n7=SecondCue\n");
   Assert.That(Ra2MissionAudioCatalog.SoundEventAt(sounds, index), Is.EqualTo(cue));
  }

  [TestCase(0, "First")]
  [TestCase(1, "Second")]
  [TestCase(2, "MapAdded")]
  [TestCase(-1, null)]
  [TestCase(int.MaxValue, null)]
  public void ExplosionWarheadIndexUsesRegistrationOrder(int index, string expected)
  {
   var rules = Ini("[Warheads]\n1=First\n4=Second\n");
   var map = Ini("[Warheads]\n73=second\n74=MapAdded\n");
   Assert.That(LegacyMapWarheadReference.Resolve(rules, map, index), Is.EqualTo(expected));
  }

  [TestCase("transylv.map", "NEWURBAN", true)]
  [TestCase("moonpatr.map", "lunar", true)]
  [TestCase("custom.mpr", "Desert", true)]
  [TestCase("custom.YRM", "TEMPERATE", true)]
  [TestCase("custom.map", "URBAN", false)]
  [TestCase("custom.mpr", "SNOW", false)]
  public void ExpansionMapRulesFollowExtensionOrEditionOnlyTheater(string name, string theater, bool expected)
  {
   Assert.That(LegacyMapPresentation.UsesExpansionMapRules(name, theater), Is.EqualTo(expected));
  }

  [TestCase("[Infantry]\n0=Neutral,dnoa,256,50,50\n", true)]
  [TestCase("[Structures]\n0=Neutral,CATRAN02,256,50,50\n", true)]
  [TestCase("[Infantry]\n0=Neutral,E1,256,50,50\n", false)]
  [TestCase("[Infantry]\n0=Neutral,MODUNIT,256,50,50\n", false)]
  [TestCase("[Infantry]\n0=Neutral,DNOA,256,50,50\n[InfantryTypes]\n99=DNOA\n", false)]
  public void ExpansionMapRulesCanBeIdentifiedFromStockPlacedActors(string map, bool expected)
  {
   var baseline = Ini("[InfantryTypes]\n1=E1\n");
   var expansion = Ini("[InfantryTypes]\n1=E1\n2=DNOA\n[BuildingTypes]\n1=CATRAN02\n");
   Assert.That(LegacyMapPresentation.ReferencesExpansionMapActors(Ini(map), baseline, expansion), Is.EqualTo(expected));
  }

  [Test] public void AnimationUsesOrdinalAcrossSparseEditorKeys()
  {
   Assert.That(LegacyMapPresentation.AnimationName(Ini("[Animations]\n947=FIRST\n900=ARRWSE\n"),"1"),Is.EqualTo("arrwse"));
   Assert.That(LegacyMapPresentation.AnimationName(Ini("[Animations]\n0=FIRST\n"),"2147483647"),Is.Null);
  }
  [Test] public void AnimationOrdinalCountsRepeatedNamesOnlyOnce()
  {
   var rules = Ini("[Animations]\n947=FIRST\n900=first\n1000=WCCLOUD1\n1010=WCCLOUD2\n");
   Assert.That(LegacyMapPresentation.AnimationName(rules, "1"), Is.EqualTo("wccloud1"));
   Assert.That(LegacyMapPresentation.AnimationName(rules, "2"), Is.EqualTo("wccloud2"));
   Assert.That(LegacyMapPresentation.AnimationName(rules, "3"), Is.Null);
  }

  [Test] public void MapAnimationRegistrationAppendsNamesWithoutReplacingGlobalSlots()
  {
   var rules = Ini("[Animations]\n50=FIRST\n100=SECOND\n");
   var map = Ini("[Animations]\n50=MAPONE\n51=first\n53=MAPTWO\n");
   Assert.That(LegacyMapPresentation.AnimationName(rules, "0", map), Is.EqualTo("first"));
   Assert.That(LegacyMapPresentation.AnimationName(rules, "1", map), Is.EqualTo("second"));
   Assert.That(LegacyMapPresentation.AnimationName(rules, "2", map), Is.EqualTo("mapone"));
   Assert.That(LegacyMapPresentation.AnimationName(rules, "3", map), Is.EqualTo("maptwo"));
   Assert.That(LegacyMapPresentation.AnimationName(rules, "4", map), Is.Null);
  }

  [Test] public void MeteorShowerUsesMapOverridesBeforeRetailArtAndDefaults()
  {
   var art = Ini("[METSMALL]\nExpireAnim=RetailHit\nTrailerAnim=RetailTrail\n");
   var map = Ini("[METSMALL]\nexpireanim=CustomHit\n");
   Assert.That(LegacyMapPresentation.MeteorShowerEffects(map, art, "metsmall"),
    Is.EqualTo(("customhit", "retailtrail")));
   Assert.That(LegacyMapPresentation.MeteorShowerEffects(map, art, "metlarge"),
    Is.EqualTo(("twlt070", "smokey2")));
  }

  [Test] public void ThemeUsesTheOriginalSoundStemAndNumericOrNamedReference()
  {
   var theme=Ini("[Themes]\n5=TranceLVania\n[TranceLVania]\nSound=trancelv\n");
   Assert.That(LegacyMapPresentation.ThemeFile(theme,"TranceLVania"),Is.EqualTo("trancelv"));
   Assert.That(LegacyMapPresentation.ThemeFile(theme,"5"),Is.EqualTo("trancelv"));
  }
  [Test] public void MissingThemeOrAudioFailsBeforeStartingTheMap()
  {
   var theme=Ini("[Themes]\n5=TranceLVania\n[TranceLVania]\nSound=trancelv\n");
   Assert.That(LegacyMapPresentation.ThemeAvailable(theme,"TranceLVania",name=>name=="trancelv.wav"),Is.True);
   Assert.That(LegacyMapPresentation.ThemeAvailable(theme,"missing",name=>true),Is.False);
   Assert.That(LegacyMapPresentation.ThemeAvailable(theme,"5",name=>false),Is.False);
  }
 }
}
