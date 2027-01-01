using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class VirtualCommandActionsTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Blank<T>() where T : class => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Field(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);
		static void Property(object target, string name, object value) => Field(target, $"<{name}>k__BackingField", value);

		static ProductionQueue Queue(Player owner, bool inWorld, params string[] names)
		{
			var actor = Blank<Actor>();
			Property(actor, "Owner", owner);
			Property(actor, "IsInWorld", inWorld);
			var queue = Blank<ProductionQueue>();
			Property(queue, "Actor", actor);
			var items = names.Select(name =>
			{
				var item = Blank<ProductionItem>();
				Field(item, "Item", name);
				Field(item, "Queue", queue);
				return item;
			}).ToList();
			Field(queue, "Queue", items);
			return queue;
		}

		[Test]
		public void CategoryCancellationGroupsAllItemsAndExcludesForeignRemovedAndOtherCategoryQueues()
		{
			var local = Blank<Player>();
			var world = Blank<World>();
			Property(world, "LocalPlayer", local);
			var palette = Blank<ProductionPaletteWidget>();
			Field(palette, "World", world);
			var first = Queue(local, true, "tank", "tank", "jeep");
			var second = Queue(local, true, "tank");
			var foreign = Queue(Blank<Player>(), true, "tank");
			var removed = Queue(local, false, "tank");
			var otherCategory = Queue(local, true, "aircraft");
			Field(palette, "currentQueues", new List<ProductionQueue> { first, second, foreign, removed });
			Field(palette, "selectedTouchQueue", otherCategory);
			var method = typeof(ProductionPaletteWidget).GetMethod("CreateSelectedCategoryCancellationOrders");
			Assert.That(method, Is.Not.Null, "Virtual cancel needs category-wide synchronized orders.");
			var orders = ((IEnumerable<Order>)method.Invoke(palette, Array.Empty<object>())).ToArray();
			Assert.That(orders, Has.Length.EqualTo(3));
			Assert.That(orders.Select(o => o.OrderString), Is.All.EqualTo("CancelProduction"));
			Assert.That(orders.Select(o => o.Subject), Is.EqualTo(new[] { first.Actor, first.Actor, second.Actor }));
			Assert.That(orders.Select(o => o.TargetString), Is.EqualTo(new[] { "tank", "jeep", "tank" }));
			Assert.That(orders.Select(o => o.ExtraData), Is.EqualTo(new uint[] { 2, 1, 1 }));
			Assert.That(first.AllQueued().Count(), Is.EqualTo(3), "Orders must not directly mutate local queue state.");
		}

		[TestCase(-1, 2u)]
		[TestCase(4, 5u)]
		public void InfiniteQueueCancellationIncludesNormalExpansionBeforeRemoval(int limit, uint count)
		{
			var local = Blank<Player>();
			var world = Blank<World>();
			Property(world, "LocalPlayer", local);
			var palette = Blank<ProductionPaletteWidget>();
			Field(palette, "World", world);
			var queue = Queue(local, true, "tank");
			queue.CurrentItem().Infinite = true;
			var info = new ProductionQueueInfo();
			Field(info, "InfiniteBuildLimit", limit);
			Field(queue, "Info", info);
			Field(palette, "currentQueues", new List<ProductionQueue> { queue });
			var method = typeof(ProductionPaletteWidget).GetMethod("CreateSelectedCategoryCancellationOrders");
			Assert.That(method, Is.Not.Null);
			var order = ((IEnumerable<Order>)method.Invoke(palette, Array.Empty<object>())).Single();
			Assert.That(order.ExtraData, Is.EqualTo(count));
			Assert.That(queue.CurrentItem().Infinite, Is.True, "Only synchronized order processing may disable repeat production.");
		}

		[TestCase(false)]
		[TestCase(true)]
		public void EmptyCategoryOrObserverProducesNoCancellation(bool observer)
		{
			var local = Blank<Player>();
			var world = Blank<World>();
			Property(world, "LocalPlayer", observer ? null : local);
			var palette = Blank<ProductionPaletteWidget>();
			Field(palette, "World", world);
			Field(palette, "currentQueues", new List<ProductionQueue> { Queue(local, true) });
			var method = typeof(ProductionPaletteWidget).GetMethod("CreateSelectedCategoryCancellationOrders");
			Assert.That(method, Is.Not.Null);
			Assert.That((IEnumerable<Order>)method.Invoke(palette, Array.Empty<object>()), Is.Empty);
		}

		sealed class KeyProbe : ContainerWidget
		{
			public readonly List<KeyInput> Events = new();
			public override bool HandleKeyPress(KeyInput input) { Events.Add(input); return true; }
		}

		[Test]
		public void VirtualEscapeDispatchesTouchDownAndUpThroughUiKeyboardFocus()
		{
			var root = Ui.Root;
			var focus = Ui.KeyboardFocusWidget;
			try
			{
				var probe = new KeyProbe();
				Ui.KeyboardFocusWidget = probe;
				var method = typeof(CommandBarLogic).GetMethod("SendVirtualEscape");
				Assert.That(method, Is.Not.Null, "Virtual Escape must reuse UI key dispatch.");
				method.Invoke(null, Array.Empty<object>());
				Assert.That(probe.Events.Select(e => e.Event), Is.EqualTo(new[] { KeyInputEvent.Down, KeyInputEvent.Up }));
				Assert.That(probe.Events.Select(e => e.Key), Is.All.EqualTo(Keycode.ESCAPE));
				Assert.That(probe.Events.Select(e => e.Modifiers), Is.All.EqualTo(Modifiers.None));
				Assert.That(probe.Events.Select(e => e.IsTouch), Is.All.True);
				Assert.That(probe.Events.Select(e => e.IsRepeat), Is.All.False);
			}
			finally { Ui.Root = root; Ui.KeyboardFocusWidget = focus; }
		}
	}
}
