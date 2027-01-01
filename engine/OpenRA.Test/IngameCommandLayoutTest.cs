using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public class IngameCommandLayoutTest
	{
		[TestCase(844, 390)]
		[TestCase(1180, 820)]
		public void DebugActionsShareOneRowBetweenSwitchGroups(int width, int height)
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			nav.Children.Add(Bare<ContainerWidget>("MENU_BUTTONS"));
			var info = Bare<ContainerWidget>("GAME_INFO_PANEL");
			root.AddChild(info);
			info.AddChild(Bare<LabelWidget>("TITLE"));
			var panel = Bare<ContainerWidget>("DEBUG_PANEL");
			info.AddChild(panel);
			var page = Bare<ContainerWidget>("DEBUG_PANEL");
			panel.AddChild(page);
			var scroll = Bare<ScrollPanelWidget>("COMMAND_DEBUG_SCROLL");
			page.AddChild(scroll);
			var body = Bare<ContainerWidget>("COMMAND_DEBUG_BODY");
			scroll.Children.Add(body);
			for (var i = 0; i < 8; i++) body.AddChild(Bare<CheckboxWidget>("TOGGLE" + i));
			for (var i = 0; i < 4; i++) body.AddChild(Bare<ButtonWidget>("ACTION" + i));
			body.AddChild(Bare<CheckboxWidget>("PATHS"));
			var size = new Size(width, height);
			new IngameCommandLayout(new IosScreenSnapshot(size, size, default)).Apply(root, null);
			Assert.That(body.Get("TOGGLE7").Bounds.Bottom, Is.LessThan(body.Get("ACTION0").Bounds.Y));
			for (var i = 1; i < 4; i++)
			{
				Assert.That(body.Get("ACTION" + i).Bounds.Y, Is.EqualTo(body.Get("ACTION0").Bounds.Y));
				Assert.That(body.Get("ACTION" + i).Bounds.X, Is.GreaterThan(body.Get("ACTION" + (i - 1)).Bounds.Right));
			}
			Assert.That(body.Get("ACTION3").Bounds.Right, Is.LessThan(body.Bounds.Width));
			Assert.That(body.Get("PATHS").Bounds.Y, Is.GreaterThan(body.Get("ACTION3").Bounds.Bottom));
		}

		[TestCase(667, 320)]
		[TestCase(844, 390)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void CommandPagesKeepChatActionsAndScoreColumnsAligned(int width, int height)
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			nav.Children.Add(Bare<ContainerWidget>("MENU_BUTTONS"));
			var info = Bare<ContainerWidget>("GAME_INFO_PANEL");
			root.AddChild(info);
			info.AddChild(Bare<LabelWidget>("TITLE"));
			var chat = Bare<ContainerWidget>("CHAT_PANEL");
			info.AddChild(chat);
			var page = Bare<ContainerWidget>("CHAT_CONTAINER");
			chat.AddChild(page);
			var chrome = Bare<ContainerWidget>("CHAT_CHROME");
			page.AddChild(chrome);
			chrome.AddChild(Bare<ButtonWidget>("CHAT_MODE"));
			chrome.AddChild(Bare<TextFieldWidget>("CHAT_TEXTFIELD"));
			chrome.AddChild(Bare<ButtonWidget>("CHAT_SEND"));
			chrome.AddChild(Bare<ScrollPanelWidget>("CHAT_SCROLLPANEL"));
			var scores = Bare<ContainerWidget>("OBJECTIVES_PANEL");
			info.AddChild(scores);
			var table = Bare<ContainerWidget>("COMMAND_SCORES");
			scores.AddChild(table);
			var header = Bare<ContainerWidget>("SCORE_HEADER");
			table.AddChild(header);
			var list = Bare<ScrollPanelWidget>("SCORE_ROWS");
			list.Layout = new ListLayout(list);
			table.AddChild(list);
			var row = Bare<ContainerWidget>("SCORE_ROW");
			list.Children.Add(row);
			for (var i = 0; i < 5; i++)
			{
				header.AddChild(Bare<LabelWidget>("COLUMN" + i));
				row.AddChild(Bare<LabelWidget>("CELL" + i));
			}

			var size = new Size(width, height);
			var layout = new IngameCommandLayout(new IosScreenSnapshot(size, size, default));
			layout.Apply(root, null);
			layout.Apply(root, null);
			var input = chrome.Get("CHAT_TEXTFIELD").Bounds;
			Assert.That(input.Width, Is.GreaterThan(100));
			Assert.That(input.X, Is.GreaterThan(chrome.Get("CHAT_MODE").Bounds.Right));
			Assert.That(input.Right, Is.LessThan(chrome.Get("CHAT_SEND").Bounds.X));
			Assert.That(chrome.Get("CHAT_SEND").Bounds.Right, Is.EqualTo(chrome.Bounds.Width));
			Assert.That(chrome.Get("CHAT_SCROLLPANEL").Bounds.Bottom, Is.LessThan(input.Y));
			Assert.That(header.Bounds.Bottom, Is.LessThanOrEqualTo(list.Bounds.Y));
			for (var i = 1; i < 5; i++)
			{
				Assert.That(row.Children[i].Bounds.X, Is.EqualTo(header.Children[i].Bounds.X));
				Assert.That(row.Children[i].Bounds.X, Is.GreaterThanOrEqualTo(row.Children[i - 1].Bounds.Right));
			}
		}

		[TestCase(667, 320)]
		[TestCase(844, 390)]
		[TestCase(1180, 820)]
		public void LivePreferencesAndCompactTabsFitWithoutOverlap(int width, int height)
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			nav.Children.Add(Bare<ContainerWidget>("MENU_BUTTONS"));
			var info = Bare<ContainerWidget>("GAME_INFO_PANEL");
			root.AddChild(info);
			info.AddChild(Bare<LabelWidget>("TITLE"));
			var tabs = Bare<ContainerWidget>("TAB_CONTAINER_4");
			info.AddChild(tabs);
			var panel = Bare<ContainerWidget>("LIVE_SETTINGS_PANEL");
			info.AddChild(panel);
			for (var i = 0; i < 4; i++)
			{
				tabs.AddChild(Bare<ButtonWidget>("TAB" + i));
				var row = Bare<ContainerWidget>("ROW" + i);
				row.AddChild(Bare<LabelWidget>("LABEL"));
				row.AddChild(Bare<SliderWidget>("VALUE"));
				panel.AddChild(row);
			}
			var size = new Size(width, height);
			var screen = new IosScreenSnapshot(size, size, default);
			new IngameCommandLayout(screen).Apply(root, null);
			// Navigation fills the available height. Only integer division can leave a remainder.
			var gap = screen.LogicalPoints(screen.IsCompactPhone ? 6 : 16);
			var nextY = 0;
			foreach (var tab in tabs.Children)
			{
				Assert.That(tab.Bounds.Y, Is.EqualTo(nextY));
				Assert.That(tab.Bounds.Height, Is.GreaterThan(0));
				Assert.That(tab.Bounds.Height, Is.EqualTo(tabs.Children[0].Bounds.Height));
				Assert.That(tab.Bounds.X, Is.Zero);
				Assert.That(tab.Bounds.Right, Is.EqualTo(tabs.Bounds.Width));
				Assert.That(tab.Bounds.Bottom, Is.LessThanOrEqualTo(tabs.Bounds.Height));
				nextY = tab.Bounds.Bottom + gap;
			}

			Assert.That(tabs.Bounds.Height - tabs.Children.Last().Bounds.Bottom, Is.InRange(0, tabs.Children.Count - 1));
			foreach (var row in panel.Children)
			{
				Assert.That(row.Bounds.Right, Is.LessThanOrEqualTo(panel.Bounds.Width));
				Assert.That(row.Bounds.Bottom, Is.LessThanOrEqualTo(panel.Bounds.Height));
				Assert.That(row.Get("VALUE").Bounds.Y, Is.GreaterThanOrEqualTo(row.Get("LABEL").Bounds.Bottom));
			}
		}

		[TestCase(667, 320, 4)]
		[TestCase(812, 375, 4)]
		[TestCase(844, 390, 4)]
		[TestCase(884, 818, 4)]
		[TestCase(1180, 820, 4)]
		[TestCase(667, 320, 2)]
		[TestCase(1180, 820, 2)]
		public void LiveQuickbarSwitchFitsBelowTheAudioAndPanControls(int width, int height, int count)
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			nav.Children.Add(Bare<ContainerWidget>("MENU_BUTTONS"));
			var info = Bare<ContainerWidget>("GAME_INFO_PANEL");
			root.AddChild(info);
			info.AddChild(Bare<LabelWidget>("TITLE"));
			var panel = Bare<ContainerWidget>("LIVE_SETTINGS_PANEL");
			info.AddChild(panel);
			for (var i = 0; i < count; i++)
			{
				var row = Bare<ContainerWidget>("ROW" + i);
				row.AddChild(Bare<LabelWidget>("LABEL"));
				row.AddChild(Bare<SliderWidget>("VALUE"));
				panel.AddChild(row);
			}
			var toggle = Bare<CheckboxWidget>("LIVE_QUICKBAR_ICONS_ONLY");
			panel.AddChild(toggle);
			var size = new Size(width, height);
			new IngameCommandLayout(new IosScreenSnapshot(size, size, default)).Apply(root, null);
			Assert.That(toggle.LabelWidth + 64, Is.EqualTo(toggle.Bounds.Width));
			Assert.That(toggle.Bounds.Height, Is.GreaterThanOrEqualTo(36));
			Assert.That(toggle.Bounds.Bottom, Is.LessThanOrEqualTo(panel.Bounds.Height));
			Assert.That(toggle.Bounds.Right, Is.LessThanOrEqualTo(panel.Bounds.Width));
			foreach (var row in panel.Children.Take(count))
			{
				Assert.That(row.Bounds.Y, Is.GreaterThanOrEqualTo(0));
				Assert.That(row.Bounds.Right, Is.LessThanOrEqualTo(panel.Bounds.Width));
				Assert.That(row.Bounds.Bottom, Is.LessThan(toggle.Bounds.Y));
				var value = row.Get("VALUE").Bounds;
				var label = row.Get("LABEL").Bounds;
				Assert.That(value.Y >= label.Bottom || value.X >= label.Right, Is.True);
				Assert.That(value.Bottom, Is.LessThanOrEqualTo(row.Bounds.Height));
				Assert.That(value.Height, Is.GreaterThanOrEqualTo(30));
			}
		}

		[TestCase(812, 375)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void CommandContentClearsOuterRail(int width, int height)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var previous = MultiplayerScreenLayout.ContentBounds(screen, compactPhone: screen.IsCompactPhone);
			var layout = new IngameCommandLayout(screen);
			Assert.That(layout.Content.X, Is.GreaterThanOrEqualTo(previous.X + screen.LogicalPoints(12)));
			Assert.That(layout.Content.Right, Is.LessThanOrEqualTo(previous.Right - screen.LogicalPoints(12)));
		}

		[TestCase(812, 375)]
		[TestCase(1180, 820)]
		public void TitleStaysInsideContentAboveMenu(int width, int height)
		{
			var size = new Size(width, height);
			var layout = new IngameCommandLayout(new IosScreenSnapshot(size, size, default));
			Assert.That(layout.Header.Y, Is.GreaterThanOrEqualTo(layout.Content.Y));
			Assert.That(layout.Header.Height, Is.GreaterThan(0));
			Assert.That(layout.Header.Bottom, Is.LessThan(layout.Navigation.Y));
		}

		[TestCase(844, 390)]
		[TestCase(1180, 820)]
		public void GameActionsClearInformationAndFooter(int width, int height)
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			var commands = Bare<ContainerWidget>("MENU_BUTTONS");
			nav.Children.Add(commands);
			foreach (var id in new[] { "RESUME", "SAVE_GAME", "LOAD_GAME", "RESTART", "SETTINGS", "MUSIC", "SURRENDER", "ABORT_MISSION" })
				commands.AddChild(Bare<ButtonWidget>(id));
			var size = new Size(width, height);
			var layout = new IngameCommandLayout(new IosScreenSnapshot(size, size, default));
			layout.Apply(root, null);
			foreach (var button in commands.Children)
			{
				Assert.That(button.Bounds.Right, Is.LessThanOrEqualTo(commands.Bounds.Width));
				Assert.That(button.Bounds.Bottom, Is.LessThanOrEqualTo(commands.Bounds.Height));
			}
			Assert.That(commands.Get("SAVE_GAME").Bounds.Y + nav.Bounds.Y, Is.GreaterThan(layout.Information.Bottom));
			Assert.That(commands.Get("RESTART").Bounds.Y, Is.EqualTo(commands.Get("SAVE_GAME").Bounds.Y));
			Assert.That(commands.Get("ABORT_MISSION").Bounds.X, Is.Not.EqualTo(commands.Get("RESTART").Bounds.X));
			Assert.That(commands.Get("RESUME").Bounds.Y, Is.EqualTo(commands.Get("SAVE_GAME").Bounds.Y));
		}

		[TestCase(844, 390)]
		[TestCase(1180, 820)]
		public void IngameOptionsPackTemplateRowsIntoTwoColumns(int width, int height)
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			nav.Children.Add(Bare<ContainerWidget>("MENU_BUTTONS"));
			var info = Bare<ContainerWidget>("GAME_INFO_PANEL");
			root.AddChild(info);
			info.AddChild(Bare<LabelWidget>("TITLE"));
			var container = Bare<ContainerWidget>("LOBBY_OPTIONS_PANEL");
			info.AddChild(container);
			var page = Bare<ContainerWidget>("LOBBY_OPTIONS_PANEL");
			container.AddChild(page);
			var scroll = Bare<ScrollPanelWidget>("OPTIONS_SCROLL");
			page.AddChild(scroll);
			var options = Bare<ContainerWidget>("LOBBY_OPTIONS");
			scroll.Children.Add(options);
			for (var i = 0; i < 6; i++)
			{
				var row = Bare<ContainerWidget>("TEMPLATE_ROW");
				options.AddChild(row);
				row.AddChild(Bare<CheckboxWidget>("OPTION"));
				var unused = Bare<CheckboxWidget>("UNUSED");
				unused.IsVisible = () => false;
				row.AddChild(unused);
			}

			var size = new Size(width, height);
			var layout = new IngameCommandLayout(new IosScreenSnapshot(size, size, default));
			layout.Apply(root, null);
			layout.Apply(root, null);
			Assert.That(options.Children.Count, Is.EqualTo(6));
			Assert.That(options.Children[0].Bounds.Y, Is.EqualTo(options.Children[1].Bounds.Y));
			Assert.That(options.Children[1].Bounds.X, Is.GreaterThan(options.Children[0].Bounds.Right));
			Assert.That(options.Children[2].Bounds.Y, Is.GreaterThan(options.Children[0].Bounds.Bottom));
			Assert.That(options.Children.SelectMany(c => c.Children).OfType<CheckboxWidget>().All(c => c.ToggleSwitch), Is.True);
		}

		[TestCase("random-soviets", "苏军", "俄罗斯", "苏军")]
		[TestCase("random-soviets", "苏军", "利比亚", "苏军")]
		[TestCase("random-allies", "盟军", "法国", "盟军 (法国)")]
		[TestCase("america", "美国", "美国", "美国")]
		public void StatsFactionNameKeepsSovietIdentityWithoutCountrySuffix(
			string factionId, string displayName, string actualName, string expected)
		{
			var logic = typeof(IngameCommandLayout).Assembly.GetType("OpenRA.Mods.Common.Widgets.Logic.GameInfoStatsLogic");
			Assert.That(logic, Is.Not.Null);
			var method = logic!.GetMethod("FormatFactionName", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method, Is.Not.Null);
			Assert.That(method!.Invoke(null, new object[] { factionId, displayName, actualName }), Is.EqualTo(expected));
		}

		[TestCase(667, 320, 0, 0, 1, true, 3)]
		[TestCase(812, 375, 44, 21, 1, true, 4)]
		[TestCase(812, 375, 44, 21, 2, true, 4)]
		[TestCase(956, 440, 62, 21, 1, true, 3)]
		[TestCase(956, 440, 62, 21, 2, true, 5)]
		[TestCase(951, 669, 0, 34, 1, true, 3)]
		[TestCase(951, 669, 0, 34, 2, true, 4)]
		[TestCase(1180, 820, 0, 20, 1, true, 5)]
		[TestCase(1440, 900, 0, 0, 1, false, 3)]
		public void SovietConsoleKeepsLiveControlsAndFooterSeparate(int width, int height, int side, int bottom, int scale, bool touch, int count)
		{
			var screen = new IosScreenSnapshot(new Size(width * scale, height * scale), new Size(width, height),
				new IosSafeAreaInsets(side, 0, side, bottom));
			var layout = new IngameCommandLayout(screen, true, touch);
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			var commands = Bare<ContainerWidget>("MENU_BUTTONS");
			nav.Children.Add(commands);
			foreach (var id in new[] { "RESUME", "LOAD_GAME", "SAVE_GAME", "RESTART", "ABORT_MISSION" })
				commands.AddChild(Bare<ButtonWidget>(id));
			var panel = Bare<ContainerWidget>("PANEL_ROOT");
			root.AddChild(panel);
			var info = Bare<ContainerWidget>("GAME_INFO_PANEL");
			panel.AddChild(info);
			info.AddChild(Bare<LabelWidget>("TITLE"));
			var tabs = Bare<ContainerWidget>("TAB_CONTAINER_" + count);
			info.AddChild(tabs);
			for (var i = 0; i < count; i++)
				tabs.AddChild(Bare<ButtonWidget>("TAB" + i));
			var live = Bare<ContainerWidget>("LIVE_SETTINGS_PANEL");
			info.AddChild(live);
			for (var i = 0; i < (touch ? 4 : 2); i++)
			{
				var row = Bare<BackgroundWidget>("ROW" + i);
				row.AddChild(Bare<LabelWidget>("LABEL"));
				row.AddChild(Bare<ButtonWidget>("MINUS"));
				row.AddChild(Bare<SliderWidget>("VALUE"));
				row.AddChild(Bare<ButtonWidget>("PLUS"));
				row.AddChild(Bare<LabelWidget>("READOUT"));
				live.AddChild(row);
			}

			if (touch)
				live.AddChild(Bare<CheckboxWidget>("LIVE_QUICKBAR_ICONS_ONLY"));
			layout.Apply(root, null);
			layout.Apply(root, null);
			Assert.That(layout.Content.X, Is.GreaterThanOrEqualTo(screen.SafeBounds.Left));
			Assert.That(layout.Content.Right, Is.LessThanOrEqualTo(screen.SafeBounds.Right));
			Assert.That(layout.Brand.X, Is.GreaterThanOrEqualTo(screen.SafeBounds.Left));
			Assert.That(layout.Brand.Bottom, Is.LessThan(layout.Information.Y));
			if (touch && height < 600)
			{
				Assert.That(layout.Header.Bottom, Is.LessThan(panel.Bounds.Y));
				Assert.That(layout.Brand.Right, Is.LessThan(layout.Header.X));
			}
			else
			{
				Assert.That(layout.Brand.Right, Is.LessThan(panel.Bounds.X + tabs.Bounds.X));
				Assert.That(layout.Navigation.Bottom, Is.LessThan(layout.Header.Y));
				Assert.That(layout.Header.Bottom, Is.LessThan(layout.Information.Y));
				Assert.That(layout.Navigation.Right, Is.LessThanOrEqualTo(layout.Content.Right));
			}
			Assert.That(tabs.Children.Cast<ButtonWidget>().All(tab => tab.Background == "nh-tab"), Is.True);
			Assert.That(panel.Bounds.Bottom, Is.LessThan(nav.Bounds.Y));
			Assert.That(nav.Bounds.Bottom, Is.LessThanOrEqualTo(screen.SafeBounds.Bottom));
			Assert.That(commands.Get("ABORT_MISSION").Bounds.X, Is.Zero);
			Assert.That(commands.Get("RESTART").Bounds.X, Is.LessThan(commands.Get("LOAD_GAME").Bounds.X));
			Assert.That(commands.Get("RESUME").Bounds.Right, Is.EqualTo(nav.Bounds.Width));
			Assert.That(commands.Get<ButtonWidget>("RESUME").Background, Is.EqualTo("soviet-console-primary"));
			if (touch && height < 600)
				Assert.That(tabs.Bounds.Right, Is.LessThan(live.Bounds.X));
			else
				Assert.That(tabs.Bounds.Bottom, Is.LessThan(live.Bounds.Y));

			var previous = 0;
			foreach (var row in live.Children)
			{
				Assert.That(row.Bounds.Y, Is.GreaterThanOrEqualTo(previous));
				Assert.That(row.Bounds.Bottom, Is.LessThanOrEqualTo(live.Bounds.Height));
				previous = row.Bounds.Bottom;
				if (row is CheckboxWidget toggle)
				{
					Assert.That(toggle.ToggleSwitch && toggle.LabelOnLeft, Is.True);
					Assert.That(row.Bounds.Width - toggle.LabelWidth, Is.GreaterThanOrEqualTo(screen.LogicalPoints(88)));
					continue;
				}

				var x = 0;
				foreach (var item in row.Children)
				{
					Assert.That(item.Bounds.X, Is.GreaterThanOrEqualTo(x));
					Assert.That(item.Bounds.Bottom, Is.LessThanOrEqualTo(row.Bounds.Height));
					Assert.That(item.Bounds.Right, Is.LessThanOrEqualTo(row.Bounds.Width));
					x = item.Bounds.Right;
				}
				var track = row.Get<SliderWidget>("VALUE");
				Assert.That(track.Bounds.Width, Is.GreaterThan(track.Bounds.Height));
				Assert.That(track.FillTrack, Is.EqualTo("soviet-console-fill"));
				Assert.That(track.Track, Is.EqualTo("soviet-console-card"));
				Assert.That(track.Thumb, Is.EqualTo("soviet-console-primary"));
				Assert.That(track.DirectTouch, Is.True);
				Assert.That(track.ThumbWidth, Is.LessThanOrEqualTo(track.Bounds.Height));
				Assert.That(track.ThumbWidth, Is.GreaterThanOrEqualTo(screen.LogicalPoints(height < 360 ? 32 : 40)));
				Assert.That(track.ThumbHeight, Is.EqualTo(track.ThumbWidth));
				Assert.That(row.Get("MINUS").Bounds.Width, Is.GreaterThanOrEqualTo(row.Get("PLUS").Bounds.Height));
				Assert.That(row.Get("PLUS").Bounds.Height, Is.GreaterThanOrEqualTo(screen.LogicalPoints(height < 360 ? 32 : 44)));
			}
		}

		[TestCase(568, 320, 0, 0, 1)]
		[TestCase(667, 320, 0, 0, 1)]
		[TestCase(812, 375, 44, 21, 2)]
		[TestCase(956, 440, 62, 21, 1)]
		[TestCase(951, 669, 0, 34, 2)]
		[TestCase(1180, 820, 0, 20, 1)]
		[TestCase(1440, 900, 0, 0, 1)]
		public void SovietArchiveKeepsPagingSearchAndAllFourRowsInsideSafeArea(int width, int height, int side, int bottom, int scale)
		{
			var screen = new IosScreenSnapshot(new Size(width * scale, height * scale), new Size(width, height),
				new IosSafeAreaInsets(side, 0, side, bottom));
			var layout = new GameSaveBrowserLogic.ConsoleArchiveLayout(screen);
			Assert.That(layout.Logo.Left, Is.GreaterThanOrEqualTo(screen.SafeBounds.Left));
			Assert.That(layout.Search.Right, Is.LessThanOrEqualTo(screen.SafeBounds.Right));
			Assert.That(layout.Footer.Bottom, Is.LessThanOrEqualTo(screen.SafeBounds.Bottom));
			Assert.That(layout.Footer.Height, Is.GreaterThanOrEqualTo(48 * scale));
			Assert.That(layout.Title.Width, Is.GreaterThanOrEqualTo(120 * scale));
			if (layout.Compact)
			{
				Assert.That(layout.Logo.Right, Is.LessThan(layout.Title.Left));
				Assert.That(layout.Title.Right, Is.LessThan(layout.Paging.Left));
				Assert.That(layout.Paging.Right, Is.LessThan(layout.Search.Left));
			}
			else
			{
				Assert.That(layout.Logo.Bottom, Is.LessThan(layout.Title.Top));
				Assert.That(layout.Title.Bottom, Is.LessThan(layout.Paging.Top));
			}

			Assert.That(layout.Paging.Bottom, Is.LessThan(layout.List.Top));
			Assert.That((layout.List.Height - 3 * layout.Gap) / 4, Is.GreaterThanOrEqualTo(screen.LogicalPoints(44)));
			Assert.That(layout.List.Right, Is.LessThan(layout.Preview.Left));
			Assert.That(layout.Preview.Bottom, Is.LessThan(layout.Field.Top));
			Assert.That(layout.Field.Bottom, Is.LessThan(layout.Footer.Top));
			Assert.That(layout.List.Bottom, Is.LessThan(layout.Footer.Top));
		}

		[Test]
		public void CompletedSaveRequiresLeavePromptAndReturnUsesSafeAction()
		{
			var button = Bare<ButtonWidget>("SAVE_BUTTON");
			var completed = false;
			var actions = new List<string>();
			GameSaveBrowserLogic.BindSaveAction(button, () => completed,
				() => actions.Add("save"), () => actions.Add("back"), () => actions.Add("prompt"));

			Assert.That(button.DisableKeyRepeat, Is.True);
			button.OnKeyPress(default);
			button.OnClick();
			completed = true;
			button.OnClick();
			button.OnKeyPress(default);
			completed = false;
			button.OnClick();
			Assert.That(actions, Is.EqualTo(new[] { "save", "save", "prompt", "back", "save" }));
		}

		static MouseInput Touch(MouseInputEvent action, int x)
			=> new MouseInput(action, MouseButton.Left, new int2(x, 24), int2.Zero, Modifiers.None, 0, true);

		[Test]
		public void ConsoleRowDividersLeaveCategoryTemplatesCloneable()
		{
			var options = new ContainerWidget();
			var template = new ContainerWidget { Id = "CHECKBOX_ROW_TEMPLATE" };
			options.AddChild(template);
			var row = new ContainerWidget();
			options.AddChild(row);
			for (var i = 0; i < 4; i++)
				row.AddChild(Bare<CheckboxWidget>("OPT" + i));
			for (var i = 0; i < 2; i++)
				MatchOptionsLayout.LayoutControls(options, 700, 46, 12, 300, 120, true);

			Assert.That(template.Clone().Children, Is.Empty);
			Assert.That(row.Children.Count, Is.EqualTo(4));
			Assert.That(options.Children.Count(w => w.Id == "MATCH_ROW_DIVIDERS"), Is.EqualTo(1));
		}

		[Test]
		public void ConsoleSwitchTogglesOnceAcrossTheRowAndHonorsDisabledState()
		{
			var toggle = Bare<CheckboxWidget>("TEST");
			toggle.Bounds = new WidgetBounds(20, 0, 300, 48);
			var changes = 0;
			var disabled = false;
			toggle.IsDisabled = () => disabled;
			toggle.IsChecked = () => changes % 2 == 1;
			toggle.OnClick = () => changes++;
			toggle.ConfigureConsoleSwitch(112, 44);
			toggle.ConfigureConsoleSwitch(112, 44);
			Assert.That(toggle.LabelWidth, Is.EqualTo(188));
			var expected = 0;
			foreach (var x in new[] { 263, 263, 264, 264, 319, 208, 30 })
			{
				toggle.OnMouseUp(Touch(MouseInputEvent.Up, x));
				expected++;
				Assert.That(changes, Is.EqualTo(expected));
			}

			toggle.OnMouseUp(Touch(MouseInputEvent.Up, 330));
			Assert.That(changes, Is.EqualTo(expected));
			disabled = true;
			foreach (var x in new[] { 30, 208, 319 })
				toggle.OnMouseUp(Touch(MouseInputEvent.Up, x));
			Assert.That(changes, Is.EqualTo(expected));
		}

		[Test]
		public void ConsoleSliderPreservesGripAndConsumesReleaseAndCancel()
		{
			var slider = new SliderWidget
			{
				Bounds = new WidgetBounds(10, 0, 248, 48), DirectTouch = true, ThumbWidth = 44, ThumbHeight = 44, Value = .5f
			};
			try
			{
				Assert.That(slider.HandleMouseInput(Touch(MouseInputEvent.Down, 154)), Is.True);
				Assert.That(slider.Value, Is.EqualTo(.5f));
				Assert.That(slider.HandleMouseInput(Touch(MouseInputEvent.Move, 174)), Is.True);
				Assert.That(slider.Value, Is.EqualTo(.6f).Within(.0001f));
				Assert.That(slider.HandleMouseInput(Touch(MouseInputEvent.Up, 254)), Is.True);
				Assert.That(slider.Value, Is.EqualTo(1f));
				Assert.That(slider.HasMouseFocus, Is.False);
				Assert.That(slider.HandleMouseInput(Touch(MouseInputEvent.Down, 84)), Is.True);
				Assert.That(slider.Value, Is.EqualTo(.25f));
				Assert.That(slider.HandleMouseInput(Touch(MouseInputEvent.Cancel, 10)), Is.True);
				Assert.That(slider.Value, Is.EqualTo(.25f));
				Assert.That(slider.HasMouseFocus, Is.False);
			}
			finally
			{
				slider.YieldMouseFocus(default);
			}
		}

		static T Bare<T>(string id) where T : Widget
		{
#pragma warning disable SYSLIB0050
			var widget = (T)FormatterServices.GetUninitializedObject(typeof(T));
#pragma warning restore SYSLIB0050
			typeof(Widget).GetField(nameof(Widget.Children))!.SetValue(widget, new List<Widget>());
			widget.Id = id;
			widget.IsVisible = () => true;
			if (widget is LabelWidget label) { label.Font = "Regular"; label.GetText = () => "Title"; }
			if (widget is ButtonWidget button) button.GetText = () => "Resume";
			return widget;
		}

		[TestCase(667, 320)]
		[TestCase(812, 375)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void WrappedInfoTabsAndCommandsStayInsideTheirParents(int width, int height)
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			root.AddChild(Bare<LabelWidget>("SHELL_TITLE"));
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			var commands = Bare<ContainerWidget>("MENU_BUTTONS");
			nav.Children.Add(commands);
			for (var i = 0; i < 9; i++) commands.AddChild(Bare<ButtonWidget>(i == 0 ? "RESUME" : "COMMAND_" + i));
			var panel = Bare<ContainerWidget>("PANEL_ROOT");
			root.AddChild(panel);
			var info = Bare<ContainerWidget>("GAME_INFO_PANEL");
			panel.AddChild(info);
			info.AddChild(Bare<LabelWidget>("TITLE"));
			var tabs = Bare<ContainerWidget>("TAB_CONTAINER_5");
			info.AddChild(tabs);
			for (var i = 0; i < 5; i++) tabs.AddChild(Bare<ButtonWidget>("TAB_" + i));
			var body = Bare<ContainerWidget>("STATS_PANEL");
			info.AddChild(body);
			var size = new Size(width, height);
			var layout = new IngameCommandLayout(new IosScreenSnapshot(size, size, default));
			layout.Apply(root, null);
			layout.Apply(root, null);
			Assert.That(body.Bounds.X, Is.GreaterThan(tabs.Bounds.Right));
			Assert.That(body.Bounds.Bottom, Is.LessThanOrEqualTo(info.Bounds.Height));
			foreach (var tab in tabs.Children)
			{
				Assert.That(tab.Bounds.Right, Is.LessThanOrEqualTo(tabs.Bounds.Width));
				Assert.That(tab.Bounds.Bottom, Is.LessThanOrEqualTo(tabs.Bounds.Height));
			}
			Assert.That(commands.Bounds.Right, Is.LessThanOrEqualTo(nav.Bounds.Width - nav.ScrollbarWidth));
			Assert.That(nav.ContentHeight, Is.GreaterThan(commands.Bounds.Bottom));
		}

		[TestCase(300, 48)]
		[TestCase(540, 48)]
		public void StatsReserveActionTargetsBeforeTextColumns(int width, int target)
		{
			var columns = IngameCommandLayout.StatsColumns(width, target);
			Assert.That(columns[3].Width, Is.EqualTo(2 * target));
			Assert.That(columns[2].Right, Is.EqualTo(columns[3].X));
			Assert.That(columns[3].Right, Is.EqualTo(width));
			for (var i = 1; i < columns.Length; i++)
				Assert.That(columns[i - 1].Right, Is.LessThanOrEqualTo(columns[i].X));
		}

		[TestCase(812, 375)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void CommandRailAndInformationStayInsideSafeFrame(int width, int height)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var layout = new IngameCommandLayout(screen);
			Assert.That(layout.Navigation.Right, Is.LessThan(layout.Information.X));
			Assert.That(layout.Navigation.Y, Is.GreaterThanOrEqualTo(layout.Header.Bottom));
			Assert.That(layout.Information.Bottom, Is.LessThanOrEqualTo(layout.Content.Bottom));
			Assert.That(layout.Information.Right, Is.LessThanOrEqualTo(layout.Content.Right));
			Assert.That(layout.ActionHeight, Is.GreaterThanOrEqualTo(56));
			Assert.That(layout.TabHeight, Is.GreaterThanOrEqualTo(48));
		}

		[Test]
		public void CompactPhoneCommandButtonsUseOneColumnWithoutVerticalOverflow()
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			var commands = Bare<ContainerWidget>("MENU_BUTTONS");
			nav.Children.Add(commands);
			for (var i = 0; i < 5; i++)
				commands.AddChild(Bare<ButtonWidget>(i == 0 ? "RESUME" : "COMMAND_" + i));

			var layout = new IngameCommandLayout(new IosScreenSnapshot(
				new Size(1558, 720), new Size(844, 390), new IosSafeAreaInsets(47, 0, 47, 21)));
			layout.Apply(root, null);

			Assert.Multiple(() =>
			{
				Assert.That(commands.Children.All(c => c.Bounds.X == 0), Is.True);
				Assert.That(commands.Children[1].Bounds.Y, Is.GreaterThan(commands.Children[0].Bounds.Bottom));
				Assert.That(commands.Children[2].Bounds.Y, Is.GreaterThan(commands.Children[0].Bounds.Y));
				Assert.That(commands.Bounds.Height, Is.LessThan(nav.Bounds.Height));
				Assert.That(nav.ContentHeight, Is.LessThanOrEqualTo(nav.Bounds.Height));
			});
		}

		[Test]
		public void PhoneInformationTabsShareOneEqualWidthRow()
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			nav.Children.Add(Bare<ContainerWidget>("MENU_BUTTONS"));
			var info = Bare<ContainerWidget>("GAME_INFO_PANEL");
			root.AddChild(info);
			info.AddChild(Bare<LabelWidget>("TITLE"));
			var tabs = Bare<ContainerWidget>("TAB_CONTAINER_4");
			info.AddChild(tabs);
			for (var i = 0; i < 4; i++) tabs.AddChild(Bare<ButtonWidget>("TAB_" + i));
			var size = new Size(667, 320);
			new IngameCommandLayout(new IosScreenSnapshot(size, size, default)).Apply(root, null);
			Assert.That(tabs.Children.All(c => c.Bounds.X == 0), Is.True);
			Assert.That(tabs.Children.Select(c => c.Bounds.Width).Max() - tabs.Children.Select(c => c.Bounds.Width).Min(), Is.LessThanOrEqualTo(1));
			Assert.That(tabs.Children.Last().Bounds.Right, Is.EqualTo(tabs.Bounds.Width));
			Assert.That(tabs.Children.Last().Bounds.Bottom, Is.LessThanOrEqualTo(tabs.Bounds.Height));
		}

		[Test]
		public void TabletCommandButtonsKeepTheSingleColumnRail()
		{
			var root = Bare<ContainerWidget>("INGAME_MENU");
			var nav = Bare<ScrollPanelWidget>("MENU_NAV");
			root.AddChild(nav);
			var commands = Bare<ContainerWidget>("MENU_BUTTONS");
			nav.Children.Add(commands);
			for (var i = 0; i < 3; i++)
				commands.AddChild(Bare<ButtonWidget>(i == 0 ? "RESUME" : "COMMAND_" + i));

			var layout = new IngameCommandLayout(new IosScreenSnapshot(
				new Size(1180, 820), new Size(1180, 820), new IosSafeAreaInsets(0, 0, 0, 20)));
			layout.Apply(root, null);

			Assert.That(commands.Children.All(button => button.Bounds.X == 0), Is.True);
			Assert.That(commands.Children[1].Bounds.Y, Is.GreaterThan(commands.Children[0].Bounds.Y));
		}

		[Test]
		public void IngameMenuRelayoutIsChangeDrivenInsteadOfPeriodic()
		{
			var source = System.IO.File.ReadAllText(System.IO.Path.Combine(
				RepositoryRoot(), "engine", "OpenRA.Mods.Common", "Widgets", "Logic", "Ingame", "IngameMenuLogic.cs"));
			var tickStart = source.IndexOf("public override void Tick()", System.StringComparison.Ordinal);
			var tickEnd = source.IndexOf("protected override void Dispose", tickStart, System.StringComparison.Ordinal);
			var tick = source.Substring(tickStart, tickEnd - tickStart);

			Assert.That(tick, Does.Contain("CommandStructureSignature"));
			Assert.That(tick, Does.Not.Contain("% 10"),
				"Periodic full-tree layout causes visible stalls while a touch scroll is in progress.");
		}

		static string RepositoryRoot()
		{
			var root = TestContext.CurrentContext.TestDirectory;
			while (root != null && !System.IO.Directory.Exists(System.IO.Path.Combine(root, "engine", "OpenRA.Mods.Common")))
				root = System.IO.Directory.GetParent(root)?.FullName;
			Assert.That(root, Is.Not.Null);
			return root!;
		}

		[TestCase(28)]
		[TestCase(40)]
		public void ChatRowsMeasureTheFinalFontBeforeWrapping(int lineHeight)
		{
			var row = Bare<ContainerWidget>("SYSTEM_LINE_TEMPLATE");
			row.Bounds.Height = 16;
			foreach (var id in new[] { "TIME", "PREFIX", "TEXT" })
			{
				var label = Bare<LabelWidget>(id);
				label.Bounds = new WidgetBounds(5, 0, 37, 16);
				row.AddChild(label);
			}
			var method = typeof(IngameChatLogic).GetMethod("PrepareCommandLineMetrics", BindingFlags.Static | BindingFlags.NonPublic);
			System.Func<LabelWidget, string, int2> measure = (_, text) => new int2(text.Length * 20, lineHeight);
			method.Invoke(null, new object[] { row, measure });
			Assert.That(row.Bounds.Height, Is.EqualTo(lineHeight));
			Assert.That(row.Get<LabelWidget>("TIME").Bounds.Width, Is.EqualTo(100));
			Assert.That(row.Children.Cast<LabelWidget>().All(c => c.VAlign == TextVAlign.Top && c.Bounds.Height == lineHeight), Is.True);
		}

		[Test]
		public void PhoneSettingLabelAndControlUseOneTouchHeight()
		{
			var column = Bare<ContainerWidget>("SETTING");
			column.Bounds = new WidgetBounds(0, 0, 600, 240);
			column.AddChild(Bare<LabelWidget>("LABEL"));
			column.AddChild(Bare<ButtonWidget>("CONTROL"));
			var layout = IosSettingsLayout.ForScreen(true, new Size(1558, 720), new Size(844, 390), default);
			var method = typeof(IosSettingsLayout).Assembly.GetType("OpenRA.Mods.Common.Widgets.Logic.SettingsLogic")
				.GetMethod("CompactPhoneSettingColumn", BindingFlags.Static | BindingFlags.NonPublic);
			method.Invoke(null, new object[] { column, layout });
			Assert.That(column.Bounds.Height, Is.EqualTo(layout.MinimumTarget));
			Assert.That(column.Children[0].Bounds.Right, Is.LessThan(column.Children[1].Bounds.X));
			Assert.That(column.Children[1].Bounds.Right, Is.LessThanOrEqualTo(column.Bounds.Width));
		}

		[TestCase(1200)]
		[TestCase(1700)]
		[TestCase(2100)]
		public void PhoneFogCheckboxAlignsWithAdjacentTwoColumnRows(int width)
		{
			var layout = IosSettingsLayout.ForScreen(true, new Size(width, 720), new Size(844, 390), default);
			var scroll = Bare<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			scroll.Bounds = new WidgetBounds(0, 0, width, 600);
			foreach (var count in new[] { 2, 1, 2 })
			{
				var row = Bare<ContainerWidget>("ROW");
				row.Bounds = new WidgetBounds(0, 0, width, 80);
				for (var i = 0; i < count; i++)
				{
					var cell = Bare<ContainerWidget>("CELL" + i);
					cell.Bounds = new WidgetBounds(10, 0, width / count - 20, 80);
					var checkbox = Bare<CheckboxWidget>("CHECKBOX");
					checkbox.Bounds = new WidgetBounds(0, 0, cell.Bounds.Width, 80);
					cell.AddChild(checkbox); row.AddChild(cell);
				}
				scroll.Children.Add(row);
				typeof(SettingsLogic).GetMethod("ReflowIosVisibleColumns", BindingFlags.Static | BindingFlags.NonPublic)
					.Invoke(null, new object[] { row, layout });
			}
			var pack = typeof(SettingsLogic).GetMethod("PackPhoneSingleRows", BindingFlags.Static | BindingFlags.NonPublic);
			for (var pass = 0; pass < 3; pass++)
			{
				pack.Invoke(null, new object[] { scroll, layout });
				var fog = scroll.Children[1];
				foreach (var sibling in new[] { scroll.Children[0], scroll.Children[2] })
				{
					Assert.That(fog.Bounds.X + fog.Children[0].Bounds.X,
						Is.EqualTo(sibling.Bounds.X + sibling.Children[0].Bounds.X));
					Assert.That(fog.Children[0].Bounds.Width, Is.EqualTo(sibling.Children[0].Bounds.Width));
				}
				Assert.That(fog.Bounds.Right, Is.LessThanOrEqualTo(width));
			}
		}

		[Test]
		public void PhoneStandaloneSettingsUseTwoColumnsAndCorrectScrollHeight()
		{
			var scroll = Bare<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			scroll.Bounds = new WidgetBounds(0, 0, 1300, 400);
			for (var i = 0; i < 4; i++)
			{
				var row = Bare<ContainerWidget>("ROW" + i);
				row.Bounds = new WidgetBounds(0, i * 180, 1300, 180);
				row.AddChild(Bare<LabelWidget>("LABEL"));
				row.AddChild(Bare<ButtonWidget>("CONTROL"));
				scroll.Children.Add(row);
			}
			var layout = IosSettingsLayout.ForScreen(true, new Size(1558, 720), new Size(844, 390), default);
			var method = typeof(SettingsLogic).GetMethod("PackPhoneSingleRows", BindingFlags.Static | BindingFlags.NonPublic);
			method.Invoke(null, new object[] { scroll, layout });
			Assert.That(scroll.Children[0].Bounds.Y, Is.EqualTo(scroll.Children[1].Bounds.Y));
			Assert.That(scroll.Children[0].Bounds.Right, Is.LessThan(scroll.Children[1].Bounds.X));
			Assert.That(scroll.Children[2].Bounds.Y, Is.GreaterThan(scroll.Children[0].Bounds.Bottom));
			Assert.That(scroll.ContentHeight, Is.LessThan(scroll.Bounds.Height));
			var contentHeight = scroll.ContentHeight;
			scroll.Layout.AdjustChildren();
			scroll.Layout.AdjustChildren();
			Assert.That(scroll.Children[0].Bounds.Y, Is.EqualTo(scroll.Children[1].Bounds.Y));
			Assert.That(scroll.ContentHeight, Is.EqualTo(contentHeight));
		}

	}
}
