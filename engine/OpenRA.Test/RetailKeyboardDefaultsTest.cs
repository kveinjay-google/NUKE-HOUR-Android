using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Widgets.Logic.Ingame;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailKeyboardDefaultsTest
	{
		[TestCase(true, 12, 0, true)]
		[TestCase(true, 0, 12, true)]
		[TestCase(false, 12, 0, false)]
		[TestCase(false, 12, 12, true)]
		public void RetailSelectAllUsesMapOnFirstPressWhileOtherModsRetainScreenFirst(
			bool retail, int screenCount, int selectedCount, bool expected)
		{
			var method = typeof(SelectAllUnitsHotkeyLogic).GetMethod("ShouldSelectAcrossMap",
				BindingFlags.NonPublic | BindingFlags.Static);
			Assert.That(method, Is.Not.Null);
			Assert.That(method.Invoke(null, new object[] { retail, screenCount, selectedCount }), Is.EqualTo(expected));
		}

		[TestCase(false, false)]
		[TestCase(true, false)]
		[TestCase(false, true)]
		public void RetailUnitsKeyboardTabCombinesLandAirAndSeaAcrossLayouts(bool phone, bool consolidated)
		{
			Assert.That(IosProductionCategoryPolicy.KeyboardSourceGroups("Vehicle", phone, consolidated, true),
				Is.EqualTo(new[] { "Vehicle", "Aircraft", "Ship" }));
			Assert.That(IosProductionCategoryPolicy.KeyboardSourceGroups("Infantry", phone, consolidated, true),
				Is.EqualTo(new[] { "Infantry" }));
		}

		[Test]
		public void OtherModsAndSixCategoryMouseTabsRetainSeparateGroups()
		{
			Assert.That(IosProductionCategoryPolicy.KeyboardSourceGroups("Vehicle", false, false, false),
				Is.EqualTo(new[] { "Vehicle" }));
			Assert.That(IosProductionCategoryPolicy.SourceGroups("Vehicle", false, false),
				Is.EqualTo(new[] { "Vehicle" }));
		}

		[Test]
		public void ModOverrideReplacesMacCommandTeamCreationWithRetailControl()
		{
			var common = MiniYaml.FromString("ControlGroupCreate01: NUMBER_1 Ctrl\n\tPlatform:\n\t\tOSX: NUMBER_1 Meta\n", "common");
			var retail = MiniYaml.FromString("ControlGroupCreate01: NUMBER_1 Ctrl\n\tPlatform:\n\t\tOSX: NUMBER_1 Ctrl\n", "retail");
			var merged = MiniYaml.Merge(new IReadOnlyCollection<MiniYamlNode>[] { common, retail }).Single();
			var mac = merged.Value.NodeWithKey("Platform").Value.NodeWithKey("OSX").Value.Value;
			Assert.That(Hotkey.TryParse(mac, out var key), Is.True);
			Assert.That(key.Key, Is.EqualTo(Keycode.NUMBER_1));
			Assert.That(key.Modifiers, Is.EqualTo(Modifiers.Ctrl));
		}
	}
}
