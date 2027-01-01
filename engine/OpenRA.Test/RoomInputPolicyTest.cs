using System.Reflection;
using System.Runtime.Serialization;
using OpenRA.Widgets;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	public class RoomInputPolicyTest
	{
		sealed class ProbeWidget : ContainerWidget
		{
			public int MouseEvents;
			public int KeyEvents;
			public override bool HandleMouseInput(MouseInput input) { MouseEvents++; return true; }
			public override bool HandleKeyPress(KeyInput input) { KeyEvents++; return true; }
		}

		[Test]
		public void ForbiddenMouseCannotCancelTouchFocusOrFallThroughToWorld()
		{
			var oldRoot = Ui.Root;
			var oldFocus = Ui.MouseFocusWidget;
			var oldSettings = Game.Settings;
			var oldKeyboard = Ui.KeyboardFocusWidget;
			try
			{
				Game.Settings = (Settings)FormatterServices.GetUninitializedObject(typeof(Settings));
				typeof(Settings).GetField("Debug").SetValue(Game.Settings, new DebugSettings());
				var manager = (OrderManager)FormatterServices.GetUninitializedObject(typeof(OrderManager));
				manager.LobbyInfo = new Session();
				manager.LobbyInfo.GlobalSettings.Multiplayer = true;
				manager.LobbyInfo.GlobalSettings.LobbyOptions["inputmode"] = new Session.LobbyOptionState { Value = "touch" };
				var world = (World)FormatterServices.GetUninitializedObject(typeof(World));
				typeof(World).GetField("OrderManager", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(world, manager);
				var root = new ProbeWidget();
				var focus = new ProbeWidget();
				root.AddChild(focus);
				Ui.Root = root;
				Ui.MouseFocusWidget = focus;
				Ui.KeyboardFocusWidget = null;
				var handler = new DefaultInputHandler(world);
				handler.OnMouseInput(new MouseInput(MouseInputEvent.Move, MouseButton.None, int2.Zero, int2.Zero, Modifiers.None, 0));
				handler.OnMouseInput(new MouseInput(MouseInputEvent.Up, MouseButton.Left, int2.Zero, int2.Zero, Modifiers.None, 0));
				handler.OnKeyInput(new KeyInput { Event = KeyInputEvent.Down, Key = Keycode.A });
				Assert.That(Ui.MouseFocusWidget, Is.SameAs(focus));
				Assert.That(focus.MouseEvents, Is.Zero);
				Assert.That(root.MouseEvents, Is.Zero);
				Assert.That(root.KeyEvents, Is.Zero);
				Assert.That(focus.KeyEvents, Is.EqualTo(1));
				handler.OnMouseInput(new MouseInput(MouseInputEvent.Move, MouseButton.None, int2.Zero, int2.Zero, Modifiers.Ctrl, 0, true));
				Assert.That(focus.MouseEvents, Is.EqualTo(1));
				handler.OnKeyInput(new KeyInput { Event = KeyInputEvent.Up, Key = Keycode.A });
				Assert.That(focus.KeyEvents, Is.EqualTo(2));
				Assert.That(Ui.MouseFocusWidget, Is.SameAs(focus));
			}
			finally
			{
				Ui.Root = oldRoot;
				Ui.MouseFocusWidget = oldFocus;
				Ui.KeyboardFocusWidget = oldKeyboard;
				Game.Settings = oldSettings;
			}
		}

		[TestCase("TWOBUTTON_PROMPT", true)]
		[TestCase("SETTINGS_PANEL", true)]
		[TestCase("INGAME_ROOT", false)]
		[TestCase("WORLD_ROOT", false)]
		[TestCase("DEBUG_PANEL", false)]
		[TestCase(null, false)]
		public void NavigationDoesNotExemptGameplaySubtrees(string id, bool allowed)
		{
			Assert.That(RoomInputPolicy.IsNavigationWindow(id), Is.EqualTo(allowed));
		}

		[TestCase("any", true, true)]
		[TestCase("any", false, true)]
		[TestCase("touch", true, true)]
		[TestCase("touch", false, false)]
		[TestCase("mouse", true, false)]
		[TestCase("mouse", false, true)]
		public void RestrictsEventSourceWithoutDependingOnConnectedDevices(string mode, bool touch, bool allowed)
		{
			Assert.That(RoomInputPolicy.AllowsSource(mode, touch), Is.EqualTo(allowed));
		}

		[TestCase(null)]
		[TestCase("")]
		[TestCase("future-mode")]
		public void UnknownModesUseCompatibleDefault(string mode)
		{
			Assert.That(RoomInputPolicy.Normalize(mode), Is.EqualTo("any"));
		}

		[TestCase(WorldType.Regular, false, true, false, "touch")]
		[TestCase(WorldType.Regular, false, false, true, "touch")]
		[TestCase(WorldType.Regular, false, false, false, "any")]
		[TestCase(WorldType.Regular, true, true, true, "any")]
		[TestCase(WorldType.Shellmap, false, true, true, "any")]
		[TestCase(WorldType.Editor, false, true, true, "any")]
		public void OnlyLiveNetworkGamesApplyRestrictions(WorldType type, bool replay, bool multiplayer, bool dedicated, string expected)
		{
			var session = new Session();
			session.GlobalSettings.Multiplayer = multiplayer;
			session.GlobalSettings.Dedicated = dedicated;
			session.GlobalSettings.LobbyOptions["inputmode"] = new Session.LobbyOptionState { Value = "touch" };
			Assert.That(RoomInputPolicy.Resolve(type, replay, session), Is.EqualTo(expected));
		}

		[Test]
		public void MissingSessionAndMissingOptionRemainUnrestricted()
		{
			Assert.That(RoomInputPolicy.FromSession(null), Is.EqualTo("any"));
			Assert.That(RoomInputPolicy.FromSession(new Session()), Is.EqualTo("any"));
			Assert.That(RoomInputPolicy.ForWorld(null), Is.EqualTo("any"));
		}

		[TestCase("touch", Modifiers.Ctrl | Modifiers.Shift)]
		[TestCase("mouse", Modifiers.Ctrl | Modifiers.Shift)]
		[TestCase("any", Modifiers.Ctrl | Modifiers.Shift)]
		public void KeyboardModifiersWorkAlongsideTouchInEveryRoom(string mode, Modifiers expected)
		{
			Assert.That(RoomInputPolicy.HardwareModifiers(mode, Modifiers.Ctrl | Modifiers.Shift), Is.EqualTo(expected));
		}

		[TestCase("any")]
		[TestCase("touch")]
		[TestCase("mouse")]
		public void ModeSurvivesSessionRoundTrip(string mode)
		{
			var session = new Session();
			session.GlobalSettings.LobbyOptions["inputmode"] = new Session.LobbyOptionState { Value = mode };
			Assert.That(RoomInputPolicy.FromSession(Session.Deserialize(session.Serialize(), "test")), Is.EqualTo(mode));
		}
	}
}
