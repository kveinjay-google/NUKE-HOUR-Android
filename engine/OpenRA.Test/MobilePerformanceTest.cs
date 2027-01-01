// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class MobilePerformanceTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);

		World world;
		uint nextId;

		[SetUp]
		public void SetUp()
		{
			world = Empty<World>();
			nextId = 1;
			var traits = typeof(World).GetField("TraitDict", Fields);
			traits.SetValue(world, Activator.CreateInstance(traits.FieldType, true));
			var map = Empty<Map>();
			Set(world, "Map", map);
			Set(map, "Grid", Empty<MapGrid>());
			map.Bounds = new Rectangle(0, 0, 4, 4);
			Set(map, "cachedTerrainIndexes", new CellLayer<short>(MapGridType.Rectangular, new Size(4, 4)));
		}

		Actor Unit(out Mobile mobile, int speed = 60, int terrain = 100)
		{
			var actor = Empty<Actor>();
			Set(actor, "World", world);
			Set(actor, "ActorID", nextId++);
			var info = new MobileInfo();
			Set(info, "Speed", speed);
			Set(info, "<LocomotorInfo>k__BackingField", new LocomotorInfo());
			mobile = new Mobile(new ActorInitializer(actor, new TypeDictionary()), info);
			Set(actor, "<OccupiesSpace>k__BackingField", mobile);
			Set(mobile, "notifyFinishedMoving", Array.Empty<INotifyFinishedMoving>());
			var locomotor = Empty<Locomotor>();
			Set(locomotor, "world", world);
			Set(locomotor, "terrainInfos", new[] { new LocomotorInfo.TerrainInfo(terrain, 100) });
			Set(mobile, "<Locomotor>k__BackingField", locomotor);
			return actor;
		}

		sealed class Speed : ISpeedModifier
		{
			public int Value = 100;
			public int Reads;
			int ISpeedModifier.GetSpeedModifier()
			{
				Reads++;
				return Value;
			}
		}

		[TestCase(60, 100)]
		[TestCase(71, 90)]
		[TestCase(113, 80)]
		[TestCase(127, 125)]
		[TestCase(13, 0)]
		public void LiveModifiersMatchDecimalProductWithTerrainLast(int speed, int terrain)
		{
			var actor = Unit(out var mobile, speed, terrain);
			var first = new Speed();
			var last = new Speed();
			actor.AddTrait(first);
			actor.AddTrait(new Speed());
			actor.AddTrait(last);
			foreach (var value in new[] { 100, 0, 67, 137, -67, 120, 100 })
			{
				first.Value = value;
				last.Value = value == 100 ? 100 : 133;
				var expected = OpenRA.Mods.Common.Util.ApplyPercentageModifiers(speed, new[] { value, 100, last.Value, terrain });
				Assert.That(mobile.MovementSpeedForCell(CPos.Zero), Is.EqualTo(expected));
			}

			Assert.That(first.Reads, Is.EqualTo(7));
			Assert.That(last.Reads, Is.EqualTo(7));
		}

		[Test]
		public void EmptyModifiersAndOverflowMatchOriginalSpeedCalculation()
		{
			Unit(out var normal, 71, 90);
			Assert.That(normal.MovementSpeedForCell(CPos.Zero), Is.EqualTo(63));
			Unit(out var large, int.MaxValue);
			Assert.That(large.MovementSpeedForCell(CPos.Zero), Is.EqualTo(int.MaxValue));
			Unit(out var overflow, int.MaxValue, 101);
			Assert.Throws<OverflowException>(() => overflow.MovementSpeedForCell(CPos.Zero));
		}

		[Test]
		public void WarmedMovementAllocatesLessThanAppendingTerrain()
		{
			var actor = Unit(out var mobile);
			for (var i = 0; i < 4; i++)
				actor.AddTrait(new Speed());

			var query = (Lazy<IEnumerable<int>>)typeof(Mobile).GetField("speedModifiers", Fields).GetValue(mobile);
			int Baseline() => OpenRA.Mods.Common.Util.ApplyPercentageModifiers(mobile.Info.Speed,
				query.Value.Append(mobile.Locomotor.MovementSpeedForCell(CPos.Zero)));
			Assert.That(mobile.MovementSpeedForCell(CPos.Zero), Is.EqualTo(Baseline()));
			var total = 0;
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 2048; i++)
				total += Baseline();
			var before = GC.GetAllocatedBytesForCurrentThread() - start;
			start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 2048; i++)
				total -= mobile.MovementSpeedForCell(CPos.Zero);
			var after = GC.GetAllocatedBytesForCurrentThread() - start;
			TestContext.WriteLine($"2048 speed queries allocated {before} bytes with Append and {after} bytes directly.");
			Assert.That(total, Is.Zero);
			Assert.That(after, Is.LessThan(before));
		}

		[Test]
		public void StraightMovementPreservesInitializedQuaternionAndHeading()
		{
			Unit(out var mobile);
			var offset = new WVec(512, 618, 55);
			foreach (var angle in new[] { 0, 0, 1, 256, 256, 1023, 0 })
			{
				var yaw = new WAngle(angle);
				mobile.Facing = yaw;
				var rotation = (WRot)typeof(Mobile).GetField("orientation", Fields).GetValue(mobile);
				Assert.That(mobile.Facing, Is.EqualTo(yaw));
				Assert.That(offset.Rotate(rotation), Is.EqualTo(offset.Rotate(WRot.FromYaw(yaw))));
			}
		}

		sealed class CenterObserver : INotifyCenterPositionChanged
		{
			public int Calls;
			void INotifyCenterPositionChanged.CenterPositionChanged(Actor self, byte oldLayer, byte newLayer) => Calls++;
		}

		[Test]
		public void DisabledRampAdjustmentSkipsTerrainLookupAndStillNotifies()
		{
			var actor = Unit(out var mobile);
			var observer = new CenterObserver();
			Set(mobile, "notifyCenterPositionChanged", new INotifyCenterPositionChanged[] { observer });
			// This map deliberately has no Ramp layer. Disabled alignment must never query it.
			var pos = new WPos(512, 512, 4);
			mobile.SetCenterPosition(actor, pos);
			mobile.SetCenterPosition(actor, pos);
			Assert.That(mobile.CenterPosition, Is.EqualTo(pos));
			Assert.That(mobile.Orientation, Is.EqualTo(WRot.None));
			Assert.That(observer.Calls, Is.EqualTo(2));
		}

		public class ActorsAt : DispatchProxy
		{
			public Actor[] Actors;
			protected override object Invoke(MethodInfo targetMethod, object[] args)
			{
				if (targetMethod.Name != nameof(IActorMap.GetActorsAt) || args.Length != 2)
					throw new NotSupportedException(targetMethod.Name);

				return Actors;
			}
		}

		sealed class CrushProbe : ICrushable, INotifyCrushed
		{
			public List<string> Events;
			public string Name;
			public bool Allowed;
			bool ICrushable.CrushableBy(Actor self, Actor crusher, BitSet<CrushClass> classes)
			{
				Events.Add("check " + Name);
				return Allowed;
			}

			LongBitSet<PlayerBitMask> ICrushable.CrushableBy(Actor self, BitSet<CrushClass> classes) => throw new NotSupportedException();
			void INotifyCrushed.WarnCrush(Actor self, Actor crusher, BitSet<CrushClass> classes) => Events.Add("warn " + Name);
			void INotifyCrushed.OnCrush(Actor self, Actor crusher, BitSet<CrushClass> classes) => Events.Add("crush " + Name);
		}

		[Test]
		public void EnterAndFinishFilterSelfAndAirborneTargetsAndPreserveEventOrder()
		{
			var self = Unit(out var mobile);
			var target = Unit(out _);
			var airborne = Unit(out var flying);
			foreach (var actor in new[] { self, target, airborne })
				Set(actor, "<IsInWorld>k__BackingField", true);
			Set(flying, "<CenterPosition>k__BackingField", new WPos(0, 0, 1));
			var events = new List<string>();
			var a = new CrushProbe { Events = events, Name = "a", Allowed = true };
			var b = new CrushProbe { Events = events, Name = "b" };
			var c = new CrushProbe { Events = events, Name = "c", Allowed = true };
			Set(target, "crushables", new ICrushable[] { a, b });
			Set(airborne, "crushables", new ICrushable[] { c });
			target.AddTrait(a);
			target.AddTrait(b);
			airborne.AddTrait(c);
			var map = DispatchProxy.Create<IActorMap, ActorsAt>();
			((ActorsAt)map).Actors = new[] { self, target, airborne };
			Set(world, "ActorMap", map);
			mobile.EnteringCell(self);
			mobile.FinishedMoving(self);
			Assert.That(events, Is.EqualTo(new[]
			{
				"check a", "warn a", "warn b", "check b", "check c",
				"check a", "crush a", "crush b", "check b", "check c"
			}));
		}
	}
}
