using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	// Called by the private-assets integration fixture after loading its actual source rules.
	// These are admission checks, not acceptance of training, flame combat or teleport gameplay.
	public static class RepublicSpecialMechanicsTest
	{
		static string Value(IniFile source, string section, string key) => source.GetSection(section, true)
			.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value?.Split(';')[0].Trim();
		static int Number(IniFile source, string section, string key) => int.Parse(Value(source, section, key), CultureInfo.InvariantCulture);
		static bool Enabled(string value) => value != null && new[] { "yes", "true", "1" }.Contains(value.ToLowerInvariant());
		static object Field(object info, string name) => info.GetType().GetField(name)?.GetValue(info);
		static int ArmorySyncHash(RepublicArmory armory) => (int)typeof(Sync).GetMethod("Hash", BindingFlags.Static | BindingFlags.NonPublic)
			.Invoke(null, new object[] { armory });

		public static void Run(Ruleset rules, IniFile source)
		{
			Assert.Multiple(() =>
			{
				VerifyTrainingArmory(rules, source);
				VerifyFlameLauncher(rules, source);
				VerifyChronoConfiguration(rules, source);
			});
		}

		public static void VerifySupportBuildings(Ruleset rules, IniFile source)
		{
			var repair = rules.Actors["republic-cadept"].TraitInfo<RepairsUnitsInfo>();
			Assert.That(repair.HpPerStep, Is.EqualTo(Number(source, "General", "RepairStep")));
			Assert.That(repair.Interval, Is.EqualTo(24));
			Assert.That(repair.ValuePercentage, Is.EqualTo(15));
			Assert.That(rules.Actors["republic-howi"].TraitInfo<RepairableInfo>().RepairActors, Does.Contain("republic-cadept"));
			Assert.That(rules.Actors["republic-caspysat"].HasTraitInfo<RevealsMapInfo>(), Is.True);
			Assert.That(rules.Actors["republic-sub2"].TraitInfo<DetectCloakedInfo>().Range.Length,
				Is.EqualTo(Number(source, "SUB2", "SensorsSight") * 1024));
		}

		public static void VerifyWeatherControl(Ruleset rules, IniFile source)
		{
			var power = rules.Actors["republic-caweat"].TraitInfo<OpenRA.Mods.RA2.Traits.SupportPowers.WeatherControlSupportPowerInfo>();
			Assert.That(power.Duration, Is.EqualTo(300));
			Assert.That(power.Deferment, Is.EqualTo(417));
			Assert.That(power.HitDelay, Is.EqualTo(17));
			Assert.That(power.ScatterDelay, Is.EqualTo(8));
			Assert.That(power.ChargeInterval, Is.EqualTo(15000));
			Assert.That(power.WeaponInfo.Warheads.OfType<OpenRA.Mods.Common.Warheads.DamageWarhead>().First().Damage,
				Is.EqualTo(Number(source, "General", "LightningDamage")));
		}

		public static void VerifyPrismSupport(Ruleset rules, IniFile source)
		{
			var tower = rules.Actors["republic-ctesla"];
			var attack = tower.TraitInfo<AttackPrismSupportedInfo>();
			var count = Number(source, "General", "PrismSupportMax");
			Assert.That(attack.MaxSupporters, Is.EqualTo(count));
			Assert.That(attack.ReloadDelay, Is.EqualTo(100));
			Assert.That(attack.ReceiverOffset.Z, Is.EqualTo(Number(source, "General", "PrismSupportHeight") * 4));
			for (var i = 1; i <= count; i++)
				Assert.That(tower.TraitInfos<FirepowerMultiplierInfo>().Single(t => t.InstanceName == "RepublicPrism" + i).Modifier,
					Is.EqualTo(100 + 150 * i));
		}

		public static void VerifyTransportConfiguration(Ruleset rules, IniFile source)
		{
			foreach (var name in new[] { "PLA", "GHOST2", "CHAR", "LTNK", "HOWI", "CMCV" })
				Assert.That(rules.Actors["republic-" + name.ToLowerInvariant()].TraitInfo<PassengerInfo>().Weight,
					Is.EqualTo(Number(source, name, "Size")), name + " must consume its source number of transport slots.");
			foreach (var name in new[] { "BGGY", "SEEK", "CAPC" })
				Assert.That(rules.Actors["republic-" + name.ToLowerInvariant()].TraitInfo<CargoInfo>().MaxWeight,
					Is.EqualTo(Number(source, name, "Passengers")));
		}

		public static void VerifyMissilePayloads(Ruleset rules, IniFile source)
		{
			foreach (var pair in new[] { (actor: "v3rocket", prefix: "V3Rocket"), (actor: "dmisl", prefix: "DMisl") })
			{
				var actor = rules.Actors["republic-" + pair.actor];
				foreach (var elite in new[] { false, true })
				{
					var explosion = actor.TraitInfos<ExplodesForMasterInfo>().Single(t => t.InstanceName == (elite ? "Elite" : null));
					var expected = Number(source, "General", pair.prefix + (elite ? "EliteDamage" : "Damage"));
					Assert.That(explosion.WeaponInfo.Warheads.OfType<OpenRA.Mods.Common.Warheads.DamageWarhead>().First().Damage,
						Is.EqualTo(expected), pair.actor + " source impact payload " + elite);
				}
			}
			Assert.That(rules.Weapons["legacy-custom-v3launcher"].MinRange.Length, Is.EqualTo(5 * 1024));
			Assert.That(rules.Weapons["legacy-custom-dredlauncher"].MinRange.Length, Is.EqualTo(8 * 1024));
		}

		public static void VerifyTrainingArmory(Ruleset rules, IniFile source)
		{
			Assert.That(Enabled(Value(source, "CAARMR", "Armory")), Is.True, "This scenario requires the source training armory.");
			var armory = rules.Actors["republic-caarmr"];
			Assert.That(armory.TraitInfo<BuildableInfo>().BuildLimit, Is.EqualTo(Number(source, "CAARMR", "BuildLimit")));
			Assert.That(armory.TraitInfos<TraitInfo>().Any(t => t.GetType().Name == "RepublicArmoryInfo"), Is.True,
				"Source CAARMR Armory=yes needs an executable infantry training trait; inheriting CARUFGL only creates a civilian building. A World test must then train an infantry actor and verify promotion, exit and permanent exhaustion.");
			Assert.That(rules.Actors["republic-pla"].TraitInfos<TraitInfo>().Any(t => t.GetType().Name == "RepublicArmoryTrainingInfo"), Is.True,
				"Source infantry must expose an actual enter/training order, not a prerequisite-only armory bonus.");
			var info = armory.TraitInfoOrDefault<RepublicArmoryInfo>();
			if (info != null) Assert.That(info.Charges, Is.EqualTo(Number(source, "CAARMR", "Ammo")));
		}

		public static void VerifyTrainingOrders(Actor armoryActor, Actor[] trainees, IniFile source, Action<int> tick)
		{
			var armory = armoryActor.Trait<RepublicArmory>();
			var charges = Number(source, "CAARMR", "Ammo");
			Assert.That(trainees, Has.Length.EqualTo(charges + 1), "Provide fresh infantry for all source charges and one exhaustion attempt.");
			Assert.That(armory.RemainingCharges, Is.EqualTo(charges));
			var previousHash = ArmorySyncHash(armory);
			for (var i = 0; i < trainees.Length; i++)
			{
				var trainee = trainees[i];
				var experience = trainee.Trait<GainsExperience>();
				Assert.That(experience.Level, Is.Zero);
				trainee.Trait<RepublicArmoryTraining>().ResolveOrder(trainee,
					new Order("RepublicArmoryTrain", trainee, Target.FromActor(armoryActor), false));
				for (var elapsed = 0; elapsed < 500 && i < charges && experience.Level != experience.MaxLevel; elapsed++) tick(1);
				for (var elapsed = 0; elapsed < 500 && trainee.CurrentActivity != null; elapsed++) tick(1);
				Assert.That(trainee.IsDead || trainee.Disposed || !trainee.IsInWorld, Is.False, "Training must return the original infantry alive.");
				Assert.That(trainee.CurrentActivity, Is.Null, "Training must complete its exit activity.");
				Assert.That(experience.Level, Is.EqualTo(i < charges ? experience.MaxLevel : 0));
				Assert.That(armory.RemainingCharges, Is.EqualTo(Math.Max(0, charges - i - 1)));
				var currentHash = ArmorySyncHash(armory);
				Assert.That(currentHash == previousHash, Is.EqualTo(i >= charges), "Every consumed training charge must affect the real engine sync hash; exhaustion must leave it unchanged.");
				previousHash = currentHash;
				if (i < charges)
				{
					var beforeRepeat = armory.RemainingCharges;
					Assert.That(armory.TryTrain(trainee), Is.False, "An already elite trainee must not consume another charge.");
					Assert.That(armory.RemainingCharges, Is.EqualTo(beforeRepeat));
				}
				// Clear the fixture entrance after each completed walking trainee.
				trainee.Trait<Mobile>().SetPosition(trainee, new CPos(5 + i, 10));
			}
			// Armory=yes suppresses ammo regeneration in the original game, even with Reload set.
			tick(1000);
			Assert.That(armory.RemainingCharges, Is.Zero, "A source armory must remain exhausted after waiting.");
		}

		public static void VerifyConcurrentTrainingOrders(Actor armoryActor, Actor[] trainees, IniFile source, Action<int> tick)
		{
			var charges = Number(source, "CAARMR", "Ammo");
			Assert.That(trainees, Has.Length.EqualTo(charges + 1));
			var armory = armoryActor.Trait<RepublicArmory>();
			Assert.That(armory.RemainingCharges, Is.EqualTo(charges));
			foreach (var trainee in trainees)
				trainee.Trait<RepublicArmoryTraining>().ResolveOrder(trainee,
					new Order("RepublicArmoryTrain", trainee, Target.FromActor(armoryActor), false));
			for (var elapsed = 0; elapsed < 1000; elapsed++)
			{
				tick(1);
				for (var i = 0; i < trainees.Length; i++)
					if (trainees[i].CurrentActivity == null && trainees[i].Trait<GainsExperience>().Level > 0)
						trainees[i].Trait<Mobile>().SetPosition(trainees[i], new CPos(5 + i, 10));
			}
			Assert.That(trainees.Count(t => t.Trait<GainsExperience>().Level == t.Trait<GainsExperience>().MaxLevel), Is.EqualTo(charges),
				"Simultaneous arrivals must debit each successful promotion once and reject the extra trainee.");
			Assert.That(armory.RemainingCharges, Is.Zero);
			Assert.That(trainees.All(t => !t.IsDead && t.IsInWorld), Is.True);
		}

		public static void VerifyEnemyTrainingRejected(Actor armoryActor, Actor enemy, Action<int> tick)
		{
			var armory = armoryActor.Trait<RepublicArmory>();
			var before = armory.RemainingCharges;
			var experience = enemy.Trait<GainsExperience>().Level;
			Assert.That(armoryActor.Owner.RelationshipWith(enemy.Owner), Is.EqualTo(PlayerRelationship.Enemy));
			Assert.That(armory.CanTrain(enemy), Is.False);
			Assert.That(armory.TryTrain(enemy), Is.False);
			enemy.Trait<RepublicArmoryTraining>().ResolveOrder(enemy,
				new Order("RepublicArmoryTrain", enemy, Target.FromActor(armoryActor), false));
			tick(20);
			Assert.That(armory.RemainingCharges, Is.EqualTo(before));
			Assert.That(enemy.Trait<GainsExperience>().Level, Is.EqualTo(experience));
		}

		public static void VerifyCaptureCancelsTraining(Actor armoryActor, Actor trainee, Player capturingEnemy, Action<int> tick)
		{
			var armory = armoryActor.Trait<RepublicArmory>();
			var before = armory.RemainingCharges;
			var level = trainee.Trait<GainsExperience>().Level;
			Assert.That(armory.CanTrain(trainee), Is.True);
			Assert.That(capturingEnemy.RelationshipWith(trainee.Owner), Is.EqualTo(PlayerRelationship.Enemy));
			trainee.Trait<RepublicArmoryTraining>().ResolveOrder(trainee,
				new Order("RepublicArmoryTrain", trainee, Target.FromActor(armoryActor), false));
			armoryActor.ChangeOwner(capturingEnemy);
			tick(500);
			Assert.That(armoryActor.Owner, Is.EqualTo(capturingEnemy));
			Assert.That(armory.RemainingCharges, Is.EqualTo(before), "Ownership change while approaching must invalidate training without spending charges.");
			Assert.That(trainee.Trait<GainsExperience>().Level, Is.EqualTo(level));
			Assert.That(trainee.IsDead, Is.False);
		}

		public static void VerifyFlameLauncher(Ruleset rules, IniFile source)
		{
			var name = Value(source, "CAPILL", "Primary");
			Assert.That(Enabled(Value(source, name, "UseFireParticles")), Is.True);
			var armament = rules.Actors["republic-capill"].TraitInfos<ArmamentInfo>().First(a => a.Name == "primary");
			var weapon = rules.Weapons[armament.Weapon.ToLowerInvariant()];
			Assert.That(weapon.Burst, Is.EqualTo(Number(source, name, "Burst")));
			Assert.That(weapon.Range.Length, Is.EqualTo((int)(decimal.Parse(Value(source, name, "Range"), CultureInfo.InvariantCulture) * 1024)));
			var baselineArmament = rules.Actors["gapill"].TraitInfos<ArmamentInfo>().First(a => a.Name == "primary");
			var baseline = rules.Weapons[baselineArmament.Weapon.ToLowerInvariant()];
			Assert.That(weapon.Projectile?.GetType(), Is.Not.EqualTo(baseline.Projectile?.GetType()),
				"CAPILL FireballLauncher UseFireParticles=yes / AttachedParticleSystem=FireStreamSys2 requires a fire-stream runtime mechanism. A copied GAPILL bullet with Damage=3 does not implement particle lifetime or AmbientDamage=3. Follow with a World test of stream damage, target armor, burst timing and flame death.");
		}

		// Call with a real source PLA in a clear World; ticks must advance that World only.
		public static void VerifyChronoCooldown(Actor pla, IniFile source, Action<int> tick)
		{
			var chrono = pla.TraitsImplementing<IResolveOrder>().Single(t => t.GetType().Name == "PortableChrono");
			var canTeleport = chrono.GetType().GetProperty("CanTeleport");
			Assert.That(canTeleport, Is.Not.Null);
			if (canTeleport == null) return;
			var start = pla.Location;
			foreach (var cells in new[] { 4, 10 })
			{
				var destination = start + new CVec(cells, 0);
				var origin = pla.CenterPosition;
				var expected = ChronoInfantryTiming.ChargeTicks((pla.World.Map.CenterOfCell(destination) - origin).Length,
					Number(source, "General", "ChronoDistanceFactor"), Number(source, "General", "ChronoMinimumDelay"));
				Assert.That(canTeleport.GetValue(chrono), Is.EqualTo(true));
				chrono.ResolveOrder(pla, new Order("PortableChronoTeleport", pla, Target.FromCell(pla.World, destination), false));
				for (var travel = 0; travel < 100 && pla.Location != destination; travel++) tick(1);
				Assert.That(pla.Location, Is.EqualTo(destination), "PLA must actually teleport to the clear requested cell.");
				Assert.That(canTeleport.GetValue(chrono), Is.EqualTo(false), "PLA must pause after teleporting.");
				var remaining = 0;
				while (!(bool)canTeleport.GetValue(chrono) && remaining <= expected + 1) { tick(1); remaining++; }
				Assert.That(remaining, Is.EqualTo(expected).Or.EqualTo(expected - 1), "Cooldown must follow actual teleport distance, allowing one arrival-frame tick.");
				start = pla.Location;
			}
		}

		public static void VerifyChronoConfiguration(Ruleset rules, IniFile source)
		{
			Assert.That(rules.Actors["republic-pla"].TraitInfos<TraitInfo>().Any(t => t.GetType().Name == "PortableChronoInfo"), Is.False,
				"PLA must run even when imported source accidentally enables Teleporter.");
			Assert.That(rules.Actors["republic-pla"].TraitInfo<MobileInfo>().PauseOnCondition.Expression, Does.Not.Contain("chrono-recharge"));
		}
	}
}
