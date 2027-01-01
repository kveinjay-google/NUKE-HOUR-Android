using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	public class ProjectedMapBoundsTest
	{
		[Test]
		public void ExclusiveBottomBoundaryDoesNotQueryOutsideTheMap()
		{
			var queried = new List<PPos>();
			var result = Map.FindCellSpaceBounds(new Rectangle(0, 0, 3, 4), p => {
				queried.Add(p); return new[] { new MPos(p.U, p.V) }; });
			Assert.That(result, Is.EqualTo((0, 4)));
			Assert.That(queried, Has.None.Matches<PPos>(p => p.V == 4));
		}
		[Test]
		public void EmptyProjectedEdgeRowsUseTheNearestVisibleCells()
		{
			var result = Map.FindCellSpaceBounds(new Rectangle(0, 0, 3, 4), p =>
				p.V is 1 or 2 ? new[] { new MPos(p.U, p.V + 5) } : Array.Empty<MPos>());
			Assert.That(result, Is.EqualTo((6, 8)));
		}
		[Test]
		public void EmptyMapRemainsInvalidRatherThanInventingTerrain()
		{
			Assert.That(Map.FindCellSpaceBounds(new Rectangle(0, 0, 3, 4), _ => Array.Empty<MPos>()),
				Is.EqualTo((int.MaxValue, int.MinValue)));
		}
	}
}
