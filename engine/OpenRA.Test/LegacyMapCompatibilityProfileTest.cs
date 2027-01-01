using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using OpenRA.GameRules;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
 [TestFixture, NonParallelizable] public class LegacyMapCompatibilityProfileTest
 {
  sealed class AuditOverlay : IRuntimeMapOverlay
  {
   public string Fingerprint {get;set;}=new string('a',64);
   public MiniYaml PreviewRules => null;
   public int Applications,Failures;
   public void Initialize(ModData modData,string directory){}
   public void Apply(Map map){Applications++;throw new InvalidDataException("Frozen map must not receive global rules again.");}
   public void ReportFailure(Exception error){Failures++;}
   public System.Collections.Generic.IReadOnlyList<string> PrepareMapDirectories(ModData modData)=>Array.Empty<string>();
  }
  static Type Profile => typeof(ThirdPartyMapAdmission).Assembly.GetType("OpenRA.Mods.RA2.Content.LegacyMapCompatibilityProfile");
  static IniFile Ini(string text) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)));
  [Test] public void DependencyInventoryIncludesPlacedTeamAiAndCreatedBuildingsOnce()
  {
   Assert.That(Profile, Is.Not.Null, "Custom maps need a complete bounded dependency inventory.");
   var source = Ini("[Units]\n0=Neutral,MTNK,256,10,10,0\n1=Neutral,MTNK,256,11,10,0\n[TaskForces]\n0=task\n[task]\n0=2,E1\n[AITriggerTypes]\nAI=x,team,Americans,1,0,SCHP,00000000,1,1,1,1,0,1,1,<none>,1,1,1\n[Actions]\na=1,125,0,CAREFN,0,0,0,0,A\n");
   var values = (string[])Profile.GetMethod("ReferencedActors").Invoke(null, new object[]{source, null});
   Assert.That(values, Is.EquivalentTo(new[]{"mtnk","e1","schp","carefn"}));
  }
  [Test] public void MapIdentityRejectsChangedModAndNewerAdapterButAllowsMatchingSnapshots()
  {
   Assert.That(Profile, Is.Not.Null);
   var method = Profile.GetMethod("ValidateIdentity");
   Assert.DoesNotThrow(()=>method.Invoke(null,new object[]{1,"", ""}));
   Assert.DoesNotThrow(()=>method.Invoke(null,new object[]{1,new string('a',64),new string('a',64)}));
   var mismatch=Assert.Throws<TargetInvocationException>(()=>method.Invoke(null,new object[]{1,new string('a',64),new string('b',64)}));
   Assert.That(mismatch.InnerException,Is.TypeOf<InvalidDataException>());
   Assert.That(mismatch.InnerException.Message,Does.Contain("MOD"));
   Assert.Throws<TargetInvocationException>(()=>method.Invoke(null,new object[]{int.MaxValue,"",""}));
  }
  [Test] public void ConversionCanRefreshItsOwnSnapshotWithoutChangingGlobalDefaultRules()
  {
   var fixture=new Ra2CrateRewardTest();fixture.SetUp();
   try
   {
    var world=(World)typeof(Ra2CrateRewardTest).GetField("world",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(fixture);
    var mod=(ModData)typeof(Ra2CrateRewardTest).GetField("mod",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(fixture);
    var method=typeof(Map).GetMethod("ReloadConversionRules");Assert.That(method,Is.Not.Null);
    var baseline=mod.DefaultRules.Actors["collector"].TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP;
    using var converted=new Map(mod,world.Map.Rules.TerrainInfo,8,8);
    converted.RuleDefinitions=converted.RuleDefinitions.WithNodesAppended(new[]{new MiniYamlNode("collector",new MiniYaml(null,new[]{new MiniYamlNode("Health",new MiniYaml(null,new[]{new MiniYamlNode("HP","1234")}))}))});
    method.Invoke(converted,Array.Empty<object>());
    Assert.That(converted.Rules.Actors["collector"].TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP,Is.EqualTo(1234));
    var overlay=new AuditOverlay();
    typeof(ModData).GetField("RuntimeMapOverlay").SetValue(mod,overlay);
    LegacyMapCompatibilityProfile.Attach(converted,new byte[]{1,2,3},new[]{"collector"},overlay.Fingerprint);
    var path=Path.Combine(Path.GetTempPath(),"map-snapshot-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(path);
    using var package=new OpenRA.FileSystem.Folder(path);converted.Save(package);
    using var matching=new Map(mod,package);
    Assert.That(matching.InvalidCustomRules,Is.False);
    Assert.That(matching.Rules.Actors["collector"].TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP,Is.EqualTo(1234));
    Assert.That(overlay.Applications,Is.Zero,"Map-local rules have precedence over the frozen MOD snapshot.");
    overlay.Fingerprint=new string('b',64);
    using var mismatched=new Map(mod,package);
    Assert.That(mismatched.InvalidCustomRules,Is.True);
    Assert.That(mismatched.InvalidCustomRulesException.Message,Does.Contain("MOD"));
    Assert.That(overlay.Failures,Is.Zero,"A map for another MOD must not deactivate the selected MOD.");
    Assert.That(mod.DefaultRules.Actors["collector"].TraitInfo<OpenRA.Mods.Common.Traits.HealthInfo>().HP,Is.EqualTo(baseline),"Global defaults must not change.");
    Assert.Throws<TargetInvocationException>(()=>method.Invoke(world.Map,Array.Empty<object>()),"Packaged maps must remain immutable.");
   }
   finally{fixture.TearDown();}
  }
  [Test] public void MapCanEnableOriginalHiddenUnitProductionWithoutChangingTheNormalRoster()
  {
   var actor=new ActorInfo("lunr",new OpenRA.Mods.Common.Traits.HealthInfo(),new OpenRA.Mods.Common.Traits.HitShapeInfo(),new OpenRA.Mods.Common.Traits.ValuedInfo());
   var map=(Map)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Map));
   typeof(Map).GetProperty("Rules").SetValue(map,new Ruleset(new System.Collections.Generic.Dictionary<string,ActorInfo>{{"lunr",actor}},new System.Collections.Generic.Dictionary<string,WeaponInfo>(),null,null,null,null,null));
   LegacyMapRuleCompatibility.Apply(map,Ini("[LUNR]\nTechLevel=10\nOwner=Russians,Confederation,Africans,Arabs\nPrerequisite=\nCost=750"),Array.Empty<string>());
   var yaml=string.Join("\n",map.RuleDefinitions.ToLines("Rules"));
   Assert.That(yaml,Does.Contain("Buildable:").And.Contain("Queue: Infantry").And.Contain("Factions: russia, cuba, libya, iraq"));
   Assert.That(actor.HasTraitInfo<OpenRA.Mods.Common.Traits.BuildableInfo>(),Is.False,"Ordinary games must retain the original construction roster.");
  }
  [TestCase("PROC", false)]
  [TestCase("UNDEFINED_FACTORY", true)]
  public void HiddenUnitProductionRequiresRealMappedPrerequisites(string prerequisite, bool rejected)
  {
   var actor=new ActorInfo("lunr",new OpenRA.Mods.Common.Traits.HealthInfo(),new OpenRA.Mods.Common.Traits.HitShapeInfo(),new OpenRA.Mods.Common.Traits.ValuedInfo());
   var prerequisiteInfo=new OpenRA.Mods.Common.Traits.ProvidesPrerequisiteInfo();
   typeof(OpenRA.Mods.Common.Traits.ProvidesPrerequisiteInfo).GetField("Prerequisite").SetValue(prerequisiteInfo,"refinery");
   var provider=new ActorInfo("narefn",prerequisiteInfo);
   var map=(Map)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Map));
   typeof(Map).GetProperty("Rules").SetValue(map,new Ruleset(new System.Collections.Generic.Dictionary<string,ActorInfo>{{"lunr",actor},{"narefn",provider}},new System.Collections.Generic.Dictionary<string,WeaponInfo>(),null,null,null,null,null));
   void Apply()=>LegacyMapRuleCompatibility.Apply(map,Ini("[LUNR]\nTechLevel=10\nOwner=Russians\nPrerequisite="+prerequisite+"\nCost=750"),Array.Empty<string>());
   if(rejected) { Assert.Throws<InvalidDataException>(Apply); Assert.That(map.RuleDefinitions,Is.Null,"A rejected conversion must not publish partial rules."); }
   else { Apply(); var yaml=string.Join("\n",map.RuleDefinitions.ToLines("Rules")); Assert.That(yaml,Does.Contain("refinery").And.Not.Contain("proc,")); }
  }
  [Test] public void ReimportingAcceptedSourceCanRefreshItsModSnapshotWithoutReplacingItDuringStaging()
  {
   var root=Path.Combine(Path.GetTempPath(),"map-reimport-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
   try
   {
    var source=Path.Combine(root,"test.map");File.WriteAllText(source,"[Basic]\nName=Test\nMultiplayerOnly=yes\n[Map]\nSize=0,0,32,32\nLocalSize=2,4,28,24\nTheater=TEMPERATE\n[IsoMapPack5]\n1=AAAA\n[Waypoints]\n0=10010\n1=20020\n");
    var staged=ThirdPartyMapImporter.Stage(new[]{source},root).Files.Single();
    var pending=Path.Combine(root,"Content/ra2-third-party-maps-v1/pending",staged.Sha256+".json");
    var accepted=Path.Combine(root,"Content/ra2-third-party-maps-v1/accepted",staged.Sha256+".json");Directory.CreateDirectory(Path.GetDirectoryName(accepted));File.Move(pending,accepted);File.Delete(staged.StagedPath);
    var package=Path.Combine(root,"maps/ra2/nukehour-storage-v1","third-party-"+staged.Sha256+".oramap");Directory.CreateDirectory(Path.GetDirectoryName(package));File.WriteAllText(package,"existing verified package");
    Assert.That(ThirdPartyMapImporter.Stage(new[]{source},root,refreshAccepted:false).Files.Single().Status,Is.EqualTo(ThirdPartyMapStatus.Duplicate),"Automatic startup scans must retain their conversion cache.");
    Assert.That(ThirdPartyMapImporter.Stage(new[]{source},root).Files.Single().Status,Is.EqualTo(ThirdPartyMapStatus.Pending));
    Assert.That(File.ReadAllText(package),Is.EqualTo("existing verified package"),"Only a successful engine validation may publish the refreshed package.");
   }
   finally{Directory.Delete(root,true);}
  }
  [TestCase("EvaMissionFailed", "MissionFailed")]
  [TestCase("EvaMissionAccomplished", "MissionAccomplished")]
  [TestCase("CustomMapDialogue", "CustomMapDialogue")]
  public void LegacyOutcomeSpeechUsesRegisteredNotificationKeysWithoutChangingCustomDialogue(string sourceKey,string notificationKey)
  {
   var method=typeof(OpenRA.Mods.RA2.Missions.Ra2MissionAudioCatalog).GetMethod("NotificationKey");
   Assert.That(method,Is.Not.Null,"Legacy outcome actions must address the registered speech pool.");
   Assert.That(method.Invoke(null,new object[]{sourceKey}),Is.EqualTo(notificationKey));
  }
  [Test] public void StaticMapObjectsDoNotConsumeTheEntireDynamicReinforcementBudget()
  {
   var method=typeof(LegacyMapAiSemantics).GetMethod("CanReinforce",new[]{typeof(int),typeof(int),typeof(int),typeof(int)});
   Assert.That(method,Is.Not.Null);
   Assert.That(method.Invoke(null,new object[]{9899,0,100,9899}),Is.EqualTo(true));
   Assert.That(method.Invoke(null,new object[]{24576,0,1,16384}),Is.EqualTo(false));
   Assert.That(method.Invoke(null,new object[]{100,128,1,9899}),Is.EqualTo(false));
   Assert.That(method.Invoke(null,new object[]{0,0,1,int.MaxValue}),Is.EqualTo(false));
  }
  [Test] public void GeneratedFrozenPresentationIsAllowedButExternalPackagesStayRestricted()
  {
   var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".oramap");
   using(var zip=System.IO.Compression.ZipFile.Open(path,System.IO.Compression.ZipArchiveMode.Create))
   {
    using(var writer=new StreamWriter(zip.CreateEntry("map.yaml").Open()))writer.Write("RequiresMod: ra2\nMapSize: 8,8\nBounds: 0,0,8,8\nRules:\n\tWorld:\n\t\tLegacyMapCompatibility:\n\t\t\tAdapterVersion: 1\n\t\t\tSourceSha256: "+new string('a',64)+"\nVoices:\n\tModVoice:\n\t\tDefaultVariant: .wav\nSequences:\n\tModImage:\n\t\tidle:\n\t\t\tFilename: mod.shp\nModelSequences:\n\tModVoxel:\n\t\tidle: mod\n");
    using(var stream=zip.CreateEntry("map.bin").Open())stream.Write(new byte[17]);
   }
   Assert.DoesNotThrow(()=>ThirdPartyMapAdmission.ValidatePackageStructure(path,true));
   Assert.Throws<InvalidDataException>(()=>ThirdPartyMapAdmission.ValidatePackageStructure(path,false));
  }
  [Test] public void LargerConvertedMapsHaveAnExplicitBoundWithoutRelaxingRawPackages()
  {
   var method=typeof(ThirdPartyMapAdmission).GetMethod("ValidateActorBudget");
   Assert.That(method,Is.Not.Null);
   Assert.DoesNotThrow(()=>method.Invoke(null,new object[]{9899,true}));
   Assert.DoesNotThrow(()=>method.Invoke(null,new object[]{16384,true}));
   foreach(var count in new[]{-1,16385,int.MaxValue}) Assert.Throws<TargetInvocationException>(()=>method.Invoke(null,new object[]{count,true}));
   Assert.Throws<TargetInvocationException>(()=>method.Invoke(null,new object[]{9899,false}));
  }
  [Test] public void KnownOriginalKremlinOverlayUsesExistingWallRatherThanBeingDiscarded()
  {
   var importer=typeof(ThirdPartyMapAdmission).Assembly.GetType("OpenRA.Mods.RA2.UtilityCommands.ImportRA2MapCommand");
   Assert.DoesNotThrow(()=>importer.GetField("OverlayToActor",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null));
   var adapter=typeof(ThirdPartyMapAdmission).Assembly.GetType("OpenRA.Mods.RA2.Content.LegacyMapOverlayCompatibility");
   Assert.That(adapter,Is.Not.Null);
   var method=adapter.GetMethod("ResolveIndex");
   Assert.That(method.Invoke(null,new object[]{Ini("[OverlayTypes]\n240=CAKRMW"),Ini("[OverlayTypes]\n244=CAKRMW"),Ini("[Basic]\nName=Map"),0}),Is.EqualTo(240));
   Assert.That(method.Invoke(null,new object[]{Ini("[OverlayTypes]\n2=CYCL"),Ini("[OverlayTypes]\n2=CYCL"),Ini("[Basic]\nName=Map"),0}),Is.EqualTo(-1));
   Assert.That(method.Invoke(null,new object[]{Ini("[Basic]\nName=Map"),Ini("[OverlayTypes]\n1=GASAND\n5=CYCL\n9=GAWALL"),Ini("[Basic]\nName=Map"),2}),Is.EqualTo(3),"Sparse INI labels do not create holes in the engine array.");
   Assert.Throws<TargetInvocationException>(()=>method.Invoke(null,new object[]{Ini("[OverlayTypes]\n2=CYCL"),Ini("[OverlayTypes]\n2=CYCL"),Ini("[OverlayTypes]\n2=MyWall"),0}));
  }
 }
}
