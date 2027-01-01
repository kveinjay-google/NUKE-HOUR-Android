using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public class MapChooserSelectionTest
	{
		static Dictionary<MapClassification, MapPreview[]> Maps(string system = null, string user = null) => new()
		{
			[MapClassification.System] = system == null ? Array.Empty<MapPreview>() : new[] { Preview(system) },
			[MapClassification.User] = user == null ? Array.Empty<MapPreview>() : new[] { Preview(user) },
			[MapClassification.Remote] = Array.Empty<MapPreview>()
		};

		static MapPreview Preview(string uid) => new(null, uid, MapGridType.Rectangular, null);

		static (MapClassification Tab, string Uid) Select(Dictionary<MapClassification, MapPreview[]> maps,
			string initial, MapClassification tab)
		{
			var method = typeof(MapChooserLogic).GetMethod("ChooseVisibleSelection", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method, Is.Not.Null, "Chooser must resolve selection against its visible map pool.");
			return ((MapClassification, string))method.Invoke(null, new object[] { maps, initial, tab });
		}

		[TestCase("a", 1, "b")]
		[TestCase("b", 1, "c")]
		[TestCase("c", -1, "b")]
		[TestCase("a", -1, null)]
		[TestCase("c", 1, null)]
		[TestCase("filtered-out", 1, "a")]
		[TestCase("filtered-out", -1, "c")]
		public void SequentialNavigationUsesVisibleOrderAndStopsAtTheEnds(string selected, int direction, string expected)
		{
			var method = typeof(MapChooserLogic).GetMethod("AdjacentVisibleMap", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { new[] { "a", "b", "c" }, selected, direction }), Is.EqualTo(expected));
			Assert.That(method.Invoke(null, new object[] { Array.Empty<string>(), selected, direction }), Is.Null);
			Assert.That(method.Invoke(null, new object[] { null, selected, direction }), Is.Null);
		}

		[TestCase(null)]
		[TestCase("")]
		[TestCase("removed-map")]
		[TestCase("filtered-internal-map")]
		public void MissingOrHiddenInitialMapFallsBackToVisibleMap(string initial)
		{
			Assert.That(Select(Maps("official", "custom"), initial, MapClassification.System),
				Is.EqualTo((MapClassification.System, "official")));
		}

		[Test]
		public void EmptyPreferredTabFallsBackToPopulatedTab() =>
			Assert.That(Select(Maps(user: "custom"), "missing", MapClassification.System),
				Is.EqualTo((MapClassification.User, "custom")));

		[Test]
		public void ExistingSelectionUsesDisplayTabInsteadOfStorageClass() =>
			Assert.That(Select(Maps("imported-official", "custom"), "imported-official", MapClassification.User),
				Is.EqualTo((MapClassification.System, "imported-official")));

		[TestCase(MapClassification.System)]
		[TestCase(MapClassification.Unknown)]
		public void EmptyMapPoolStillHasAValidTabAndNoSelection(MapClassification preferred) =>
			Assert.That(Select(Maps(), "missing", preferred), Is.EqualTo((MapClassification.System, (string)null)));
	}
}
