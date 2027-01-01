using System;
using System.IO;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class MouseEdgeScrollTest
	{
		static MouseInput Input(int x, int y, bool touch = false, MouseInputEvent ev = MouseInputEvent.Move) =>
			new(ev, MouseButton.None, new int2(x, y), int2.Zero, Modifiers.None, 0, isTouch: touch);

		[Test]
		public void MouseEdgeScrollingIsEnabledByDefault() =>
			Assert.That(new GameSettings().ViewportEdgeScroll, Is.True);

		[TestCase("", true)]
		[TestCase("Game:\n\tViewportEdgeScroll: False\n", false)]
		[TestCase("Game:\n\tViewportEdgeScroll: True\n", true)]
		public void OldSettingsAdoptDefaultAndExplicitPreferenceSurvivesSave(string yaml, bool expected)
		{
			var path = Path.Combine(Path.GetTempPath(), "mouse-edge-" + Guid.NewGuid() + ".yaml");
			try
			{
				File.WriteAllText(path, yaml);
				var settings = new Settings(path, new Arguments(Array.Empty<string>()));
				Assert.That(settings.Game.ViewportEdgeScroll, Is.EqualTo(expected));
				settings.Save();
				Assert.That(new Settings(path, new Arguments(Array.Empty<string>())).Game.ViewportEdgeScroll, Is.EqualTo(expected));
			}
			finally { File.Delete(path); }
		}

		[TestCase(0, 300, ScrollDirection.Left)]
		[TestCase(799, 300, ScrollDirection.Right)]
		[TestCase(400, 0, ScrollDirection.Up)]
		[TestCase(400, 599, ScrollDirection.Down)]
		[TestCase(0, 0, ScrollDirection.Left | ScrollDirection.Up)]
		[TestCase(799, 599, ScrollDirection.Right | ScrollDirection.Down)]
		[TestCase(0, 599, ScrollDirection.Left | ScrollDirection.Down)]
		[TestCase(799, 0, ScrollDirection.Right | ScrollDirection.Up)]
		[TestCase(4, 300, ScrollDirection.Left)]
		[TestCase(5, 300, ScrollDirection.None)]
		[TestCase(794, 300, ScrollDirection.None)]
		[TestCase(795, 300, ScrollDirection.Right)]
		[TestCase(400, 300, ScrollDirection.None)]
		[TestCase(-1, 300, ScrollDirection.None)]
		[TestCase(800, 300, ScrollDirection.None)]
		[TestCase(400, -1, ScrollDirection.None)]
		[TestCase(400, 600, ScrollDirection.None)]
		public void UsesEffectiveWindowEdgesAndRejectsOutsideCoordinates(int x, int y, ScrollDirection expected)
		{
			var state = new MouseEdgeScrollState();
			state.Update(Input(x, y));
			Assert.That(state.Directions(new Size(800, 600), 5, true, true, true, false), Is.EqualTo(expected));
		}

		[TestCase(false, true, true, false)]
		[TestCase(true, false, true, false)]
		[TestCase(true, true, false, false)]
		[TestCase(true, true, true, true)]
		public void SettingsFocusDeviceAndModalGatesStopScrolling(bool enabled, bool focus, bool allowed, bool modal)
		{
			var state = new MouseEdgeScrollState();
			state.Update(Input(0, 300));
			Assert.That(state.Directions(new Size(800, 600), 5, enabled, focus, allowed, modal), Is.EqualTo(ScrollDirection.None));
		}

		[TestCase(0)]
		[TestCase(-1)]
		[TestCase(int.MinValue)]
		[TestCase(int.MaxValue)]
		public void ExtremeMarginsCannotProduceOppositeDirections(int margin)
		{
			var state = new MouseEdgeScrollState();
			state.Update(Input(0, 300));
			var directions = state.Directions(new Size(800, 600), margin, true, true, true, false);
			Assert.That(directions.Includes(ScrollDirection.Left), Is.True);
			Assert.That(directions.Includes(ScrollDirection.Right), Is.False);
			Assert.That(directions.Includes(ScrollDirection.Up) && directions.Includes(ScrollDirection.Down), Is.False);
		}

		[TestCase(0, 600)]
		[TestCase(800, 0)]
		[TestCase(1, 1)]
		[TestCase(-1, -1)]
		public void InvalidWindowSizeStopsScrolling(int width, int height)
		{
			var state = new MouseEdgeScrollState();
			state.Update(Input(0, 0));
			Assert.That(state.Directions(new Size(width, height), 5, true, true, true, false), Is.EqualTo(ScrollDirection.None));
		}

		[TestCase(MouseInputEvent.Move)]
		[TestCase(MouseInputEvent.Down)]
		[TestCase(MouseInputEvent.Up)]
		public void EveryTouchPhaseCancelsMouseEligibility(MouseInputEvent ev)
		{
			var state = new MouseEdgeScrollState();
			state.Update(Input(0, 300));
			state.Update(Input(0, 300, true, ev));
			Assert.That(state.Directions(new Size(800, 600), 5, true, true, true, false), Is.EqualTo(ScrollDirection.None));
		}

		[Test]
		public void CancelResetAndWheelCannotActivateAStalePointer()
		{
			var state = new MouseEdgeScrollState();
			state.Update(Input(0, 300));
			state.Update(Input(0, 300, ev: MouseInputEvent.Cancel));
			state.Update(Input(0, 300, ev: MouseInputEvent.Scroll));
			Assert.That(state.Directions(new Size(800, 600), 5, true, true, true, false), Is.EqualTo(ScrollDirection.None));
			state.Update(Input(0, 300));
			state.Reset();
			Assert.That(state.Directions(new Size(800, 600), 5, true, true, true, false), Is.EqualTo(ScrollDirection.None));
		}

		[Test]
		public void TooltipRefreshDoesNotTurnTouchIntoMouseOrReplaceGenuinePosition()
		{
			var root = Ui.Root;
			var focus = Ui.MouseFocusWidget;
			var hover = Ui.MouseOverWidget;
			var position = Viewport.LastMousePos;
			try
			{
				Ui.Root = new ContainerWidget();
				Ui.MouseFocusWidget = null;
				Ui.MouseOverWidget = null;
				Ui.HandleInput(Input(0, 300, true));
				Ui.ResetTooltips();
				Assert.That(Ui.MouseEdgeScroll.Directions(new Size(800, 600), 5, true, true, true, false), Is.EqualTo(ScrollDirection.None));
				Ui.HandleInput(Input(799, 300));
				Viewport.LastMousePos = int2.Zero;
				Ui.ResetTooltips();
				Assert.That(Ui.MouseEdgeScroll.Directions(new Size(800, 600), 5, true, true, true, false), Is.EqualTo(ScrollDirection.Right));
				Ui.HandleInput(Input(0, 0, ev: MouseInputEvent.Cancel));
				Assert.That(Ui.MouseEdgeScroll.Directions(new Size(800, 600), 5, true, true, true, false), Is.EqualTo(ScrollDirection.None));
			}
			finally
			{
				Ui.Root = root;
				Ui.MouseFocusWidget = focus;
				Ui.MouseOverWidget = hover;
				Viewport.LastMousePos = position;
				Ui.MouseEdgeScroll.Reset();
			}
		}
	}
}
