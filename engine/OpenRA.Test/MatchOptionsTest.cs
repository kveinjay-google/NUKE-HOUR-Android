using NUnit.Framework;
using System;
using System.Reflection;
using System.Runtime.Serialization;
using OpenRA.Network;
using OpenRA.Traits;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.Common.Saves;
using OpenRA.Saves;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class MatchOptionsTest
	{
		[TestCase("0", false)]
		[TestCase("1", true)]
		[TestCase("5", true)]
		[TestCase("60", true)]
		[TestCase("61", false)]
		[TestCase("-1", false)]
		[TestCase("1.5", false)]
		[TestCase("2147483647", false)]
		[TestCase("", false)]
		public void CustomPeaceTimeIsBounded(string value, bool valid) => Assert.That(PeaceTime.ValidCustomMinutes(value), Is.EqualTo(valid));

		[TestCase("5", 40, 7500)]
		[TestCase("15", 20, 45000)]
		[TestCase("60", 40, 90000)]
		[TestCase("0", 40, 0)]
		[TestCase("99999999", 40, 0)]
		[TestCase("5", 0, 0)]
		public void PeaceTimeUsesSimulationTicks(string value, int timestep, int ticks) => Assert.That(PeaceTime.DurationTicks(value, timestep), Is.EqualTo(ticks));

		[TestCase("cash", 0)]
		[TestCase("peace-time", 0)]
		[TestCase("friendlyfire", 1)]
		[TestCase("crate-reward-picker", 2)]
		[TestCase("ore-regrowth", 2)]
		[TestCase("ai-repair-bridges", 3)]
		[TestCase("map-defined-extra-option", 4)]
		public void EveryOptionHasACategoryIncludingMapExtensions(string id, int category) => Assert.That(MatchOptionsLayout.Category(id), Is.EqualTo(category));
		[TestCase(4, 34, 8, 230, 64, 64)]
		[TestCase(4, 40, 12, 550, 90, 90)]
		[TestCase(1, 40, 12, 550, 90, 52)]
		[TestCase(8, 34, 8, 230, 64, 42)]
		public void ResponsiveRowsUseAvailableHeightWithoutOversizingSparsePages(int rows, int target, int gap, int height, int cap, int expected) =>
			Assert.That(MatchOptionsLayout.RowPitch(rows, target, gap, height, cap), Is.EqualTo(expected));

		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object target, string name, object value) => target.GetType()
			.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);

		[TestCase(0, 20, 60)]
		[TestCase(7499, 20, 60)]
		[TestCase(7500, 20, 40)]
		[TestCase(0, -20, 80)]
		public void ActualHealthAndWeaponBoundariesFollowSavedSimulationTick(int tick, int damage, int expectedHp)
		{
			var session = new Session();
			session.GlobalSettings.LobbyOptions[PeaceTime.OptionId] = new Session.LobbyOptionState { Value = "5" };
			var manager = Empty<OrderManager>(); manager.LobbyInfo = session;
			var world = Empty<World>(); Set(world, "OrderManager", manager); Set(world, "Type", WorldType.Regular);
			Set(world, "Timestep", 40); Set(world, "<WorldTick>k__BackingField", tick);
			var field = typeof(World).GetField("TraitDict", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
			field.SetValue(world, Activator.CreateInstance(field.FieldType, true));
			var worldActor = Empty<Actor>(); Set(worldActor, "World", world); Set(world, "WorldActor", worldActor);
			worldActor.AddTrait(new PeaceTime());
			var attacker = Empty<Actor>(); Set(attacker, "World", world); Set(attacker, "<Owner>k__BackingField", Empty<Player>());
			var victim = Empty<Actor>(); Set(victim, "World", world); Set(victim, "<Owner>k__BackingField", Empty<Player>());
			var health = Empty<Health>(); Set(health, "Info", new HealthInfo());
			Set(health, "<HP>k__BackingField", 60); Set(health, "<MaxHP>k__BackingField", 100);
			Set(health, "notifyDamage", Array.Empty<INotifyDamage>());
			Set(health, "notifyDamagePlayer", Array.Empty<INotifyDamage>());
			Set(health, "notifyDamageStateChanged", Array.Empty<INotifyDamageStateChanged>());
			Set(health, "damageModifiers", Array.Empty<IDamageModifier>());
			Set(health, "damageModifiersPlayer", Array.Empty<IDamageModifier>());
			health.InflictDamage(victim, attacker, new Damage(damage), true);
			Assert.That(health.HP, Is.EqualTo(expectedHp));
			var weapon = new WeaponInfo();
			var warhead = new SpreadDamageWarhead(); Set(warhead, "Damage", damage); weapon.Warheads.Add(warhead);
			Assert.That(PeaceTime.BlocksWeapon(attacker, victim.Owner, weapon), Is.EqualTo(tick < 7500 && damage > 0));
			Assert.That(PeaceTime.Blocks(attacker, attacker.Owner), Is.False);
		}

		[Test]
		public void PeaceTraitRoundTripsThroughPublishedSnapshotRegistry()
		{
			var registry = GameSaveSnapshotRegistry.Create();
			var codec = new SnapshotGraphCodec(registry);
			var payload = codec.Capture(new System.Collections.Generic.Dictionary<string, object> { ["peace"] = new PeaceTime() });
			Assert.That(codec.Restore(payload)["peace"], Is.TypeOf<PeaceTime>());
		}

	}
}
