// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Saves;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class SelectionDecorationPerformanceTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
		static void Set<T>(T target, string field, object value) => typeof(T).GetField(field, Fields).SetValue(target, value);
		static void SetKeys(Modifiers keys) =>
			typeof(Game).GetField("modifiers", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, keys);

		Settings previousSettings;
		Modifiers previousKeys;

		[SetUp]
		public void SetUp()
		{
			previousSettings = Game.Settings;
			previousKeys = Game.GetModifierKeys();
			Game.Settings = Empty<Settings>();
			Set(Game.Settings, "Game", new GameSettings { StatusBars = StatusBarsType.Standard });
			SetKeys(Modifiers.None);
		}

		[TearDown]
		public void TearDown()
		{
			Game.Settings = previousSettings;
			SetKeys(previousKeys);
		}

		sealed class Hidden : IDefaultVisibility
		{
			public bool IsVisible(Actor self, Player byPlayer) => false;
		}

		sealed class Marker : SelectionBoxAnnotationRenderable
		{
			public readonly string Name;
			public Marker(string name) : base(WPos.Zero, default, Color.White) { Name = name; }
		}

		sealed class Decoration : IDecoration
		{
			readonly IRenderable[] items;
			public bool Enabled;
			public bool RequiresSelection { get; }

			public Decoration(bool requiresSelection, params string[] names)
			{
				RequiresSelection = requiresSelection;
				items = names.Select(name => (IRenderable)new Marker(name)).ToArray();
			}

			public IEnumerable<IRenderable> RenderDecoration(Actor self, WorldRenderer wr, ISelectionDecorations container) =>
				Enabled ? items : Array.Empty<IRenderable>();
		}

		sealed class Overlay : SelectionDecorationsBase
		{
			public Overlay() : base(new SelectionDecorationsInfo()) { }
			protected override int2 GetDecorationOrigin(Actor self, WorldRenderer wr, string pos, int2 margin) => int2.Zero;
			protected override IEnumerable<IRenderable> RenderSelectionBox(Actor self, WorldRenderer wr, Color color) =>
				new[] { new Marker("box") };
			protected override IEnumerable<IRenderable> RenderSelectionBars(Actor self, WorldRenderer wr, bool displayHealth, bool displayExtra) =>
				new[] { new Marker((displayHealth ? "hp" : "") + (displayExtra ? "extra" : "")) };
		}

		sealed class Scene
		{
			public readonly Actor Actor = Empty<Actor>();
			public readonly World World = Empty<World>();
			public readonly WorldRenderer Renderer = Empty<WorldRenderer>();
			public readonly Selection Selection = new();
			public readonly Overlay Overlay = new();
			public readonly Decoration Veteran = new(false, "rank1");
			public readonly Decoration Elite = new(false, "rank2", "star");
			public readonly List<IFinalizedRenderable> Output = new();

			public Scene()
			{
				Set(Actor, "World", World);
				Set(World, "Selection", Selection);
				Set(World, "Type", WorldType.Regular);
				Set(Renderer, "World", World);
				Set(Renderer, "<Viewport>k__BackingField", Empty<Viewport>());
				Set(Renderer.Viewport, "zoom", 1f);
				Set(Renderer.Viewport, "<MinZoom>k__BackingField", 1f);
				var group = new Decoration(true, "group") { Enabled = true };
				Set<SelectionDecorationsBase>(Overlay, "decorations", new IDecoration[] { Veteran, Elite });
				Set<SelectionDecorationsBase>(Overlay, "selectedDecorations", new IDecoration[] { Veteran, group, Elite });
			}

			public IEnumerable<IRenderable> Deferred() => ((IRenderAnnotations)Overlay).RenderAnnotations(Actor, Renderer);
			public void Prepare() => ((IAnnotationOnlyRender)Overlay).PrepareAnnotations(Actor, Renderer, Output);

			public void Check(string expected, IEnumerable<IRenderable> deferred = null)
			{
				var original = (deferred ?? Deferred()).Select(r => r.PrepareRender(Renderer)).ToArray();
				Output.Clear();
				Prepare();
				Assert.That(string.Join(",", original.Cast<Marker>().Select(m => m.Name)), Is.EqualTo(expected));
				Assert.That(string.Join(",", Output.Cast<Marker>().Select(m => m.Name)), Is.EqualTo(expected));
			}
		}

		[Test]
		public void BarsFollowCurrentRolloverModifiersPreferenceAndDamage()
		{
			var s = new Scene();
			s.Check("");
			var deferred = s.Deferred();
			s.Selection.SetRollover(new[] { s.Actor });
			s.Check("hpextra", deferred);
			s.Selection.SetRollover(Array.Empty<Actor>());
			SetKeys(Modifiers.Alt | Modifiers.Shift);
			s.Check("hpextra");
			SetKeys(Modifiers.None);
			Game.Settings.Game.StatusBars = StatusBarsType.AlwaysShow;
			s.Check("hpextra");
			Game.Settings.Game.StatusBars = StatusBarsType.DamageShow;
			s.Check("extra");
			var health = Empty<Health>();
			Set(health, "<MaxHP>k__BackingField", 100);
			Set(health, "<HP>k__BackingField", 50);
			Set(s.Actor, "health", health);
			s.Check("hpextra");
			Set(s.World, "Type", WorldType.Editor);
			SetKeys(Modifiers.Alt);
			s.Check("");
		}

		[Test]
		public void LiveRanksGroupAndZoomPreserveOrderAndFog()
		{
			var s = new Scene();
			s.Veteran.Enabled = true;
			s.Check("rank1");
			s.Veteran.Enabled = false;
			s.Elite.Enabled = true;
			s.Check("rank2,star");
			Set(s.Renderer.Viewport, "zoom", 0.5f);
			s.Check("");
			var deferred = s.Deferred();
			((HashSet<Actor>)s.Selection.Actors).Add(s.Actor);
			s.Check("box,hpextra", deferred);
			Set(s.Renderer.Viewport, "zoom", 1f);
			s.Check("box,hpextra,group,rank2,star");
			Set(s.Actor, "visibilityModifiers", Array.Empty<IVisibilityModifier>());
			Set(s.Actor, "defaultVisibility", new Hidden());
			s.World.RenderPlayer = Empty<Player>();
			s.Check("");
		}

		[Test]
		public void InactiveDecorationsAllocateNothingAfterWarmup()
		{
			var s = new Scene();
			for (var i = 0; i < 64; i++)
				s.Prepare();
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 1024; i++)
				s.Prepare();
			var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
			Assert.That(s.Output, Is.Empty);
			Assert.That(allocated, Is.Zero);
		}

		static Actor Unit(uint id)
		{
			var actor = Empty<Actor>();
			Set(actor, "ActorID", id);
			return actor;
		}

		[Test]
		public void RolloverFollowsMembershipByIdWithoutChangingSelection()
		{
			var selection = new Selection();
			var other = new Selection();
			var all = Enumerable.Range(0, 128).Select(i => Unit((uint)i)).ToArray();
			var original = (HashSet<Actor>)selection.Actors;
			original.Add(all[12]);
			other.SetRollover(all.Take(64));
			foreach (var n in new[] { 64, 64, 1, 0, 15, 16, 17, 64 })
			{
				var members = selection.RolloverContains(all[0]) ? all.Skip(64).Take(n) : all.Take(n);
				var expected = members.ToArray();
				selection.SetRollover(expected);
				foreach (var a in all)
					Assert.That(selection.RolloverContains(Unit(a.ActorID)), Is.EqualTo(expected.Contains(a)));
			}

			var last = Unit(uint.MaxValue);
			selection.SetRollover(Enumerable.Repeat(last, 64).Append((Actor)null));
			Assert.That(selection.RolloverContains(Unit(uint.MaxValue)), Is.True);
			Assert.That(selection.RolloverContains(all[0]), Is.False);
			Assert.That(selection.RolloverContains(null), Is.True);
			Assert.That(other.RolloverContains(all[0]), Is.True);
			Assert.That(other.RolloverContains(last), Is.False);
			Assert.That(selection.Hash, Is.Zero);
			Assert.That(selection.Actors.Single(), Is.SameAs(all[12]));
		}

		[Test]
		public void InterruptedRolloverLeavesOnlyTheEnumeratedPrefix()
		{
			var selection = new Selection();
			var old = Unit(2);
			var current = Unit(3);
			var enumerations = 0;
			IEnumerable<Actor> Members(bool interrupt)
			{
				enumerations++;
				for (var i = 0; i < 64; i++)
					yield return current;

				Assert.That(selection.RolloverContains(old), Is.False);
				Assert.That(selection.RolloverContains(current), Is.True);
				if (interrupt)
					throw new InvalidOperationException();
			}

			selection.SetRollover(Enumerable.Repeat(old, 64));
			Assert.Throws<InvalidOperationException>(() => selection.SetRollover(Members(true)));
			Assert.That(selection.RolloverContains(current), Is.True);
			Assert.That(selection.RolloverContains(old), Is.False);
			selection.SetRollover(Members(false));
			Assert.That(enumerations, Is.EqualTo(2));
			Assert.That(selection.RolloverContains(current), Is.True);
			Assert.That(selection.RolloverContains(old), Is.False);
		}

		[Test]
		public void RestoredRolloverIsQueryableBeforeAndAfterReplacement()
		{
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var selection = new Selection();
			IReadOnlyDictionary<string, object> roots = new Dictionary<string, object> { ["selection"] = selection };
			for (uint id = 1; id <= 2; id++)
			{
				var actor = Unit(id);
				selection.SetRollover(Enumerable.Repeat(actor, 64).Append(Unit(9)));
				var snapshot = codec.Capture(roots);
				roots = codec.Restore(snapshot);
				selection = (Selection)roots["selection"];
				Assert.That(selection.RolloverContains(actor), Is.True);
				Assert.That(selection.RolloverContains(Unit(9)), Is.True);
				Assert.That(selection.RolloverContains(Unit(3 - id)), Is.False);
				Assert.That(codec.Capture(roots), Is.EqualTo(snapshot));
			}
		}

		[Test]
		public void LargeRolloverUpdatesVisibleBarsAndRank()
		{
			var s = new Scene();
			s.Veteran.Enabled = true;
			var others = Enumerable.Range(1, 64).Select(i => Unit((uint)i)).ToArray();
			s.Selection.SetRollover(others);
			s.Check("rank1");
			s.Selection.SetRollover(others.Skip(1).Append(s.Actor));
			s.Check("hpextra,rank1");
			s.Selection.SetRollover(others);
			s.Check("rank1");
		}

		[Test]
		public void SteadyRolloverUpdateAndQueriesAllocateNothing()
		{
			var selection = new Selection();
			var members = Enumerable.Range(0, 256).Select(i => Unit((uint)i)).ToArray();
			var miss = Unit(256);
			int Update()
			{
				selection.SetRollover(members);
				var hits = 0;
				foreach (var actor in members)
					if (selection.RolloverContains(actor) && !selection.RolloverContains(miss))
						hits++;

				return hits;
			}

			for (var i = 0; i < 32; i++)
				Update();
			var count = 0;
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 64; i++)
				count += Update();
			var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
			Assert.That(count, Is.EqualTo(64 * members.Length));
			Assert.That(bytes, Is.Zero);
		}

		[Test]
		public void HighestPriorityKeepsOrderTiesDuplicatesAndModifierRules()
		{
			var world = Empty<World>();
			Actor Choice(uint id, int priority, SelectionPriorityModifiers keys)
			{
				var info = new SelectableInfo();
				Set(info, "Priority", priority);
				Set(info, "PriorityModifiers", keys);
				var a = Unit(id);
				Set(a, "World", world);
				Set(a, "Info", new ActorInfo("unit", info));
				return a;
			}

			var min = Choice(1, int.MinValue, SelectionPriorityModifiers.Alt);
			var low = Choice(2, -5, SelectionPriorityModifiers.Ctrl);
			var first = Choice(3, -2, SelectionPriorityModifiers.None);
			var second = Choice(4, -2, SelectionPriorityModifiers.None);
			var max = Choice(5, int.MaxValue, SelectionPriorityModifiers.None);
			var group = new[] { min, low, first, low, second, first };
			Assert.That(Array.Empty<Actor>().SubsetWithHighestSelectionPriority(Modifiers.None), Is.Empty);
			Assert.That(new[] { min }.SubsetWithHighestSelectionPriority(Modifiers.None), Is.EqualTo(new[] { min }));
			Assert.That(group.SubsetWithHighestSelectionPriority(Modifiers.None), Is.EqualTo(new[] { first, second, first }));
			Assert.That(group.SubsetWithHighestSelectionPriority(Modifiers.Ctrl), Is.EqualTo(new[] { low, low }));
			Assert.That(group.SubsetWithHighestSelectionPriority(Modifiers.Alt), Is.EqualTo(new[] { min }));
			Assert.That(group.SubsetWithHighestSelectionPriority(Modifiers.Ctrl | Modifiers.Alt), Is.EqualTo(new[] { first, second, first }));
			Assert.That(group.Append(max).SubsetWithHighestSelectionPriority(Modifiers.Ctrl), Is.EqualTo(new[] { low, low, max }));

			var reads = 0;
			IEnumerable<Actor> Source()
			{
				reads++;
				foreach (var unit in group)
					yield return unit;
			}

			var result = Source().SubsetWithHighestSelectionPriority(Modifiers.None);
			Assert.That(reads, Is.EqualTo(1));
			group[2] = max;
			Assert.That(result, Is.EqualTo(new[] { first, second, first }));
			Assert.That(result, Is.EqualTo(new[] { first, second, first }));
			Assert.That(reads, Is.EqualTo(1));
		}

		sealed class CustomSelection : SelectionDecorations, IRender
		{
			public CustomSelection(Actor self, SelectionDecorationsInfo info) : base(self, info) { }
			IEnumerable<IRenderable> IRender.Render(Actor self, WorldRenderer wr) => new[] { new Marker("custom") };
		}

		sealed class MouseBounds : IAutoMouseBounds
		{
			public Rectangle AutoMouseoverBounds(Actor self, WorldRenderer wr) => new Rectangle(2, 4, 6, 8);
		}

		[Test]
		public void SkipOnlyStockWorldIteratorsAndKeepScreenBounds()
		{
			var s = new Scene();
			var flat = Empty<SelectionDecorations>();
			var iso = Empty<IsometricSelectionDecorations>();
			var custom = Empty<CustomSelection>();
			var interactable = new Interactable(new InteractableInfo());
			Set(interactable, "autoBounds", new IAutoMouseBounds[] { new MouseBounds() });
			Set(flat, "interactable", interactable);
			Set(s.Actor, "renderModifiers", Array.Empty<IRenderModifier>());
			Set(s.Actor, "renders", new IRender[] { flat });
			Assert.That(s.Actor.ScreenBounds(s.Renderer).Single(), Is.EqualTo(new Rectangle(2, 4, 6, 8)));
			Assert.That(((IAnnotationOnlyRender)custom).CanRenderAnnotationsOnly, Is.False);
			Set(s.Actor, "renders", new IRender[] { flat, custom, iso });
			Assert.That(((Marker)s.Actor.Render(s.Renderer).Single()).Name, Is.EqualTo("custom"));

			long Measure(IRender[] renders)
			{
				Set(s.Actor, "renders", renders);
				var start = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 1024; i++)
					foreach (var item in s.Actor.Render(s.Renderer))
						s.Output.Add(item.PrepareRender(s.Renderer));
				return GC.GetAllocatedBytesForCurrentThread() - start;
			}

			var empty = Array.Empty<IRender>();
			var stock = new IRender[] { flat, iso };
			Measure(empty);
			Measure(stock);
			var baseline = Measure(empty);
			var actual = Measure(stock);
			Assert.That(s.Output, Is.Empty);
			Assert.That(actual, Is.EqualTo(baseline));
		}

		sealed class Location : IOccupySpace
		{
			public WPos CenterPosition { get; set; } = new WPos(-512, 1024, 128);
			public CPos TopLeft => default;
			public (CPos Cell, SubCell SubCell)[] OccupiedCells() => throw new NotSupportedException();
		}

		sealed class Box : IModel
		{
			public uint Frames => 1;
			public uint Sections => 1;
			public Rectangle AggregateBounds => new Rectangle(-13, -8, 24, 15);
			public float[] TransformationMatrix(uint section, uint frame) => throw new NotSupportedException();
			public float[] Size => throw new NotSupportedException();
			public float[] Bounds(uint frame) => throw new NotSupportedException();
			public ModelRenderData RenderData(uint section) => throw new NotSupportedException();
		}

		sealed class CustomBounds : SelectionDecorations, IRender
		{
			public CustomBounds(Actor self, SelectionDecorationsInfo info) : base(self, info) { }
			IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
			{
				yield return Rectangle.Empty;
				yield return new Rectangle(53, 29, 0, 0);
				yield return new Rectangle(30, 40, 3, 2);
			}
		}

		sealed class BoundsModifier : IRenderModifier
		{
			public int Calls;
			public bool Replace;
			IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> r) => r;
			IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> r)
			{
				Calls++;
				return Replace ? r.Take(1).Append(Rectangle.Empty) : r;
			}
		}

		static Scene BoundsScene(out List<ModelAnimation> parts)
		{
			var s = new Scene();
			Set(s.Actor, "<OccupiesSpace>k__BackingField", new Location());
			Set(s.Renderer, "TileSize", new Size(60, 30));
			Set(s.Renderer, "TileScale", 1024);
			var info = new InteractableInfo();
			Set(info, "Bounds", new[] { new WDist(1544), new WDist(2509), WDist.Zero, new WDist(-289) });
			var flat = Empty<SelectionDecorations>();
			Set(flat, "interactable", new Interactable(info));
			var voxels = Empty<OpenRA.Mods.Cnc.Traits.Render.RenderVoxels>();
			Set(voxels, "Info", new OpenRA.Mods.Cnc.Traits.Render.RenderVoxelsInfo());
			parts = new List<ModelAnimation> { new(new Box(), null, null, null, null, true) };
			Set(voxels, "components", parts);
			var sprites = Empty<RenderSprites>();
			var field = typeof(RenderSprites).GetField("anims", Fields);
			field.SetValue(sprites, Activator.CreateInstance(field.FieldType));
			var muzzle = typeof(RenderSprites).Assembly.GetType("OpenRA.Mods.Common.Traits.Render.WithMuzzleOverlay", true);
			Set(s.Actor, "renders", new IRender[] { flat, voxels, sprites, (IRender)RuntimeHelpers.GetUninitializedObject(muzzle) });
			Set(s.Actor, "renderModifiers", Array.Empty<IRenderModifier>());
			return s;
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ScreenMapAvoidsPerTraitAllocations(bool modifier)
		{
			var s = BoundsScene(out _);
			if (modifier)
				Set(s.Actor, "renderModifiers", new IRenderModifier[] { new BoundsModifier() });
			var expected = s.Actor.ScreenBounds(s.Renderer).Union();
			Assert.That(expected.IsEmpty, Is.False);
			long Measure(bool direct)
			{
				var start = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 4096; i++)
				{
					var actual = direct ? s.Actor.ScreenBoundsUnion(s.Renderer) : s.Actor.ScreenBounds(s.Renderer).Union();
					if (actual != expected)
						throw new InvalidOperationException();
				}

				return GC.GetAllocatedBytesForCurrentThread() - start;
			}

			Measure(true);
			Measure(false);
			var before = Measure(false);
			var after = Measure(true);
			TestContext.WriteLine($"Screen map allocations over 4096 updates: {before} -> {after}");
			if (modifier)
				Assert.That(after, Is.LessThan(before / 2));
			else
				Assert.That(after, Is.Zero);
		}

		[Test]
		public void ScreenMapPreservesVisibilityOffsetsAndOrder()
		{
			var s = BoundsScene(out var parts);
			var hidden = false;
			var reads = 0;
			parts.Add(new ModelAnimation(new Box(), () => { reads++; return new WVec(4096, 0, 0); }, null, () => hidden, null, false));
			foreach (var value in new[] { false, true, false })
			{
				hidden = value;
				var expected = s.Actor.ScreenBounds(s.Renderer).Union();
				reads = 0;
				Assert.That(s.Actor.ScreenBoundsUnion(s.Renderer), Is.EqualTo(expected));
				Assert.That(reads, Is.EqualTo(hidden ? 0 : 1));
			}
		}

		[Test]
		public void ScreenMapHonorsDerivedRenderersAndModifiedSequences()
		{
			var s = BoundsScene(out _);
			var first = new BoundsModifier();
			var last = new BoundsModifier();
			Set(s.Actor, "renderModifiers", new IRenderModifier[] { first, last });
			Set(s.Actor, "renders", new IRender[] { Empty<CustomBounds>() });
			Assert.That(s.Actor.ScreenBoundsUnion(s.Renderer), Is.EqualTo(new Rectangle(30, 29, 23, 13)));
			first.Replace = true;
			Assert.That(s.Actor.ScreenBoundsUnion(s.Renderer), Is.EqualTo(new Rectangle(0, 0, 53, 29)));
			Assert.That(first.Calls, Is.EqualTo(2));
			Assert.That(last.Calls, Is.EqualTo(2));
			Set(s.Actor, "renders", Array.Empty<IRender>());
			Assert.That(s.Actor.ScreenBoundsUnion(s.Renderer), Is.EqualTo(Rectangle.Empty));
		}
	}
}
