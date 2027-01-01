using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ElevatedBridgeArtTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value, Type type = null) =>
			(type ?? target.GetType()).GetField(name, Fields).SetValue(target, value);

		sealed class Position : IOccupySpace
		{
			public CPos TopLeft { get; set; }
			public WPos CenterPosition => WPos.Zero;
			public (CPos Cell, SubCell SubCell)[] OccupiedCells() => Array.Empty<(CPos, SubCell)>();
		}

		sealed class Sequence : ISpriteSequence
		{
			public string Name { get; set; }
			public int Length => 1;
			public int Facings => 1;
			public int Tick => 40;
			public int ZOffset => 0;
			public int ShadowZOffset => 0;
			public Rectangle Bounds => default;
			public bool IgnoreWorldTint => false;
			public float Scale => 1;
			public void ResolveSprites(SpriteCache cache) => throw new NotSupportedException();
			public Sprite GetSprite(int frame) => throw new NotSupportedException();
			public Sprite GetSprite(int frame, WAngle facing) => throw new NotSupportedException();
			public (Sprite Sprite, WAngle Rotation) GetSpriteWithRotation(int frame, WAngle facing) => throw new NotSupportedException();
			public Sprite GetShadow(int frame, WAngle facing) => null;
			public float GetAlpha(int frame) => 1;
		}

		// Runs the real BridgeLayer, BridgePlaceholder callbacks, body callbacks and Animation.
		// Only world/actor setup and sprite loading are replaced; no renderer is required.
		sealed class Fixture
		{
			public readonly World World = Empty<World>();
			public readonly Queue<Action<World>> Tasks = new();
			public readonly BridgeLayer Layer;
			public readonly Actor Self;
			public readonly WithBridgeSpriteBody Body;
			public readonly CVec Axis;
			readonly object traits;
			uint id;

			public Fixture(bool alongX = true)
			{
				Axis = alongX ? new CVec(1, 0) : new CVec(0, 1);
				var map = Empty<Map>();
				Set(map, "Grid", new MapGrid(new MiniYaml(null, new[] { new MiniYamlNode("Type", "Rectangular") })));
				Set(map, "<MapSize>k__BackingField", new int2(32, 32));
				var sequences = Empty<SequenceSet>();
				Set(sequences, "images", new Dictionary<string, IReadOnlyDictionary<string, ISpriteSequence>>
				{
					{ "bridge", new[] { "idle", "adead", "bdead", "isolated" }.ToDictionary(n => n, n => (ISpriteSequence)new Sequence { Name = n }) }
				});
				Set(map, "sequences", new Lazy<SequenceSet>(() => sequences));
				Set(World, "Map", map);
				Set(World, "frameEndActions", Tasks);
				var field = typeof(World).GetField("TraitDict", Fields);
				traits = Activator.CreateInstance(field.FieldType, true);
				field.SetValue(World, traits);
				var worldActor = Actor(new CPos(0, 0));
				Set(World, "WorldActor", worldActor);
				Layer = new BridgeLayer(World);
				AddTrait(worldActor, Layer);
				Self = Actor(new CPos(10, 10));
				var info = new WithBridgeSpriteBodyInfo();
				Set(info, "Type", "ElevatedBridge");
				Set(info, "AOffset", -Axis);
				Set(info, "BOffset", Axis);
				Set(info, "ADestroyedSequences", new[] { "adead" });
				Set(info, "BDestroyedSequences", new[] { "bdead" });
				Set(info, "ABDestroyedSequences", new[] { "isolated" });
				Body = Empty<WithBridgeSpriteBody>();
				Set(Body, "self", Self);
				Set(Body, "bridgeInfo", info);
				Set(Body, "bridgeLayer", Layer);
				Set(Body, "DefaultAnimation", new Animation(World, "bridge"), typeof(WithSpriteBody));
				AddTrait(Self, Body);
				Body.DefaultAnimation.PlayRepeating("idle");
				((INotifyAddedToWorld)(object)Body).AddedToWorld(Self);
				Drain();
			}

			Actor Actor(CPos cell)
			{
				var actor = Empty<Actor>();
				Set(actor, "World", World);
				Set(actor, "ActorID", ++id);
				Set(actor, "<IsInWorld>k__BackingField", true);
				Set(actor, "<OccupiesSpace>k__BackingField", new Position { TopLeft = cell });
				return actor;
			}

			void AddTrait(Actor actor, object trait) => traits.GetType().GetMethod("AddTrait").Invoke(traits, new[] { actor, trait });

			public (Actor Actor, BridgePlaceholder Trait) Segment(int offset, bool dead, string type = "ElevatedBridge")
			{
				var actor = Actor(Self.Location + Axis * offset);
				var info = new BridgePlaceholderInfo();
				Set(info, "Type", type);
				Set(info, "FootprintOffsets", new[] { CVec.Zero });
				Set(info, "DamageState", dead ? DamageState.Dead : DamageState.Undamaged);
				var placeholder = new BridgePlaceholder(actor, info);
				AddTrait(actor, placeholder);
				return (actor, placeholder);
			}

			public void Add((Actor Actor, BridgePlaceholder Trait) segment) => ((INotifyAddedToWorld)segment.Trait).AddedToWorld(segment.Actor);
			public void Remove((Actor Actor, BridgePlaceholder Trait) segment) => ((INotifyRemovedFromWorld)segment.Trait).RemovedFromWorld(segment.Actor);
			public void Drain() { while (Tasks.Count > 0) Tasks.Dequeue()(World); }
			public string Selected => Body.DefaultAnimation.CurrentSequence.Name;
		}

		[TestCase(-1, 0)]
		[TestCase(32, 0)]
		[TestCase(0, -1)]
		[TestCase(0, 32)]
		public void BridgeNeighbourOutsideMapHasNoSegment(int x, int y)
		{
			var fixture = new Fixture();
			fixture.Layer.Add(fixture.Self, new[] { new CPos(0, 1) });
			Assert.That(fixture.Layer[new CPos(0, 1)], Is.SameAs(fixture.Self));
			Assert.That(fixture.Layer[new CPos(x, y)], Is.Null);
		}

		[TestCase(true)]
		[TestCase(false)]
		public void InsertionDestructionAndRepairUseFinalNeighborTopology(bool alongX)
		{
			var f = new Fixture(alongX);
			var a = f.Segment(-1, false);
			var b = f.Segment(1, false);
			f.Add(a); f.Add(b); f.Drain();
			Assert.That(f.Selected, Is.EqualTo("idle"));
			f.Remove(b); f.Drain(); // Removal can be processed before death's placeholder is created.
			Assert.That(f.Selected, Is.EqualTo("idle"));
			b = f.Segment(1, true);
			f.Add(b); f.Drain();
			Assert.That(f.Selected, Is.EqualTo("bdead"));
			f.Remove(a); a = f.Segment(-1, true); f.Add(a); f.Drain();
			Assert.That(f.Selected, Is.EqualTo("isolated"), "Explicit approximation for an isolated surviving slab.");
			f.Remove(b); b = f.Segment(1, false); f.Add(b); f.Drain();
			Assert.That(f.Selected, Is.EqualTo("adead"));
			f.Remove(a); a = f.Segment(-1, false); f.Add(a); f.Drain();
			Assert.That(f.Selected, Is.EqualTo("idle"));
		}

		[Test]
		public void ReplacementBeforeOldRemovalKeepsNewOwnerAndCoalescesNotifications()
		{
			var f = new Fixture();
			var old = f.Segment(1, false);
			f.Add(old); f.Drain();
			var dead = f.Segment(1, true);
			f.Add(dead); f.Remove(old);
			f.Add(f.Segment(-1, true));
			for (var i = 0; i < 20; i++) f.Add(dead);
			Assert.That(f.Tasks.Count, Is.EqualTo(1));
			Assert.That(f.Layer[dead.Actor.Location], Is.SameAs(dead.Actor));
			f.Drain();
			Assert.That(f.Selected, Is.EqualTo("isolated"));
		}

		[Test]
		public void UnrelatedCellsTypesAndRemovedBodiesDoNotChangeTheBridge()
		{
			var f = new Fixture();
			f.Add(f.Segment(4, true));
			Assert.That(f.Tasks, Is.Empty);
			f.Add(f.Segment(-1, true, "GroundLevelBridge")); f.Drain();
			Assert.That(f.Selected, Is.EqualTo("idle"));
			f.Add(f.Segment(1, true));
			Set(f.Self, "<IsInWorld>k__BackingField", false);
			((INotifyRemovedFromWorld)f.Body).RemovedFromWorld(f.Self);
			f.Drain();
			Assert.That(f.Selected, Is.EqualTo("idle"));
			f.Add(f.Segment(1, false));
			Assert.That(f.Tasks, Is.Empty);
		}

		[TestCase("bridge1", 0, 7, 8, 6, "-1,0", "1,0")]
		[TestCase("bridge2", 9, 16, 17, 15, "0,-1", "0,1")]
		[TestCase("bridgb1", 0, 7, 8, 6, "-1,0", "1,0")]
		[TestCase("bridgb2", 9, 16, 17, 15, "0,-1", "0,1")]
		public void RulesMapTopologyToRetailFramesAndPreserveSpriteGeometry(string actor, int idle, int a, int b, int both, string aOffset, string bOffset)
		{
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("RA2_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && (!Directory.Exists(Path.Combine(root.FullName, ".git")) ||
				!Directory.Exists(Path.Combine(root.FullName, "mods", "ra2")))) root = root.Parent;
			Assert.That(root, Is.Not.Null);
			var rules = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/bridges.yaml"));
			var common = rules.Single(n => n.Key == "^ElevatedBridgeSegment").Value.Nodes;
			Assert.That(common.Single(n => n.Key == "WithBridgeSpriteBody").Value.Nodes.Single(n => n.Key == "Type").Value.Value, Is.EqualTo("ElevatedBridge"));
			var body = rules.Single(n => n.Key == actor).Value.Nodes.Single(n => n.Key == "WithBridgeSpriteBody").Value.Nodes;
			Assert.That(body.Single(n => n.Key == "AOffset").Value.Value, Is.EqualTo(aOffset));
			Assert.That(body.Single(n => n.Key == "BOffset").Value.Value, Is.EqualTo(bOffset));
			var sequences = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/sequences/bridges.yaml"))
				.Single(n => n.Key == actor).Value.Nodes;
			foreach (var (name, frame) in new[] { ("idle", idle), ("adead", a), ("bdead", b), ("isolated", both) })
			{
				var node = sequences.Single(n => n.Key == name).Value.Nodes;
				Assert.That(int.Parse(node.SingleOrDefault(n => n.Key == "Start")?.Value.Value ?? "0"), Is.EqualTo(frame));
				Assert.That(node.Single(n => n.Key == "ZRamp").Value.Value, Is.EqualTo("1"));
				Assert.That(node.Single(n => n.Key == "Offset").Value.Value, Is.EqualTo(actor.EndsWith("1") ? "0, -16, 65" : "0, -31, 65"));
			}
		}
	}
}
