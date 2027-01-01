using OpenRA.Traits;

using NUnit.Framework;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class MapEdgeShroudTest
	{
		[Test]
		public void OutsideMapDoesNotPaintBlackFringeOverExploredEdgeCell()
		{
			var visible = Shroud.CellVisibility.Explored | Shroud.CellVisibility.Visible;
			Assert.That(ShroudRenderer.ResolveMapEdgeNeighbor(false, Shroud.CellVisibility.Hidden, visible), Is.EqualTo(visible));
		}

		[Test]
		public void RealUnexploredNeighborStillProducesShroud()
		{
			Assert.That(ShroudRenderer.ResolveMapEdgeNeighbor(true, Shroud.CellVisibility.Hidden,
				Shroud.CellVisibility.Explored | Shroud.CellVisibility.Visible), Is.EqualTo(Shroud.CellVisibility.Hidden));
		}

		[Test]
		public void FoggedEdgeDoesNotGainVisibility()
		{
			Assert.That(ShroudRenderer.ResolveMapEdgeNeighbor(false, Shroud.CellVisibility.Hidden,
				Shroud.CellVisibility.Explored), Is.EqualTo(Shroud.CellVisibility.Explored));
		}
	}
}
