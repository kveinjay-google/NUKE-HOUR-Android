using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class ActorMembershipSafetyTest
	{
		internal static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		internal static void Set(object obj, string name, object value)
		{
			for (var t = obj.GetType(); t != null; t = t.BaseType)
			{
				var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if (f == null) continue;
				f.SetValue(obj, value); return;
			}
			throw new InvalidOperationException(name);
		}
		internal static World NewWorld()
		{
			var w = Empty<World>();
			Set(w, "actors", new SortedDictionary<uint, Actor>());
			Set(w, "frameEndActions", new Queue<Action<World>>());
			var field = typeof(World).GetField("TraitDict", BindingFlags.Instance | BindingFlags.NonPublic);
			field.SetValue(w, Activator.CreateInstance(field.FieldType, true));
			Set(w, "ActorAdded", (Action<Actor>)(_ => { }));
			Set(w, "ActorRemoved", (Action<Actor>)(_ => { }));
			return w;
		}
		internal static Actor NewActor(World w, uint id)
		{
			var a = Empty<Actor>(); Set(a, "World", w); Set(a, "ActorID", id);
			Set(a, "Info", new ActorInfo("bmisl")); Set(a, "created", true); return a;
		}
		[Test]
		public void DuplicateAddAndRemoveNotifyOnlyOnceAndAllowLegitimateReentry()
		{
			var w = NewWorld(); var a = NewActor(w, 570); var adds = 0; var removes = 0;
			w.ActorAdded += _ => adds++; w.ActorRemoved += _ => removes++;
			w.Add(a); w.Add(a);
			Assert.That(adds, Is.EqualTo(1)); Assert.That(a.IsInWorld, Is.True);
			w.Remove(a); w.Remove(a);
			Assert.That(removes, Is.EqualTo(1)); Assert.That(a.IsInWorld, Is.False);
			w.Add(a); Assert.That(adds, Is.EqualTo(2)); Assert.That(a.IsInWorld, Is.True);
		}
		[Test]
		public void IdentityCollisionDoesNotCorruptExistingActorOrNewActorFlag()
		{
			var w = NewWorld(); var a = NewActor(w, 570); var b = NewActor(w, 570); w.Add(a);
			Assert.Catch(() => w.Add(b));
			Assert.That(a.IsInWorld, Is.True); Assert.That(b.IsInWorld, Is.False);
			Assert.Catch(() => w.Remove(b));
			Assert.That(w.Actors, Is.EquivalentTo(new[] { a }));
		}
		[TestCase("<Disposed>k__BackingField")]
		[TestCase("<WillDispose>k__BackingField")]
		public void DelayedAddCannotReviveDisposedOrDisposingActor(string flag)
		{
			var w = NewWorld(); var a = NewActor(w, 570); Set(a, flag, true);
			w.Add(a); Assert.That(w.Actors, Is.Empty); Assert.That(a.IsInWorld, Is.False);
		}

		[TestCase(false, "parent-dead")]
		[TestCase(true, "parent-dead")]
		[TestCase(false, "parent-removed")]
		[TestCase(true, "parent-removed")]
		[TestCase(false, "child-dead")]
		[TestCase(true, "child-dead")]
		[TestCase(false, "child-already-added")]
		[TestCase(true, "child-already-added")]
		public void DeferredSpawnerCallbacksHandleStaleActorsWithoutMovingOrRevivingThem(bool carrier, string change)
		{
			var w=NewWorld(); var parent=NewActor(w,1); var child=NewActor(w,2);
			Set(parent,"<IsInWorld>k__BackingField",true);
			if (carrier)
			{
				var info=new BaseSpawnerParentInfo(); Set(info,"Actors",Array.Empty<string>());
				new BaseSpawnerParent(new ActorInitializer(parent,new TypeDictionary()),info).SpawnIntoWorld(parent,child,WPos.Zero);
			}
			else
				new BaseSpawnerMaster(new ActorInitializer(parent,new TypeDictionary()),new BaseSpawnerMasterInfo()).SpawnIntoWorld(parent,child,WPos.Zero);
			if(change=="parent-dead") Set(parent,"<Disposed>k__BackingField",true);
			if(change=="parent-removed") Set(parent,"<IsInWorld>k__BackingField",false);
			if(change=="child-dead") Set(child,"<Disposed>k__BackingField",true);
			if(change=="child-already-added") w.Add(child);
			var queue=(Queue<Action<World>>)typeof(World).GetField("frameEndActions",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(w);
			Assert.DoesNotThrow(()=> {while(queue.Count>0) queue.Dequeue()(w);});
			Assert.That(child.IsInWorld,Is.EqualTo(change=="child-already-added"));
			if(change.StartsWith("parent-")) Assert.That(child.Disposed,Is.True);
		}

		[Test]
		public void CrossWorldActorCannotBeInserted()
		{
			var w = NewWorld(); var a = NewActor(NewWorld(), 570);
			Assert.Catch(() => w.Add(a)); Assert.That(w.Actors, Is.Empty); Assert.That(a.IsInWorld, Is.False);
		}
	}
}
