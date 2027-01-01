using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class ProductionPaletteAllocationTest
	{
		[Test]
		public void ClearingTheCategoryRetainsDictionaryButDropsOldCellReferences()
		{
			var widget = (ProductionPaletteWidget)FormatterServices.GetUninitializedObject(typeof(ProductionPaletteWidget));
			var oldIcon = new ProductionIcon { Name = "previous-category", Queued = new List<ProductionItem>() };
			var cells = new Dictionary<Rectangle, ProductionIcon> { [new Rectangle(0, 0, 64, 48)] = oldIcon };
			Set(widget, "icons", cells);
			Set(widget, "currentQueues", new List<ProductionQueue>());
			Set(widget, "<DisplayedIconCount>k__BackingField", 1);
			Set(widget, "OnIconCountChanged", (Action<int, int>)((before, after) =>
			{
				Assert.That(before, Is.EqualTo(1));
				Assert.That(after, Is.Zero);
			}));

			widget.RefreshIcons();

			Assert.That(Get(widget, "icons"), Is.SameAs(cells));
			Assert.That(cells, Is.Empty);
			Assert.That(widget.DisplayedIconCount, Is.Zero);
			Assert.That(widget.TotalIconCount, Is.Zero);
			Assert.That(oldIcon.Name, Is.EqualTo("previous-category"), "An active touch target must not be rewritten.");
		}

		[Test]
		public void WarmDictionaryRefillAvoidsContainerAllocationsWithoutReusingIcons()
		{
			const int cells = 24;
			const int iterations = 2000;
			var entries = new KeyValuePair<Rectangle, ProductionIcon>[cells];
			for (var i = 0; i < cells; i++)
				entries[i] = new KeyValuePair<Rectangle, ProductionIcon>(new Rectangle(i * 64, 0, 64, 48), new ProductionIcon());
			var reused = new Dictionary<Rectangle, ProductionIcon>();
			Refill(reused, entries);
			// Both branches use the same cells. This isolates container churn only.
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < iterations; i++)
				Refill(new Dictionary<Rectangle, ProductionIcon>(), entries);
			var before = GC.GetAllocatedBytesForCurrentThread() - start;
			start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < iterations; i++)
				Refill(reused, entries);
			var after = GC.GetAllocatedBytesForCurrentThread() - start;
			TestContext.Progress.WriteLine($"Palette dictionary only, {cells} cells, {iterations} refills: baseline={before} bytes; retained={after} bytes.");
			Assert.That(after, Is.LessThan(before));
			Assert.That(reused.Count, Is.EqualTo(cells));
		}

		static void Refill(Dictionary<Rectangle, ProductionIcon> dictionary, KeyValuePair<Rectangle, ProductionIcon>[] entries)
		{
			dictionary.Clear();
			foreach (var entry in entries)
				dictionary.Add(entry.Key, entry.Value);
		}

		static void Set(object target, string name, object value) =>
			target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

		static object Get(object target, string name) =>
			target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
	}
}
