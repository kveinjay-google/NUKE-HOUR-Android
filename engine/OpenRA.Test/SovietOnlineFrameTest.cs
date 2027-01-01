// Copyright (c) NUKE HOUR contributors. Licensed under GPL-3.0-or-later.
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SovietOnlineFrameTest
	{
		[Test]
		public void BriefingBreaksKeepPunctuationAndGraphemesTogether()
		{
			var input = "守住基地，等待支援。";
			var lines = MissionBrowserLogic.WrapCampaignText(input, 4, s => s.Length);
			Assert.That(lines, Is.EqualTo("守住基\n地，等待\n支援。"));
			Assert.That(MissionBrowserLogic.WrapCampaignText("水\n\n陆", 2, s => s.Length), Is.EqualTo("水\n\n陆"));
			Assert.That(MissionBrowserLogic.WrapCampaignText("中a\u0301文", 2, s => s.Length), Is.EqualTo("中\na\u0301\n文"));
		}

		[Test]
		public void EmptyCampaignPreservesTextAndWrapsWithoutSpaces()
		{
			var input = "没有任务。请导入战役；再试。";
			var chinese = MissionBrowserLogic.WrapEmptyCampaign(input, 6, s => s.Length, s => s);
			Assert.That(chinese, Is.EqualTo("没有任务。\n请导入战役；\n再试。"));
			Assert.That(chinese.Replace("\n", ""), Is.EqualTo(input));
			Assert.That(MissionBrowserLogic.WrapEmptyCampaign("No files. Import files.", 14, s => s.Length, s => s),
				Is.EqualTo("No files.\nImport files."));
			Assert.That(MissionBrowserLogic.WrapEmptyCampaign("暂无。", 10, s => s.Length, s => s), Is.EqualTo("暂无。"));
		}

		[Test]
		public void HeadersRemainOpaqueAndImageFreeAcrossStates()
		{
			foreach (var state in new[] { "", "-hover", "-pressed", "-disabled", "-focused",
				"-highlighted", "-highlighted-hover", "-highlighted-pressed", "-highlighted-disabled", "-highlighted-focused" })
			{
				var name = SovietOnlineLayout.Header + state;
				Assert.That(WidgetUtils.UsesStretchedMetalPanel(name), Is.True);
				Assert.That(LobbyPosterArt.SolidPanelColor(name), Is.EqualTo(Color.FromArgb(255, 23, 27, 31)));
			}

			foreach (var other in new[] { null, "", SovietOnlineLayout.Panel, SovietOnlineLayout.Card,
				SovietOnlineLayout.Primary, "lobby-metal-control", "tactical-theme-cc-mp-control" })
				Assert.That(LobbyPosterArt.SolidPanelColor(other), Is.Null);
		}

		[TestCase(295, 36)]
		[TestCase(756, 40)]
		[TestCase(919, 50)]
		[TestCase(1380, 72)]
		public void CommandTitlesLeaveTheTextAndChassisUncovered(int width, int height)
		{
			Assert.That(LobbyPosterArt.SolidPanelColor(LobbyPosterArt.SectionTitle), Is.Null);
			var span = LobbyPosterArt.TitleRuleWidth(width, height);
			Assert.That(span, Is.InRange(0, width / 4));
			Assert.That(width - 2 * span, Is.GreaterThanOrEqualTo(System.Math.Min(width, System.Math.Max(320, 9 * height))));
		}

		[Test]
		public void HeaderRemainsBehindItsLabelAfterResize()
		{
			var panel = new ContainerWidget();
			var label = new ContainerWidget { Id = "TITLE" };
			panel.AddChild(label);
			SovietOnlineLayout.Chassis(panel);
			foreach (var width in new[] { 730, 922, 730 })
			{
				SovietOnlineLayout.Plate(panel, "CONSOLE_TITLE_PLATE", new WidgetBounds(4, 6, width, 36), SovietOnlineLayout.Header);
				var header = panel.Get<BackgroundWidget>("CONSOLE_TITLE_PLATE");
				Assert.That(panel.Children, Is.EqualTo(new Widget[] { panel.Get("CONSOLE_BASE"), header, label }));
				Assert.That(header.Background, Is.EqualTo(SovietOnlineLayout.Header));
				Assert.That(header.Bounds.Width, Is.EqualTo(width));
				Assert.That(header.IgnoreMouseOver, Is.True);
			}
		}

		[TestCase(556)]
		[TestCase(560)]
		[TestCase(720)]
		[TestCase(904)]
		public void BrowserLeavesSpaceForLatencyAndLocalizedColumns(int width)
		{
			var columns = IosMultiplayerBrowserLayout.ServerColumnBounds(width, 48, soviet: true);
			Assert.That(columns[0].X, Is.Zero);
			Assert.That(columns[4].Right, Is.EqualTo(width));
			for (var i = 1; i < columns.Length; i++)
				Assert.That(columns[i].Left, Is.EqualTo(columns[i - 1].Right));

			Assert.That(columns[1].Width - 8, Is.GreaterThanOrEqualTo(68));
			Assert.That(columns[2].Width - 8, Is.GreaterThanOrEqualTo(118));
			Assert.That(columns[3].Width - 8, Is.GreaterThanOrEqualTo(102));
			Assert.That(columns[4].Width - 8, Is.GreaterThanOrEqualTo(75));
		}

		[Test]
		public void EmptyMapResultDrawsAboveListOnceAndBelowOtherControls()
		{
			var parent = new ContainerWidget();
			var result = new ContainerWidget { Id = "MAP_RESULT_COUNT", IgnoreMouseOver = false };
			var frame = new ContainerWidget { Id = "MAP_GRID_FRAME" };
			var panes = new ContainerWidget { Id = "MAP_TAB_PANES" };
			var action = new ContainerWidget { Id = "BUTTON_OK" };
			foreach (var child in new[] { result, frame, panes, action })
				parent.AddChild(child);
			MapChooserLogic.PlaceEmptyResult(parent, result);
			MapChooserLogic.PlaceEmptyResult(parent, result);
			Assert.That(parent.Children, Is.EqualTo(new Widget[] { frame, panes, result, action }));
			Assert.That(result.Parent, Is.SameAs(parent));
			Assert.That(result.IgnoreMouseOver, Is.True);
		}

		[TestCase(956, 440, 62, 21, 1)]
		[TestCase(956, 440, 62, 21, 2)]
		[TestCase(812, 375, 44, 21, 1)]
		[TestCase(951, 669, 0, 34, 1)]
		[TestCase(1180, 820, 0, 20, 1)]
		[TestCase(1440, 900, 0, 0, 1)]
		public void MultiplayerHubAndRankedControlsFitSafeArea(int width, int height, int side, int bottom, int scale)
		{
			var snapshot = new IosScreenSnapshot(new Size(width * scale, height * scale), new Size(width, height),
				new IosSafeAreaInsets(side, 0, side, bottom));
			var frame = new SovietOnlineFrame(snapshot, touch: bottom != 0);
			var safe = snapshot.SafeBounds;
			Assert.That(frame.Content.Left, Is.GreaterThanOrEqualTo(safe.Left));
			Assert.That(frame.Content.Right, Is.LessThanOrEqualTo(safe.Right));
			Assert.That(frame.Content.Top, Is.GreaterThanOrEqualTo(safe.Top));
			Assert.That(frame.Content.Bottom, Is.LessThanOrEqualTo(safe.Bottom));
			Assert.That(frame.Back.Height, Is.GreaterThanOrEqualTo(48 * scale));
			Assert.That(frame.Back.Width, Is.GreaterThanOrEqualTo(48 * scale));
			Assert.That(frame.Back.Right, Is.EqualTo(frame.Content.Width));
			Assert.That(frame.Back.Left, Is.EqualTo(frame.Heading.Right + frame.Gap));
			Assert.That(frame.Body.Top, Is.EqualTo(frame.Back.Bottom + frame.Gap));
			Assert.That(frame.Body.Bottom, Is.EqualTo(frame.Content.Height));
			var first = frame.Cell(frame.Body, 0, 2, 0, 2);
			var last = frame.Cell(frame.Body, 1, 2, 1, 2);
			Assert.That(first.Right + frame.Gap, Is.EqualTo(last.Left));
			Assert.That(first.Bottom + frame.Gap, Is.EqualTo(last.Top));
			Assert.That(last.Right, Is.EqualTo(frame.Content.Width));
			Assert.That(last.Bottom, Is.EqualTo(frame.Content.Height));
			Assert.That(first.Height, Is.GreaterThanOrEqualTo(frame.Target));
			Assert.That(frame.Footer.Height, Is.GreaterThanOrEqualTo(frame.Target));
			Assert.That(frame.Cell(frame.Footer, 2, 3).Right, Is.EqualTo(frame.Content.Width));
			Assert.That(frame.Cell(frame.Footer, 1, 3).Width, Is.GreaterThanOrEqualTo(frame.Target));
		}

		[TestCase(568, 320, 0, 0)]
		[TestCase(812, 375, 44, 21)]
		[TestCase(956, 440, 62, 21)]
		[TestCase(951, 669, 0, 34)]
		public void RegistrationAndRecoveryLeaveSpaceForErrors(int width, int height, int side, int bottom)
		{
			var size = new Size(width, height);
			var frame = new SovietOnlineFrame(new IosScreenSnapshot(size, size, new IosSafeAreaInsets(side, 0, side, bottom)), true);
			foreach (var count in new[] { 2, 3 })
			{
				var form = frame.AccountRows(count);
				Assert.That(form.First.Top, Is.GreaterThan(frame.Body.Top));
				Assert.That(form.First.Height, Is.GreaterThanOrEqualTo(frame.Target));
				Assert.That(form.Step, Is.GreaterThan(form.First.Height));
				Assert.That(form.First.Bottom + (count - 1) * form.Step, Is.LessThan(form.Status.Top));
				Assert.That(form.Status.Bottom, Is.LessThan(frame.Footer.Top));
			}
		}

		[TestCase(812, 375, 44, 21)]
		[TestCase(956, 440, 62, 21)]
		[TestCase(951, 669, 0, 34)]
		[TestCase(1180, 820, 0, 20)]
		[TestCase(1440, 900, 0, 0)]
		public void CampaignIntelligenceAndLaunchStayBelowTheMetalHeading(int width, int height, int side, int bottom)
		{
			var snapshot = new IosScreenSnapshot(new Size(width, height), new Size(width, height),
				new IosSafeAreaInsets(side, 0, side, bottom));
			var layout = new CampaignBrowserLayout(snapshot, soviet: true, touch: bottom != 0);
			Assert.That(layout.Back.Bottom + layout.Gap, Is.EqualTo(layout.Factions.Top));
			Assert.That(layout.Back.Right, Is.EqualTo(layout.Content.Right));
			Assert.That(layout.List.Right + layout.Gap, Is.EqualTo(layout.Summary.Left));
			Assert.That(layout.Summary.Right + layout.Gap, Is.EqualTo(layout.Info.Left));
			Assert.That(layout.Info.Right, Is.LessThanOrEqualTo(layout.Content.Right));
			Assert.That(layout.Info.Bottom + layout.Gap, Is.EqualTo(layout.Start.Top));
			Assert.That(layout.Start.Bottom, Is.EqualTo(layout.Content.Bottom));
			Assert.That(layout.Start.Right, Is.EqualTo(layout.Content.Right));
			Assert.That(layout.Start.Height, Is.GreaterThanOrEqualTo(48));
			var noOther = new CampaignBrowserLayout(snapshot, soviet: true, touch: bottom != 0, hasOtherMissions: false);
			Assert.That(noOther.Factions.Bottom, Is.EqualTo(layout.Content.Bottom));
			Assert.That(layout.Factions.Bottom + layout.Gap, Is.EqualTo(layout.Start.Top));
			Assert.That(noOther.List, Is.EqualTo(layout.List));
			var spacing = System.Math.Max(2, layout.Gap / 3);
			Assert.That((layout.ListHeight - layout.Heading - 2 * spacing) % (layout.RowHeight + spacing), Is.Zero);
			var expanded = new CampaignBrowserLayout(snapshot, expanded: true, soviet: true, touch: bottom != 0);
			Assert.That(expanded.Info.Width, Is.EqualTo(layout.Content.Width));
			Assert.That(expanded.Info.Bottom, Is.EqualTo(layout.Info.Bottom));
		}
	}
}
