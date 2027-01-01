#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class CampaignProgressTest
	{
		[Test]
		public void DurableCompletionsSurviveSettingsReplacementAndIgnoreInterruptedWrites()
		{
			var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "campaign-progress-" + System.Guid.NewGuid().ToString("N"));
			try
			{
				CampaignProgress.PersistCompletion(directory, "allied-03");
				System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "allied-04.tmp"), "allied-04");
				System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "allied-05.completed"), "truncated");
				Assert.That(CampaignProgress.ReadCompletions(directory), Is.EqualTo(new[] { "allied-03" }));
				CampaignProgress.PersistCompletion(directory, "ALLIED-03");
				Assert.That(CampaignProgress.ReadCompletions(directory), Has.Length.EqualTo(1));
				Assert.Throws<System.ArgumentException>(() => CampaignProgress.PersistCompletion(directory, "../escape"));
			}
			finally
			{
				if (System.IO.Directory.Exists(directory))
					System.IO.Directory.Delete(directory, true);
			}
		}

		[Test]
		public void FirstMissionIsUnlockedWithoutAPrerequisite()
		{
			Assert.That(CampaignProgress.IsUnlocked(null, new[] { "allied-01" }), Is.True);
			Assert.That(CampaignProgress.IsUnlocked("", System.Array.Empty<string>()), Is.True);
		}

		[Test]
		public void LaterMissionRequiresCompletedPredecessorCaseInsensitively()
		{
			Assert.That(CampaignProgress.IsUnlocked("allied-01", new[] { "ALLIED-01" }), Is.True);
			Assert.That(CampaignProgress.IsUnlocked("allied-01", new[] { "soviet-01" }), Is.False);
			Assert.That(CampaignProgress.IsCompleted("allied-01", null), Is.False);
		}

		[TestCase("allied-01", "allied-02-map")]
		[TestCase("ALLIED-01", "allied-02-map")]
		[TestCase("soviet-01", "soviet-02-map")]
		[TestCase("allied-12", null)]
		[TestCase("", null)]
		public void ContinuationUsesTheDeclaredPredecessor(string completed, string expected)
		{
			var candidates = new[] { ("allied-01-map", ""), ("allied-02-map", "allied-01"), ("soviet-02-map", "soviet-01") };
			Assert.That(CampaignProgress.FindSuccessor(completed, candidates), Is.EqualTo(expected));
		}

		[Test]
		public void AmbiguousCampaignBranchesRemainAPlayerChoice()
		{
			Assert.That(CampaignProgress.FindSuccessor("allied-01", new[] { ("a", "allied-01"), ("b", "allied-01") }), Is.Null);
		}

		[TestCase("World:\n\tMissionData:\n\t\tUnlockPrerequisite: allied-03", "allied-03")]
		[TestCase("World:\n\tMissionData:\n\t\tUnlockPrerequisite:", null)]
		[TestCase("World:\n\tMissionData:\n\t\tUnlockPrerequisite: a\n\t\tUnlockPrerequisite: b", null)]
		[TestCase("World:\n\tMissionData:\n\t\tUnlockPrerequisite: a\n\t\t-UnlockPrerequisite:", null)]
		[TestCase("World:\n\tMissionData:\n\t\tUnlockPrerequisite: a\n\t\tInherits: ^Other", null)]
		[TestCase("World:\n\tMissionData:\n\t\tUnlockPrerequisite: a\n\t-MissionData:", null)]
		[TestCase("World:\n\tMissionData:\n\t\tUnlockPrerequisite: a\n\tMissionData@Other:", null)]
		[TestCase("World:\n\tInherits@mission: ^Other\n\tMissionData:\n\t\tUnlockPrerequisite: a", null)]
		[TestCase("^Other:\n\tMissionData:\n\t\tUnlockPrerequisite: a", null)]
		public void OnlyUnambiguousMissionRulesProvidePrerequisiteHints(string yaml, string expected)
		{
			Assert.That(Hint(yaml), Is.EqualTo(expected));
		}

		[Test]
		public void AdditionalRulesCannotSilentlyOverridePrerequisiteHints()
		{
			const string Direct = "World:\n\tMissionData:\n\t\tUnlockPrerequisite: allied-03";
			Assert.That(Hint(Direct, extra: Direct), Is.Null);
			Assert.That(Hint(Direct, overlay: Direct), Is.Null);
			Assert.That(Hint(Direct, overlay: "World:\n\t-MissionData:"), Is.Null);
			Assert.That(Hint(Direct, mod: "^BaseWorld:\n\tMissionData:\n\t\tUnlockPrerequisite: b"), Is.Null);
			Assert.That(Hint(Direct, mod: "World:\n\tInherits: ^BaseWorld", overlay: "World:\n\tMapOptions:"), Is.EqualTo("allied-03"));
		}

		static string Hint(string yaml, string extra = "", string mod = "", string overlay = null)
		{
			var inner = typeof(MapPreview).GetNestedType("InnerData", BindingFlags.NonPublic);
			return (string)inner.GetMethod("DirectPrerequisite").Invoke(null, new object[]
			{
				new[] { MiniYaml.FromString(yaml, "rules.yaml"), MiniYaml.FromString(extra, "inline") },
				new[] { MiniYaml.FromString(mod, "base.yaml") },
				overlay == null ? null : new MiniYaml(null, MiniYaml.FromString(overlay, "overlay.yaml"))
			});
		}

		[Test]
		public void ContinuationDoesNotResolveSkirmishOrUnavailableMapRules()
		{
			var resolved = new List<string>();
			var maps = Enumerable.Range(0, 268).Select(i => Preview("lobby-" + i, MapVisibility.Lobby))
				.Append(Preview("menu", MapVisibility.Shellmap))
				.Append(Preview("current", MapVisibility.MissionSelector))
				.Append(Preview("absent", MapVisibility.MissionSelector, MapStatus.Unavailable))
				.Append(Preview("unrelated", MapVisibility.MissionSelector, hint: "soviet-04"))
				.Append(Preview("next", MapVisibility.MissionSelector | MapVisibility.Lobby, hint: "allied-03"))
				.ToList();

			Assert.That(CampaignProgress.FindMapSuccessor(" ALLIED-03 ", "current", maps), Is.EqualTo("next"));
			Assert.That(CampaignProgress.FindMapSuccessor("allied-03", "current", maps), Is.EqualTo("next"));
			Assert.That(resolved, Is.EqualTo(new[] { "next" }));

			// A newly imported, explicitly scripted mission makes the route ambiguous.
			maps.Add(Preview("custom", MapVisibility.Lobby, declaresMission: true));
			Assert.That(CampaignProgress.FindMapSuccessor("allied-03", "current", maps), Is.Null);
			Assert.That(resolved, Is.EqualTo(new[] { "next", "custom" }));

			MapPreview Preview(string uid, MapVisibility visibility, MapStatus status = MapStatus.Available, bool declaresMission = false, string hint = null)
			{
				// Stand in for the map index without bootstrapping the renderer and retail assets.
				const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
				var preview = new MapPreview(null, uid, MapGridType.Rectangular, null);
				var data = typeof(MapPreview).GetField("innerData", Private).GetValue(preview);
				var type = data.GetType();
				type.GetField("Status").SetValue(data, status);
				type.GetField("Visibility").SetValue(data, visibility);
				type.GetField("DeclaresMissionData").SetValue(data, declaresMission);
				type.GetField("MissionPrerequisiteHint").SetValue(data, hint);
				type.GetField("actors", Private).SetValue(data, new Lazy<(ActorInfo, ActorInfo)>(() =>
				{
					resolved.Add(uid);
					var mission = new MissionDataInfo();
					FieldLoader.LoadField(mission, nameof(mission.UnlockPrerequisite), "allied-03");
					return (new ActorInfo("world", mission), null);
				}));
				return preview;
			}
		}

		[Test]
		public void AddingCompletionRejectsEmptyIdsAndDeduplicatesExistingProgress()
		{
			Assert.That(CampaignProgress.AddCompletion(new[] { "ALLIED-01" }, "allied-01"),
				Is.EqualTo(new[] { "ALLIED-01" }));
			Assert.That(CampaignProgress.AddCompletion(new[] { "allied-01" }, "soviet-01"),
				Is.EqualTo(new[] { "allied-01", "soviet-01" }));
			Assert.That(CampaignProgress.AddCompletion(new[] { "allied-01" }, "  "),
				Is.EqualTo(new[] { "allied-01" }));
		}
	}
}
