using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Activities;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Saves;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Saves;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class GameSavePersistentCallbacksTest
	{
		const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
		const string TeslaSignal = "OpenRA.Mods.Cnc.Traits.INotifyTeslaCharging.Charging";
		const string SupportSignal = "OpenRA.Mods.Common.Traits.INotifySupportPower.";
		const string SupportOverlay = "Render.WithSupportPowerChargedOverlay";

		static object Empty(Type type) => FormatterServices.GetUninitializedObject(type);
		static Type Trait(string mod, string name) => Type.GetType($"OpenRA.Mods.{mod}.Traits.{name}, OpenRA.Mods.{mod}", true);
		static FieldInfo Field(object value, string name) => value.GetType().GetField(name, Members);
		static object Get(object value, string name) => Field(value, name).GetValue(value);
		static void Set(object value, string name, object fieldValue) => Field(value, name).SetValue(value, fieldValue);

		// Use the actual callbacks from the shipping assemblies. Compiler-assigned
		// lambda ordinals vary between methods and are not hardcoded here.
		static T Bind<T>(Type trait, string trigger, object target = null) where T : Delegate
		{
			var signature = typeof(T).GetMethod("Invoke");
			var method = trait.GetNestedTypes(BindingFlags.NonPublic).Prepend(trait)
				.SelectMany(t => t.GetMethods(Members)).Single(m =>
					(m.Name == trigger || m.Name.StartsWith("<" + trigger + ">b__", StringComparison.Ordinal)) &&
					m.ReturnType == signature.ReturnType && m.GetParameters().Select(p => p.ParameterType)
						.SequenceEqual(signature.GetParameters().Select(p => p.ParameterType)));
			return method.CreateDelegate<T>(target ?? Empty(method.DeclaringType));
		}

		static IReadOnlyDictionary<string, object> RoundTrip(Dictionary<string, object> roots)
		{
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var bytes = codec.Capture(roots);
			var restored = codec.Restore(bytes);
			Assert.That(codec.Capture(restored), Is.EqualTo(bytes));
			return restored;
		}

		[Test]
		public void LegacyMapCompatibilitySurvivesCaptureAndRestore()
		{
			// Imported maps add this fieldless trait to World. The actor and its trait
			// index must still refer to the same instance after restoring the graph.
			var type = Trait("RA2", "LegacyMapCompatibility");
			var marker = Activator.CreateInstance(type);
			var restored = RoundTrip(new Dictionary<string, object>
			{
				["worldTrait"] = marker, ["traitIndex"] = marker
			});
			Assert.That(restored["worldTrait"].GetType(), Is.EqualTo(type));
			Assert.That(restored["worldTrait"], Is.Not.SameAs(marker));
			Assert.That(restored["traitIndex"], Is.SameAs(restored["worldTrait"]));
		}

		// Use the production resource walker with just the named World rule subtree.
		// No renderer, live timer, or rule object may enter the restored mutable graph.
		static GameSaveSnapshotBindings TimerBindings(LegacyMapTimedBuildingInfo info, LegacyMapTimedBuilding live)
		{
			var bindings = (GameSaveSnapshotBindings)Empty(typeof(GameSaveSnapshotBindings));
			Set(bindings, "keys", new Dictionary<object, string>(ReferenceEqualityComparer.Instance));
			Set(bindings, "values", new Dictionary<string, object>(StringComparer.Ordinal));
			Set(bindings, "traversed", new HashSet<object>(ReferenceEqualityComparer.Instance));
			Set(bindings, "fieldCache", new Dictionary<Type, FieldInfo[]>());
			Set(bindings, "mutableTraits", new HashSet<object>(ReferenceEqualityComparer.Instance) { live });
			var type = info.GetType();
			var identity = Uri.EscapeDataString(type.Assembly.GetName().Name + "/" + type.FullName);
			var path = "actor-info/world/trait/" + identity + "/named/" + Uri.EscapeDataString(info.InstanceName) + "/0";
			typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members).Invoke(bindings, new object[] { path, info });
			Assert.That(bindings.TryGetKey(info, out var key), Is.True);
			Assert.That(bindings.Resolve(key), Is.SameAs(info));
			Assert.That(bindings.TryGetKey(live, out _), Is.False);
			return bindings;
		}

		[TestCase(false)]
		[TestCase(true)]
		[NonParallelizable]
		public void LegacyMapTimedBuildingSurvivesCaptureAndRestore(bool repeat)
		{
			// Same asset-free World as LegacyMapTriggerRuntimeTest. Drive the timer
			// explicitly and let World.Tick drain the real frame-end placement tasks.
			var fixture = new Ra2CrateRewardTest();
			fixture.SetUp();
			try
			{
				var world = (World)Get(fixture, "world");
				world.Map.Rules.Actors["base"].TraitInfo<OpenRA.Mods.Common.Traits.BuildingInfo>().TerrainTypes.Add("Clear");
				var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
				LegacyMapTimedBuildingInfo Rule(string name)
				{
					var settings = new MiniYaml(null, new[]
					{
						new MiniYamlNode("Actor", "base"), new MiniYamlNode("Location", "5,5"),
						new MiniYamlNode("DelayTicks", "3"), new MiniYamlNode("Repeat", repeat ? "True" : "False")
					});
					var rule = new MiniYamlNode("LegacyMapTimedBuilding@" + name, settings);
					var actor = new ActorInfo(Game.ModData.ObjectCreator, "world", new MiniYaml(null, new[] { rule }));
					return actor.TraitInfos<LegacyMapTimedBuildingInfo>().Single();
				}

				LegacyMapTimedBuilding Reload(LegacyMapTimedBuilding timer)
				{
					var original = (LegacyMapTimedBuildingInfo)Get(timer, "info");
					var bytes = codec.Capture(new Dictionary<string, object> { ["timer"] = timer }, TimerBindings(original, timer));
					// A different instance of the same type must never be accepted as a fallback.
					Assert.Throws<System.IO.InvalidDataException>(() => codec.Restore(bytes, TimerBindings(Rule("1"), timer)));
					var fresh = Rule("0");
					var bindings = TimerBindings(fresh, timer);
					var restored = codec.Restore(bytes, bindings);
					var loaded = (LegacyMapTimedBuilding)restored["timer"];
					Assert.That(loaded, Is.Not.SameAs(timer));
					Assert.That(Get(loaded, "info"), Is.SameAs(fresh));
					Assert.That(Get(loaded, "info"), Is.Not.SameAs(original));
					Assert.That(Get(loaded, "elapsed"), Is.EqualTo(Get(timer, "elapsed")));
					Assert.That(Get(loaded, "finished"), Is.EqualTo(Get(timer, "finished")));
					Assert.That(codec.Capture(restored, bindings), Is.EqualTo(bytes));
					return loaded;
				}

				void Advance(LegacyMapTimedBuilding timer, int ticks)
				{
					for (var i = 0; i < ticks; i++)
					{
						timer.Tick(world.WorldActor);
						world.Tick();
					}
				}

				IEnumerable<Actor> Buildings() => world.Actors.Where(a => a.Info.Name == "base");
				var init = new ActorInitializer(world.WorldActor, new OpenRA.Primitives.TypeDictionary());
				var source = (LegacyMapTimedBuilding)Rule("0").Create(init);
				Advance(source, 2);
				var active = Reload(source);
				Assert.That(Get(active, "elapsed"), Is.EqualTo(2));
				Assert.That(Buildings(), Is.Empty);
				Advance(active, 1);
				var first = Buildings().Single();
				Assert.That(first.Owner.InternalName, Is.EqualTo("Neutral"));
				Assert.That(first.Location, Is.EqualTo(new CPos(5, 5)));
				Assert.That(Get(source, "elapsed"), Is.EqualTo(2));
				Assert.That(Get(active, "elapsed"), Is.EqualTo(0));
				var again = Reload(active);
				Assert.That(Get(again, "finished"), Is.EqualTo(!repeat));
				Advance(again, 3);
				Assert.That(Buildings().Single(), Is.SameAs(first));
				first.Dispose();
				world.Tick();
				Advance(again, 1);
				var pending = Reload(again);
				Assert.That(Get(pending, "elapsed"), Is.EqualTo(repeat ? 1 : 0));
				Advance(pending, 1);
				Assert.That(Buildings(), Is.Empty);
				Advance(pending, 1);
				if (repeat)
				{
					var replacement = Buildings().Single();
					Assert.That(replacement.ActorID, Is.Not.EqualTo(first.ActorID));
					Assert.That(replacement.Owner.InternalName, Is.EqualTo("Neutral"));
					Assert.That(replacement.Location, Is.EqualTo(new CPos(5, 5)));
				}
				else
					Assert.That(Buildings(), Is.Empty);
			}
			finally
			{
				fixture.TearDown();
			}
		}

		// Exercise the normal Actor constructor and the trait list observed by a save.
		// Extend the private headless fixture only, without requiring expansion assets.
		static void RepublicWorld(Action<World, Player> verify)
		{
			var fixture = new Ra2CrateRewardTest();
			fixture.SetUp();
			try
			{
				var world = (World)Get(fixture, "world");
				var rules = (Dictionary<string, ActorInfo>)Get(world.Map.Rules.Actors, "dict");
				void Extend(string name, string parent, params OpenRA.Traits.TraitInfo[] additions)
				{
					var inherited = rules[parent].TraitInfos<OpenRA.Traits.TraitInfo>();
					rules.Add(name, new ActorInfo(name, inherited.Concat(additions).ToArray()));
				}

				var armory = new RepublicArmoryInfo();
				Set(armory, "Charges", 2);
				var cargo = new OpenRA.Mods.Common.Traits.CargoInfo();
				Set(cargo, "MaxWeight", 1);
				Extend("school", "base", armory);
				Extend("recruit", "collector", new RepublicArmoryTrainingInfo(), new OpenRA.Mods.Common.Traits.PassengerInfo());
				Extend("carrier", "collector", cargo, GunnerRule());
				verify(world, (Player)Get(fixture, "owner"));
			}
			finally
			{
				fixture.TearDown();
			}
		}

		static RepublicGunnerInfo GunnerRule()
		{
			var info = new RepublicGunnerInfo();
			info.PassengerConditions.Add("recruit", "mounted");
			return info;
		}

		static Actor SpawnRepublic(World world, Player owner, string name, int x, bool active = true) =>
			world.CreateActor(active, name, new OpenRA.Primitives.TypeDictionary { new OwnerInit(owner), new LocationInit(new CPos(x, 5)) });

		static T SavedRepublicTrait<T>(Actor actor) where T : class
		{
			actor.World.Tick();
			var entry = actor.World.CaptureSnapshotState().ActorTraits.Single(a => ReferenceEquals(a.Actor, actor));
			var trait = entry.Traits.OfType<T>().Single();
			Assert.That(trait, Is.SameAs(actor.Trait<T>()));
			return trait;
		}

		// Bind only the immutable, unnamed actor rule. Attempting the same walk on
		// a live component must be rejected even if it has no mutable fields.
		static T ReloadRepublicTrait<T>(Actor actor, T live, OpenRA.Traits.TraitInfo fresh) where T : class
		{
			GameSaveSnapshotBindings Bind(string actorName, OpenRA.Traits.TraitInfo info)
			{
				var bindings = (GameSaveSnapshotBindings)Empty(typeof(GameSaveSnapshotBindings));
				Set(bindings, "keys", new Dictionary<object, string>(ReferenceEqualityComparer.Instance));
				Set(bindings, "values", new Dictionary<string, object>(StringComparer.Ordinal));
				Set(bindings, "traversed", new HashSet<object>(ReferenceEqualityComparer.Instance));
				Set(bindings, "fieldCache", new Dictionary<Type, FieldInfo[]>());
				Set(bindings, "mutableTraits", new HashSet<object>(ReferenceEqualityComparer.Instance) { live });
				var type = info.GetType();
				var identity = Uri.EscapeDataString(type.Assembly.GetName().Name + "/" + type.FullName);
				var path = "actor-info/" + Uri.EscapeDataString(actorName) + "/trait/" + identity + "/unnamed/0";
				var walk = typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members);
				walk.Invoke(bindings, new object[] { path, info });
				Assert.That(bindings.TryGetKey(info, out var key), Is.True);
				Assert.That(bindings.Resolve(key), Is.SameAs(info));
				var rejection = Assert.Throws<TargetInvocationException>(() => walk.Invoke(bindings, new object[] { path, live }));
				Assert.That(rejection.InnerException, Is.TypeOf<System.IO.InvalidDataException>());
				Assert.That(bindings.TryGetKey(live, out _), Is.False);
				return bindings;
			}

			var original = (OpenRA.Traits.TraitInfo)Get(live, "info");
			Assert.That(actor.Info.TraitInfos<OpenRA.Traits.TraitInfo>(), Does.Contain(original));
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var bytes = codec.Capture(new Dictionary<string, object> { ["trait"] = live, ["index"] = live }, Bind(actor.Info.Name, original));
			Assert.Throws<System.IO.InvalidDataException>(() => codec.Restore(bytes, Bind("wrong-actor", fresh)));
			var bindings = Bind(actor.Info.Name, fresh);
			var restored = codec.Restore(bytes, bindings);
			var loaded = (T)restored["trait"];
			Assert.That(loaded, Is.Not.SameAs(live));
			Assert.That(restored["index"], Is.SameAs(loaded));
			Assert.That(Get(loaded, "info"), Is.SameAs(fresh));
			Assert.That(Get(loaded, "info"), Is.Not.SameAs(original));
			Assert.That(codec.Capture(restored, bindings), Is.EqualTo(bytes));
			return loaded;
		}

		[Test, NonParallelizable]
		public void RepublicSnapshotArmoryPreservesActorIdentityAndRemainingCharges()
		{
			RepublicWorld((world, owner) =>
			{
				var building = SpawnRepublic(world, owner, "school", 4);
				var first = SpawnRepublic(world, owner, "recruit", 5);
				var next = SpawnRepublic(world, owner, "recruit", 6);
				var reserve = SpawnRepublic(world, owner, "recruit", 7);
				var live = building.Trait<RepublicArmory>();
				Assert.That(live.TryTrain(first), Is.True);
				Assert.That(live.RemainingCharges, Is.EqualTo(1));
				Assert.That(SavedRepublicTrait<RepublicArmory>(building), Is.SameAs(live));

				// Project the host to its mutable actor identity, avoiding the unrelated
				// presentation, player, and map graphs. Never bind an actor as a rule.
				var identity = (Actor)Empty(typeof(Actor));
				Set(identity, "ActorID", building.ActorID);
				Set(identity, "<IsInWorld>k__BackingField", building.IsInWorld);
				var sample = (RepublicArmory)typeof(object).GetMethod("MemberwiseClone", Members).Invoke(live, null);
				Set(sample, "self", identity);
				var saved = RoundTrip(new Dictionary<string, object> { ["armory"] = sample, ["building"] = identity, ["index"] = sample });
				var loaded = (RepublicArmory)saved["armory"];
				var restored = (Actor)saved["building"];
				Assert.That(loaded, Is.Not.SameAs(sample));
				Assert.That(loaded, Is.SameAs(saved["index"]));
				Assert.That(Get(loaded, "self"), Is.SameAs(restored));
				Assert.That(restored, Is.Not.SameAs(identity));
				Assert.That(restored.ActorID, Is.EqualTo(building.ActorID));
				Assert.That(loaded.RemainingCharges, Is.EqualTo(1));
				Set(restored, "<Owner>k__BackingField", owner);
				Assert.That(loaded.TryTrain(first), Is.False);
				Assert.That(loaded.TryTrain(next), Is.True);
				var experience = next.Trait<OpenRA.Mods.Common.Traits.GainsExperience>();
				Assert.That(experience.Level, Is.EqualTo(experience.MaxLevel));
				Assert.That(loaded.RemainingCharges, Is.Zero);
				Assert.That(loaded.TryTrain(reserve), Is.False);
				Assert.That(live.RemainingCharges, Is.EqualTo(1));
			});
		}

		[Test, NonParallelizable]
		public void RepublicSnapshotTrainingRebindsRulesAndIssuesOrders()
		{
			RepublicWorld((world, owner) =>
			{
				var recruit = SpawnRepublic(world, owner, "recruit", 4);
				var building = SpawnRepublic(world, owner, "school", 5);
				var live = SavedRepublicTrait<RepublicArmoryTraining>(recruit);
				var fresh = new RepublicArmoryTrainingInfo();
				var loaded = ReloadRepublicTrait(recruit, live, fresh);
				var order = loaded.IssueOrder(recruit, loaded.Orders.Single(), OpenRA.Traits.Target.FromActor(building), true);
				Assert.That(order.OrderString, Is.EqualTo("RepublicArmoryTrain"));
				Assert.That(order.Target.Actor, Is.SameAs(building));
				Assert.That(order.Queued, Is.True);
				Assert.That(loaded.VoicePhraseForOrder(recruit, order), Is.EqualTo(fresh.Voice));
			});
		}

		[Test, NonParallelizable]
		public void RepublicSnapshotGunnerRestoresAndReleasesPassengerCondition()
		{
			RepublicWorld((world, owner) =>
			{
				var carrier = SpawnRepublic(world, owner, "carrier", 4);
				var recruit = SpawnRepublic(world, owner, "recruit", 5, false);
				var cargo = carrier.Trait<OpenRA.Mods.Common.Traits.Cargo>();
				world.Tick();
				Assert.That(cargo.Load(carrier, recruit), Is.True);
				var live = SavedRepublicTrait<RepublicGunner>(carrier);
				var token = (int)Get(live, "token");
				Assert.That(carrier.TokenValid(token), Is.True);
				var loaded = ReloadRepublicTrait(carrier, live, GunnerRule());
				Assert.That(Get(loaded, "condition"), Is.EqualTo("mounted"));
				Assert.That(Get(loaded, "token"), Is.EqualTo(token));

				// Re-index the restored listener exactly once so Cargo.Unload invokes
				// it instead of also notifying the stale pre-save listener.
				var entries = world.CaptureSnapshotState().ActorTraits;
				Set(world, "TraitDict", Activator.CreateInstance(Field(world, "TraitDict").FieldType, true));
				foreach (var entry in entries)
					foreach (var trait in entry.Traits)
						entry.Actor.AddTrait(ReferenceEquals(trait, live) ? loaded : trait);
				Assert.That(carrier.Trait<RepublicGunner>(), Is.SameAs(loaded));
				Assert.That(cargo.Unload(carrier), Is.SameAs(recruit));
				Assert.That(carrier.TokenValid(token), Is.False);
				Assert.That(Get(loaded, "token"), Is.EqualTo(Actor.InvalidConditionToken));
				Assert.That(Get(loaded, "condition"), Is.Null);
				Assert.That(cargo.Load(carrier, recruit), Is.True);
				var replacement = (int)Get(loaded, "token");
				Assert.That(replacement, Is.Not.EqualTo(token));
				Assert.That(carrier.TokenValid(replacement), Is.True);
				Assert.That(Get(loaded, "condition"), Is.EqualTo("mounted"));
				Assert.That(cargo.Unload(carrier), Is.SameAs(recruit));
				Assert.That(carrier.TokenValid(replacement), Is.False);
			});
		}

		// Keep the tests asset-free. Only the host or immutable rule is external;
		// every actor, queued activity, delegate and closure goes through the codec.
		static IReadOnlyDictionary<string, object> ParadeRoundTrip(Dictionary<string, object> roots,
			string key, object original, object replacement)
		{
			GameSaveSnapshotBindings References(object value)
			{
				var refs = (GameSaveSnapshotBindings)Empty(typeof(GameSaveSnapshotBindings));
				Set(refs, "keys", new Dictionary<object, string>(ReferenceEqualityComparer.Instance) { [value] = key });
				Set(refs, "values", new Dictionary<string, object>(StringComparer.Ordinal) { [key] = value });
				return refs;
			}

			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var bytes = codec.Capture(roots, References(original));
			var bindings = References(replacement);
			var restored = codec.Restore(bytes, bindings);
			Assert.That(codec.Capture(restored, bindings), Is.EqualTo(bytes));
			return restored;
		}

		[Test]
		public void ParadeSnapshotReviewKeepsFormationAndResumesItsClock()
		{
			var rule = new ParadeReviewInfo();
			var host = (Actor)Empty(typeof(Actor));
			Set(host, "Info", new ActorInfo("world", rule));
			var review = new ParadeReview(rule);
			var cell = new CPos(4, 7);
			Set(review, "ticks", 16);
			Set(review, "escortDestination", cell);
			Set(review, "guardLanes", new[] { new[] { cell } });
			Set(review, "earlyFlypast", true);
			((Dictionary<uint, CPos>)Get(review, "guardDestinations")).Add(7, cell);
			((Dictionary<uint, int>)Get(review, "cheerUntil")).Add(7, 91);
			var actor = (Actor)Empty(typeof(Actor));
			Set(actor, "ActorID", 7u);
			((List<(Actor, ParadeInfantryBody)>)Get(review, "spectators")).Add((actor, (ParadeInfantryBody)Empty(typeof(ParadeInfantryBody))));
			((List<(Actor, OpenRA.Mods.Common.Traits.Mobile, int)>)Get(review, "guards"))
				.Add((actor, (OpenRA.Mods.Common.Traits.Mobile)Empty(typeof(OpenRA.Mods.Common.Traits.Mobile)), 2));

			// Reuse the production rule walker and reject a mismatched actor key.
			var loaded = ReloadRepublicTrait(host, review, new ParadeReviewInfo());
			var spectator = ((List<(Actor, ParadeInfantryBody)>)Get(loaded, "spectators")).Single();
			var guard = ((List<(Actor, OpenRA.Mods.Common.Traits.Mobile, int)>)Get(loaded, "guards")).Single();
			Assert.That(guard.Item1, Is.SameAs(spectator.Item1));
			Assert.That(guard.Item1, Is.Not.SameAs(actor));
			Assert.That(guard.Item3, Is.EqualTo(2));
			Assert.That(((Dictionary<uint, CPos>)Get(loaded, "guardDestinations"))[guard.Item1.ActorID], Is.EqualTo(cell));
			Assert.That(((Dictionary<uint, int>)Get(loaded, "cheerUntil"))[spectator.Item1.ActorID], Is.EqualTo(91));
			Assert.That(((CPos[][])Get(loaded, "guardLanes")).Single().Single(), Is.EqualTo(cell));
			Assert.That(Get(loaded, "escortDestination"), Is.EqualTo(cell));
			Assert.That(Get(loaded, "earlyFlypast"), Is.True);
			loaded.Tick(host);
			Assert.That(Get(loaded, "ticks"), Is.EqualTo(17));
			Assert.That(Get(review, "ticks"), Is.EqualTo(16));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ParadeSnapshotInfantryAndCheerCompletion(bool cheering)
		{
			var body = (ParadeInfantryBody)Empty(typeof(ParadeInfantryBody));
			var type = typeof(ParadeInfantryBody).BaseType;
			var state = type.GetField("state", Members);
			var info = type.BaseType.GetField("Info", Members);
			var original = new ParadeInfantryBodyInfo();
			var fresh = new ParadeInfantryBodyInfo();
			// No sprite lookup is needed for an empty list of stand sequences.
			foreach (var rule in new[] { original, fresh })
				typeof(ParadeInfantryBodyInfo).BaseType.GetField("StandSequences", Members).SetValue(rule, Array.Empty<string>());
			info.SetValue(body, original);
			state.SetValue(body, Enum.Parse(state.FieldType, "Attacking"));
			type.GetField("DefaultAnimation", Members).SetValue(body, Empty(typeof(Animation)));
			var actor = Empty(typeof(Actor));
			var roots = new Dictionary<string, object> { ["actor"] = actor };
			if (cheering)
			{
				var finish = Bind<Action>(typeof(ParadeInfantryBody), "Cheer");
				Set(finish.Target, "<>4__this", body);
				Set(finish.Target, "self", actor);
				roots.Add("finish", finish);
			}
			else
				roots.Add("body", body);

			var result = ParadeRoundTrip(roots, "rule/parade-body", original, fresh);
			var done = cheering ? (Action)result["finish"] : null;
			var loaded = cheering ? Get(done.Target, "<>4__this") : result["body"];
			Assert.That(loaded, Is.Not.SameAs(body));
			Assert.That(info.GetValue(loaded), Is.SameAs(fresh));
			Assert.That(state.GetValue(loaded).ToString(), Is.EqualTo("Attacking"));
			if (cheering)
			{
				Assert.That(Get(done.Target, "self"), Is.SameAs(result["actor"]));
				done();
				Assert.That(state.GetValue(loaded).ToString(), Is.EqualTo("Waiting"));
				Assert.That(state.GetValue(body).ToString(), Is.EqualTo("Attacking"));
			}
		}

		static Actor ParadeUnit(CPos cell)
		{
			var actor = (Actor)Empty(typeof(Actor));
			var mobile = Empty(typeof(OpenRA.Mods.Common.Traits.Mobile));
			Set(actor, "created", true);
			Set(actor, "<OccupiesSpace>k__BackingField", mobile);
			Set(mobile, "self", actor);
			Set(mobile, "<ToCell>k__BackingField", cell);
			return actor;
		}

		[TestCase("UpdateGuards")]
		[TestCase("Tick")]
		public void ParadeSnapshotQueuedPathUsesRestoredMobile(string method)
		{
			var cells = new[] { new CPos(1, 4), new CPos(2, 4), new CPos(3, 4), new CPos(4, 4) };
			var actor = ParadeUnit(cells[0]);
			var mobile = (OpenRA.Mods.Common.Traits.Mobile)actor.OccupiesSpace;
			var path = Bind<Func<OpenRA.Mods.Common.Traits.BlockedByActor, (bool, List<CPos>)>>(typeof(ParadeReview), method);
			if (method == "UpdateGuards")
			{
				Set(path.Target, "guard", (actor, mobile, 1));
				Set(path.Target, "lane", cells);
				Set(path.Target, "destinationIndex", 2);
				Set(path.Target, "target", cells[2]);
			}
			else
			{
				Set(path.Target, "escortMobile", mobile);
				Set(path.Target, "trail", cells.Take(3).ToArray());
			}

			actor.QueueActivity(mobile.MoveTo(path));
			var loaded = (Actor)RoundTrip(new Dictionary<string, object> { ["actor"] = actor })["actor"];
			var next = (Func<OpenRA.Mods.Common.Traits.BlockedByActor, (bool, List<CPos>)>)Get(loaded.CurrentActivity, "getPath");
			Assert.That(next.Method, Is.EqualTo(path.Method));
			Assert.That(next.Target, Is.Not.SameAs(path.Target));
			const OpenRA.Mods.Common.Traits.BlockedByActor check = OpenRA.Mods.Common.Traits.BlockedByActor.All;
			var (arrived, steps) = next(check);
			Assert.That(arrived, Is.False);
			Assert.That(steps, Is.EqualTo(new[] { cells[2], cells[1] }));
			Set(loaded.OccupiesSpace, "<ToCell>k__BackingField", cells[2]);
			var (finished, remaining) = next(check);
			Assert.That(finished, Is.True);
			Assert.That(remaining, Is.Empty);
			Assert.That(path(check).Item1, Is.False);
		}

		[Test]
		public void ParadeSnapshotFlypastKeepsQueuedCompletionAndCachedDelegates()
		{
			// Walk the actual three closure scopes. Identify the two generated
			// delegate caches by type and suffix, never by a fixed lambda ordinal.
			var type = typeof(ParadeReview);
			FieldInfo Parent(object value) => value.GetType().GetFields(Members).Single(f => f.FieldType.DeclaringType == type);
			object Attach(object child)
			{
				var field = Parent(child);
				var parent = Empty(field.FieldType);
				field.SetValue(child, parent);
				return parent;
			}

			FieldInfo Cache(object scope, Type signature)
			{
				var field = scope.GetType().GetFields(Members).Single(f => f.FieldType == signature && f.Name.StartsWith("<>9__", StringComparison.Ordinal));
				var method = scope.GetType().GetMethod("<SpawnFlypast>b__" + field.Name.Substring("<>9__".Length), Members);
				field.SetValue(scope, method.CreateDelegate(signature, scope));
				return field;
			}

			var aircraft = ParadeUnit(new CPos(12, 9));
			var finish = Bind<Action>(type, "SpawnFlypast");
			var frame = Attach(finish.Target);
			var flight = Attach(frame);
			var oldWorld = Empty(typeof(World));
			var newWorld = Empty(typeof(World));
			var pending = new Queue<Action<World>>();
			Set(newWorld, "frameEndActions", pending);
			Set(finish.Target, "aircraft", aircraft);
			Set(frame, "w", oldWorld);
			Set(flight, "kind", "parade-air-zep");
			Set(flight, "<>4__this", Empty(type));
			var ownerCache = Cache(flight, typeof(Predicate<Player>));
			var disposalCache = Cache(finish.Target, typeof(Action<World>));
			aircraft.QueueActivity(new CallFunc(finish));

			var result = ParadeRoundTrip(new Dictionary<string, object> { ["aircraft"] = aircraft }, "host/world", oldWorld, newWorld);
			var loaded = (Actor)result["aircraft"];
			var action = (Action)Get(loaded.CurrentActivity, "a");
			Assert.That(action.Method, Is.EqualTo(finish.Method));
			Assert.That(Get(action.Target, "aircraft"), Is.SameAs(loaded));
			var restoredFrame = Parent(action.Target).GetValue(action.Target);
			Assert.That(Get(restoredFrame, "w"), Is.SameAs(newWorld));
			var restoredFlight = Parent(restoredFrame).GetValue(restoredFrame);
			var select = (Predicate<Player>)ownerCache.GetValue(restoredFlight);
			Assert.That(select.Target, Is.SameAs(restoredFlight));
			var player = (Player)Empty(typeof(Player));
			Set(player, "InternalName", "Soviet");
			Assert.That(select(player), Is.True);
			Set(restoredFlight, "kind", "parade-air-orca");
			Assert.That(select(player), Is.False);
			Assert.That(((Predicate<Player>)ownerCache.GetValue(flight))(player), Is.True);
			var dispose = (Action<World>)disposalCache.GetValue(action.Target);
			Assert.That(dispose.Target, Is.SameAs(action.Target));
			Assert.That(loaded.CurrentActivity.Tick(loaded), Is.True);
			Assert.That(pending.Single(), Is.SameAs(dispose));
		}

		[Test]
		public void ParadeSnapshotVeteranSightTracksRestoredRank()
		{
			// Optional Republic rules grant sight through a conditional Common trait.
			// Restore both its active state and the observer that revokes the bonus.
			OpenRA.Mods.Common.Traits.RevealsShroudMultiplierInfo Rule()
			{
				var rule = new OpenRA.Mods.Common.Traits.RevealsShroudMultiplierInfo();
				Set(rule, "Modifier", 120);
				rule.GetType().BaseType.GetField("RequiresCondition", Members).SetValue(rule,
					new OpenRA.Support.BooleanExpression("rank-veteran && !rank-elite"));
				return rule;
			}

			var original = Rule();
			var fresh = Rule();
			var trait = new OpenRA.Mods.Common.Traits.RevealsShroudMultiplier(original);
			var observer = trait.GetVariableObservers().Single().Notifier;
			var rank = new Dictionary<string, int> { ["rank-veteran"] = 1, ["rank-elite"] = 0 };
			observer(null, rank);
			Assert.That(trait.IsTraitDisabled, Is.False);
			var restored = ParadeRoundTrip(new Dictionary<string, object> { ["bonus"] = trait, ["observer"] = observer },
				"rule/sight-veteran", original, fresh);
			var loaded = (OpenRA.Mods.Common.Traits.RevealsShroudMultiplier)restored["bonus"];
			var notify = (OpenRA.Traits.VariableObserverNotifier)restored["observer"];
			var sight = (OpenRA.Mods.Common.Traits.IRevealsShroudModifier)loaded;
			Assert.That(loaded.Info, Is.SameAs(fresh));
			Assert.That(notify.Target, Is.SameAs(loaded));
			Assert.That(sight.GetRevealsShroudModifier(), Is.EqualTo(120));
			rank["rank-elite"] = 1;
			notify(null, rank);
			Assert.That(sight.GetRevealsShroudModifier(), Is.EqualTo(100));
			Assert.That(trait.IsTraitDisabled, Is.False);
		}

		[TestCase("Common", "Cargo")]
		[TestCase("RA2", "Garrisonable")]
		public void PickupWaitStillObservesTheRestoredLock(string mod, string name)
		{
			var predicate = Bind<Func<bool>>(Trait(mod, name), "LockForPickup");
			var state = Field(predicate.Target, "state");
			state.SetValue(predicate.Target, Enum.Parse(state.FieldType, "Locked"));
			var restored = RoundTrip(new Dictionary<string, object>
			{
				["wait"] = new WaitFor(predicate, false), ["receiver"] = predicate.Target
			});
			var wait = (WaitFor)restored["wait"];
			Assert.That(wait.Tick(null), Is.False);
			state.SetValue(restored["receiver"], Enum.Parse(state.FieldType, "Free"));
			Assert.That(wait.Tick(null), Is.True);
			Assert.That(predicate(), Is.False);
		}

		[TestCase("Cnc", "Render.WithTeslaChargeOverlay", TeslaSignal, "charging")]
		[TestCase("RA2", SupportOverlay, SupportSignal + "Activated", "visible")]
		public void OverlayCompletionChangesOnlyTheRestoredOwner(string mod, string name, string trigger, string field)
		{
			var finish = Bind<Action>(Trait(mod, name), trigger);
			Set(finish.Target, field, true);
			var restored = RoundTrip(new Dictionary<string, object> { ["finish"] = finish, ["owner"] = finish.Target });
			((Action)restored["finish"])();
			Assert.That(Get(restored["owner"], field), Is.False);
			Assert.That(Get(finish.Target, field), Is.True);
		}

		[Test]
		public void ChargeAndDeployKeepTheirReceivers()
		{
			var deploy = Trait("RA2", "GrantTimedConditionOnDeploy");
			var start = Bind<Action>(deploy, "Deploy");
			var charged = Bind<Action>(Trait("RA2", SupportOverlay), SupportSignal + "Charged");
			var cancel = Bind<Action>(Trait("Cnc", "Render.WithTeslaChargeAnimation"), TeslaSignal);
			var actor = Empty(typeof(Actor));
			Set(cancel.Target, "self", actor);
			var restored = RoundTrip(new Dictionary<string, object>
			{
				["queued"] = new CallFunc(start), ["finish"] = Bind<Action>(deploy, "OnDeployCompleted", start.Target),
				["end"] = Bind<Action>(deploy, "OnUndeployCompleted", start.Target), ["charged"] = charged,
				["overlay"] = charged.Target, ["cancel"] = cancel, ["actor"] = actor
			});
			var target = ((Action)Get(restored["queued"], "a")).Target;
			Assert.That(((Action)restored["finish"]).Target, Is.SameAs(target));
			Assert.That(((Action)restored["end"]).Target, Is.SameAs(target));
			Assert.That(((Action)restored["charged"]).Target, Is.SameAs(restored["overlay"]));
			Assert.That(Get(((Action)restored["cancel"]).Target, "self"), Is.SameAs(restored["actor"]));
		}

		[Test]
		public void SurvivorDelayAndQueuedMovesKeepTheirRemainingTimeAndPositions()
		{
			var survivor = Bind<Action>(Trait("RA2", "SpawnSurvivors"), "Spawn");
			var unit = Empty(typeof(Actor));
			Set(survivor.Target, "unit", unit);
			var delayed = new DelayedAction(75, survivor);
			delayed.Tick(null);
			var move = Bind<Action>(Trait("Common", "Aircraft"), "LocalMove");
			var jump = Bind<Action>(Trait("RA2", "ChronoshiftableWithSpriteEffect"), "Teleport");
			var from = new WPos(300, 900, 25);
			var to = new WPos(1200, 500, 0);
			Set(move.Target, "fromPos", from);
			Set(jump.Target, "cachedTargetPosition", to);
			var restored = RoundTrip(new Dictionary<string, object>
			{
				["unit"] = unit, ["delay"] = delayed, ["move"] = new CallFunc(move), ["jump"] = new CallFunc(jump)
			});
			Assert.That(Get(restored["delay"], "delay"), Is.EqualTo(74));
			Assert.That(Get(((Action)Get(restored["delay"], "a")).Target, "unit"), Is.SameAs(restored["unit"]));
			Assert.That(Get(((Action)Get(restored["move"], "a")).Target, "fromPos"), Is.EqualTo(from));
			Assert.That(Get(((Action)Get(restored["jump"], "a")).Target, "cachedTargetPosition"), Is.EqualTo(to));
		}

		[Test]
		public void OpenToppedMuzzleCompletionRemovesTheRestoredFlash()
		{
			var attack = Trait("RA2", "AttackOpenTopped");
			var owner = Empty(attack);
			var finish = Bind<Action>(attack, "DoAttack");
			// Link the nested scopes for the shot, port, weapon and transport.
			object Parent(object inner)
			{
				var field = inner.GetType().GetFields(Members).Single(f => f.FieldType.DeclaringType == attack);
				var outer = Empty(field.FieldType);
				field.SetValue(inner, outer);
				return outer;
			}

			var port = Parent(finish.Target);
			var transport = Parent(Parent(port));
			Set(transport, "<>4__this", owner);
			Set(transport, "targetYaw", new WAngle(200));
			var anim = (Animation)Empty(typeof(Animation));
			Set(anim, "facingFunc", Bind<Func<WAngle>>(attack, "DoAttack", transport));
			var flash = new AnimationWithOffset(anim, Bind<Func<WVec>>(attack, "DoAttack", port),
				Bind<Func<bool>>(attack, "DoAttack"), Bind<Func<WPos, int>>(attack, "DoAttack", transport));
			var pair = (flash, "palette");
			var muzzles = new HashSet<(AnimationWithOffset, string)> { pair };
			Set(owner, "muzzles", muzzles);
			Set(finish.Target, "pair", pair);
			var restored = RoundTrip(new Dictionary<string, object> { ["shot"] = finish, ["weapon"] = owner });
			var shots = (HashSet<(AnimationWithOffset, string)>)Get(restored["weapon"], "muzzles");
			var restoredFlash = shots.Single().Item1;
			Assert.That(restoredFlash.DisableFunc(), Is.False);
			Assert.That(((Func<WAngle>)Get(restoredFlash.Animation, "facingFunc"))(), Is.EqualTo(new WAngle(200)));
			((Action)restored["shot"])();
			Assert.That(shots, Is.Empty);
			Assert.That(muzzles.Count, Is.EqualTo(1));
		}

		[Test]
		public void TurretDeploymentRetainsTheSameInfantryAndNotifierList()
		{
			var type = Trait("RA2", "Render.WithTurretDeployAnimation");
			const string trigger = "OpenRA.Mods.Common.Traits.INotifyDeployTriggered.";
			var deploy = Bind<Action>(type, trigger + "Deploy");
			var retract = Bind<Action>(type, trigger + "Undeploy");
			var owner = Empty(type);
			var actor = Empty(typeof(Actor));
			Set(owner, "notifiers", Array.CreateInstance(Field(owner, "notifiers").FieldType.GetElementType(), 0));
			foreach (var callback in new[] { deploy, retract })
			{
				Set(callback.Target, "<>4__this", owner);
				Set(callback.Target, "self", actor);
			}

			var restored = RoundTrip(new Dictionary<string, object>
			{
				["deploy"] = deploy, ["retract"] = retract, ["owner"] = owner, ["actor"] = actor
			});
			foreach (var name in new[] { "deploy", "retract" })
			{
				var callback = (Action)restored[name];
				Assert.That(Get(callback.Target, "self"), Is.SameAs(restored["actor"]));
				Assert.That(Get(callback.Target, "<>4__this"), Is.SameAs(restored["owner"]));
				callback();
			}
		}

		[Test]
		public void HelicopterDeploymentRetainsBothDirectionsAndCachedCompletions()
		{
			var type = Trait("RA2", "WithAircraftDeployAnimation");
			var play = type.GetNestedTypes(BindingFlags.NonPublic).Single(t => t.GetField("deploy", Members) != null);
			var handlers = play.GetMethods(Members).Where(m => m.Name.StartsWith("<Play>b__", StringComparison.Ordinal)
				&& m.GetParameters().Length == 0).OrderBy(m => m.Name, StringComparer.Ordinal).ToArray();
			var caches = play.GetFields(Members).Where(f => f.FieldType == typeof(Action<World>)).ToArray();
			Assert.That(handlers.Length, Is.EqualTo(2));
			Assert.That(caches.Length, Is.EqualTo(2));
			var owner = Empty(type);
			var roots = new Dictionary<string, object> { ["owner"] = owner };
			for (var i = 0; i < handlers.Length; i++)
			{
				var state = Empty(play);
				Set(state, "<>4__this", owner);
				Set(state, "deploy", i == 0);
				foreach (var cache in caches)
				{
					var name = "<Play>b__" + cache.Name.Substring("<>9__".Length);
					cache.SetValue(state, play.GetMethod(name, Members).CreateDelegate<Action<World>>(state));
				}

				roots["action" + i] = handlers[i].CreateDelegate<Action>(state);
			}

			var restored = RoundTrip(roots);
			for (var i = 0; i < handlers.Length; i++)
			{
				var action = (Action)restored["action" + i];
				Assert.That(action.Method, Is.EqualTo(handlers[i]));
				Assert.That(Get(action.Target, "deploy"), Is.EqualTo(i == 0));
				Assert.That(Get(action.Target, "<>4__this"), Is.SameAs(restored["owner"]));
				foreach (var cache in caches)
					Assert.That(((Action<World>)cache.GetValue(action.Target)).Target, Is.SameAs(action.Target));
			}
		}

		[Test]
		public void VirusCloudFadeFrameTracksTheRestoredAge()
		{
			var type = Trait("RA2", "RetailVirusCloud");
			var frame = Bind<Func<int>>(type, "OpenRA.Traits.ITick.Tick");
			var cloud = Empty(type);
			Set(cloud, "age", 1012);
			Set(frame.Target, "<>4__this", cloud);
			var restored = RoundTrip(new Dictionary<string, object> { ["frame"] = frame, ["cloud"] = cloud });
			var restoredFrame = (Func<int>)restored["frame"];
			Assert.That(restoredFrame(), Is.EqualTo(3));
			Set(restored["cloud"], "age", 1016);
			Assert.That(restoredFrame(), Is.EqualTo(4));
			Assert.That(frame(), Is.EqualTo(3));
		}
	}
}
