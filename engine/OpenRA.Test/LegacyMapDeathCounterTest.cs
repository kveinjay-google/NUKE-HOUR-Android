using System;
using System.Reflection;
using System.Linq;
using OpenRA.Primitives;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture, NonParallelizable]
	public class LegacyMapDeathCounterTest
	{
		[Test] public void ReinforcementsKilledAfterMapStartCountAndDisposalsDoNot()
		{
			var fixture = new Ra2CrateRewardTest(); fixture.SetUp();
			try
			{
				var world = (World)typeof(Ra2CrateRewardTest).GetField("world", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(fixture);
				var runtime = new RetailCampaignRuntime(new RetailCampaignRuntimeInfo());
				typeof(RetailCampaignRuntime).GetField("world", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(runtime, world);
				var player = world.Players.First(p => !p.NonCombatant);
				var count = typeof(RetailCampaignRuntime).GetMethod("DestroyedCount", BindingFlags.Instance | BindingFlags.NonPublic);
				var record = typeof(RetailCampaignRuntime).GetMethod("RecordCampaignDeath", BindingFlags.Instance | BindingFlags.Public);
				var unit = world.CreateActor("collector", new TypeDictionary { new OwnerInit(player), new LocationInit(new CPos(6, 6)) });
				unit.Kill(world.WorldActor); record?.Invoke(runtime, new object[] { unit }); world.Tick();
				Assert.That(count.Invoke(runtime, new object[] { player, false }), Is.EqualTo(1), "Late reinforcement deaths must satisfy later wave thresholds.");
				record?.Invoke(runtime, new object[] { unit });
				Assert.That(count.Invoke(runtime, new object[] { player, false }), Is.EqualTo(1), "Duplicate death notification must not count twice.");
				var sold = world.CreateActor("collector", new TypeDictionary { new OwnerInit(player), new LocationInit(new CPos(6, 7)) });
				sold.Dispose(); record?.Invoke(runtime, new object[] { sold }); world.Tick();
				Assert.That(count.Invoke(runtime, new object[] { player, false }), Is.EqualTo(1), "Leaving the world without death must not advance destruction conditions.");
			}
			finally { fixture.TearDown(); }
		}
	}
}
