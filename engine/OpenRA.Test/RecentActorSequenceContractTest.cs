using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class RecentActorSequenceContractTest
	{
		Dictionary<string, MiniYaml> rules, sequences, weapons;
		[OneTimeSetUp]
		public void LoadMergedDefinitions()
		{
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root.FullName, "mods", "ra2", "mod.yaml")))
				root = root.Parent;
			Assert.That(root, Is.Not.Null);
			var manifest = MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/mod.yaml"));
			Dictionary<string, MiniYaml> Load(string key) => MiniYaml.Merge(manifest.Single(n => n.Key == key).Value.Nodes.Select(n => MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2", n.Key.Substring(4))))).ToDictionary(n => n.Key, n => n.Value);
			rules = Load("Rules"); sequences = Load("Sequences"); weapons = Load("Weapons");
		}

		[TestCase("ivan")]
		[TestCase("bfrt")]
		[TestCase("boris")]
		[TestCase("cleg")]
		[TestCase("civan")]
		[TestCase("ccomand")]
		[TestCase("ptroop")]
		[TestCase("jumpjet")]
		[TestCase("camach")]
		[TestCase("caslab")]
		[TestCase("capowr")]
		[TestCase("camach.buildable")]
		[TestCase("caslab.buildable")]
		[TestCase("capowr.buildable")]
		[TestCase("amcv.colorpicker")]
		public void ActorCreationOverlaysExistEvenWhenTheirConditionIsInitiallyDisabled(string actor)
		{
			var rule = rules[actor];
			var sprite = rule.Nodes.Single(n => n.Key == "RenderSprites");
			var image = sprite.Value.Nodes.FirstOrDefault(n => n.Key == "Image")?.Value.Value ?? actor;
			foreach (var trait in rule.Nodes.Where(n => n.Key.Split('@')[0] == "WithIdleOverlay"))
			{
				var info = FieldLoader.Load<WithIdleOverlayInfo>(trait.Value);
				var actualImage = info.Image ?? image;
				Assert.That(sequences.ContainsKey(actualImage), Is.True, actor + ": " + actualImage);
				foreach (var sequence in new[] { info.Sequence, info.StartSequence }.Where(s => !string.IsNullOrEmpty(s)))
					Assert.That(sequences[actualImage].Nodes.Any(n => n.Key == sequence), Is.True, actor + ": " + trait.Key + " -> " + actualImage + "/" + sequence);
			}
		}



		[TestCase("IvanBomber")]
		[TestCase("IvanBomberE")]
		public void IvanBombDefinitionsUseOneAttachedFuse(string name)
		{
			var weapon = weapons[name];
			var projectile = weapon.Nodes.Single(n => n.Key == "Projectile");
			Assert.That(projectile.Value.Value, Is.EqualTo("AttachedTimedBomb"));
			var info = FieldLoader.Load<OpenRA.Mods.RA2.Projectiles.AttachedTimedBombInfo>(projectile.Value);
			Assert.That(info.FuseTicks, Is.EqualTo(100));
			Assert.That(sequences[info.Image].Nodes.Any(n => n.Key == info.Sequence), Is.True);
			foreach (var wh in weapon.Nodes.Where(n => n.Key.StartsWith("Warhead@")))
				Assert.That(wh.Value.Nodes.Any(n => n.Key == "Delay" && n.Value.Value != "0"), Is.False, "Do not delay a second time: " + wh.Key);
			// Retail Ivan and Chrono Ivan are untrainable; the legacy elite weapon
			// remains a valid definition but is not equipped by either actor.
			foreach (var actor in new[] { "ivan", "civan" })
			{
				Assert.That(rules[actor].Nodes.Any(n => n.Key == "GainsExperience"), Is.False, actor);
				Assert.That(rules[actor].Nodes.Where(n => n.Key.StartsWith("Armament@")).Any(n => n.Value.Nodes.Any(f => f.Key == "Weapon" && f.Value.Value == name)), Is.EqualTo(name == "IvanBomber"), actor);
			}
		}

		[Test]
		public void NewProductionActorsHaveAllHdPresentationAliases()
		{
			foreach (var actor in new[] { "bfrt", "boris", "camach.buildable", "caslab.buildable", "capowr.buildable" })
				foreach (var prefix in new[] { "hd-production-", "wide-production-", "large-production-" })
					Assert.That(sequences.ContainsKey(prefix + actor), Is.True, prefix + actor);
			foreach (var actor in rules.Where(kv => !kv.Key.StartsWith("^") && kv.Value.Nodes.Any(n => n.Key == "Buildable")))
				if (!sequences.ContainsKey("hd-production-" + actor.Key)) TestContext.Progress.WriteLine("CAMEO_AUDIT_NO_HD " + actor.Key);
		}

		[Test]
		public void OverlayLintUsesActorImageWhileUnrelatedOptionalImagesKeepTheirExistingMeaning()
		{
			foreach (var name in new[] { "Sequence", "StartSequence" })
			{
				var attribute = (SequenceReferenceAttribute)Attribute.GetCustomAttribute(typeof(WithIdleOverlayInfo).GetField(name), typeof(SequenceReferenceAttribute));
				Assert.That(attribute.FallbackToActorImage, Is.True);
			}
			Assert.That(new SequenceReferenceAttribute(allowNullImage: true).FallbackToActorImage, Is.False);
		}
	}
}
