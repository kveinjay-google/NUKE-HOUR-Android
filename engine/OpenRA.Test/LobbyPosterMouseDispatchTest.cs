using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class LobbyPosterMouseDispatchTest
	{
		[Test]
		public void ExternalMouseReleaseAfterOpeningCardKeepsEditorInteractive()
		{
			var root = new ContainerWidget { Bounds = new WidgetBounds(0, 0, 800, 500) };
			var card = new LobbyPosterWidget { Bounds = new WidgetBounds(10, 10, 240, 300) };
			var editor = new LobbyPosterModalWidget { Bounds = root.Bounds };
			var panel = new ContainerWidget { Bounds = new WidgetBounds(40, 40, 720, 420) };
			editor.AddChild(panel);
			root.AddChild(card);
			var closed = 0;
			card.Click = () => root.AddChild(editor);
			editor.Close = () => closed++;
			var previous = Ui.MouseFocusWidget;
			Ui.MouseFocusWidget = null;
			void Mouse(MouseInputEvent phase, int x, int y)
			{
				var input = new MouseInput(phase, MouseButton.Left, new int2(x, y), int2.Zero, Modifiers.None, 1);
				Assert.That((Ui.MouseFocusWidget ?? root).HandleMouseInputOuter(input), Is.True);
			}

			try
			{
				Mouse(MouseInputEvent.Down, 100, 100);
				Mouse(MouseInputEvent.Up, 100, 100);
				Assert.That(editor.Parent, Is.SameAs(root));
				Mouse(MouseInputEvent.Up, 100, 100);
				Mouse(MouseInputEvent.Down, 100, 100);
				Mouse(MouseInputEvent.Up, 100, 100);
				Mouse(MouseInputEvent.Down, 3, 3);
				Mouse(MouseInputEvent.Up, 100, 100);
				Assert.That(closed, Is.Zero);
				Assert.That(Ui.MouseFocusWidget, Is.Null);
				Mouse(MouseInputEvent.Down, 3, 3);
				Mouse(MouseInputEvent.Up, 3, 3);
				Assert.That(closed, Is.EqualTo(1));
			}
			finally
			{
				Ui.MouseFocusWidget = previous;
			}
		}
	}
}
