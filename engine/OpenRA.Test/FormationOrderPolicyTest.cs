// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, which is free software. It is made
// available to you under the terms of the GNU General Public License
// as published by the Free Software Foundation, either version 3 of
// the License, or (at your option) any later version.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class FormationOrderPolicyTest
	{
		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		[TestCase(3)]
		[TestCase(4)]
		[TestCase(5)]
		[TestCase(9)]
		public void CreatesCompactUniqueDeterministicOffsets(int count)
		{
			var first = FormationOrderPolicy.CreateOffsets(count);
			var second = FormationOrderPolicy.CreateOffsets(count);

			Assert.That(first, Has.Count.EqualTo(count));
			Assert.That(first.Distinct().Count(), Is.EqualTo(count));
			Assert.That(second, Is.EqualTo(first));

			if (count == 0)
				return;

			var width = first.Max(offset => offset.X) - first.Min(offset => offset.X) + 1;
			var height = first.Max(offset => offset.Y) - first.Min(offset => offset.Y) + 1;
			Assert.That(System.Math.Abs(width - height), Is.LessThanOrEqualTo(1));
			Assert.That(first.Min(offset => offset.LengthSquared), Is.EqualTo(0));
		}

		[Test]
		public void AssignsNearestUniqueLegalCellsInStableUnitOrder()
		{
			var units = new[]
			{
				new TestUnit(30, new CPos(12, 10)),
				new TestUnit(10, new CPos(8, 10)),
				new TestUnit(20, new CPos(10, 10)),
			};

			var blocked = new HashSet<CPos> { new(10, 10) };
			var assignments = FormationOrderPolicy.Assign(
				units,
				unit => unit.Id,
				unit => unit.Cell,
				new CPos(10, 10),
				(_, cell) => !blocked.Contains(cell),
				searchRadius: 2);

			Assert.That(assignments.Select(assignment => assignment.Unit.Id), Is.EqualTo(new uint[] { 10, 20, 30 }));
			Assert.That(assignments.Select(assignment => assignment.Cell).Distinct().Count(), Is.EqualTo(3));
			Assert.That(assignments.All(assignment => !blocked.Contains(assignment.Cell)), Is.True);
			Assert.That(assignments, Is.EqualTo(FormationOrderPolicy.Assign(
				units,
				unit => unit.Id,
				unit => unit.Cell,
				new CPos(10, 10),
				(_, cell) => !blocked.Contains(cell),
				searchRadius: 2)));
		}

		[Test]
		public void ColumnUsesDistinctForwardCellsAndSendsLeadUnitDeepest()
		{
			var units = new[]
			{
				new TestUnit(1, new CPos(2, 10)),
				new TestUnit(2, new CPos(4, 10)),
				new TestUnit(3, new CPos(6, 10)),
			};

			var assignments = FormationOrderPolicy.AssignMove(
				units, unit => unit.Id, unit => unit.Cell, new CPos(10, 10),
				(_, cell) => cell.Y == 10);

			Assert.That(assignments.Select(a => a.Unit.Id), Is.EqualTo(new uint[] { 3, 2, 1 }));
			Assert.That(assignments.Select(a => a.Cell), Is.EqualTo(new[] { new CPos(12, 10), new CPos(11, 10), new CPos(10, 10) }));
		}

		[Test]
		public void TwoLaneExitUsesBothLanesAndSkipsUnreachableCells()
		{
			var units = Enumerable.Range(1, 6)
				.Select(id => new TestUnit((uint)id, new CPos(id, 10))).ToArray();
			var target = new CPos(10, 10);
			var assignments = FormationOrderPolicy.AssignMove(units, unit => unit.Id, unit => unit.Cell,
				target, (_, cell) => (cell.Y == 10 || cell.Y == 11) && cell != new CPos(11, 10));

			Assert.That(assignments, Has.Count.EqualTo(units.Length));
			Assert.That(assignments.Select(a => a.Cell).Distinct().Count(), Is.EqualTo(units.Length));
			Assert.That(assignments.Any(a => a.Cell.Y == 11), Is.True);
			Assert.That(assignments.All(a => a.Cell.X >= target.X && a.Cell != new CPos(11, 10)), Is.True);
			Assert.That(FormationOrderPolicy.AssignMove(units.Reverse(), unit => unit.Id, unit => unit.Cell,
				target, (_, cell) => (cell.Y == 10 || cell.Y == 11) && cell != new CPos(11, 10)), Is.EqualTo(assignments));
		}

		[Test]
		public void OmitsUnitWhenNoLegalDestinationExists()
		{
			var unit = new TestUnit(1, new CPos(4, 4));
			var assignments = FormationOrderPolicy.Assign(
				new[] { unit },
				candidate => candidate.Id,
				candidate => candidate.Cell,
				unit.Cell,
				(_, _) => false,
				searchRadius: 1);

			Assert.That(assignments, Is.Empty);
		}

		[Test]
		public void ScatterAndFormUpAlternateOnlyAfterSuccessfulCommands()
		{
			var state = ScatterFormUpState.Scatter;
			state = ScatterFormUpTogglePolicy.Next(state, commandIssued: false);
			Assert.That(state, Is.EqualTo(ScatterFormUpState.Scatter));

			state = ScatterFormUpTogglePolicy.Next(state, commandIssued: true);
			Assert.That(state, Is.EqualTo(ScatterFormUpState.FormUp));

			state = ScatterFormUpTogglePolicy.Next(state, commandIssued: true);
			Assert.That(state, Is.EqualTo(ScatterFormUpState.Scatter));
		}

		[Test]
		public void DynamicButtonIconNameSurvivesFactionSkinRebind()
		{
			var formUp = false;
			var button = (ButtonWidget)FormatterServices.GetUninitializedObject(typeof(ButtonWidget));
			typeof(Widget).GetField(nameof(Widget.Children))!.SetValue(button, new List<Widget>());
			var icon = new ImageWidget { Id = "ICON", ImageName = "scatter" };
			button.AddChild(icon);

			WidgetUtils.BindButtonIcon(button, () => formUp ? "form-up" : "scatter");
			Assert.That(icon.GetImageName(), Is.EqualTo("scatter"));

			formUp = true;
			WidgetUtils.BindButtonIcon(button);
			Assert.That(icon.GetImageName(), Is.EqualTo("form-up"),
				"Refreshing the faction icon collection must not replace the dynamic Scatter/Form Up provider.");
		}

		[Test]
		public void MatchesOriginalAssignmentsOnMixedTerrainAndTiedRanks()
		{
			var random = new Random(731911);
			for (var sample = 0; sample < 64; sample++)
			{
				var layer = (byte)(sample % 3);
				var target = sample % 8 == 0
					? new CPos(2046, -2047, layer)
					: new CPos(random.Next(-8, 9), random.Next(-8, 9), layer);
				var count = sample < 2 ? sample : random.Next(2, 53);
				var units = Enumerable.Range(1, count)
					.Select(id => new TestUnit((uint)id, new CPos(random.Next(-6, 7), random.Next(-6, 7), layer)))
					.OrderBy(_ => random.Next()).ToArray();
				bool Legal(TestUnit u, CPos c) => (sample % 5) switch
				{
					0 => true,
					1 => false,
					2 => c.Y == target.Y || c.Y == target.Y - 1,
					3 => u.Id % 4 != 0 && ((c.X + c.Y + (int)u.Id) & 3) != 1,
					_ => (c.X - (int)u.Id) % 5 == 0 && c.Y % 2 == 0,
				};

				var radius = sample % 6 - 1;
				Assert.That(FormationOrderPolicy.Assign(units, u => u.Id, u => u.Cell, target, Legal, radius),
					Is.EqualTo(ReferenceAssign(units, u => u.Id, u => u.Cell, target, Legal, radius)), $"Form up {sample}");
				Assert.That(FormationOrderPolicy.AssignMove(units, u => u.Id, u => u.Cell, target, Legal),
					Is.EqualTo(ReferenceAssignMove(units, u => u.Id, u => u.Cell, target, Legal)), $"Move {sample}");
			}
		}

		[Test]
		public void EqualDepthAndLateralTiesPreserveCellAndActorOrder()
		{
			var units = new[] { new TestUnit(2, CPos.Zero), new TestUnit(1, CPos.Zero) };
			Assert.That(FormationOrderPolicy.AssignMove(units, u => u.Id, u => u.Cell, CPos.Zero, (_, _) => true), Is.Empty);
			var result = FormationOrderPolicy.AssignMove(units, u => u.Id, u => u.Cell, new CPos(10, 0),
				(_, c) => c.X == 10 && Math.Abs(c.Y) == 1);
			Assert.That(result.Select(a => a.Unit.Id), Is.EqualTo(new uint[] { 1, 2 }));
			Assert.That(result.Select(a => a.Cell.Y), Is.EqualTo(new[] { -1, 1 }));
		}

		[TestCase(false, 600)]
		[TestCase(true, 600)]
		[TestCase(true, 2000)]
		public void LargeGroupRetainsOriginalDestinationsWithFewerLegalityChecks(bool move, int count)
		{
			var units = Enumerable.Range(0, count)
				.Select(i => new TestUnit((uint)i + 1, new CPos(i % 30, i / 30))).ToArray();
			var target = move ? new CPos(200, (int)units.Average(u => u.Cell.Y)) : new CPos(15, 10);
			var checks = 0;
			bool Legal(TestUnit unit, CPos cell)
			{
				checks++;
				return true;
			}

			IReadOnlyList<FormationAssignment<TestUnit>> Run(bool reference) => move
				? reference ? ReferenceAssignMove(units, u => u.Id, u => u.Cell, target, Legal)
					: FormationOrderPolicy.AssignMove(units, u => u.Id, u => u.Cell, target, Legal)
				: reference ? ReferenceAssign(units, u => u.Id, u => u.Cell, target, Legal)
					: FormationOrderPolicy.Assign(units, u => u.Id, u => u.Cell, target, Legal);

			var timer = Stopwatch.StartNew();
			var expected = Run(true);
			var beforeMs = timer.Elapsed.TotalMilliseconds;
			var before = checks;
			checks = 0;
			timer.Restart();
			var actual = Run(false);
			timer.Stop();
			TestContext.Progress.WriteLine($"move={move} units={count} assigned={actual.Count}, " +
				$"checks {before} -> {checks}, elapsed {beforeMs:F3} -> {timer.Elapsed.TotalMilliseconds:F3} ms");
			Assert.That(actual, Is.EqualTo(expected));
			Assert.That(actual, Has.Count.EqualTo(move ? Math.Min(25 * 49, count) : count));
			Assert.That(checks, Is.LessThan(before / 8));
		}

		// Frozen reference for the previous candidate ranking. Time is diagnostic only.
		static IReadOnlyList<FormationAssignment<T>> ReferenceAssign<T>(
			IEnumerable<T> units,
			Func<T, uint> stableId,
			Func<T, CPos> currentCell,
			CPos center,
			Func<T, CPos, bool> canUseCell,
			int searchRadius = 4)
		{
			var orderedUnits = units.OrderBy(stableId).ToArray();
			if (orderedUnits.Length == 0)
				return Array.Empty<FormationAssignment<T>>();

			searchRadius = Math.Max(0, searchRadius);
			var ideals = FormationOrderPolicy.CreateOffsets(orderedUnits.Length).Select(offset => center + offset).ToArray();
			var candidateCells = ideals
				.SelectMany((ideal, idealIndex) => SearchOffsets(searchRadius)
					.Select(delta => (Cell: ideal + delta, IdealIndex: idealIndex, DisplacementSquared: delta.LengthSquared)))
				.GroupBy(candidate => candidate.Cell)
				.Select(group => group
					.OrderBy(candidate => candidate.DisplacementSquared)
					.ThenBy(candidate => candidate.IdealIndex)
					.First())
				.ToArray();

			var usedCells = new HashSet<CPos>();
			var assignments = new List<FormationAssignment<T>>(orderedUnits.Length);
			foreach (var unit in orderedUnits)
			{
				var source = currentCell(unit);
				var target = candidateCells
					.Where(candidate => !usedCells.Contains(candidate.Cell) && canUseCell(unit, candidate.Cell))
					.OrderBy(candidate => (candidate.Cell - source).LengthSquared)
					.ThenBy(candidate => candidate.DisplacementSquared)
					.ThenBy(candidate => candidate.IdealIndex)
					.ThenBy(candidate => candidate.Cell.Y)
					.ThenBy(candidate => candidate.Cell.X)
					.Select(candidate => (CPos?)candidate.Cell)
					.FirstOrDefault();

				if (!target.HasValue)
					continue;

				usedCells.Add(target.Value);
				assignments.Add(new FormationAssignment<T>(unit, target.Value));
			}

			return assignments;
		}

		static IReadOnlyList<FormationAssignment<T>> ReferenceAssignMove<T>(
			IEnumerable<T> units, Func<T, uint> stableId, Func<T, CPos> currentCell,
			CPos destination, Func<T, CPos, bool> canUseCell)
		{
			var group = units.OrderBy(stableId).ToArray();
			if (group.Length < 2)
				return Array.Empty<FormationAssignment<T>>();

			var center = new CPos((int)group.Average(u => currentCell(u).X),
				(int)group.Average(u => currentCell(u).Y), destination.Layer);
			var forward = destination - center;
			if (forward == CVec.Zero)
				return Array.Empty<FormationAssignment<T>>();

			int Depth(CVec offset) => offset.X * forward.X + offset.Y * forward.Y;
			int Lateral(CVec offset) => offset.X * forward.Y - offset.Y * forward.X;

			var radius = Math.Min(24, Math.Max(4, group.Length));
			var cells = SearchOffsets(radius)
				.Where(offset => Depth(offset) >= 0)
				.OrderBy(offset => offset.LengthSquared)
				.ThenByDescending(Depth)
				.ThenBy(offset => offset.Y)
				.ThenBy(offset => offset.X)
				.Select(offset => destination + offset)
				.Where(cell => group.Any(unit => canUseCell(unit, cell)))
				.Take(group.Length)
				.ToList();

			var assignments = new List<FormationAssignment<T>>(group.Length);
			foreach (var unit in group.OrderByDescending(u => Depth(currentCell(u) - center)))
			{
				var source = currentCell(unit);
				var cell = cells.Where(c => canUseCell(unit, c))
					.OrderByDescending(c => Depth(c - destination))
					.ThenBy(c => Math.Abs(Lateral(c - source)))
					.Select(c => (CPos?)c)
					.FirstOrDefault();
				if (!cell.HasValue)
					continue;

				cells.Remove(cell.Value);
				assignments.Add(new FormationAssignment<T>(unit, cell.Value));
			}

			return assignments;
		}

		static IEnumerable<CVec> SearchOffsets(int radius)
		{
			for (var y = -radius; y <= radius; y++)
			{
				for (var x = -radius; x <= radius; x++)
					yield return new CVec(x, y);
			}
		}

		sealed class TestUnit
		{
			public readonly uint Id;
			public readonly CPos Cell;

			public TestUnit(uint id, CPos cell)
			{
				Id = id;
				Cell = cell;
			}
		}
	}
}
