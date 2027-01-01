using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Traits;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	public partial class ChronoInfantryTemporalRuntimeTest
	{
		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		[TestCase(3)]
		[TestCase(7)]
		[TestCase(9)]
		public void CrateSuperweaponChargesStackAndActivateWithoutLaunchers(int type)
		{
			world.LobbyInfo.GlobalSettings.LobbyOptions["superweapons"] =
				new OpenRA.Network.Session.LobbyOptionState { Value = "False" };
			var grant = typeof(RetailCampaignRuntime).GetMethod("GrantScenarioSuperweapon", BindingFlags.Static | BindingFlags.NonPublic);
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			grant.Invoke(null, new object[] { owner, type, true, false, true });
			grant.Invoke(null, new object[] { owner, type, true, false, true });
			Tick(1);
			var powers = manager.Powers.Values.ToArray();
			Assert.That(powers.Length, Is.EqualTo(2));
			Assert.That(powers.All(p => p.Ready), Is.True);
			foreach (var power in powers)
			{
				manager.ResolveOrder(manager.Self, new Order(power.Key, manager.Self,
					Target.FromCell(world, new CPos(12, 4)), false) { ExtraLocation = new CPos(4, 4) });
				Assert.That(manager.Powers.ContainsKey(power.Key), Is.False);
			}
			Tick(8);
		}

		[TestCase(50, 50)] // 125 HP minus 75 damage, before clamping.
		[TestCase(100, 0)]
		public void NightmareAttackDamageReceivesFiftyPercentBonus(int damage, int remainingHp)
		{
			var attacker = Create("campaignunit", new CPos(4, 4));
			var victim = Enemy();
			typeof(Player).GetField("AiDifficulty").SetValue(owner, AiDifficultyCatalog.GetOfficial("nightmare"));
			victim.InflictDamage(attacker, new Damage(damage));
			Assert.That(victim.Trait<Health>().HP, Is.EqualTo(remainingHp));
		}

		[Test]
		public void RandomSuperweaponCrateGrantsReadyChargeToItsCollector()
		{
			var collector = Create("campaignunit", new CPos(9, 5));
			var crate = Create("crate", new CPos(9, 5));
			var action = new Ra2SuperweaponCrateAction(crate, new Ra2SuperweaponCrateActionInfo());
			Assert.That(action.GetSelectionShares(collector), Is.GreaterThan(0));
			action.Activate(collector);
			Tick(1);
			Assert.That(owner.PlayerActor.Trait<SupportPowerManager>().Powers.Values.Single().Ready, Is.True);
		}
	}
}
