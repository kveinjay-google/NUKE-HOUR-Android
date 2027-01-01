using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class RuntimeModOverlayTest
	{
		[Test, NonParallelizable]
		public void ClassicYuriProjectsBothManifestCopiesAndPreservesTheDefault()
		{
			var root = new DirectoryInfo(Environment.GetEnvironmentVariable("NUKEHOUR_RANKED_TEST_ROOT") ??
				TestContext.CurrentContext.TestDirectory);
			while (root != null && !File.Exists(Path.Combine(root.FullName, "mods", "ra2", "mod.yaml")))
				root = root.Parent;
			Assert.That(root, Is.Not.Null);
			using var package = new FileSystem.Folder(Path.Combine(root.FullName, "mods", "ra2"));
			var previous = Game.UseClassicYuri;
			try
			{
				Game.UseClassicYuri = false;
				using var mod = new Manifest("ra2", package);
				Assert.That(mod.Metadata.Version, Is.EqualTo("nukehour-storage-v1"));
				Assert.That(mod.Rules, Does.Contain("ra2|bits/longmen/longmen-rules.yaml"));
				Assert.That(mod.ModelSequences, Does.Contain("ra2|sequences/frontier-models.yaml"));
				Game.UseClassicYuri = true;
				using var classic = new Manifest("ra2", package);
				using var copy = new Manifest(classic.Id, classic.Package);
				Assert.That(copy.Metadata.Version, Is.EqualTo(Manifest.ClassicYuriStorageVersion));
				Assert.That(copy.Metadata.CompatibilityOrVersion, Is.EqualTo(classic.Metadata.CompatibilityOrVersion));
				Assert.That(copy.Metadata.CompatibilityOrVersion, Is.Not.EqualTo(mod.Metadata.CompatibilityOrVersion));
				Assert.That(copy.MapFolders.Keys, Is.SupersetOf(mod.MapFolders.Keys));
				Assert.That(copy.MapFolders.Keys, Does.Contain("~^SupportDir|maps/ra2/" + Manifest.ClassicYuriStorageVersion));
				Assert.That(copy.Rules, Is.EqualTo(mod.Rules.TakeWhile(path => !path.Contains("eastasia-pack/"))));
				Assert.That(copy.Rules, Does.Contain("ra2|rules/yuri-vehicles.yaml"));
				Assert.That(copy.Sequences, Is.EqualTo(mod.Sequences.TakeWhile(path => !path.Contains("eastasia-pack/"))
					.Append("ra2|sequences/production-cameos-classic-remaster.yaml")));
				Assert.That(copy.ModelSequences, Is.EqualTo(new[] { "ra2|sequences/voxels.yaml" }));
				Assert.That(copy.Weapons, Is.EqualTo(mod.Weapons.TakeWhile(path => !path.Contains("eastasia-pack/"))));
				Assert.That(copy.Chrome, Is.EqualTo(new[] { "ra2|chrome.yaml" }));
				Assert.That(copy.Voices, Is.EqualTo(new[] { "ra2|audio/voices.yaml" }));
				Assert.That(copy.FluentMessages, Is.EqualTo(mod.FluentMessages.TakeWhile(path => !path.EndsWith("/eastasia.ftl"))));
				Assert.That(copy.ChromeMetrics, Is.EqualTo(new[] { "common|metrics.yaml", "ra2|metrics.yaml" }));
				Assert.That(copy.OptionalSequences, Is.EqualTo(mod.OptionalSequences));
				var directory = Path.Combine(Path.GetTempPath(), "classic-overlay-" + Guid.NewGuid().ToString("N"));
				var source = Path.Combine(directory, "source");
				Directory.CreateDirectory(source);
				File.WriteAllText(Path.Combine(source, "rules.ini"), "[E1]\nStrength=222");
				var manager = new ModManagement(Path.Combine(directory, "Mods"));
				var active = manager.Import(source, "Test");
				manager.Activate(active.Id);
				var data = (ModData)FormatterServices.GetUninitializedObject(typeof(ModData));
				typeof(ModData).GetField(nameof(ModData.Manifest)).SetValue(data, copy);
				var overlay = new LegacyModRuntimeOverlay();
				overlay.Initialize(data, Path.Combine(directory, "Mods"));
				Assert.That(overlay.SelectedModId, Is.Null);
				Assert.That(overlay.Fingerprint, Is.Null);
				Assert.That(manager.Active.Id, Is.EqualTo(active.Id));
				Assert.Throws<InvalidDataException>(() => Mods.RoomModPreparation.Prepare(data, "external", "1", "digest", "map", default));
				using var unrelated = new Manifest("other", package);
				Assert.That(unrelated.IsClassicYuri, Is.False);
				Assert.That(unrelated.Rules, Is.EqualTo(mod.Rules));
				Game.UseClassicYuri = false;
				using var restored = new Manifest("ra2", package);
				Assert.That(restored.Rules, Is.EqualTo(mod.Rules));
				Assert.That(restored.Metadata.CompatibilityOrVersion, Is.EqualTo(mod.Metadata.CompatibilityOrVersion));
				Assert.That(restored.MapFolders, Is.EqualTo(mod.MapFolders));
			}
			finally { Game.UseClassicYuri = previous; }
		}

		[Test] public void ActiveRulesAreFrozenUntilRuntimeRecreationAndBaseRestoresOnDeactivation()
		{
			var root = Path.Combine(Path.GetTempPath(), "runtime-mod-" + Guid.NewGuid().ToString("N"));
			var source = Path.Combine(root, "source"); Directory.CreateDirectory(source);
			File.WriteAllText(Path.Combine(source, "rules.ini"), "[E1]\nStrength=222");
			var manager = new ModManagement(Path.Combine(root, "Mods"));
			var imported = manager.Import(source, "Test"); manager.Activate(imported.Id);
			var snapshot = new LegacyModRuntimeOverlay(); snapshot.Initialize(null, Path.Combine(root, "Mods"));
			var originalFingerprint = snapshot.Fingerprint;
			File.WriteAllText(Path.Combine(manager.ContentDirectory(imported.Id), "rules.ini"), "[E1]\nStrength=333");
			manager.Deactivate();
			var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
			var rules = new Ruleset(new Dictionary<string, ActorInfo> { ["e1"] = new ActorInfo("e1", new HealthInfo(), new HitShapeInfo()) }, new Dictionary<string, WeaponInfo>(), null, null, null, null, null);
			typeof(Map).GetProperty(nameof(Map.Rules)).SetValue(map, rules);
			snapshot.Apply(map);
			Assert.That(string.Join("\n", map.RuleDefinitions.ToLines("Rules")), Does.Contain("HP: 222").And.Not.Contain("HP: 333"));
			Assert.That(snapshot.Fingerprint, Is.EqualTo(originalFingerprint));
			var baseRuntime = new LegacyModRuntimeOverlay(); baseRuntime.Initialize(null, Path.Combine(root, "Mods"));
			Assert.That(baseRuntime.Fingerprint, Is.Null);
			manager.Activate(imported.Id);
			var changedRuntime = new LegacyModRuntimeOverlay(); changedRuntime.Initialize(null, Path.Combine(root, "Mods"));
			Assert.That(changedRuntime.Fingerprint, Is.Not.EqualTo(originalFingerprint), "Actual rule bytes are part of network identity.");
			changedRuntime.ReportFailure(new InvalidDataException("unsupported gameplay"));
			Assert.That(manager.Active, Is.Null);
			Assert.That(manager.List().Single().Reports.Any(r => r.Contains("unsupported gameplay")), Is.True);
			Assert.Throws<InvalidDataException>(() => changedRuntime.Apply(map));
		}
		[Test] public void ReportIoFailureDoesNotDisableRulesAndOldRuntimeCannotDeactivateNewSelection()
		{
			Log.AddChannel("debug", null);
			var root = Path.Combine(Path.GetTempPath(), "runtime-mod-report-" + Guid.NewGuid().ToString("N"));
			var source = Path.Combine(root, "source"); Directory.CreateDirectory(source);
			File.WriteAllText(Path.Combine(source, "rules.ini"), "[E1]\nStrength=222");
			var manager = new ModManagement(Path.Combine(root, "Mods")); var first = manager.Import(source, "First"); manager.Activate(first.Id);
			var runtime = new LegacyModRuntimeOverlay(); runtime.Initialize(null, Path.Combine(root, "Mods"));
			Directory.CreateDirectory(Path.Combine(manager.ContentDirectory(first.Id), "compatibility-" + runtime.Fingerprint + ".json"));
			var map = (Map)FormatterServices.GetUninitializedObject(typeof(Map));
			var rules = new Ruleset(new Dictionary<string, ActorInfo> { ["e1"] = new ActorInfo("e1", new HealthInfo(), new HitShapeInfo()) }, new Dictionary<string, WeaponInfo>(), null, null, null, null, null);
			typeof(Map).GetProperty(nameof(Map.Rules)).SetValue(map, rules);
			Assert.DoesNotThrow(() => runtime.Apply(map));
			Assert.That(manager.Active.Id, Is.EqualTo(first.Id));
			Assert.That(Directory.EnumerateFiles(manager.ContentDirectory(first.Id), "*.tmp-*"), Is.Empty);
			File.WriteAllText(Path.Combine(source, "rules.ini"), "[E1]\nStrength=333");
			var second = manager.Import(source, "Second"); manager.Activate(second.Id);
			runtime.ReportFailure(new InvalidDataException("old runtime failed"));
			Assert.That(manager.Active.Id, Is.EqualTo(second.Id));
		}
		[Test] public void RuntimeIdentitySeparatesActiveContentAndPreservesBaseStorage()
		{
			var baseline = new string('a', 64); var one = new string('b', 64); var two = new string('c', 64);
			Assert.That(RuntimeMapOverlayIdentity.Combine(baseline, null), Is.EqualTo(baseline));
			Assert.That(RuntimeMapOverlayIdentity.Combine(baseline, one), Is.Not.EqualTo(RuntimeMapOverlayIdentity.Combine(baseline, two)));
			Assert.That(RuntimeMapOverlayIdentity.StorageVersion("v1", null), Is.EqualTo("v1"));
			Assert.That(RuntimeMapOverlayIdentity.StorageVersion("v1", one), Is.Not.EqualTo(RuntimeMapOverlayIdentity.StorageVersion("v1", two)));
			Assert.Throws<InvalidOperationException>(() => RuntimeMapOverlayIdentity.Combine(baseline, "../unsafe"));
		}
	}
}
