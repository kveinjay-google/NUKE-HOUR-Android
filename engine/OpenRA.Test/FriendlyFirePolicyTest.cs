using System;
using System.Reflection;
using System.Runtime.Serialization;
using OpenRA.Primitives;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using NUnit.Framework;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public class FriendlyFirePolicyTest
	{
		[TestCase(true, false)]
		[TestCase(false, true)]
		public void NetworkRoomsDefaultToProtectionEvenWithOneHuman(bool multiplayer, bool dedicated)
		{
			var session = new Session();
			session.GlobalSettings.Multiplayer = multiplayer;
			session.GlobalSettings.Dedicated = dedicated;
			Assert.That(FriendlyFirePolicy.ProtectAllies(session, true), Is.True);
			session.GlobalSettings.LobbyOptions["friendlyfire"] = new Session.LobbyOptionState { Value = "True" };
			Assert.That(FriendlyFirePolicy.ProtectAllies(Session.Deserialize(session.Serialize(), "test"), true), Is.False);
			session.GlobalSettings.LobbyOptions["friendlyfire"].Value = "False";
			Assert.That(FriendlyFirePolicy.ProtectAllies(session, true), Is.True);
		}

		[Test]
		public void SinglePlayerAndOtherModsRetainExistingBehavior()
		{
			var session = new Session();
			session.GlobalSettings.Multiplayer = false;
			Assert.That(FriendlyFirePolicy.ProtectAllies(session, true), Is.False);
			session.GlobalSettings.Multiplayer = true;
			Assert.That(FriendlyFirePolicy.ProtectAllies(session, false), Is.False);
		}

		[TestCase(true, true, PlayerRelationship.Ally, 100, true)]
		[TestCase(true, true, PlayerRelationship.Ally, -100, false)]
		[TestCase(true, true, PlayerRelationship.Ally, 0, false)]
		[TestCase(true, true, PlayerRelationship.Enemy, 100, false)]
		[TestCase(true, true, PlayerRelationship.Neutral, 100, false)]
		[TestCase(true, false, PlayerRelationship.Ally, 100, false)]
		[TestCase(false, true, PlayerRelationship.Ally, 100, false)]
		public void OnlyPositiveTeammateDamageIsBlocked(bool protectedMatch, bool differentOwners,
			PlayerRelationship relationship, int damage, bool blocked)
		{
			Assert.That(FriendlyFirePolicy.BlocksDamage(protectedMatch, differentOwners, relationship, damage), Is.EqualTo(blocked));
		}
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value) => target.GetType()
			.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);

		[TestCase(false, 20, 60, true)]
		[TestCase(false, 20, 60, false)]
		[TestCase(true, 20, 40, true)]
		[TestCase(true, 20, 40, false)]
		[TestCase(false, -20, 80, true)]
		public void ActualHealthBoundaryBlocksTeammatesEvenWhenModifiersAreBypassed(bool friendlyFire, int damage, int expectedHp, bool ignoreModifiers)
		{
			var session = new Session();
			session.GlobalSettings.LobbyOptions["friendlyfire"] = new Session.LobbyOptionState { Value = friendlyFire.ToString() };
			var manager = Empty<OrderManager>(); manager.LobbyInfo = session;
			var world = Empty<World>(); Set(world, "OrderManager", manager); Set(world, "Type", WorldType.Regular);
			var field = typeof(World).GetField("TraitDict", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
			field.SetValue(world, Activator.CreateInstance(field.FieldType, true));
			var worldActor = Empty<Actor>(); Set(worldActor, "World", world); Set(world, "WorldActor", worldActor);
			var optionsInfo = new MapOptionsInfo(); Set(optionsInfo, "FriendlyFireCheckboxVisible", true);
			var options = new MapOptions(optionsInfo); worldActor.AddTrait(options);
			((INotifyCreated)options).Created(worldActor);
			var attackerOwner = Empty<Player>(); var victimOwner = Empty<Player>();
			victimOwner.PlayerMask = new LongBitSet<PlayerBitMask>("friendly-fire-victim");
			attackerOwner.AlliedPlayersMask = victimOwner.PlayerMask;
			var attacker = Empty<Actor>(); Set(attacker, "World", world); Set(attacker, "<Owner>k__BackingField", attackerOwner);
			var victim = Empty<Actor>(); Set(victim, "World", world); Set(victim, "<Owner>k__BackingField", victimOwner);
			var health = Empty<Health>(); Set(health, "Info", new HealthInfo());
			Set(health, "<HP>k__BackingField", 60); Set(health, "<MaxHP>k__BackingField", 100);
			Set(health, "notifyDamage", Array.Empty<INotifyDamage>());
			Set(health, "notifyDamagePlayer", Array.Empty<INotifyDamage>());
			Set(health, "notifyDamageStateChanged", Array.Empty<INotifyDamageStateChanged>());
			Set(health, "damageModifiers", Array.Empty<IDamageModifier>());
			Set(health, "damageModifiersPlayer", Array.Empty<IDamageModifier>());
			health.InflictDamage(victim, attacker, new Damage(damage), ignoreModifiers);
			Assert.That(health.HP, Is.EqualTo(expectedHp));

			var weapon = new WeaponInfo();
			var warhead = new SpreadDamageWarhead(); Set(warhead, "Damage", damage);
			weapon.Warheads.Add(warhead);
			Assert.That(FriendlyFirePolicy.BlocksWeapon(attacker, victimOwner, weapon), Is.EqualTo(!friendlyFire && damage > 0));
		}

	}
}
