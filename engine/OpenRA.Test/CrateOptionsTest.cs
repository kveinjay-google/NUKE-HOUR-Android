using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Network;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class CrateOptionsTest
	{
		[TestCase("off", 0)]
		[TestCase("slow", 6000)]
		[TestCase("normal", 3000)]
		[TestCase("fast", 1500)]
		[TestCase("very-fast", 750)]
		[TestCase("invalid", 3000)]
		public void CrateRateUsesBoundedMatchOptions(string value, int expected)
		{
			Assert.That(Ra2CrateRules.Interval(3000, value), Is.EqualTo(expected));
		}

		[Test]
		public void CrateRewardsDefaultToAllAndCanBeIndependentlyDisabled()
		{
			var settings = new Session.Global();
			var rules = new Ra2CrateRules(settings);
			Assert.That(Ra2CrateRules.RewardTypes.All(rules.AllowsReward), Is.True);
			settings.LobbyOptions["crate-reward-cash"] = new Session.LobbyOptionState { Value = "False" };
			rules = new Ra2CrateRules(settings);
			Assert.That(rules.AllowsReward("cash"), Is.False);
			Assert.That(rules.AllowsReward("unit"), Is.True);
		}

		[Test]
		public void RewardGridGroupsEverySimulationRewardButNotOtherOptions()
		{
			Assert.That(Ra2CrateRules.RewardTypes.Select(t => "crate-reward-" + t)
				.All(LobbyCrateRewardPicker.IsReward), Is.True);
			foreach (var id in new[] { "crates", "crate-rate", "crate-reward-picker", "crate-reward-mod-extension" })
				Assert.That(LobbyCrateRewardPicker.IsReward(id), Is.False, id);
		}

		[TestCase(844, 390, true)]
		[TestCase(568, 320, true)]
		[TestCase(1180, 820, true)]
		[TestCase(1440, 900, false)]
		public void RewardGridReservesThreeVisibleRowsAndScrollSpaceForAllRewards(int width, int height, bool touch)
		{
			var screen = new IosScreenSnapshot(new Size(width, height), new Size(width, height), default);
			var layout = new LobbyOptionPickerLayout(screen, Ra2CrateRules.RewardTypes.Length, touch);
			Assert.That(layout.Columns, Is.EqualTo(2));
			var rows = (Ra2CrateRules.RewardTypes.Length + layout.Columns - 1) / layout.Columns;
			Assert.That(layout.ContentHeight, Is.EqualTo(rows * (layout.CellHeight + layout.Gap) + layout.Gap));
			Assert.That(layout.Height, Is.EqualTo(3 * layout.CellHeight + 4 * layout.Gap));
			Assert.That(layout.ContentHeight, Is.GreaterThan(layout.Height));
			Assert.That(layout.Scrollbar, Is.GreaterThan(0));
			Assert.That(layout.Columns * (layout.CellWidth + layout.Gap) + layout.Gap + layout.Scrollbar,
				Is.LessThanOrEqualTo(layout.Width));
			Assert.That(layout.Width, Is.LessThan(screen.SafeBounds.Width));
			Assert.That(layout.Height, Is.LessThan(screen.SafeBounds.Height));
			Assert.That(layout.CellHeight, Is.GreaterThanOrEqualTo(screen.LogicalPoints(44)));
		}

		[Test]
		public void PurchaseSwitchDoesNotDisableNaturalCrates()
		{
			var settings = new Session.Global();
			settings.LobbyOptions["crate-purchase"] = new Session.LobbyOptionState { Value = "False" };
			var rules = new Ra2CrateRules(settings);
			Assert.That(rules.CanPurchase, Is.False);
			Assert.That(rules.ModifySpawnInterval(3000), Is.EqualTo(3000));
			settings.LobbyOptions["crate-purchase"].Value = "True";
			settings.LobbyOptions["crate-rate"] = new Session.LobbyOptionState { Value = "off" };
			rules = new Ra2CrateRules(settings);
			Assert.That(rules.CanPurchase, Is.True);
			Assert.That(rules.ModifySpawnInterval(3000), Is.Zero);
		}

		[Test]
		public void CratePurchaseIsOptionalWithoutChangingExistingLayouts()
		{
			Assert.That(CommandBarCatalog.AllIds, Does.Contain("BUY_CRATE"));
			Assert.That(CommandBarCatalog.Get("BUY_CRATE").DefaultVisible, Is.False);
			Assert.That(CustomCommandBarWidget.TouchIconCollectionFor("BUY_CRATE", "yuri"), Is.EqualTo("commandbar-round-yuri"));
		}
	}
}
