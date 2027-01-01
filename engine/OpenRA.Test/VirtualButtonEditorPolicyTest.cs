using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;
using NUnit.Framework;
using OpenRA.Mods.RA2.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class VirtualButtonEditorPolicyTest
	{
		[Test]
		public void CurrentTouchLayoutPreservesUserOrderAndAllowsRemovingEveryAction()
		{
			Assert.That(CommandBarLayoutPolicy.NormalizeVisibleOrder(new[] { "CYCLE_BASE", "STOP", "CTRL_TOGGLE" }, true, CommandBarLayoutPolicy.CurrentVersion), Is.EqualTo(new[] { "CYCLE_BASE", "STOP", "CTRL_TOGGLE" }));
			Assert.That(CommandBarLayoutPolicy.NormalizeVisibleOrder(Array.Empty<string>(), true, CommandBarLayoutPolicy.CurrentVersion), Is.Empty);
			Assert.That(CommandBarLayoutPolicy.CanHide("CTRL_TOGGLE", true), Is.True);
		}
		[Test]
		public void EditorCatalogIncludesJoystickAndNewActions()
		{
			foreach (var id in new[] { "DEPLOY", "FORCE_ATTACK", "SELECT_TYPE", "CANCEL_BUILD", "ESCAPE" })
				Assert.That(CommandBarLayoutPolicy.AvailableIds(new[] { id }, true), Does.Contain(id));
		}
		[Test]
		public void RemovedGroupSixThroughTenCannotSurviveSavedLayoutOrEnterCandidates()
		{
			var removed = new[] { "GROUP_06", "GROUP_07", "GROUP_08", "GROUP_09", "GROUP_10" };
			Assert.That(CommandBarLayoutPolicy.AvailableIds(removed, true), Is.Empty);
			Assert.That(CommandBarLayoutPolicy.NormalizeVisibleOrder(removed, true, CommandBarLayoutPolicy.CurrentVersion), Is.Empty);
		}
		[Test]
		public void FullRailKeepsTemporaryAircraftLandingEntry()
		{
			var method = typeof(CommandBarLayoutPolicy).GetMethod("RailIds");
			Assert.That(method, Is.Not.Null);
			var ids = new[] { "GROUP_01", "GROUP_02", "STOP", "FORCE_MOVE" };
			Assert.That(method.Invoke(null, new object[] { ids, 2, true }), Is.EqualTo(new[] { "GROUP_01", "FORCE_MOVE" }));
			Assert.That(method.Invoke(null, new object[] { ids, 2, false }), Is.EqualTo(new[] { "GROUP_01", "GROUP_02" }));
		}
		[Test]
		public void RegionMovesAreUniqueAndOrdered()
		{
			var type = typeof(CommandBarPreferences).Assembly.GetType("OpenRA.Mods.RA2.Widgets.VirtualButtonPlacement");
			Assert.That(type, Is.Not.Null);
			var state = Activator.CreateInstance(type!, new object[] { new[] { "STOP", "ESCAPE" }, new[] { "DEPLOY" } });
			var move = type!.GetMethod("Move");
			move!.Invoke(state, new object[] { "ESCAPE", "ring", 0 });
			Assert.That(type.GetProperty("Rail")!.GetValue(state), Is.EqualTo(new[] { "STOP" }));
			Assert.That(type.GetProperty("Ring")!.GetValue(state), Is.EqualTo(new[] { "ESCAPE", "DEPLOY" }));
			move.Invoke(state, new object[] { "DEPLOY", "tray", 0 });
			Assert.That(type.GetProperty("Ring")!.GetValue(state), Is.EqualTo(new[] { "ESCAPE" }));
			move.Invoke(state, new object[] { "STOP", "rail", 0 });
			Assert.That(type.GetProperty("Rail")!.GetValue(state), Is.EqualTo(new[] { "STOP" }));
		}
		[Test]
		public void ForwardReorderUsesTheGapBeforeRemovalAndRingAcceptsMoreThanSixActions()
		{
			var state = new VirtualButtonPlacement(new[] { "STOP", "ESCAPE", "SELL" }, new[] { "DEPLOY", "FORCE_ATTACK", "SELECT_TYPE", "GROUP_01", "GROUP_02", "GROUP_03" });
			Assert.That(state.Move("STOP", "rail", 2), Is.True);
			Assert.That(state.Rail, Is.EqualTo(new[] { "ESCAPE", "STOP", "SELL" }));
			Assert.That(state.Move("ESCAPE", "ring", 0), Is.True);
			Assert.That(state.Rail, Does.Not.Contain("ESCAPE"));
			Assert.That(state.Move("GROUP_01", "ring", 7), Is.True);
			Assert.That(state.Ring.Last(), Is.EqualTo("GROUP_01"));
		}

		[Test]
		public void EveryCandidateCanBePlacedWithoutDroppingEarlierActions()
		{
			var ids = CommandBarLayoutPolicy.AvailableIds(CommandBarCatalog.All.Select(slot => slot.Id), true).ToArray();
			var state = new VirtualButtonPlacement(Array.Empty<string>(), Array.Empty<string>());
			foreach (var id in ids)
				Assert.That(state.Move(id, "ring", state.Ring.Count), Is.True, id);
			Assert.That(state.Ring, Is.EqualTo(ids));
			Assert.That(new VirtualButtonPlacement(Array.Empty<string>(), state.Ring).Ring, Is.EqualTo(ids));
		}

		[Test, NonParallelizable]
		public void SavedEmptyRegionsAndPositionSurviveReload()
		{
			const BindingFlags staticFields = BindingFlags.Static | BindingFlags.NonPublic;
			var platform = typeof(Platform);
			var supportPathField = platform.GetField("userSupportPath", staticFields)!;
			var initializedField = platform.GetField("supportDirInitialized", staticFields)!;
			var previousPath = supportPathField.GetValue(null);
			var previousInitialized = initializedField.GetValue(null);
			var dir = Path.Combine(Environment.GetEnvironmentVariable("RA2_MAP_ADMISSION_ROOT")!, "artifacts", "virtual-buttons-20261012", "preferences-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(dir);
			try
			{
				supportPathField.SetValue(null, dir + Path.DirectorySeparatorChar);
				initializedField.SetValue(null, true);
				CommandBarPreferences.Save(new[] { "ESCAPE", "STOP" }, true, new int2(5000, 7500), new[] { "SELECT_TYPE", "DEPLOY" });
				var prefs = CommandBarPreferences.Load();
				Assert.That(prefs.VisibleOrder, Is.EqualTo(new[] { "ESCAPE", "STOP" }));
				Assert.That(prefs.RingOrder, Is.EqualTo(new[] { "SELECT_TYPE", "DEPLOY" }));
				Assert.That(prefs.Customized, Is.False);
				CommandBarPreferences.Save(prefs.VisibleOrder, prefs.Expanded, customized: true);
				Assert.That(CommandBarPreferences.Load().Customized, Is.True);
				var all = CommandBarCatalog.All.Select(slot => slot.Id).ToArray();
				CommandBarPreferences.Save(Array.Empty<string>(), true, ringOrder: all);
				Assert.That(CommandBarPreferences.Load().RingOrder, Is.EqualTo(all));
				CommandBarPreferences.Save(Array.Empty<string>(), true, ringOrder: Array.Empty<string>());
				prefs = CommandBarPreferences.Load();
				Assert.That(prefs.VisibleOrder, Is.Empty);
				Assert.That(prefs.RingOrder, Is.Empty);
				Assert.That(prefs.TouchPosition, Is.EqualTo(new int2(5000, 7500)));
			}
			finally
			{
				supportPathField.SetValue(null, previousPath);
				initializedField.SetValue(null, previousInitialized);
			}
		}

		[TestCase(1558, 720, 844, 390, 47)]
		[TestCase(1334, 750, 667, 375, 0)]
		[TestCase(2360, 1640, 1180, 820, 0)]
		[NonParallelizable]
		public void SixRingActionsAndPagedTrayStayInsideSafeAreaWithoutOverlappingRail(int width, int height, int pointWidth, int pointHeight, int inset)
		{
			const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
			var root = Ui.Root;
			var settings = Game.Settings;
			try
			{
				Game.Settings = (Settings)FormatterServices.GetUninitializedObject(typeof(Settings));
				typeof(Settings).GetField("Game")!.SetValue(Game.Settings, new GameSettings());
				Ui.Root = new ContainerWidget();
				var bar = new CustomCommandBarWidget();
				Ui.Root.AddChild(bar);
				var buttons = (Dictionary<string, ButtonWidget>)typeof(CustomCommandBarWidget).GetField("buttons", flags)!.GetValue(bar)!;
				foreach (var id in CommandBarCatalog.AllIds)
				{
					var button = (ButtonWidget)FormatterServices.GetUninitializedObject(typeof(ButtonWidget));
					button.IsVisible = () => true;
					typeof(Widget).GetField("Children")!.SetValue(button, new List<Widget>());
					buttons[id] = button; bar.AddChild(button);
				}
				var ring = new List<string> { "DEPLOY", "SELECT_TYPE", "FORCE_ATTACK", "CANCEL_BUILD", "ESCAPE", "GUARD" };
				typeof(CustomCommandBarWidget).GetField("ringOrder", flags)!.SetValue(bar, ring);
				typeof(CustomCommandBarWidget).GetField("visibleOrder", flags)!.SetValue(bar, new List<string> { "CTRL_TOGGLE", "GROUP_01", "GROUP_02", "GROUP_03", "GROUP_04", "GROUP_05", "STOP", "SELL", "AUTO_REPAIR", "CYCLE_BASE" });
				typeof(CustomCommandBarWidget).GetField("expanded", flags)!.SetValue(bar, true);
				typeof(CustomCommandBarWidget).GetField("customizedTouchLayout", flags)!.SetValue(bar, true);
				var snapshot = new IosScreenSnapshot(new Size(width, height), new Size(pointWidth, pointHeight), new IosSafeAreaInsets(inset, 0, inset, 21));
				typeof(CustomCommandBarWidget).GetMethod("ApplyTouchLayout", flags)!.Invoke(bar, new object[] { snapshot, true, null });
				var panels = (List<Rectangle>)typeof(CustomCommandBarWidget).GetField("touchPanelBounds", flags)!.GetValue(bar)!;
				Assert.That(panels.Count, Is.EqualTo(2), "one rail and one unified candidate container");
				foreach (var id in ring)
				{
					Assert.That(snapshot.SafeBounds.Contains(buttons[id].RenderBounds), Is.True, id);
					Assert.That(panels.Any(rect => rect.IntersectsWith(buttons[id].RenderBounds)), Is.False, id);
				}
				foreach (var button in buttons.Values.Where(b => b.IsVisible())) Assert.That(snapshot.SafeBounds.Contains(button.RenderBounds), Is.True);
				typeof(CustomCommandBarWidget).GetField("visibleOrder", flags)!.SetValue(bar, CommandBarCatalog.AllIds.Except(ring).ToList());
				typeof(CustomCommandBarWidget).GetMethod("ApplyTouchLayout", flags)!.Invoke(bar, new object[] { snapshot, false, null });
				Assert.That(panels.Count, Is.EqualTo(1), "normal rail never creates a second row");
				var activeRects = buttons.Where(pair => !ring.Contains(pair.Key) && pair.Value.IsVisible()).Select(pair => pair.Value.RenderBounds).ToArray();
				Assert.That(activeRects.Select(rect => rect.Y).Distinct().Count(), Is.EqualTo(1));
				foreach (var rect in activeRects) Assert.That(panels[0].Contains(rect), Is.True);
				var allPlaced = CommandBarLayoutPolicy.AvailableIds(CommandBarCatalog.All.Select(slot => slot.Id), true).ToList();
				typeof(CustomCommandBarWidget).GetField("ringOrder", flags)!.SetValue(bar, allPlaced);
				typeof(CustomCommandBarWidget).GetField("visibleOrder", flags)!.SetValue(bar, new List<string>());
				typeof(CustomCommandBarWidget).GetMethod("ApplyTouchLayout", flags)!.Invoke(bar, new object[] { snapshot, false, null });
				foreach (var id in allPlaced)
				{
					Assert.That(buttons[id].IsVisible(), Is.True, id);
					Assert.That(snapshot.SafeBounds.Contains(buttons[id].RenderBounds), Is.True, id);
				}
				var extra = allPlaced.Skip(6).Select(id => buttons[id].RenderBounds).ToArray();
				Assert.That(extra.Distinct().Count(), Is.EqualTo(extra.Length), "unsaved extra controls must not stack");


			}
			finally { Ui.Root = root; Game.Settings = settings; }
		}

	}
}
