using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Activities;
using OpenRA.Graphics;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.FileSystem;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;
namespace OpenRA.Test
{
	// Real converted GHra2 health, armor, attacks, armaments and damage projectiles.
	// Sprite/sound fields and purely visual warheads are omitted for headless execution.
		public class RepublicCombatScenario
	{
		string directory;
		Ruleset sourceRules;
		ModData mod;
		World world;
		Sound oldSound;
		ModData oldMod;
		OrderManager oldOrders;
		Player owner;

		sealed class HeadlessPlatform : IPlatform
		{
			public IPlatformWindow CreateWindow(Size size, WindowMode mode, float scale, int vertices, int indices, int display, GLProfile profile) => throw new NotSupportedException();
			public ISoundEngine CreateSound(string device) => new OpenRA.Platforms.Default.DummySoundEngine();
			public IHapticEngine CreateHaptics() => new NullHapticEngine();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		
		static MiniYaml SerializeTrait(TraitInfo trait)
		{
			var yaml = OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(trait);
			if (trait is BuildingInfo building)
			{
				var footprint = string.Concat(Enumerable.Range(0, building.Dimensions.Y).SelectMany(y => Enumerable.Range(0, building.Dimensions.X)
					.Select(x => building.Footprint.TryGetValue(new CVec(x, y), out var cell) ? (char)cell : '_')));
				return yaml.WithNodes(yaml.Nodes.Where(n => n.Key != "Footprint").Append(new MiniYamlNode("Footprint", footprint)));
			}
			return yaml;
		}

		public static void Run(Ruleset rules)
		{
			var scenario = new RepublicCombatScenario { sourceRules = rules };
			try
			{
				scenario.SetUp();
				scenario.Verify();
			}
			finally { scenario.TearDown(); }
		}
		void Verify()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			Create("republic-cacnst", new CPos(2, 2));
			var enemyBase = Create("republic-cacnst", new CPos(15, 7), enemy);
			Tick(1);
			Assert.That(owner.WinState, Is.EqualTo(WinState.Undefined));
			Assert.That(enemy.WinState, Is.EqualTo(WinState.Undefined));
			VerifyCarrierCycle();
			VerifyChinaAircraft();
			VerifyGunnerWeapons(enemy);
			VerifyProneFireDamage(enemy);
			VerifyPsychicAreaFire(enemy);
			VerifyReactorBlast(enemy);
			VerifyMissileLaunchers(enemy);
			VerifyPrismSupport(enemy);
			VerifyWeatherControl(enemy);
			foreach (var name in new[] { "republic-pla", "republic-ltnk", "republic-howi" })
			{
				var shooter = Create(name, new CPos(8, 7));
				Tick(1);
				VerifyEnabledWeapon(shooter, enemy);
				if (name == "republic-pla")
				{
					var primary = shooter.TraitsImplementing<Armament>().Where(a => !a.IsTraitDisabled).Select(a => a.Info.Weapon).ToArray();
					shooter.Trait<GrantConditionOnDeploy>().ResolveOrder(shooter, new Order("GrantConditionOnDeploy", shooter, false));
					Tick(60);
					var secondary = shooter.TraitsImplementing<Armament>().Where(a => !a.IsTraitDisabled).Select(a => a.Info.Weapon).ToArray();
					Assert.That(secondary, Is.Not.Empty, "Source PLA deployment must enable its secondary armament.");
					Assert.That(secondary, Is.Not.EqualTo(primary), "Deployment must change the actual source weapon.");
					VerifyEnabledWeapon(shooter, enemy);
				}
				if (shooter.TraitOrDefault<GainsExperience>() is GainsExperience experience)
				{
					experience.GiveLevels(2, true);
					Tick(1);
					Assert.That(experience.Level, Is.GreaterThanOrEqualTo(2));
					VerifyEnabledWeapon(shooter, enemy);
				}
				world.Remove(shooter);
			}
			VerifyFireStream(enemy);
			VerifyWideFireStream(enemy);
			var tank = Create("republic-ltnk", new CPos(12, 7));
			Tick(1);
			var weapon = tank.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled).Weapon;
			var baseHP = enemyBase.Trait<IHealth>().HP;
			for (var i = 0; i < 10000 && !enemyBase.IsDead; i++)
			{
				Impact(weapon, tank, enemyBase);
				Tick(1);
			}
			Assert.That(enemyBase.IsDead, Is.True, "Source tank damage must destroy the enemy base.");
			Tick(5);
			Assert.That(enemy.WinState, Is.EqualTo(WinState.Lost), "Real conquest conditions must defeat the player after its required base is destroyed.");
			Assert.That(owner.WinState, Is.EqualTo(WinState.Won), "Real conquest conditions must award victory to the surviving opponent.");
			Console.WriteLine($"Republic combat: primary/deployed/elite PLA and tank projectiles damaged actual source armor; destroyed {baseHP} HP base and resolved conquest victory.");
		}

