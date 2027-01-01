using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class PlayerNameEditingTest
	{
		Widget previousFocus;

		[SetUp]
		public void Setup() { previousFocus = Ui.KeyboardFocusWidget; Ui.KeyboardFocusWidget = null; }

		[TearDown]
		public void Cleanup() { Ui.KeyboardFocusWidget = previousFocus; }

		static TextFieldWidget Field(string text)
		{
#pragma warning disable SYSLIB0050
			var field = (TextFieldWidget)FormatterServices.GetUninitializedObject(typeof(TextFieldWidget));
#pragma warning restore SYSLIB0050
			typeof(Widget).GetField(nameof(Widget.Children)).SetValue(field, new List<Widget>());
			field.Bounds = new WidgetBounds(0, 0, 240, 48);
			field.IsVisible = () => true;
			field.IsDisabled = () => false;
			field.OnLoseFocus = () => { };
			field.OnTextEdited = () => { };
			field.Text = text;
			return field;
		}

		static void FirstTouch(TextFieldWidget field)
		{
			var option = typeof(TextFieldWidget).GetField("SelectAllOnTouchFocus");
			Assert.That(option, Is.Not.Null, "Player name fields need opt-in full-name selection on first touch.");
			option.SetValue(field, true);
			var input = new MouseInput(MouseInputEvent.Down, MouseButton.Left, new int2(120, 24), int2.Zero, Modifiers.None, 1, true);
			var handled = typeof(TextFieldWidget).GetMethod("ActivateMouseSelection", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(field, new object[] { input });
			Assert.That(handled, Is.True);
			Assert.That(field.CursorPosition, Is.EqualTo(field.Text.Length));
		}

		static void Backspace(TextFieldWidget field)
		{
			Assert.That(field.HandleKeyPress(new KeyInput { Event = KeyInputEvent.Down, Key = Keycode.BACKSPACE }), Is.True);
		}

		[TestCase("n")]
		[TestCase("NUKE HOUR")]
		[TestCase("Kevin")]
		public void ExistingNameCanBeDeletedCompletelyCharacterByCharacter(string name)
		{
			var field = Field(name);
			field.TakeKeyboardFocus();
			field.CursorPosition = name.Length;
			for (var i = 0; i < name.Length; i++) Backspace(field);
			Assert.That(field.Text, Is.Empty);
			Assert.That(field.CursorPosition, Is.Zero);
			Backspace(field);
			Assert.That(field.Text, Is.Empty);
			field.HandleTextInput("New name");
			Assert.That(field.Text, Is.EqualTo("New name"));
		}

		[TestCase("n")]
		[TestCase("Kevin")]
		[TestCase("NUKE HOUR")]
		public void FirstTouchThenDeleteClearsEntireExistingName(string name)
		{
			var field = Field(name);
			FirstTouch(field);
			Backspace(field);
			Assert.That(field.Text, Is.Empty);
			Assert.That(field.CursorPosition, Is.Zero);
		}

		[Test]
		public void FirstTouchThenTypingReplacesRatherThanInsertsInMiddle()
		{
			var field = Field("Kevin");
			FirstTouch(field);
			field.HandleTextInput("玩家");
			Assert.That(field.Text, Is.EqualTo("玩家"));
			Backspace(field);
			Backspace(field);
			Assert.That(field.Text, Is.Empty);
		}
	}
}
