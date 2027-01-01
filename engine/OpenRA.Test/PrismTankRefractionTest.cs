using System;
using System.Linq;
using NUnit.Framework;
using System.Reflection;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Warheads;
namespace OpenRA.Test
{
 [TestFixture, NonParallelizable] public class PrismTankRefractionTest
 {
  [Test] public void NormalAndElitePrismWeaponsHaveFiniteRefractionChains()
  {
   var weapons = Ra2TestRules.LoadWeapons();
   foreach(var name in new[]{"Comet","SuperComet","SuperCometFragment"})
    Assert.That(weapons.Single(n=>n.Key==name).Value.Nodes.Any(n=>n.Value.Value=="PrismRefraction"),Is.True,name+" needs actual refracted projectiles");
   Assert.That(weapons.Single(n=>n.Key=="Comet").Value.Nodes.Single(n=>n.Key=="Projectile").Value.Nodes.Single(n=>n.Key=="HitTargetActor").Value.Value,Is.EqualTo("true"),"retail CometWH has no cell-spread splash");
   Assert.That(weapons.Single(n=>n.Key=="CometFragment").Value.Nodes.Single(n=>n.Key=="Projectile").Value.Nodes.Single(n=>n.Key=="HitTargetActor").Value.Value,Is.EqualTo("true"),"fragments hit their chosen actor");
   Assert.That(weapons.Single(n=>n.Key=="CometFragment").Value.Nodes.Any(n=>n.Value.Value=="PrismRefraction"),Is.False,"ordinary fragments must terminate");
  }
  [Test] public void RefractionHasOriginalFragmentStrengthAndCannotRecurseForever()
  {
   var f=new Ra2CrateRewardTest { PrismWeapons=true };f.SetUp();
   try {
    var world=(World)typeof(Ra2CrateRewardTest).GetField("world",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(f);
    var rules=world.Map.Rules;
    Assert.That(rules.Weapons["comet"].Range,Is.EqualTo(new WDist(10240)));
    Assert.That(rules.Weapons["supercomet"].Range,Is.EqualTo(new WDist(10240)));
    foreach(var name in new[]{"comet","supercomet","cometfragment","supercometfragment"}) {
     var damage=rules.Weapons[name].Warheads.OfType<OpenRA.Mods.Common.Warheads.SpreadDamageWarhead>().Single();
     Assert.That(damage.Damage,Is.EqualTo(name=="comet"?100:name=="supercomet"?150:name=="cometfragment"?30:50));
     Assert.That(damage.Range,Is.EqualTo(new[]{WDist.Zero}),name+" must not add non-retail splash");
    }
    Assert.That(rules.Weapons["cometfragment"].Range,Is.EqualTo(new WDist(3072)));
    Assert.That(rules.Weapons["supercometfragment"].Range,Is.EqualTo(new WDist(5120)));
    Assert.That(rules.Weapons["comet"].Warheads.OfType<PrismRefractionWarhead>().Single().Count,Is.EqualTo(5));
    Assert.That(rules.Weapons["supercometfragment"].Warheads.OfType<PrismRefractionWarhead>().Single().Count,Is.EqualTo(3));
    var loop=new PrismRefractionWarhead();FieldLoader.Load(loop,new MiniYaml(null,new[]{new MiniYamlNode("Weapon","comet")}));
    rules.Weapons["cometfragment"].Warheads.Add(loop);
    Assert.Throws<YamlException>(()=>loop.RulesetLoaded(rules,rules.Weapons["comet"]));
   }finally{f.TearDown();}
  }
  [TestCase("comet")]
  [TestCase("supercomet")]
  public void FirstRefractionEmitsExactlyFiveVisibleProjectilesAtMost(string name)
  {
   var f=new Ra2CrateRewardTest { PrismWeapons=true };f.SetUp();
   try {
    var world=(World)typeof(Ra2CrateRewardTest).GetField("world",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(f);
    var owner=world.Players.Single(p=>p.InternalName=="Owner");var enemy=world.Players.Single(p=>p.InternalName=="Enemy");
    Actor Create(int x,int y,Player p)=>world.CreateActor("collector",new TypeDictionary{new OwnerInit(p),new LocationInit(new CPos(x,y))});
    var shooter=Create(1,2,owner);var primary=Create(5,5,enemy);
    foreach(var cell in new[]{new CPos(6,5),new CPos(5,6),new CPos(4,5),new CPos(5,4),new CPos(6,6),new CPos(4,4)})Create(cell.X,cell.Y,enemy);
    world.Tick();
    var weapon=world.Map.Rules.Weapons[name];
    weapon.Warheads.OfType<PrismRefractionWarhead>().Single().DoImpact(Target.FromActor(primary),new OpenRA.GameRules.WarheadArgs{Weapon=weapon,SourceActor=shooter,WeaponTarget=Target.FromActor(primary),Source=shooter.CenterPosition,ImpactPosition=primary.CenterPosition});
    world.Tick();
    Assert.That(world.Effects.OfType<OpenRA.Mods.Common.Projectiles.LaserZap>().Count(),Is.EqualTo(5));
    for(var i=0;i<35;i++)world.Tick();
    Assert.That(world.Effects.OfType<OpenRA.Mods.Common.Projectiles.LaserZap>().Any(),Is.False);
   }finally{f.TearDown();}
  }
  [Test] public void PrimaryLaserDoesNotApplySplashOnTopOfRefractionDamage()
  {
   var f=new Ra2CrateRewardTest { PrismWeapons=true }; f.SetUp();
   try {
    var world=(World)typeof(Ra2CrateRewardTest).GetField("world",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(f);
    var owner=world.Players.Single(p=>p.InternalName=="Owner");var enemy=world.Players.Single(p=>p.InternalName=="Enemy");
    Actor Create(int x,int y,Player p)=>world.CreateActor("collector",new TypeDictionary{new OwnerInit(p),new LocationInit(new CPos(x,y))});
    var shooter=Create(1,2,owner);var primary=Create(5,5,enemy);var victim=Create(6,5,enemy);var ally=Create(5,6,owner);
    world.Tick();var weapon=world.Map.Rules.Weapons["comet"];
    var projectile=weapon.Projectile.Create(new OpenRA.GameRules.ProjectileArgs{Weapon=weapon,SourceActor=shooter,Source=shooter.CenterPosition,CurrentSource=()=>shooter.CenterPosition,DamageModifiers=Array.Empty<int>(),InaccuracyModifiers=Array.Empty<int>(),RangeModifiers=Array.Empty<int>(),PassiveTarget=primary.CenterPosition,GuidedTarget=Target.FromActor(primary),CurrentMuzzleFacing=()=>WAngle.Zero});
    world.Add(projectile);for(var i=0;i<5;i++)world.Tick();
    Assert.That(primary.IsDead,Is.True);
    Assert.That(victim.Trait<IHealth>().HP,Is.EqualTo(70),"nearby victim receives fragment damage only");
    Assert.That(ally.Trait<IHealth>().HP,Is.EqualTo(100));
   }finally{f.TearDown();}
  }
  [Test] public void ActualLaserFragmentsDamageNearbyEnemiesButNotAlliesOrOriginalTarget()
  {
   var f=new Ra2CrateRewardTest { PrismWeapons=true }; f.SetUp();
   try {
    var world=(World)typeof(Ra2CrateRewardTest).GetField("world",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(f);
    var owner=world.Players.Single(p=>p.InternalName=="Owner");var enemy=world.Players.Single(p=>p.InternalName=="Enemy");
    Actor Create(int x,int y,Player p)=>world.CreateActor("collector",new TypeDictionary{new OwnerInit(p),new LocationInit(new CPos(x,y))});
    var shooter=Create(1,2,owner);var primary=Create(5,5,enemy);var victim=Create(7,5,enemy);var ally=Create(5,7,owner);var far=Create(9,5,enemy);
    world.Tick();
    Assert.That(world.FindActorsInCircle(primary.CenterPosition,new WDist(3072)).Contains(victim),Is.True);
    var weapon=world.Map.Rules.Weapons["comet"];var branch=weapon.Warheads.OfType<PrismRefractionWarhead>().Single();
    branch.DoImpact(Target.FromActor(primary),new OpenRA.GameRules.WarheadArgs {Weapon=weapon,SourceActor=shooter,WeaponTarget=Target.FromActor(primary),Source=shooter.CenterPosition,ImpactPosition=primary.CenterPosition});
    for(var i=0;i<4;i++)world.Tick();
#pragma warning disable SYSLIB0050
    var renderer=(OpenRA.Graphics.WorldRenderer)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(OpenRA.Graphics.WorldRenderer));
#pragma warning restore SYSLIB0050
    typeof(OpenRA.Graphics.WorldRenderer).GetField("World").SetValue(renderer,world);
    typeof(OpenRA.Graphics.WorldRenderer).GetField("TileSize").SetValue(renderer,new Size(60,30));
    typeof(OpenRA.Graphics.WorldRenderer).GetField("TileScale").SetValue(renderer,1024);
    var beams=world.Effects.OfType<OpenRA.Mods.Common.Projectiles.LaserZap>().SelectMany(p=>p.Render(renderer)).OfType<OpenRA.Mods.Common.Graphics.BeamRenderable>().ToArray();
    Assert.That(beams,Has.Length.EqualTo(2),"the refracted ray has both a house-colored glow and a white core");
    Assert.That(beams[0].Pos,Is.EqualTo(primary.CenterPosition));
    Assert.That(beams[0].ScreenEndpoints(renderer).End.XY,Is.EqualTo(renderer.Screen3DPosition(victim.CenterPosition).XY));
    Assert.That(beams[0].ScreenEndpoints(renderer).Start.Z,Is.GreaterThan(renderer.Screen3DPosition(primary.CenterPosition).Z));
    Assert.That(victim.Trait<IHealth>().HP,Is.EqualTo(70));Assert.That(ally.Trait<IHealth>().HP,Is.EqualTo(100));Assert.That(primary.Trait<IHealth>().HP,Is.EqualTo(100));Assert.That(far.Trait<IHealth>().HP,Is.EqualTo(100));
   } finally {f.TearDown();}
  }
 }
}
