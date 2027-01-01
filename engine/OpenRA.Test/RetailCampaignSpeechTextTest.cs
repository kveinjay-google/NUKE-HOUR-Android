#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System.IO;
using NUnit.Framework;
using OpenRA.Mods.RA2.Missions;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailCampaignSpeechTextTest
	{
		[TestCase("Mis_A1_EvaProtectStatue", "retail-speech-allied-01-protect-statue")]
		[TestCase("Mis_A1_EvaReachFort", "retail-speech-allied-01-reach-fort")]
		[TestCase("Mis_A1_EvaControlFort", "retail-speech-allied-01-control-fort")]
		[TestCase("EVA_BattlefieldControlOnline", "retail-speech-allied-01-control-online")]
		[TestCase("Mis_A1_EvaBridgeDestroyed", "retail-speech-allied-01-bridge-destroyed")]
		[TestCase("Mis_A1_EvaRepairBridge", "retail-speech-allied-01-repair-bridge")]
		[TestCase("Mis_A1_EvaUrbanWarning", "retail-speech-allied-01-urban-warning")]
		[TestCase("Mis_A1_EvaBarrelWarning", "retail-speech-allied-01-barrel-warning")]
		[TestCase("Mis_A5_AllSoldier3", "retail-speech-allied-01-hidden-infantry")]
		[TestCase("EVA_ReinforcementsHaveArrived", "retail-speech-allied-01-reinforcements")]
		[TestCase("EVA_PrimaryObjectiveAchieved", "retail-speech-allied-01-objective-achieved")]
		[TestCase("EVA_CriticalStrucureLost", "retail-speech-allied-01-critical-structure-lost")]
		[TestCase("Mis_A1_EvaTanyaDeath", "retail-speech-allied-01-tanya-lost")]
		[TestCase("EVA_EstablishBattlefieldControl", "retail-speech-allied-01-establish-control")]
		[TestCase("Unit_Eva_Engineer", "retail-speech-allied-01-engineer-ready")]
		[TestCase("EVA_NewObjectiveReceived", "retail-speech-allied-01-new-objective")]
		public void AlliedFirstMissionSpeechHasSubtitleLookup(string cue, string expectedMessageId)
		{
			Assert.That(RetailCampaignSpeechText.MessageId("allied-01", cue), Is.EqualTo(expectedMessageId));
			Assert.That(RetailCampaignSpeechText.MessageId("soviet-01", cue), Is.Null);

			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && (!Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2")) ||
				!Directory.Exists(Path.Combine(root.FullName, "mods", "ra2", "fluent"))))
				root = root.Parent;

			Assert.That(root, Is.Not.Null, "Could not locate the RA2 Fluent translations.");
			foreach (var locale in new[] { "chrome.ftl", Path.Combine("zh-CN", "chrome.ftl") })
			{
				var path = Path.Combine(root!.FullName, "mods", "ra2", "fluent", locale);
				StringAssert.Contains(expectedMessageId + " =", File.ReadAllText(path), locale);
			}
		}

		[Test]
		public void UnknownSpeechCuesDoNotInventSubtitles()
		{
			Assert.That(RetailCampaignSpeechText.MessageId("allied-01", "unknown-cue"), Is.Null);
		}
	}
}
