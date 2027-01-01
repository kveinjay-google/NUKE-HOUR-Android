using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public sealed class EastAsiaTouchHudTest
	{
		const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

		static ChromeProvider.Collection Atlas(params string[] names)
		{
			var atlas = new ChromeProvider.Collection();
			typeof(ChromeProvider.Collection).GetField("Image").SetValue(atlas, "ra2|hud.png");
			foreach (var name in names)
				atlas.Regions.Add(name, new Rectangle(0, 0, 64, 64));
			return atlas;
		}

		static ImageWidget AddIcon(CustomCommandBarWidget bar, string id, string name)
		{
			var button = (ButtonWidget)FormatterServices.GetUninitializedObject(typeof(ButtonWidget));
			button.Id = id;
			typeof(Widget).GetField(nameof(Widget.Children)).SetValue(button, new List<Widget>());
			var icon = new ImageWidget { Id = "ICON", ImageName = name };
			button.AddChild(icon);
			var buttons = (Dictionary<string, ButtonWidget>)typeof(CustomCommandBarWidget).GetField("buttons", Instance).GetValue(bar);
			var icons = (Dictionary<string, ImageWidget>)typeof(CustomCommandBarWidget).GetField("icons", Instance).GetValue(bar);
			buttons.Add(id, button);
			icons.Add(id, icon);
			return icon;
		}

		[TestCase("china", "soviets")]
		[TestCase("japan", "allies")]
		public void CountryControlsRepaintAcrossExpansionAndKeepParentFallbacks(string faction, string parent)
		{
			const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
			var collections = typeof(ChromeProvider).GetField("collections", flags);
			var metrics = typeof(ChromeMetrics).GetField("data", flags);
			var oldCollections = collections.GetValue(null);
			var oldMetrics = metrics.GetValue(null);
			var oldMod = Game.ModData;
			try
			{
				Game.ModData = null;
				var chrome = new Dictionary<string, ChromeProvider.Collection>();
				collections.SetValue(null, chrome);
				metrics.SetValue(null, new Dictionary<string, string> { { "TouchFactionSuffix-" + faction, parent } });
				Assert.That(TouchFactionSkin.ActivateForPlayer(faction, false), Is.EqualTo(parent));
				Assert.That(TouchFactionSkin.ActiveControls, Is.EqualTo(faction));
				Assert.That(TouchFactionSkin.JoystickCollection(faction), Is.EqualTo("ios-touch-joystick-" + parent));
				Assert.That(TouchFactionSkin.ActionCollection(faction), Is.EqualTo("ios-touch-actions-" + parent));
				Assert.That(TouchFactionSkin.CountryPanel(faction), Is.Null);
				Assert.That(TouchFactionSkin.ControlIconCollection(faction, "stop", "original"), Is.EqualTo("original"));

				var stick = "eastasia-joystick-" + faction;
				var actions = "eastasia-actions-" + faction;
				var shortcuts = "eastasia-shortcuts-" + faction;
				var panel = "eastasia-quickbar-" + faction;
				chrome[stick] = Atlas("base", "thumb");
				Assert.That(TouchFactionSkin.JoystickPartCollection(faction, "base"), Is.EqualTo(stick));
				Assert.That(TouchFactionSkin.JoystickPartCollection(faction, "thumb-active"), Is.Null);
				chrome[panel] = Atlas();
				Assert.That(TouchFactionSkin.CountryPanel(faction), Is.Null);
				typeof(ChromeProvider.Collection).GetField("PanelRegion").SetValue(chrome[panel], new[] { 832, 208, 16, 12, 128, 40, 16, 12 });
				chrome[actions] = Atlas("ios-deploy", "ios-select-type", "ios-force-attack");
				Assert.That(TouchFactionSkin.ControlIconCollection(faction, "ios-deploy", "original"), Is.EqualTo("original"));
				chrome[actions + "-highlighted"] = chrome[actions];
				chrome[shortcuts + "-highlighted"] = chrome[shortcuts] = Atlas("expand", "collapse", "ctrl", "group-1",
					"group-2", "group-3", "group-4", "group-5", "production-x5", "queue-orders", "stop", "sell",
					"auto-repair", "beacon", "cycle-base", "deselect");
				foreach (var collection in new[] { actions, shortcuts })
					foreach (var name in chrome[collection].Regions.Keys)
						Assert.That(TouchFactionSkin.ControlIconCollection(faction, name, "original"), Is.EqualTo(collection), name);

				var bar = new CustomCommandBarWidget();
				var toggle = new ImageWidget();
				typeof(CustomCommandBarWidget).GetField("collapseIcon", Instance).SetValue(bar, toggle);
				var deploy = AddIcon(bar, "DEPLOY", "ios-deploy");
				var stop = AddIcon(bar, "STOP", "stop");
				var scatter = AddIcon(bar, "SCATTER", "scatter");
				var formUp = false;
				scatter.GetImageName = () => formUp ? "form-up" : "scatter";
				void Refresh() => typeof(CustomCommandBarWidget).GetMethod("RefreshTouchChrome", Instance).Invoke(bar, new object[] { true });
				foreach (var expanded in new[] { false, true })
				{
					typeof(CustomCommandBarWidget).GetField("expanded", Instance).SetValue(bar, expanded);
					Refresh();
					Assert.That(bar.Background, Is.EqualTo(panel));
					Assert.That(toggle.GetImageCollection(), Is.EqualTo(shortcuts));
					Assert.That(stop.GetImageCollection(), Is.EqualTo(shortcuts));
					Assert.That(deploy.GetImageCollection(), Is.EqualTo(actions));
					formUp = true;
					Assert.That(scatter.GetImageName(), Is.EqualTo("form-up"));
					Assert.That(scatter.GetImageCollection(), Is.EqualTo(TouchFactionSkin.CommandGlyphCollection(parent)));
					formUp = false;
					Assert.That(scatter.GetImageCollection(), Is.EqualTo(CustomCommandBarWidget.TouchIconCollectionFor("SCATTER", parent)));
				}

				TouchFactionSkin.ActivateForPlayer(faction, true);
				Refresh();
				Assert.That(TouchFactionSkin.ActiveControls, Is.EqualTo("allies"));
				Assert.That(bar.Background, Is.EqualTo("ios-touch-quickbar-panel-allies"));
				Assert.That(deploy.GetImageCollection(), Is.EqualTo("ios-touch-actions-allies"));
			}
			finally
			{
				TouchFactionSkin.ResetActive();
				collections.SetValue(null, oldCollections);
				metrics.SetValue(null, oldMetrics);
				Game.ModData = oldMod;
			}
		}
	}
}
