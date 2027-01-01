using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class LobbyPointerInputTest
	{
		Widget savedRoot, savedFocus, savedHover;

		[SetUp]
		public void SetUp()
		{
			savedRoot = Ui.Root;
			savedFocus = Ui.MouseFocusWidget;
			savedHover = Ui.MouseOverWidget;
			Ui.Root = new ContainerWidget { Bounds = new WidgetBounds(0, 0, 1000, 800) };
			Ui.MouseFocusWidget = Ui.MouseOverWidget = null;
		}

		[TearDown]
		public void TearDown()
		{
			Ui.Root = savedRoot;
			Ui.MouseFocusWidget = savedFocus;
			Ui.MouseOverWidget = savedHover;
		}

		static LobbyPosterButtonWidget Choice(string id, Action click, bool disabled = false)
		{
			// No renderer or artwork loading: exercise the real input classes and child routing.
			#pragma warning disable SYSLIB0050
			var button = (LobbyPosterButtonWidget)FormatterServices.GetUninitializedObject(typeof(LobbyPosterButtonWidget));
			#pragma warning restore SYSLIB0050
			typeof(Widget).GetField(nameof(Widget.Children)).SetValue(button, new List<Widget>());
			button.Id = id;
			button.Bounds = new WidgetBounds(50, 40, 100, 80);
			button.IsVisible = () => true;
			button.IsDisabled = () => disabled;
			button.ConsumeDisabledInput = true;
			button.ConfigurationChrome = true;
			button.DisabledClick = () => { };
			button.GetText = () => "";
			button.OnMouseDown = _ => { };
			button.OnMouseUp = _ => click();
			button.AddChild(new LobbyConfigurationArtWidget { Bounds = new WidgetBounds(0, 0, 100, 80) });
			button.AddChild(new LobbyPosterFlagWidget { Bounds = new WidgetBounds(6, 5, 88, 55) });
			return button;
		}

		static void Send(MouseInputEvent kind, bool touch, int x = 200, int y = 150) =>
			Ui.HandleInput(new MouseInput(kind, MouseButton.Left, new int2(x, y), int2.Zero,
				Modifiers.None, 1, isTouch: touch), synthetic: true);

		[TestCase("CONFIG_FACTION_america")]
		[TestCase("CONFIG_COLOR_1")]
		[TestCase("CONFIG_TEAM_2")]
		[TestCase("CONFIG_SPAWN_3")]
		[TestCase("CONFIG_DONE")]
		public void IllustratedModalChoiceAcceptsMouseAndTouchAlternately(string id)
		{
			var closed = 0;
			var selected = 0;
			var modal = new LobbyPosterModalWidget { Bounds = Ui.Root.Bounds, Close = () => closed++ };
			var panel = new ContainerWidget { Bounds = new WidgetBounds(100, 100, 600, 400) };
			Ui.Root.AddChild(modal);
			modal.AddChild(panel);
			panel.AddChild(Choice(id, () => selected++));
			foreach (var touch in new[] { false, true, false })
			{
				var before = selected;
				Send(MouseInputEvent.Down, touch);
				Assert.That(selected, Is.EqualTo(before), "An incomplete click must not submit.");
				Send(MouseInputEvent.Move, touch);
				Send(MouseInputEvent.Up, touch);
				Assert.That(selected, Is.EqualTo(before + 1));
				Assert.That(Ui.MouseFocusWidget, Is.Null);
				Assert.That(closed, Is.Zero, "Artwork and modal backdrop must not swallow the click.");
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void CancelledPressDoesNotSubmitOrBlockNextDevice(bool touch)
		{
			var selected = 0;
			var button = Choice("CONFIG_FACTION_russia", () => selected++);
			button.Bounds = new WidgetBounds(150, 140, 100, 80);
			Ui.Root.AddChild(button);
			Send(MouseInputEvent.Down, touch);
			Send(MouseInputEvent.Cancel, touch);
			Send(MouseInputEvent.Up, touch);
			Assert.That(selected, Is.Zero);
			Send(MouseInputEvent.Down, !touch);
			Send(MouseInputEvent.Up, !touch);
			Assert.That(selected, Is.EqualTo(1));
			Assert.That(Ui.MouseFocusWidget, Is.Null);
		}
	}
}
