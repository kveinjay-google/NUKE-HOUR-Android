using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;
using OpenRA.Support;
using OpenRA.Mods.Cnc.FileFormats;

namespace OpenRA.Test
{
 [TestFixture, NonParallelizable]
 public class RetailMapConversionPerformanceTest
 {
  [Test] public void RetailConversionProducesIdenticalContentWithoutSpriteSequenceInitialization()
  {
   var root=Environment.GetEnvironmentVariable("RA2_IMPORT_BENCH_ROOT");
   if(string.IsNullOrEmpty(root)) Assert.Ignore("Requires local user-imported retail assets.");
   Platform.OverrideEngineDir(Path.Combine(root,"engine"));
   Game.InitializeSettings(Arguments.Empty);
   Log.AddChannel("debug",null);Log.AddChannel("perf",null);
   var mods=new InstalledMods(new[]{Path.Combine(root,"engine/mods"),Path.Combine(root,"mods")},Array.Empty<string>());
   var loaded=(Dictionary<string,Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
   foreach(var assembly in new[]{typeof(OpenRA.Mods.Common.Traits.MobileInfo).Assembly,typeof(LZOCompression).Assembly,typeof(RetailMapInstaller).Assembly})
   {using var input=File.OpenRead(assembly.Location);loaded[CryptoUtil.SHA1Hash(input)]=assembly;}
   using var mod=new ModData(mods["ra2"],mods);Game.ModData=mod;
   var terrain=mod.DefaultTerrainInfo.Values.First();
   // Warm shared defaults before measuring per-map construction.
   _=mod.DefaultRules;
   var ctor=typeof(Map).GetConstructor(new[]{typeof(ModData),typeof(ITerrainInfo),typeof(int),typeof(int),typeof(bool)});
   Assert.That(ctor,Is.Not.Null,"Conversion must support avoiding unused sprite metadata.");
   var results=new List<Dictionary<string,string>>();
   foreach(var initialize in new[]{true,false,true,false})
   {
    var sw=Stopwatch.StartNew();var alloc=GC.GetAllocatedBytesForCurrentThread();
    using var map=(Map)ctor.Invoke(new object[]{mod,terrain,32,32,initialize});
    map.SetBounds(new PPos(2,4),new PPos(29,27));
    var elapsed=sw.Elapsed.TotalMilliseconds;var allocated=GC.GetAllocatedBytesForCurrentThread()-alloc;
    var path=Path.Combine(Path.GetTempPath(),"retail-map-benchmark-"+Guid.NewGuid()+".oramap");
    try{
     Game.CosmeticRandom=new MersenneTwister(12345);
     using(var zip=OpenRA.FileSystem.ZipFileLoader.Create(path))map.Save(zip);
     using var archive=ZipFile.OpenRead(path);
     results.Add(archive.Entries.ToDictionary(e=>e.FullName,e=>{using var s=e.Open();return CryptoUtil.SHA1Hash(s);}));
    }finally{File.Delete(path);}
    TestContext.Progress.WriteLine($"MAP_CONSTRUCTION sequences={initialize} ms={elapsed:F3} threadBytes={allocated}");
   }
   foreach(var result in results.Skip(1))Assert.That(result,Is.EquivalentTo(results[0]),"Saved map YAML, binary and preview must remain identical.");
  }
 }
}
