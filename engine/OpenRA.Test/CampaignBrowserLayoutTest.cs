using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class CampaignBrowserLayoutTest
	{
		[TestCase("campaign-allied-title", "allies")]
		[TestCase("campaign-yr-allied-title", "allies")]
		[TestCase("campaign-yr-soviet-title", "soviets")]
		[TestCase("campaign-yuri-title", "yuri")]
		[TestCase("Missions", "")]
		public void FactionTabsPreserveExpansionAndCustomGroups(string group, string faction)
			=> Assert.That(MissionBrowserLogic.CampaignFactionForGroup(group), Is.EqualTo(faction));

		[TestCase("allied-01", "Missions", "", "allies")]
		[TestCase("soviet-12", "Missions", "", "soviets")]
		[TestCase("yr-allied-07", "Missions", "", "allies")]
		[TestCase("yr-soviet-03", "Missions", "", "soviets")]
		[TestCase("custom", "Missions", "yuri", "yuri")]
		[TestCase("custom", "Missions", "germany", "allies")]
		[TestCase("custom", "Missions", "russia", "soviets")]
		[TestCase("custom", "Missions", "", "")]
		[TestCase("custom", "Yuri's Revenge Allied Campaign", "", "allies")]
		public void LooseImportedMissionsUseTheirOwnIdentity(string id, string group, string playerFaction, string expected)
		{
			var resolver = typeof(MissionBrowserLogic).GetMethod("ResolveCampaignFaction");
			Assert.That(resolver, Is.Not.Null);
			Assert.That(resolver.Invoke(null, new object[] { id, group, new[] { playerFaction } }), Is.EqualTo(expected));
		}

		[Test]
		public void BriefingParagraphsHaveExactlyTwoCharacterFirstLineIndent()
			=> Assert.That(MissionBrowserLogic.IndentCampaignParagraphs(" 第一段\n第二段\n\n第三段"),
				Is.EqualTo("\u3000\u3000第一段\n\u3000\u3000第二段\n\n\u3000\u3000第三段"));

		[Test]
		public void MissionNumberAppearsInSharedTitleFormatter()
		{
			var method = typeof(CampaignBrowserLayout).GetMethod("NumberedTitle");
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { 1, "孤独守卫" }), Is.EqualTo("01 孤独守卫"));
			Assert.That(method.Invoke(null, new object[] { 12, "Polar Storm" }), Is.EqualTo("12 Polar Storm"));
			Assert.That(method.Invoke(null, new object[] { 0, "Custom" }), Is.EqualTo("Custom"));
		}
		[TestCase("Hail to the Chief")]
		[TestCase("The Fox and the Hound")]
		[TestCase("尤里超时空防御战")]
		public void MissionTitlesRefitAfterResizeWithoutLosingTheirOriginalText(string title)
		{
			var width = 136;
			var getText = CampaignBrowserLayout.CreateTitleGetter(() => title, () => width, value => value.Length * 20);
			Assert.That(getText().Length * 20, Is.LessThanOrEqualTo(width));
			Assert.That(getText(), Is.Not.EqualTo(title));
			width = 600;
			Assert.That(getText(), Is.EqualTo(title));
			width = 80;
			Assert.That(getText().Length * 20, Is.LessThanOrEqualTo(width));
		}

		[Test]
		public void MissionStatusIsPlacedAfterTheVisibleTitleWithoutOverlap()
		{
			var bounds = CampaignBrowserLayout.MissionRowTextBounds(
				rowWidth: 320, rowHeight: 64, gap: 12, statusWidth: 48, measuredTitleWidth: 180);
			Assert.That(bounds.Status.X, Is.GreaterThanOrEqualTo(bounds.Title.Right + 12));
			Assert.That(bounds.Status.Right, Is.LessThanOrEqualTo(320 - 12));
			Assert.That(bounds.Title.Width, Is.EqualTo(180));
		}

		[Test]
		public void LongMissionTitleReservesSpaceForLocalizedStatus()
		{
			var bounds = CampaignBrowserLayout.MissionRowTextBounds(
				rowWidth: 240, rowHeight: 64, gap: 10, statusWidth: 60, measuredTitleWidth: 400);
			Assert.That(bounds.Status.X, Is.GreaterThanOrEqualTo(bounds.Title.Right + 10));
			Assert.That(bounds.Status.Right, Is.LessThanOrEqualTo(230));
			Assert.That(bounds.Title.Width, Is.EqualTo(150));
		}

		[TestCase(956, 440)]
		[TestCase(1180, 820)]
		[TestCase(1440, 900)]
		public void ExpandedIntelligenceUsesFullContentWidthWithInsetText(int width, int height)
		{
			var snapshot = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var layout = new CampaignBrowserLayout(snapshot, expanded: true);
			Assert.That(layout.Info.X, Is.EqualTo(layout.Content.X));
			Assert.That(layout.Info.Width, Is.EqualTo(layout.Content.Width));
			Assert.That(layout.Intel.Width, Is.EqualTo(layout.Info.Width - 2 * layout.Gap));
			Assert.That(layout.Info.Bottom, Is.LessThan(layout.Back.Y));
		}

		[TestCase(1440, 900)]
		[TestCase(1024, 768)]
		[TestCase(1180, 820)]
		[TestCase(852, 393)]
		[TestCase(812, 375)]
		public void CampaignModulesStaySeparatedWithinTheFrame(int width, int height)
		{
			var snapshot = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var layout = new CampaignBrowserLayout(snapshot);
			var frame = MultiplayerScreenLayout.ContentBounds(snapshot);
			Assert.That(layout.Summary.Width, Is.EqualTo(layout.List.Width));
			Assert.That(layout.Summary.Width, Is.EqualTo(layout.Info.Width));
			Assert.That(layout.Summary.Height, Is.EqualTo(layout.List.Height));
			Assert.That(layout.Summary.Height, Is.EqualTo(layout.Info.Height));
			Assert.That(layout.Summary.Y, Is.EqualTo(layout.Info.Y));
			Assert.That(layout.Content.X, Is.GreaterThanOrEqualTo(frame.X + snapshot.LogicalPoints(12)));
			Assert.That(layout.Back.Bottom, Is.LessThanOrEqualTo(frame.Bottom - snapshot.LogicalPoints(12)));
			Assert.That(System.Math.Abs(layout.List.Width - layout.Info.Width), Is.LessThanOrEqualTo(1));
			Assert.That(layout.Factions.Y, Is.EqualTo(layout.Summary.Y));
			Assert.That(layout.List.Right, Is.LessThan(layout.Info.X));
			Assert.That(layout.List.Bottom, Is.LessThan(layout.Start.Y));
			Assert.That(layout.Start.Bottom, Is.LessThanOrEqualTo(layout.Content.Bottom));
			Assert.That(layout.Back.Right, Is.LessThanOrEqualTo(layout.Content.Right));
			Assert.That(layout.Start.Height, Is.GreaterThanOrEqualTo(48));
			Assert.That(layout.List.Right + layout.Gap, Is.EqualTo(layout.Summary.X));
			Assert.That(layout.Summary.Right + layout.Gap, Is.EqualTo(layout.Info.X));
			Assert.That(layout.Summary.Y, Is.EqualTo(layout.List.Y));
			Assert.That(layout.Intel.Y, Is.EqualTo(layout.Gap));
			Assert.That(layout.Intel.Height, Is.EqualTo(layout.Info.Height - 2 * layout.Gap));
			Assert.That(layout.Map.Width, Is.EqualTo(layout.Summary.Width - 2 * layout.Gap));
			Assert.That(layout.Map.Y, Is.EqualTo(layout.Gap));
			Assert.That(layout.Map.Height, Is.EqualTo(layout.Summary.Height - 2 * layout.Gap));
			Assert.That(layout.RowHeight, Is.GreaterThanOrEqualTo(48));
		}
	}
}
