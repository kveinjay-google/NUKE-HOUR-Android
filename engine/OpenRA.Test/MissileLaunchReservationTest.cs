using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;
using static OpenRA.Test.ActorMembershipSafetyTest;
namespace OpenRA.Test
{
	[TestFixture]
	public class MissileLaunchReservationTest
	{
		sealed class Position : IOccupySpace
		{
			public WPos CenterPosition => WPos.Zero;
			public CPos TopLeft => new(0,0);
			public (CPos Cell, SubCell SubCell)[] OccupiedCells() => Array.Empty<(CPos, SubCell)>();
		}
		sealed class Slave : BaseSpawnerSlave
		{
			public Slave() : base(new BaseSpawnerSlaveInfo()) { }
			public override void Attack(Actor self, Target target) { }
		}
		sealed class Launcher : MissileSpawnerMaster
		{
			public readonly List<Actor> Launched = new();
			public Launcher(Actor self, MissileSpawnerMasterInfo info) : base(new ActorInitializer(self,new TypeDictionary()), info) { }
			public override void SpawnIntoWorld(Actor self, Actor slave, WPos pos) => Launched.Add(slave);
		}

		sealed class Carrier : CarrierParent
		{
			public BaseSpawnerChildEntry Entry => ChildEntries[0];
			public Carrier(Actor self, CarrierParentInfo info) : base(new ActorInitializer(self,new TypeDictionary()),info) { }
			public override void SpawnIntoWorld(Actor self, Actor child, WPos pos) { }
		}
		sealed class FlightController : CarrierChild
		{
			public int Calls;
			public FlightController() : base(new CarrierChildInfo()) { }
			public override void Stop(Actor self) { Calls++; }
			public override void Attack(Actor self, Target target) { Calls++; }
		}
		[TestCase("dead",0)]
		[TestCase("removed",0)]
		[TestCase("replaced",0)]
		[TestCase("active",2)]
		public void CarrierOrdersDoNotFollowAStaleLaunchCallback(string state,int expected)
		{
			var w=NewWorld();var self=NewActor(w,1);Set(self,"<OccupiesSpace>k__BackingField",new Position());
			var info=new CarrierParentInfo();Set(info,"Actors",new[]{"hornet"});
			var carrier=new Carrier(self,info);Set(carrier,"<IsTraitDisabled>k__BackingField",false);
			var child=NewActor(w,2);var controller=new FlightController();
			var entry=carrier.Entry;entry.Actor=child;Set(entry,"SpawnerChild",controller);
			var a=Empty<Armament>();Set(a,"Info",new ArmamentInfo());
			var target=Target.FromPos(WPos.Zero);((INotifyAttack)carrier).Attacking(self,target,a,null);
			Set(child,"<IsInWorld>k__BackingField",state!="removed");
			if(state=="dead")Set(child,"<Disposed>k__BackingField",true);
			if(state=="replaced")entry.Actor=NewActor(w,3);
			var q=(Queue<Action<World>>)typeof(World).GetField("frameEndActions",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(w);
			while(q.Count>0)q.Dequeue()(w);
			Assert.That(controller.Calls,Is.EqualTo(expected));
		}

		[Test]
		public void BoomerTorpedoesDoNotTriggerTheMissileLauncher()
		{
			var root=new System.IO.DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root.FullName, "mods", "ra2", "mod.yaml")))
				root = root.Parent;
			var nodes=MiniYaml.FromFile(System.IO.Path.Combine(root.FullName,"mods/ra2/rules/yuri-naval.yaml"));
			var bsub=System.Linq.Enumerable.Single(nodes,n=>n.Key=="bsub");
			var yaml=System.Linq.Enumerable.Single(bsub.Value.Nodes,n=>n.Key=="MissileSpawnerMaster");
			var info=FieldLoader.Load<MissileSpawnerMasterInfo>(yaml.Value);
			Assert.That(info.ArmamentNames,Is.EquivalentTo(new[]{"secondary"}));
			var w=NewWorld();var self=NewActor(w,1);var launcher=new Launcher(self,info);
			Set(launcher,"<IsTraitDisabled>k__BackingField",false);
			var a=Empty<Armament>();Set(a,"Info",new ArmamentInfo());
			var target=Target.FromPos(WPos.Zero);
			Assert.DoesNotThrow(()=>((INotifyAttack)launcher).Attacking(self,target,a,null));
			Assert.That(launcher.Launched,Is.Empty);
		}

		[Test]
		public void ThreeSameFrameAttacksConsumeTwoDifferentMissilesOnlyOnce()
		{
			var w=NewWorld(); var self=NewActor(w,1); Set(self,"<OccupiesSpace>k__BackingField",new Position());
			var info=new MissileSpawnerMasterInfo(); Set(info,"Actors",new[]{"bmisl","bmisl"});
			var launcher=new Launcher(self,info);
			Set(launcher,"<IsTraitDisabled>k__BackingField",false);
			foreach(var entry in launcher.SlaveEntries)
			{
				entry.Actor=NewActor(w,(uint)(570+Array.IndexOf(launcher.SlaveEntries,entry)));
				entry.Actor.AddTrait(Empty<BallisticMissile>()); entry.SpawnerSlave=new Slave();
			}
			var armament=Empty<Armament>(); Set(armament,"Info",new ArmamentInfo());
			var target=Target.FromPos(new WPos(1000,1000,0));
			for(var i=0;i<3;i++) ((INotifyAttack)launcher).Attacking(self,target,armament,null);
			Assert.That(launcher.Launched.Count,Is.EqualTo(2));
			Assert.That(launcher.Launched[0],Is.Not.SameAs(launcher.Launched[1]));
		}
	}
}