		void VerifyFireStream(Player enemy)
		{
			var shooter = Create("republic-capill", new CPos(5, 5));
			var victim = Create("republic-ltnk", new CPos(7, 5), enemy);
			Tick(1);
			var weapon = shooter.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled).Weapon;
			Assert.That(weapon.Projectile, Is.InstanceOf<OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo>(),
				"Actual CAPILL must create a moving fire stream rather than inherit the GAPILL InstantHit.");
			var info = (OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo)weapon.Projectile;
			var position = shooter.CenterPosition;
			var target = Target.FromActor(victim);
			var projectile = weapon.Projectile.Create(new ProjectileArgs {
				Weapon = weapon, SourceActor = shooter, Source = position, CurrentSource = () => position,
				Facing = (victim.CenterPosition - position).Yaw, CurrentMuzzleFacing = () => (victim.CenterPosition - position).Yaw,
				GuidedTarget = target, PassiveTarget = victim.CenterPosition,
				DamageModifiers = Array.Empty<int>(), InaccuracyModifiers = Array.Empty<int>(), RangeModifiers = Array.Empty<int>() });
			var before = victim.Trait<IHealth>().HP;
			world.Add(projectile);
			Tick(3);
			Assert.That(victim.Trait<IHealth>().HP, Is.EqualTo(before), "Distant tank must not take instantaneous muzzle-to-target damage.");
			for (var elapsed = 0; elapsed < 200 && victim.Trait<IHealth>().HP == before; elapsed++) Tick(1);
			var firstHit = victim.Trait<IHealth>().HP;
			Assert.That(firstHit, Is.LessThan(before), "Moving source fire particles must reach and damage the enemy.");
			Tick(20);
			Assert.That(victim.Trait<IHealth>().HP, Is.LessThan(firstHit), "A live stream must inflict repeated damage, not one terminal impact.");
			Tick(OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo.SourceFramesToTicks(info.Lifetime)
				+ OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo.SourceFramesToTicks(info.ParticleLifetime) + 20);
			var expiredHP = victim.Trait<IHealth>().HP;
			Tick(30);
			Assert.That(victim.Trait<IHealth>().HP, Is.EqualTo(expiredHP), "Expired stream and particles must not continue damage.");
			if (victim.IsInWorld) world.Remove(victim);
			world.Remove(shooter);
			Tick(1);
		}

		void VerifyWideFireStream(Player enemy)
		{
			var shooter = Create("republic-capill", new CPos(5, 5));
			// One cell sideways from the fixed ray: beyond the old 512-unit gate.
			var victim = Create("republic-ltnk", new CPos(7, 6), enemy);
			Tick(1);
			var sourceWeapon = shooter.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled).Weapon;
			var yaml = WeaponNode("wide-fire-regression", sourceWeapon).Value;
			// Test-only clone widens the actual source SpreadDamage radius. Damage,
			// armor verses, particle movement and finite lifetime stay source-derived.
			yaml = yaml.WithNodes(yaml.Nodes.Select(n => n.Value.Value == "SpreadDamage"
				? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Where(f => f.Key != "Range")
					.Append(new MiniYamlNode("Range", "0, 2048, 2049")))) : n));
			var weapon = new WeaponInfo(yaml);
			foreach (var warhead in weapon.Warheads.OfType<IRulesetLoaded<WeaponInfo>>()) warhead.RulesetLoaded(world.Map.Rules, weapon);
			var info = (OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo)weapon.Projectile;
			var source = shooter.CenterPosition;
			var rayEnd = world.Map.CenterOfCell(new CPos(7, 5));
			Assert.That((victim.CenterPosition - rayEnd).Length, Is.GreaterThan(512));
			Assert.That((victim.CenterPosition - rayEnd).Length, Is.LessThan(2048));
			var before = victim.Trait<IHealth>().HP;
			world.Add(weapon.Projectile.Create(new ProjectileArgs {
				Weapon = weapon, SourceActor = shooter, Source = source, CurrentSource = () => source,
				Facing = (rayEnd - source).Yaw, CurrentMuzzleFacing = () => (rayEnd - source).Yaw,
				GuidedTarget = Target.FromPos(rayEnd), PassiveTarget = rayEnd,
				DamageModifiers = Array.Empty<int>(), InaccuracyModifiers = Array.Empty<int>(), RangeModifiers = Array.Empty<int>() }));
			Tick(3);
			Assert.That(victim.Trait<IHealth>().HP, Is.EqualTo(before), "Wide source falloff still must wait for moving particles.");
			for (var elapsed = 0; elapsed < 200 && victim.Trait<IHealth>().HP == before; elapsed++) Tick(1);
			Assert.That(victim.IsDead ? 0 : victim.Trait<IHealth>().HP, Is.LessThan(before), "Moving stream must detect actual warhead radius beyond 512 units.");
			Tick(OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo.SourceFramesToTicks(info.Lifetime)
				+ OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo.SourceFramesToTicks(info.ParticleLifetime) + 20);
			var expiredHP = victim.Trait<IHealth>().HP;
			Tick(30);
			Assert.That(victim.Trait<IHealth>().HP, Is.EqualTo(expiredHP), "Wider detection must not extend stream lifetime.");
			if (victim.IsInWorld) world.Remove(victim);
			world.Remove(shooter);
			Tick(1);
		}

		void VerifyEnabledWeapon(Actor shooter, Player enemy)
		{
			var armament = shooter.TraitsImplementing<Armament>().First(a => !a.IsTraitDisabled);
			var weapon = armament.Weapon;
			var victim = Create("republic-ltnk", new CPos(8, 5), enemy);
			Tick(1);
			var before = victim.Trait<IHealth>().HP;
			var armor = victim.Info.TraitInfos<ArmorInfo>().Select(a => a.Type).ToArray();
			var expected = weapon.Warheads.OfType<OpenRA.Mods.Common.Warheads.DamageWarhead>().Sum(w =>
				OpenRA.Mods.Common.Util.ApplyPercentageModifiers(w.Damage,
					armor.Where(w.Versus.ContainsKey).Select(a => w.Versus[a])));
			Assert.That(expected, Is.GreaterThan(0), $"Actual {armament.Info.Weapon} must damage source tank armor.");
			Impact(weapon, shooter, victim);
			Tick(weapon.Warheads.Select(w => w.Delay).DefaultIfEmpty(0).Max() + 1);
			Assert.That(before - (victim.IsDead ? 0 : victim.Trait<IHealth>().HP), Is.EqualTo(Math.Min(before, expected)),
				$"Center impact from actual {armament.Info.Weapon} must match converted damage and armor verses.");
			if (victim.IsInWorld) world.Remove(victim);
			victim = Create("republic-ltnk", new CPos(8, 5), enemy);
			Tick(1);
			before = victim.Trait<IHealth>().HP;
			Assert.That(weapon.Projectile, Is.Not.Null, "Actual weapon must retain its projectile implementation.");
			var source = shooter.CenterPosition;
			var target = Target.FromActor(victim);
			var projectile = weapon.Projectile.Create(new ProjectileArgs {
				Weapon = weapon, SourceActor = shooter, Source = source, CurrentSource = () => source,
				Facing = (victim.CenterPosition - source).Yaw, CurrentMuzzleFacing = () => (victim.CenterPosition - source).Yaw,
				GuidedTarget = target, PassiveTarget = victim.CenterPosition,
				DamageModifiers = Array.Empty<int>(), InaccuracyModifiers = Array.Empty<int>(), RangeModifiers = Array.Empty<int>() });
			Assert.That(projectile, Is.Not.Null);
			world.Add(projectile);
			Tick(200);
			Assert.That(victim.IsDead ? 0 : victim.Trait<IHealth>().HP, Is.LessThan(before), $"Actual {armament.Info.Weapon} projectile must travel and inflict damage.");
			if (victim.IsInWorld) world.Remove(victim);
			victim = Create("republic-ltnk", new CPos(8, 5), enemy);
			Tick(1);
			before = victim.Trait<IHealth>().HP;
			if (shooter.TraitOrDefault<Aircraft>() is Aircraft flight)
			{
				shooter.CancelActivity();
				flight.SetPosition(shooter, world.Map.CenterOfCell(new CPos(8, 7)) + new WVec(0, 0, flight.Info.CruiseAltitude.Length));
				flight.Facing = (victim.CenterPosition - shooter.CenterPosition).Yaw;
				shooter.Trait<AmmoPool>().GiveAmmo(shooter, 3);
			}
			var attack = shooter.TraitsImplementing<AttackBase>().First(a => !a.IsTraitDisabled);
			attack.AttackTarget(Target.FromActor(victim), AttackSource.Default, false, true);
			for (var i = 0; i < 300 && !victim.IsDead && victim.Trait<IHealth>().HP == before; i++) Tick(1);
			Assert.That(victim.IsDead ? 0 : victim.Trait<IHealth>().HP, Is.LessThan(before), $"Source {shooter.Info.Name} Attack/Armament must actually fire {armament.Info.Weapon}.");
			shooter.CancelActivity();
			if (victim.IsInWorld) world.Remove(victim);
			Tick(20);
		}

		void VerifyWeatherControl(Player enemy)
		{
			var device = Create("republic-caweat", new CPos(3, 22));
			var victim = Create("republic-howi", new CPos(22, 22), enemy);
			var manager = owner.PlayerActor.Trait<SupportPowerManager>();
			Tick(1);
			var power = manager.Powers["WeatherControlDevice"];
			Assert.That(power.Ready, Is.False);
			Tick(power.TotalTicks + 1);
			Assert.That(power.Ready, Is.True, "Weather power must become available after its source recharge interval.");
			var info = device.Info.TraitInfo<OpenRA.Mods.RA2.Traits.SupportPowers.WeatherControlSupportPowerInfo>();
			var health = victim.Trait<IHealth>();
			var before = health.HP;
			manager.ResolveOrder(owner.PlayerActor, new Order("WeatherControlDevice", owner.PlayerActor, Target.FromActor(victim), false));
			Tick(info.Deferment);
			Assert.That(health.HP, Is.EqualTo(before), "Storm damage must wait for source announcement deferment.");
			Tick(info.Duration + 100);
			Assert.That(health.HP, Is.LessThan(before), "Activating the actual weather support power must cause lightning damage.");
			Assert.That(power.Ready, Is.False, "Activation must consume the charge and start recharging.");
			if (!victim.Disposed) victim.Dispose();
			Tick(1);
			victim = Create("republic-howi", new CPos(22, 22), enemy);
			var after = victim.Trait<IHealth>().HP;
			Tick(200);
			Assert.That(victim.Trait<IHealth>().HP, Is.EqualTo(after), "Lightning must stop after the storm and delayed impacts finish.");
			device.Dispose(); victim.Dispose(); Tick(1);
			Console.WriteLine("Republic weather: full source recharge, activation, announcement deferment, actual damage, expiry and recharge reset verified.");
		}

		void VerifyPrismSupport(Player enemy)
		{
			foreach (var supporters in new[] { 0, 1, 8 })
			{
				var tower = Create("republic-ctesla", new CPos(10, 20));
				var helpers = Enumerable.Range(0, supporters).Select(i => Create("republic-ctesla", new CPos(8 + i % 3, 17 + i / 3))).ToArray();
				var victim = Create("republic-howi", new CPos(15, 20), enemy);
				Tick(1);
				var health = victim.Trait<IHealth>();
				var before = health.HP;
				tower.Trait<AttackPrismSupported>().AttackTarget(Target.FromActor(victim), AttackSource.Default, false, true);
				for (var t = 0; t < 100 && health.HP == before; t++) Tick(1);
				Assert.That(before - health.HP, Is.EqualTo(120 * (100 + 150 * supporters) / 100),
					"China prism shot must apply every successful source support bonus, count=" + supporters);
				tower.CancelActivity();
				tower.Dispose(); victim.Dispose();
				foreach (var helper in helpers) helper.Dispose();
				Tick(1);
			}
			Console.WriteLine("Republic prism: actual unsupported, one-supporter and eight-supporter shots use source additive bonuses.");
		}

		void VerifyMissileLaunchers(Player enemy)
		{
			foreach (var name in new[] { "republic-v32", "republic-mboat" })
			{
				foreach (var elite in new[] { false, true })
				{
					var launcher = Create(name, name.EndsWith("mboat", StringComparison.Ordinal) ? new CPos(30, 15) : new CPos(10, 15));
					if (elite) launcher.Trait<GainsExperience>().GiveLevels(2, true);
					Tick(1);
					var spawner = launcher.Trait<MissileSpawnerMaster>();
					var count = spawner.Info.Actors.Length;
					Assert.That(count, Is.EqualTo(name.EndsWith("mboat", StringComparison.Ordinal) ? 2 : 3));
					Assert.That(spawner.SlaveEntries.Count(e => e.IsValid && !e.Actor.IsInWorld), Is.EqualTo(count));
					var victim = Create("republic-howi", new CPos(20, 15), enemy);
					Tick(1);
					var health = victim.Trait<IHealth>();
					var before = health.HP;
					launcher.TraitsImplementing<AttackBase>().Single(a => !a.IsTraitDisabled)
						.AttackTarget(Target.FromActor(victim), AttackSource.Default, false, true);
					var missileName = spawner.Info.Actors[0];
					Actor missile = null;
					for (var tick = 0; tick < 400 && missile == null; tick++)
					{
						Tick(1);
						missile = world.Actors.FirstOrDefault(a => a.Info.Name == missileName && a.Owner == owner);
					}
					Assert.That(missile, Is.Not.Null, name + " must launch its actual child missile.");
					launcher.CancelActivity();
					for (var tick = 0; tick < 600 && !missile.IsDead; tick++) Tick(1);
					Assert.That(missile.IsDead, Is.True, missileName + " must finish flight and detonate.");
					Assert.That(health.HP, Is.LessThan(before), name + " missile must damage the target.");
					Tick(spawner.Info.RespawnTicks * count + 5);
					Assert.That(spawner.SlaveEntries.Count(e => e.IsValid && !e.Actor.IsInWorld), Is.EqualTo(count), name + " must replenish its complete missile load.");
					launcher.Dispose(); victim.Dispose(); Tick(1);
				}
			}
			Console.WriteLine("Republic missiles: actual V3 and missile boat normal/elite launch, flight, impact and complete reload verified.");
		}

		void VerifyReactorBlast(Player enemy)
		{
			var reactor = Create("republic-canrct", new CPos(18, 25));
			var victim = Create("republic-howi", new CPos(17, 25), enemy);
			Tick(1);
			var weapon = world.Map.Rules.Weapons["legacy-custom-nukepayload"];
			var target = Target.FromPos(reactor.CenterPosition);
			var args = new WarheadArgs { Weapon = weapon, SourceActor = reactor, WeaponTarget = target, DamageModifiers = new[] { 50 } };
			var before = victim.Trait<IHealth>().HP;
			weapon.Impact(target, args);
			Tick(weapon.Warheads.Select(w => w.Delay).DefaultIfEmpty(0).Max() + 1);
			var expected = before - victim.Trait<IHealth>().HP;
			Assert.That(expected, Is.GreaterThan(0));
			world.Remove(victim);
			victim = Create("republic-howi", new CPos(17, 25), enemy);
			Tick(1);
			before = victim.Trait<IHealth>().HP;
			reactor.Kill(reactor);
			Tick(weapon.Warheads.Select(w => w.Delay).DefaultIfEmpty(0).Max() + 2);
			Assert.That(before - victim.Trait<IHealth>().HP, Is.EqualTo(expected), "Actual reactor destruction must apply source half-strength payload.");
			world.Remove(victim);
			Console.WriteLine("Republic reactor: actual destruction uses the half-strength source death blast.");
		}

		void VerifyProneFireDamage(Player enemy)
		{
			var shooter = Create("republic-capill", new CPos(5, 20));
			var victim = Create("republic-pla", new CPos(6, 20), enemy);
			Tick(1);
			var weapon = world.Map.Rules.Weapons["legacy-custom-fireballlauncher"];
			var before = victim.Trait<IHealth>().HP;
			Impact(weapon, shooter, victim);
			Tick(1);
			var standingDamage = before - victim.Trait<IHealth>().HP;
			victim.InflictDamage(shooter, new Damage(1, new BitSet<DamageType>("TriggerProne")));
			before = victim.Trait<IHealth>().HP;
			Impact(weapon, shooter, victim);
			Tick(1);
			Assert.That(before - victim.Trait<IHealth>().HP, Is.EqualTo(standingDamage * 6), "Source fire must deal sixfold damage after real prone activation.");
			world.Remove(shooter); world.Remove(victim);
			Console.WriteLine("Republic fire: real prone activation changes source fire damage by exactly 600 percent.");
		}

		void VerifyPsychicAreaFire(Player enemy)
		{
			var shooter = Create("republic-bggy", new CPos(10, 20));
			var nearby = Create("republic-pla", new CPos(11, 20), enemy);
			var distant = Create("republic-pla", new CPos(20, 20), enemy);
			Tick(1);
			shooter.GrantCondition("ifv-psi");
			var weapon = shooter.TraitsImplementing<Armament>().Single(a => !a.IsTraitDisabled).Weapon;
			var projectile = weapon.Projectile.Create(new ProjectileArgs {
				Weapon = weapon, SourceActor = shooter, Source = shooter.CenterPosition,
				CurrentSource = () => shooter.CenterPosition, Facing = WAngle.Zero, CurrentMuzzleFacing = () => WAngle.Zero,
				GuidedTarget = Target.FromActor(distant), PassiveTarget = distant.CenterPosition,
				DamageModifiers = Array.Empty<int>(), InaccuracyModifiers = Array.Empty<int>(), RangeModifiers = Array.Empty<int>() });
			var before = nearby.Trait<IHealth>().HP;
			world.Add(projectile); Tick(2);
			Assert.That(nearby.IsDead || nearby.Trait<IHealth>().HP < before, Is.True, "AreaFire must hit around its vehicle.");
			Assert.That(distant.Trait<IHealth>().HP, Is.EqualTo(distant.Info.TraitInfo<HealthInfo>().HP), "AreaFire must not relocate to the clicked target.");
			foreach (var actor in new[] { shooter, nearby, distant }) if (actor.IsInWorld) world.Remove(actor);
			Console.WriteLine("Republic IFV: psychic AreaFire impacts around the vehicle and leaves the distant clicked target unharmed.");
		}

		void VerifyGunnerWeapons(Player enemy)
		{
			var modes = new[] { "", "ifv-repair", "ifv-mg", "ifv-flak", "ifv-hero", "ifv-sniper", "ifv-tesla",
				"ifv-demo", "ifv-psi", "ifv-deso", "ifv-chrono", "ifv-terror", "ifv-cow" };
			var weapons = new[] { "hovermissile", "repairbullet", "crm60", "crflakguygun", "crmp5", "awpe", "crelectricbolt",
				"crnuke", "crmindcontrol", "crradbeamweapon", "crneutronrifle", "crterrorbomb", "cowshot" };
			for (var mode = 0; mode < modes.Length; mode++)
			{
				var vehicle = Create("republic-bggy", new CPos(10, 10));
				Tick(1);
				if (mode != 0) vehicle.GrantCondition(modes[mode]);
				var enabled = vehicle.TraitsImplementing<Armament>().Where(a => !a.IsTraitDisabled).ToArray();
				Assert.That(enabled.Select(a => a.Info.Weapon), Is.EqualTo(new[] { "legacy-custom-" + weapons[mode] }),
					"Exactly the source-selected gunner weapon must be active for mode " + mode);
				if (mode is 7 or 11)
				{
					var victim = Create("republic-pla", new CPos(10, 9), enemy);
					Tick(1);
					var before = victim.Trait<IHealth>().HP;
					Assert.That(enabled[0].CheckFire(vehicle, vehicle.Trait<Mobile>(), Target.FromActor(victim)), Is.True);
					Tick(5);
					Assert.That(vehicle.IsDead, Is.True, "Suicide passenger mode must destroy the vehicle after firing.");
					Assert.That(victim.IsDead || victim.Trait<IHealth>().HP < before, Is.True, "Suicide weapon must deliver its source blast.");
					if (victim.IsInWorld) world.Remove(victim);
				}
				else world.Remove(vehicle);
			}
			Console.WriteLine("Republic IFV: all 13 source weapon modes activate exclusively; both distinct suicide weapons fire and destroy their transport.");
		}

		void VerifyChinaAircraft()
		{
			var enemy = world.Players.First(p => p.InternalName == "Enemy");
			var airfield = Create("republic-caradr", new CPos(20, 18));
			var plane = Create("republic-j10", new CPos(8, 7));
			Tick(1);
			var flight = plane.Trait<Aircraft>();
			plane.CancelActivity();
			flight.SetPosition(plane, plane.CenterPosition + new WVec(0, 0, flight.Info.CruiseAltitude.Length));
			Assert.That(plane.TraitsImplementing<Armament>().Single(a => !a.IsTraitDisabled).Info.Weapon, Is.EqualTo("legacy-custom-maverick2"));
			VerifyEnabledWeapon(plane, enemy);
			plane.Trait<GainsExperience>().GiveLevels(2, true);
			Tick(1);
			Assert.That(plane.TraitsImplementing<Armament>().Single(a => !a.IsTraitDisabled).Info.Weapon, Is.EqualTo("legacy-custom-maverick2e"));
			var ammo = plane.Trait<AmmoPool>();
			ammo.GiveAmmo(plane, 3);
			plane.CancelActivity();
			flight.SetPosition(plane, world.Map.CenterOfCell(new CPos(8, 7)) + new WVec(0, 0, flight.Info.CruiseAltitude.Length));
			VerifyEnabledWeapon(plane, enemy);
			ammo.TakeAmmo(plane, ammo.CurrentAmmoCount);
			flight.ResolveOrder(plane, new Order("ForceEnter", plane, Target.FromActor(airfield), false));
			for (var i = 0; i < 1500 && (!flight.AtLandAltitude || !ammo.HasFullAmmo); i++) Tick(1);
			Assert.That(flight.ReservedActor, Is.SameAs(airfield), "J10 must recognize the Chinese radar airfield as a service host.");
			Assert.That(flight.AtLandAltitude, Is.True);
			Assert.That(ammo.HasFullAmmo, Is.True, "J10 must replenish all three rounds at the Chinese radar airfield.");
			TestContext.WriteLine("China J10 normal/elite attacks, radar airfield landing and three-round rearm passed.");
			plane.Kill(plane);
			airfield.Kill(airfield);
			Tick(2);
		}

		void VerifyCarrierCycle()
		{
			foreach (var name in new[] { "republic-carrier2", "republic-dest2" })
			{
				var ship = Create(name, new CPos(32, 8));
				Tick(2);
				var parent = ship.Trait<CarrierParent>();
				var count = ship.Info.TraitInfo<CarrierParentInfo>().Actors.Length;
				Assert.That(parent.GetChildrenInsideCount(), Is.EqualTo(count), name + " must start with its source aircraft complement.");
				var children = (BaseSpawnerChildEntry[])typeof(BaseSpawnerParent).GetField("ChildEntries", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(parent);
				var aircraft = children[0].Actor;
				var armament = ship.TraitsImplementing<Armament>().First(a => parent.Info.ArmamentNames.Contains(a.Info.Name));
				var target = Target.FromPos(world.Map.CenterOfCell(new CPos(36, 8)));
				((INotifyAttack)parent).Attacking(ship, target, armament, null);
				Tick(1);
				Assert.That(aircraft.IsInWorld, Is.True, name + " must launch a real child into the world.");
				var ammo = aircraft.Trait<AmmoPool>();
				ammo.TakeAmmo(aircraft, ammo.CurrentAmmoCount);
				aircraft.Trait<CarrierChild>().EnterSpawner(aircraft);
				for (var i = 0; i < 600 && aircraft.IsInWorld; i++) Tick(1);
				Assert.That(aircraft.IsInWorld, Is.False, name + " aircraft must complete its return activity.");
				Assert.That(ammo.HasFullAmmo, Is.True, name + " returning aircraft must refill ammo.");
				Tick(ship.Info.TraitInfo<CarrierParentInfo>().RearmTicks + 1);
				((INotifyAttack)parent).Attacking(ship, target, armament, null);
				Tick(1);
				Assert.That(aircraft.IsInWorld, Is.True, name + " must relaunch the returned aircraft.");
				aircraft.Kill(ship);
				Tick(ship.Info.TraitInfo<CarrierParentInfo>().RespawnTicks + 5);
				Assert.That(children[0].Actor, Is.Not.SameAs(aircraft));
				Assert.That(children[0].IsValid, Is.True, name + " must replace a destroyed aircraft.");
				TestContext.WriteLine(name + " real aircraft launch, return, ammo refill, relaunch and destroyed-child regeneration passed.");
				ship.Kill(ship);
				Tick(2);
			}
		}

		static void Impact(WeaponInfo weapon, Actor shooter, Actor victim) => weapon.Impact(Target.FromActor(victim),
			new WarheadArgs { Weapon = weapon, WeaponTarget = Target.FromActor(victim), SourceActor = shooter, ImpactPosition = victim.CenterPosition, DamageModifiers = Array.Empty<int>() });

		static MiniYamlNode WeaponNode(string name, WeaponInfo weapon)
		{
			var fields = OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(weapon).Nodes
				.Where(n => n.Key != "Projectile" && n.Key != "Warheads" && n.Key != "Report" && n.Key != "StartBurstReport" && n.Key != "AfterFireSound").ToList();
			if (weapon.Projectile != null)
			{
				var visual = new[] { "Image", "TrailImage", "ContrailLength", "BounceSound", "LaunchSounds" };
				var projectile = OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(weapon.Projectile).Nodes.Where(n => !visual.Contains(n.Key)).ToList();
				if (weapon.Projectile is OpenRA.Mods.RA2.Projectiles.RepublicFireStreamInfo) projectile.Add(new MiniYamlNode("Image", ""));
				fields.Add(new MiniYamlNode("Projectile", new MiniYaml(weapon.Projectile.GetType().Name[..^4], projectile)));
			}
			for (var i = 0; i < weapon.Warheads.Count; i++)
			{
				var warhead = weapon.Warheads[i];
				// CreateEffect and LeaveSmudge need pixels; keep every gameplay warhead.
				if (warhead.GetType().Name is "CreateEffectWarhead" or "LeaveSmudgeWarhead" or "ShakeScreenWarhead") continue;
				fields.Add(new MiniYamlNode("Warhead@" + i, new MiniYaml(warhead.GetType().Name[..^7],
					OpenRA.Mods.RA2.Content.LegacyMapRuleCompatibility.SerializeFields(warhead).Nodes)));
			}
			return new MiniYamlNode(name, new MiniYaml(null, fields));
		}
		public void SetUp()
		{
			world = null; mod = null;
			Game.InitializeSettings(Arguments.Empty);
			foreach (var channel in new[] { "debug", "perf", "sound" }) Log.AddChannel(channel, null);
			oldSound = Game.Sound; oldMod = Game.ModData; oldOrders = (OrderManager)typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			Game.Sound = new Sound(new HeadlessPlatform(), Game.Settings.Sound);
			directory = Path.Combine(Path.GetTempPath(), "republic-combat-" + Guid.NewGuid().ToString("N"));
			var modPath = Path.Combine(directory, "republic-combat-test"); Directory.CreateDirectory(modPath);
			var loaded = (Dictionary<string, Assembly>)typeof(ObjectCreator).GetField("ResolvedAssemblies", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			var assemblies = new[] { typeof(MobileInfo).Assembly, typeof(OpenRA.Mods.Cnc.Activities.Teleport).Assembly, typeof(AffectedByTemporalInfo).Assembly, GetType().Assembly };
			foreach (var assembly in assemblies)
			{
				using var input = File.OpenRead(assembly.Location); loaded[CryptoUtil.SHA1Hash(input)] = assembly;
			}
			File.WriteAllText(Path.Combine(modPath, "mod.yaml"), @"Metadata:
	Title: Republic actual combat test
	Version: test
FileSystem: DefaultFileSystem
	Packages:
		$republic-combat-test: test
Rules:
	test|rules.yaml
Weapons:
	test|weapons.yaml
TileSets:
	test|terrain.yaml
ChromeMetrics:
	test|metrics.yaml
Cursors:
	test|cursors.yaml
LoadScreen: BlankLoadScreen
DefaultOrderGenerator: UnitOrderGenerator
TerrainFormat: DefaultTerrain
SpriteSequenceFormat: DefaultSpriteSequence
MapGrid:
	Type: Rectangular
	TileSize: 24,24
GameSpeeds:
	DefaultSpeed: default
	Speeds:
		default:
			Name: Default
			Timestep: 40
			OrderLatency: 3
Assemblies: " + string.Join(", ", assemblies.Select(a => a.Location)) + "\n");
			File.WriteAllText(Path.Combine(modPath, "metrics.yaml"), "Metrics:\n\tWorldSelectCursor: select\n\tWorldDefaultCursor: default\n");
			File.WriteAllText(Path.Combine(modPath, "cursors.yaml"), "Cursors:\n");
			File.WriteAllText(Path.Combine(modPath, "terrain.yaml"), @"General:
	Name: Test
	Id: TEST
Terrain:
	TerrainType@Clear:
		Type: Clear
		Color: 00FF00
	TerrainType@Water:
		Type: Water
		Color: 0000FF
Templates:
	Template@0:
		Id: 0
		Images: unused
		Size: 1,1
		Tiles:
			0: Clear
	Template@1:
		Id: 1
		Images: unused
		Size: 1,1
		Tiles:
			0: Water
");
			var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (root != null && !Directory.Exists(Path.Combine(root.FullName, "OpenRA.Mods.RA2"))) root = root.Parent;
			var actorNodes = new List<MiniYamlNode>();
			var wanted = new[] { "ValuedInfo", "HealthInfo", "ArmorInfo", "TargetableInfo", "BuildingInfo", "MobileInfo", "AttackFrontalInfo", "WeatherControlSupportPowerInfo", "AttackPrismSupportedInfo", "AttackTurretedInfo", "TurretedInfo", "ArmamentInfo", "GrantConditionOnDeployInfo", "GainsExperienceInfo", "FirepowerMultiplierInfo", "ReloadDelayMultiplierInfo", "MustBeDestroyedInfo", "CarrierParentInfo", "CarrierChildInfo", "AircraftInfo", "AttackAircraftInfo", "AmmoPoolInfo", "RearmableInfo", "ReservableInfo", "ExitInfo", "CargoInfo", "RepublicGunnerInfo", "GrantConditionOnAttackInfo", "KillsSelfInfo", "TakeCoverInfo", "MissileSpawnerMasterInfo", "MissileSpawnerSlaveInfo", "BallisticMissileInfo", "HasParentInfo", "ExplodesForMasterInfo", "ExternalConditionInfo", "GrantExternalConditionToSpawnedMissileInfo" };
			foreach (var name in new[] { "republic-cacnst", "republic-pla", "republic-ltnk", "republic-capill", "republic-howi", "republic-canrct", "republic-bggy", "republic-carrier2", "republic-dest2", "republic-hornet", "republic-asw", "republic-j10", "republic-caradr", "republic-caweat", "republic-ctesla", "republic-v32", "republic-mboat", "republic-v3rocket", "republic-dmisl" })
			{
				var nodes = sourceRules.Actors[name].TraitInfos<TraitInfo>().Where(t => wanted.Contains(t.GetType().Name))
					.Select(t => new MiniYamlNode(t.GetType().Name[..^4] + (t.InstanceName == null ? "" : "@" + t.InstanceName), SerializeTrait(t))).ToList();
				if (name == "republic-canrct")
					nodes.Add(new MiniYamlNode("FireWarheadsOnDeath", SerializeTrait(sourceRules.Actors[name].TraitInfo<FireWarheadsOnDeathInfo>())));
				// Animation sounds and muzzle sprite references are presentation only.
				var presentation = new[] { "MuzzleSequence", "DeploySounds", "UndeploySounds", "LevelUpImage", "LevelUpNotification", "LevelUpTextNotification", "TakeoffSounds", "LandingSounds", "LaunchSounds", "ChargeAudio", "PaletteEffectType" };
				nodes = nodes.Select(n => n.WithValue(n.Value.WithNodes(n.Value.Nodes.Where(f => !presentation.Contains(f.Key))))).ToList();
				if (name == "republic-caweat") nodes = nodes.Select(n => n.Key.StartsWith("WeatherControlSupportPower", StringComparison.Ordinal) ? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Where(f => f.Key != "DisplayRadarPing").Append(new MiniYamlNode("DisplayRadarPing", "false")))) : n).ToList();
				nodes.Add(new MiniYamlNode("HitShape", new MiniYaml(null)));
				nodes.Add(new MiniYamlNode("AlwaysVisible", new MiniYaml(null)));
				nodes.Add(new MiniYamlNode("BodyOrientation", new MiniYaml(null, new[] { new MiniYamlNode("QuantizedFacings", "1") })));
				actorNodes.Add(new MiniYamlNode(name, new MiniYaml(null, nodes)));
			}

			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), @"World:
	TintedCellsLayer:
	BuildingInfluence:
	ActorMap:
	ScreenMap:
	Selection:
	ControlGroups:
	CreateMapPlayers:
	Faction:
		Name: Test
		InternalName: cuba
	Locomotor:
		Name: amphibious
		TerrainSpeeds:
			Clear: 100
			Water: 100
	PathFinder:
	BuildingInfluence:
	ResourceLayer:
		ResourceTypes:
			Ore:
				ResourceIndex: 1
				TerrainType: Clear
				AllowedTerrainTypes: Clear
				MaxDensity: 100
	MapOptions:
Player:
	DeveloperMode:
	TechTree:
	SupportPowerManager:
	PlayerResources:
	Shroud:
		FogCheckboxEnabled: false
		ExploredMapCheckboxEnabled: true
" + actorNodes.WriteToString());
			var fixtureRules = MiniYaml.FromFile(Path.Combine(modPath, "rules.yaml"));
			// Exercise canonical water/shore locomotion instead of a fixture-only approximation.
			fixtureRules = fixtureRules.Select(n => n.Key == "World" ? n.WithValue(n.Value.WithNodes(
				n.Value.Nodes.Where(t => t.Key != "Locomotor").Concat(MiniYaml.FromFile(Path.Combine(root.FullName, "mods/ra2/rules/world.yaml")).Single(a => a.Key == "^BaseWorld").Value.Nodes.Where(t => t.Key.StartsWith("Locomotor@"))))) : n).ToList();
			var victory = sourceRules.Actors["player"].TraitInfos<TraitInfo>().Where(t => t is MissionObjectivesInfo or ConquestVictoryConditionsInfo)
				.Select(t => new MiniYamlNode(t.GetType().Name[..^4], t is ConquestVictoryConditionsInfo
					? SerializeTrait(t).WithNodes(SerializeTrait(t).Nodes.Where(n => n.Key != "SuppressNotifications").Append(new MiniYamlNode("SuppressNotifications", "true")))
					: SerializeTrait(t)));
			Assert.That(victory.Count(), Is.EqualTo(2), "Use real source mission objectives and conquest victory conditions.");
			fixtureRules = fixtureRules.Select(n => n.Key == "Player" ? n.WithValue(n.Value.WithNodes(n.Value.Nodes.Concat(victory))) : n).ToList();
			File.WriteAllText(Path.Combine(modPath, "rules.yaml"), fixtureRules.WriteToString());
			var weapons = new[] { "republic-pla", "republic-ltnk", "republic-capill", "republic-howi", "republic-canrct", "republic-bggy", "republic-carrier2", "republic-dest2", "republic-hornet", "republic-asw", "republic-j10", "republic-caradr", "republic-caweat", "republic-ctesla", "republic-v32", "republic-mboat", "republic-v3rocket", "republic-dmisl" }.SelectMany(n => sourceRules.Actors[n].TraitInfos<ArmamentInfo>())
				.Select(a => a.Weapon.ToLowerInvariant()).Distinct().Select(n => WeaponNode(n, sourceRules.Weapons[n])).ToList();
			foreach (var weapon in new[] { "republic-v3rocket", "republic-dmisl" }.SelectMany(n => sourceRules.Actors[n].TraitInfos<ExplodesForMasterInfo>()).Select(t => t.Weapon.ToLowerInvariant()).Distinct())
				weapons.Add(WeaponNode(weapon, sourceRules.Weapons[weapon]));
			weapons.Add(WeaponNode("legacy-custom-republic-lightning", sourceRules.Weapons["legacy-custom-republic-lightning"]));
			weapons.Add(WeaponNode("legacy-custom-nukepayload", sourceRules.Weapons["legacy-custom-nukepayload"]));
			File.WriteAllText(Path.Combine(modPath, "weapons.yaml"), weapons.WriteToString());
			using var manifestCheck = new Manifest("republic-combat-test", new Folder(modPath));
			var installed = new InstalledMods(new[] { directory }, Array.Empty<string>());
			mod = new ModData(installed["republic-combat-test"], installed); Game.ModData = mod;
			using (var map = new Map(mod, mod.DefaultTerrainInfo["TEST"], 48, 32))
			{
				map.RequiresMod = "republic-combat-test";
				for (var y = 1; y < 30; y++)
					for (var x = 28; x < 46; x++) map.Tiles[new CPos(x, y)] = new TerrainTile(1, 0);
				map.SetBounds(new PPos(1, 1), new PPos(46, 30));
				
				map.PlayerDefinitions = MiniYaml.FromString("PlayerReference@Neutral:\n\tName: Neutral\n\tOwnsWorld: true\n\tNonCombatant: true\n\tFaction: cuba\nPlayerReference@Owner:\n\tName: Owner\n\tFaction: cuba\n\tEnemies: Enemy\nPlayerReference@Enemy:\n\tName: Enemy\n\tFaction: cuba\n\tEnemies: Owner\n", "fixture");
				var mapPath = Path.Combine(modPath, "map"); Directory.CreateDirectory(mapPath);
				map.Save(new Folder(mapPath));
			}
			var package = new Folder(Path.Combine(modPath, "map"));
			using var sourceMap = new Map(mod, package);
			mod.MapCache[sourceMap.Uid].UpdateFromMap(package, new Folder(modPath), MapClassification.System, new[] { "republic-combat-test" }, MapGridType.Rectangular, mod.GetRulesYaml());
			var orders = new OrderManager(new EchoConnection());
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, orders);
			world = (World)Activator.CreateInstance(typeof(World), BindingFlags.Instance | BindingFlags.NonPublic, null,
				new object[] { sourceMap.Uid, mod, orders, WorldType.Regular }, null);
			orders.World = world;
			foreach (var actor in new[] { world.WorldActor }.Concat(world.Players.Select(p => p.PlayerActor)))
				foreach (var trait in actor.TraitsImplementing<IWorldLoaded>()) trait.WorldLoaded(world, null);
			owner = world.Players.First(p => p.InternalName == "Owner");
		}

		public void TearDown()
		{
			world?.Dispose(); mod?.Dispose(); Game.Sound?.Dispose(); Game.Sound = oldSound; Game.ModData = oldMod;
			typeof(Game).GetField("OrderManager", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, oldOrders);
			if (directory != null) Directory.Delete(directory, true);
		}

		Actor Create(string type, CPos cell, Player player = null) => world.CreateActor(type,
			new TypeDictionary { new OwnerInit(player ?? owner), new LocationInit(cell) });
		void Tick(int count) { for (var i = 0; i < count; i++) world.Tick(); }

	}
}
