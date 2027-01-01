using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits.Render;

namespace OpenRA.Test
{
	[TestFixture]
	public class PowerVisualStateTest
	{
		[TestCase("WithIdleOverlay@top")]
		[TestCase("WithIdleOverlay@full")]
		public void PsychicTowerAnimationStopsWithoutPowerAndResumes(string overlay)
		{
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("RA2_SOURCE_ROOT") ?? TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var tower = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/yuri-structures.yaml")).Single(n => n.Key == "yapsyt");
			var info = FieldLoader.Load<WithIdleOverlayInfo>(tower.Value.Nodes.Single(n => n.Key == overlay).Value);
			Assert.That(info.PauseOnCondition, Is.Not.Null, "The powered attack logic must also stop the visible rotation");
			Assert.That(info.PauseOnCondition.Evaluate(new Dictionary<string, int> { ["lowpower"] = 1 }), Is.True);
			Assert.That(info.PauseOnCondition.Evaluate(new Dictionary<string, int> { ["lowpower"] = 0 }), Is.False);
		}
	}
}
