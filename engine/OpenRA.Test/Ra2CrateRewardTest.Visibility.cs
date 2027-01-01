using System.Linq;
using NUnit.Framework;
using OpenRA.Traits;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Test
{
	public partial class Ra2CrateRewardTest
	{
		static readonly Shroud.CellVisibility ClearView = Shroud.CellVisibility.Explored | Shroud.CellVisibility.Visible;

		[Test, Property("classic-visibility", "true")]
		public void ClassicExplorationRemainsVisibleAfterScoutLeavesDespiteSavedFogOption()
		{
			var shroud = owner.Shroud;
			var cell = new PPos(4, 4);
			Assert.That(shroud.GetVisibility(cell).HasFlag(Shroud.CellVisibility.Explored), Is.False);
			var enemy = Create("collector", new CPos(4, 4), world.Players.Single(p => p.InternalName == "Enemy"));
			var visibility = new HiddenUnderFog(new HiddenUnderFogInfo());
			Assert.That(visibility.IsVisible(enemy, owner), Is.False);
			var scout = new object();
			shroud.AddSource(scout, Shroud.SourceType.Visibility, new[] { cell }); Tick(1);
			Assert.That(shroud.GetVisibility(cell), Is.EqualTo(ClearView));
			shroud.RemoveSource(scout); Tick(50);
			Assert.That(shroud.FogEnabled, Is.False, "Persisted fog=True must not override locked classic rules.");
			Assert.That(shroud.GetVisibility(cell), Is.EqualTo(ClearView));
			Assert.That(visibility.IsVisible(enemy, owner), Is.True, "Enemy units on explored terrain stay visible.");
			Assert.That(shroud.IsExplored(new PPos(15, 9)), Is.False, "Unscouted terrain must remain hidden.");
		}

		[Test, Property("classic-visibility", "true")]
		public void ClassicRevealCratePermanentlyClearsFogButNotEnemyExploration()
		{
			Action(Create("crate", mine), "Ra2RevealMapCrateAction").Activate(Create("collector", mine)); Tick(50);
			foreach (var cell in world.Map.ProjectedCells.Where(world.Map.Contains))
				Assert.That(owner.Shroud.GetVisibility(cell), Is.EqualTo(ClearView), cell.ToString());
			Assert.That(world.Players.Single(p => p.InternalName == "Enemy").Shroud.IsExplored(new PPos(4, 4)), Is.False);
		}

		[Test, Property("classic-visibility", "true")]
		public void ClassicSatelliteStaysClearAfterPowerLossAndDestruction()
		{
			var satellite = Create("visibility-satellite", new CPos(2, 2)); Tick(2);
			var cell = new PPos(15, 9);
			Assert.That(owner.Shroud.GetVisibility(cell), Is.EqualTo(ClearView));
			var powerLoss = satellite.GrantCondition("lowpower"); Tick(2);
			Assert.That(owner.Shroud.GetVisibility(cell), Is.EqualTo(ClearView));
			satellite.RevokeCondition(powerLoss); Tick(2);
			satellite.Dispose(); Tick(2);
			Assert.That(owner.Shroud.GetVisibility(cell), Is.EqualTo(ClearView));
		}

		[Test, Property("classic-visibility", "true")]
		public void ClassicGapStillHidesRevealedTerrainAndClearsWhenRemoved()
		{
			var shroud = owner.Shroud;
			var cell = new PPos(4, 4);
			shroud.ExploreAll(); Tick(1);
			var enemy = Create("collector", new CPos(4, 4), world.Players.Single(p => p.InternalName == "Enemy"));
			var visibility = new HiddenUnderFog(new HiddenUnderFogInfo());
			Assert.That(visibility.IsVisible(enemy, owner), Is.True);
			var gap = new object();
			shroud.AddSource(gap, Shroud.SourceType.Shroud, new[] { cell }); Tick(1);
			Assert.That(shroud.IsExplored(cell), Is.False);
			Assert.That(visibility.IsVisible(enemy, owner), Is.False);
			Assert.That(shroud.GetVisibility(cell).HasFlag(Shroud.CellVisibility.Explored), Is.False);
			var satellite = Create("visibility-satellite", new CPos(2, 2)); Tick(2);
			Assert.That(shroud.IsExplored(cell), Is.False, "Satellite must not penetrate active gap shroud.");
			shroud.RemoveSource(gap); Tick(1);
			Assert.That(visibility.IsVisible(enemy, owner), Is.True);
			Assert.That(shroud.GetVisibility(cell), Is.EqualTo(ClearView));
		}
	}
}
