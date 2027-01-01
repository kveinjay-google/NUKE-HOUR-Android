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

using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class RetailCampaignCatalogTest
	{
		[Test]
		public void CatalogDefinesBothCompleteOriginalCampaignsInOrder()
		{
			Assert.That(RetailCampaignCatalog.Missions.Count, Is.EqualTo(38));
			Assert.That(RetailCampaignCatalog.Missions.Take(12).Select(m => m.Id),
				Is.EqualTo(Enumerable.Range(1, 12).Select(i => $"allied-{i:00}")));
			Assert.That(RetailCampaignCatalog.Missions.Skip(12).Take(12).Select(m => m.Id),
				Is.EqualTo(Enumerable.Range(1, 12).Select(i => $"soviet-{i:00}")));
		}

		[Test]
		public void ExpansionCampaignsHaveSevenIndependentMissionsAndRetailSourceIdentity()
		{
			foreach (var prefix in new[] { "yr-allied", "yr-soviet" })
			{
				var missions = RetailCampaignCatalog.Missions.Where(m => m.Id.StartsWith(prefix + "-")).ToArray();
				Assert.That(missions.Select(m => m.Id), Is.EqualTo(Enumerable.Range(1, 7).Select(i => $"{prefix}-{i:00}")));
				Assert.That(missions.Select(m => m.Archive), Is.All.EqualTo("mapsmd03.mix"));
				Assert.That(missions[0].UnlockPrerequisite, Is.Null.Or.Empty);
				for (var i = 1; i < missions.Length; i++)
					Assert.That(missions[i].UnlockPrerequisite, Is.EqualTo(missions[i - 1].Id));
			}
			Assert.That(RetailCampaignCatalog.Resolve("mapsmd03.mix", "ALL01UMD.MAP")?.Id, Is.EqualTo("yr-allied-01"));
			Assert.That(RetailCampaignCatalog.Resolve("mapsmd03.mix", "sov07tmd.map")?.Id, Is.EqualTo("yr-soviet-07"));
			Assert.That(RetailCampaignInstaller.IsCampaignArchive("mapsmd03.mix"), Is.True);
		}

		[Test]
		public void SourceResolutionIsCaseInsensitiveAndUnambiguous()
		{
			var allied = RetailCampaignCatalog.Resolve("MAPS01.MIX", "ALL01T.MAP");
			var soviet = RetailCampaignCatalog.Resolve("maps02.mix", "sov12s.map");

			Assert.That(allied?.Id, Is.EqualTo("allied-01"));
			Assert.That(soviet?.Id, Is.EqualTo("soviet-12"));
			Assert.That(RetailCampaignCatalog.Resolve("maps02.mix", "all01t.map"), Is.Null);
			Assert.That(RetailCampaignCatalog.Missions.SelectMany(m => m.SourceNames)
				.GroupBy(n => n, System.StringComparer.OrdinalIgnoreCase)
				.Any(g => g.Count() > 1), Is.False);
		}

		[Test]
		public void CatalogProvidesNamedMissionsAndIndependentFactionProgression()
		{
			var allied = RetailCampaignCatalog.Missions.Take(12).ToArray();
			var soviet = RetailCampaignCatalog.Missions.Skip(12).Take(12).ToArray();

			Assert.That(allied.Select(m => m.BrowserTitle),
				Is.EqualTo(Enumerable.Range(1, 12).Select(i => $"mission-allied-{i:00}-title")));
			Assert.That(soviet.Select(m => m.BrowserTitle),
				Is.EqualTo(Enumerable.Range(1, 12).Select(i => $"mission-soviet-{i:00}-title")));
			Assert.That(RetailCampaignCatalog.Missions.Where(m => m.Id != "yr-soviet-03").Select(m => m.CompatibilityRevision),
				Is.All.EqualTo(13));
			Assert.That(allied[0].UnlockPrerequisite, Is.Null.Or.Empty);
			Assert.That(soviet[0].UnlockPrerequisite, Is.Null.Or.Empty);
			for (var i = 1; i < 12; i++)
			{
				Assert.That(allied[i].UnlockPrerequisite, Is.EqualTo(allied[i - 1].Id));
				Assert.That(soviet[i].UnlockPrerequisite, Is.EqualTo(soviet[i - 1].Id));
			}
		}
	}
}
