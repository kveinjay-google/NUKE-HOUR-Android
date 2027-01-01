using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class ChronosphereInfantryRulesTest
	{
		Dictionary<string, MiniYaml> rules;
		[OneTimeSetUp]
		public void LoadMergedRules()
		{
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root.FullName, "mods", "ra2", "mod.yaml")))
				root = root.Parent;
			Assert.That(root, Is.Not.Null);
			var manifest = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/mod.yaml"));
			var sources = manifest.Single(n => n.Key == "Rules").Value.Nodes.Select(n =>
				MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2", n.Key.Substring(4))));
			rules = MiniYaml.Merge(sources).ToDictionary(n => n.Key, n => n.Value);
		}

		ChronoshiftableWithSpriteEffectInfo Info(string actor) => FieldLoader.Load<ChronoshiftableWithSpriteEffectInfo>(rules[actor].NodeWithKey("ChronoshiftableWithSpriteEffect").Value);

		[TestCase("cleg")]
		[TestCase("civan")]
		[TestCase("ccomand")]
		public void ChronoInfantrySurvivePermanentChronosphereTransport(string actor)
		{
			var info = Info(actor);
			Assert.That(info.ExplodeInstead, Is.False, actor);
			Assert.That(info.ReturnToOrigin, Is.False, actor);
			Assert.That(info.Image, Is.EqualTo("chrono"));
			Assert.That(info.WarpInSequence, Is.EqualTo("warpin"));
			Assert.That(info.WarpOutSequence, Is.EqualTo("warpout"));
			Assert.That(info.ChronoshiftSound, Is.EqualTo("schrmov.wav"));
			Assert.That(rules[actor].Nodes.Any(n => n.Key == "PortableChrono"), Is.True);
		}

		[TestCase("e1")]
		[TestCase("ivan")]
		[TestCase("ghost")]
		[TestCase("ptroop")]
		public void OrdinaryInfantryKeepOriginalChronosphereBehavior(string actor)
		{
			var info = Info(actor);
			Assert.That(info.ExplodeInstead, Is.True, actor);
			Assert.That(info.WarpInSequence, Is.Null);
			Assert.That(info.WarpOutSequence, Is.Null);
		}
	}
}
