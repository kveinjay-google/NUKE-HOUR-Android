using System.IO;
using System.Reflection;
using System.Text;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Content;
namespace OpenRA.Test
{
 [TestFixture] public class LegacyMapHouseReferenceTest
 {
  [Test] public void ReservedSpecialHouseIsNotLostWhenMapHasNoHouseTable()
  {
   var method=typeof(LegacyMapScenarioCompatibility).GetMethod("ResolveHouseReference",BindingFlags.Public|BindingFlags.Static);
   Assert.That(method,Is.Not.Null,"Map default house identities need their own resolver.");
   var ini=new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[Basic]\nMultiplayerOnly=1\n")));
   Assert.That(method.Invoke(null,new object[]{ini,"13"}),Is.EqualTo("Special"));
   Assert.That(method.Invoke(null,new object[]{ini,"12"}),Is.EqualTo("Neutral"));
   var overrideIni=new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[Houses]\n12=CustomCivilian\n")));
   Assert.That(method.Invoke(null,new object[]{overrideIni,"12"}),Is.EqualTo("CustomCivilian"));
  }
  [Test] public void ScriptedNeutralAttackTeamsAreHostileButOrdinaryCivilianMapsRemainNeutral()
  {
   var fixture=new Ra2CrateRewardTest();fixture.SetUp();
   try
   {
    var world=(World)typeof(Ra2CrateRewardTest).GetField("world",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(fixture);
    var map=world.Map;
    map.PlayerDefinitions=map.PlayerDefinitions.Concat(new[]{
     new MiniYamlNode("PlayerReference@AuditPlayerOne",new MiniYaml(null,new[]{new MiniYamlNode("Name","AuditPlayerOne"),new MiniYamlNode("Playable","True"),new MiniYamlNode("Faction","Random")})),
     new MiniYamlNode("PlayerReference@AuditPlayerTwo",new MiniYaml(null,new[]{new MiniYamlNode("Name","AuditPlayerTwo"),new MiniYamlNode("Playable","True"),new MiniYamlNode("Faction","Random")}))}).ToArray();
    var ordinary=new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[Basic]\nMultiplayerOnly=1\n")));
    LegacyMapScenarioCompatibility.AddScenarioHousePlayers(map,ordinary);
    Assert.That(new MapPlayers(map.PlayerDefinitions).Players["Neutral"].Enemies,Is.Empty);
    var scripted=new IniFile(new MemoryStream(Encoding.UTF8.GetBytes("[TeamTypes]\n0=wave\n[wave]\nHouse=Neutral\nScript=attack\nTaskForce=task\n[TaskForces]\n0=task\n[task]\n0=1,E1\n[ScriptTypes]\n0=attack\n[attack]\n0=0,1\n[Actions]\nspawn=1,7,0,wave,0,0,0,0,A\n")));
    LegacyMapScenarioCompatibility.AddScenarioHousePlayers(map,scripted);
    Assert.That(new MapPlayers(map.PlayerDefinitions).Players["Neutral"].Enemies,Does.Contain("AuditPlayerOne"));
    Assert.That(new MapPlayers(map.PlayerDefinitions).Players["Neutral"].Enemies,Is.EquivalentTo(new MapPlayers(map.PlayerDefinitions).Players.Values.Where(p=>p.Playable).Select(p=>p.Name)));
   }
   finally{fixture.TearDown();}
  }
 }
}
