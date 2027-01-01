using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class DropDownReentryTest
	{
		#pragma warning disable SYSLIB0050 // Headless widget state follows existing UI tests.
		static DropDownButtonWidget OpenDropdown(out Widget original, out Widget root)
		{
			// Seed an already-open popup without loading renderer/art/game resources.
			var dropdown = (DropDownButtonWidget)FormatterServices.GetUninitializedObject(typeof(DropDownButtonWidget));
			original = new ContainerWidget();
			root = new ContainerWidget();
			var mask = new MaskWidget();
			root.AddChild(mask);
			root.AddChild(original);
			Set(dropdown, "panel", original);
			Set(dropdown, "panelRoot", root);
			Set(dropdown, "fullscreenMask", mask);
			return dropdown;
		}

		static void Set(object obj, string field, object value) =>
			typeof(DropDownButtonWidget).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(obj, value);

		public class WindowProxy : DispatchProxy
		{
			protected override object Invoke(MethodInfo targetMethod, object[] args) =>
				targetMethod.Name == "get_EffectiveWindowSize" ? new Size(1200, 800) :
				throw new InvalidOperationException("Unexpected rendering call " + targetMethod.Name);
		}

		[Test]
		public void CloseAndReopenCleansMaskAndAllowsFreshPanel()
		{
			var previousRenderer = Game.Renderer;
			var previousRoot = Ui.Root;
			var previousFocus = Ui.MouseFocusWidget;
			var previousHover = Ui.MouseOverWidget;
			try
			{
				Ui.Root = new ContainerWidget();
				Ui.MouseFocusWidget = Ui.MouseOverWidget = null;
				var renderer = (Renderer)FormatterServices.GetUninitializedObject(typeof(Renderer));
				typeof(Renderer).GetField("<Window>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
					.SetValue(renderer, DispatchProxy.Create<IPlatformWindow, WindowProxy>());
				Game.Renderer = renderer;
				var dropdown = OpenDropdown(out _, out var oldRoot);
				Assert.That(dropdown.IsOpen, Is.True);
				dropdown.RemovePanel();
				Assert.That(dropdown.IsOpen, Is.False);
				Assert.That(oldRoot.Children, Is.Empty);
				Assert.DoesNotThrow(dropdown.RemovePanel);
				var next = new ContainerWidget { Bounds = new WidgetBounds(0, 0, 300, 200) };
				dropdown.GetPopupSafeBounds = () => new Rectangle(0, 0, 1200, 800);
				dropdown.AttachPanel(next);
				Assert.That(dropdown.IsOpen, Is.True);
				Assert.That(Ui.Root.Children.Count, Is.EqualTo(2));
				Assert.That(Ui.Root.Children[1], Is.SameAs(next));
				dropdown.RemovePanel();
				Assert.That(Ui.Root.Children, Is.Empty);
				Assert.That(dropdown.IsOpen, Is.False);
			}
			finally
			{
				Game.Renderer = previousRenderer;
				Ui.Root = previousRoot;
				Ui.MouseFocusWidget = previousFocus;
				Ui.MouseOverWidget = previousHover;
			}
		}

		[Test]
		public void RepeatedAttachPreservesExistingPanelMaskAndPreparation()
		{
			var dropdown = OpenDropdown(out var original, out var root);
			var prepared = 0;
			dropdown.PreparePanel = _ => prepared++;
			var replacement = new ContainerWidget();
			for (var i = 0; i < 20; i++)
				Assert.DoesNotThrow(() => dropdown.AttachPanel(replacement, () => Assert.Fail("Must not replace cancel callback")));
			Assert.That(root.Children.Count, Is.EqualTo(2));
			Assert.That(root.Children[1], Is.SameAs(original));
			Assert.That(replacement.Parent, Is.Null);
			Assert.That(prepared, Is.Zero);
		}

		[Test]
		public void SuperweaponRepeatReturnsBeforeLoadingAnotherPanelOrReadingOrders()
		{
			var dropdown = OpenDropdown(out _, out var root);
			Assert.DoesNotThrow(() => LobbySuperweaponBanPicker.Open(dropdown, null, () => false));
			Assert.That(root.Children.Count, Is.EqualTo(2));
		}

		[Test]
		public void CrateRepeatReturnsBeforeLoadingAnotherPanelOrReadingOrders()
		{
			var dropdown = OpenDropdown(out _, out var root);
			Assert.DoesNotThrow(() => LobbyCrateRewardPicker.Open(dropdown, null, null, () => false));
			Assert.That(root.Children.Count, Is.EqualTo(2));
		}

		[Test]
		public void SingleChoiceRepeatDoesNotReloadTemplateOrRebuildSelection()
		{
			var dropdown = OpenDropdown(out _, out _);
			Assert.DoesNotThrow(() => dropdown.ShowDropDown<int>("UNAVAILABLE", 100, new[] { 1 },
				(_, __) => throw new Exception("Must preserve existing choices")));
		}

		[Test]
		public void GroupedChoiceRepeatDoesNotReloadTemplateOrRebuildSelection()
		{
			var dropdown = OpenDropdown(out _, out _);
			Assert.DoesNotThrow(() => dropdown.ShowDropDown<int>("UNAVAILABLE", 100,
				new Dictionary<string, IEnumerable<int>> { ["group"] = new[] { 1 } },
				(_, __) => throw new Exception("Must preserve existing choices")));
		}
	}
}
