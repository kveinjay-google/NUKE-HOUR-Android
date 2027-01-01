using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using NUnit.Framework;
using OpenRA.Activities;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Mods.Common.Saves;
using OpenRA.Mods.Common.Scripting;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Support;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class GameSaveSnapshotBindingsTest
	{
		sealed class NativeSound : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 7;
			public bool Complete => false;
			public void SetPosition(WPos position) { }
		}

		[Test]
		public void GarrisonRetainsPassengersWeaponsAndLiveReferencesAcrossRepeatedSnapshots()
		{
			var building = Empty<Actor>();
			var passenger = Empty<Actor>();
			Set(building, "ActorID", 41u);
			Set(passenger, "ActorID", 42u);
			var info = new AttackGarrisonedInfo();
			var attack = new AttackGarrisoned(building, info) { IsAiming = true };
			var movement = Empty<Mobile>();
			var sprites = Empty<OpenRA.Mods.Common.Traits.Render.RenderSprites>();
			var weapon = Empty<Armament>();
			Set(weapon, "<Actor>k__BackingField", passenger);
			Set(weapon, "notifyAttacks", new List<(Actor, INotifyAttack)>());
			Set(attack, "notifyAttacks", Array.Empty<INotifyAttack>());

			// Use the real attack delegate so that an empty or detached weapon list cannot pass.
			var type = typeof(AttackGarrisoned);
			Set(attack, "getArmaments", type.GetMethod("InitializeGetArmaments", Members).Invoke(attack, new object[] { building }));
			((List<Armament>)type.GetField("armaments", Members).GetValue(attack)).Add(weapon);
			System.Collections.IDictionary Passengers(AttackGarrisoned owner, string field) =>
				(System.Collections.IDictionary)type.GetField(field, Members).GetValue(owner);
			Passengers(attack, "paxFacing").Add(passenger, movement);
			Passengers(attack, "paxPos").Add(passenger, movement);
			Passengers(attack, "paxRender").Add(passenger, sprites);

			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var bindings = EmptyBindings();
			typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members).Invoke(bindings, new object[] { "garrison-info", info });
			var snapshot = codec.Capture(new Dictionary<string, object>
			{
				["attack"] = attack, ["weapon"] = weapon, ["building"] = building, ["passenger"] = passenger,
				["movement"] = movement, ["sprites"] = sprites
			}, bindings);
			var restored = codec.Restore(snapshot, bindings);
			var loaded = (AttackGarrisoned)restored["attack"];
			var occupant = (Actor)restored["passenger"];
			Assert.That(loaded.Info, Is.SameAs(info));
			Assert.That(loaded.IsAiming, Is.True);
			Assert.That(loaded.Armaments.Single(), Is.SameAs(restored["weapon"]));
			Assert.That(loaded.Armaments.Single().Actor, Is.SameAs(occupant));
			Assert.That(Passengers(loaded, "paxFacing")[occupant], Is.SameAs(restored["movement"]));
			Assert.That(Passengers(loaded, "paxPos")[occupant], Is.SameAs(restored["movement"]));
			Assert.That(Passengers(loaded, "paxRender")[occupant], Is.SameAs(restored["sprites"]));

			((INotifyPassengerExited)loaded).OnPassengerExited((Actor)restored["building"], occupant);
			var again = (AttackGarrisoned)codec.Restore(codec.Capture(restored, bindings), bindings)["attack"];
			Assert.That(again.Armaments, Is.Empty);
			foreach (var field in new[] { "paxFacing", "paxPos", "paxRender" })
				Assert.That(Passengers(again, field).Count, Is.Zero, field);
		}

		[Test]
		public void GarrisonFiringCallbacksHaveSnapshotRegistrations()
		{
			var registry = GameSaveSnapshotRegistry.Create();
			var callbacks = (Dictionary<MethodInfo, string>)typeof(SnapshotTypeRegistry).GetField("CallbackIds", Members).GetValue(registry);
			var owners = typeof(AttackGarrisoned).GetNestedTypes(BindingFlags.NonPublic)
				.Where(t => t.Name.StartsWith("<>c", StringComparison.Ordinal));
			var firing = owners.SelectMany(t => t.GetMethods(Members | BindingFlags.Static | BindingFlags.DeclaredOnly))
				.Where(m => m.Name.StartsWith("<DoAttack>", StringComparison.Ordinal)).ToArray();
			Assert.That(firing, Is.Not.Empty);
			foreach (var method in firing)
				Assert.That(callbacks.ContainsKey(method), Is.True, method.ToString());
		}

		[Test]
		public void FactionGrantRetainsOwnerAndTokenAcrossRepeatedSnapshots()
		{
			var type = typeof(GameSaveSnapshotRegistry).Assembly.GetType("OpenRA.Mods.Common.Traits.GrantConditionOnFaction", true);
			var trait = FormatterServices.GetUninitializedObject(type);
			Set(trait, "faction", "vietnam");
			Set(trait, "conditionToken", 17);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["trait"] = trait });
			var restored = codec.Restore(snapshot);
			Assert.That(type.GetField("faction", Members).GetValue(restored["trait"]), Is.EqualTo("vietnam"));
			Assert.That(type.GetField("conditionToken", Members).GetValue(restored["trait"]), Is.EqualTo(17));
			Assert.That(codec.Capture(restored), Is.EqualTo(snapshot));
		}

		[Test]
		public void AmbientSoundKeepsTimingWithoutNativeHandles()
		{
			var type = typeof(ParaDrop).Assembly.GetType("OpenRA.Mods.Common.Traits.Sound.AmbientSound", true);
			var emitter = FormatterServices.GetUninitializedObject(type);
			var playing = new NativeSound();
			var handles = new HashSet<ISound> { playing };
			var position = new WPos(1024, 2048, 0);
			Set(emitter, "currentSounds", handles);
			Set(emitter, "delay", 137);
			Set(emitter, "cachedPosition", position);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["emitter"] = emitter });
			Assert.That(handles.Single(), Is.SameAs(playing));
			var restored = codec.Restore(snapshot);
			Assert.That(type.GetField("currentSounds", Members).GetValue(restored["emitter"]), Is.Empty);
			Assert.That(type.GetField("delay", Members).GetValue(restored["emitter"]), Is.EqualTo(137));
			Assert.That(type.GetField("cachedPosition", Members).GetValue(restored["emitter"]), Is.EqualTo(position));
			Assert.That(codec.Capture(restored), Is.EqualTo(snapshot));
		}

		[TestCase(typeof(ParaDrop), typeof(ParatroopersPower), "Drop")]
		[TestCase(typeof(AttackBomber), typeof(AirstrikePower), "Attack")]
		public void FlightEventsKeepSharedAircraftState(Type trait, Type power, string range)
		{
			var aircraft = Empty<Actor>();
			Set(aircraft, "ActorID", 21u);
			var other = Empty<Actor>();
			Set(other, "ActorID", 22u);
			var component = FormatterServices.GetUninitializedObject(trait);
			var defaults = trait.GetNestedType("<>c", BindingFlags.NonPublic);
			var receiver = FormatterServices.GetUninitializedObject(defaults);
			var initial = defaults.GetMethods(Members).Where(m => m.Name.StartsWith("<.ctor>b__", StringComparison.Ordinal))
				.OrderBy(m => m.Name, StringComparer.Ordinal).ToArray();
			var handler = power.GetNestedTypes(BindingFlags.NonPublic).Single(t => t.GetField("aircraftInRange", Members) != null);
			var state = FormatterServices.GetUninitializedObject(handler);
			Set(state, "aircraft", new List<Actor> { aircraft, other });
			Set(state, "aircraftInRange", new Dictionary<Actor, bool> { [aircraft] = true, [other] = false });
			Set(state, "<>4__this", FormatterServices.GetUninitializedObject(power));
			var fields = new[] { "OnRemovedFromWorld", "OnEntered" + range + "Range", "OnExited" + range + "Range" };
			var names = new[] { "OnRemovedFromWorld", "OnEnterRange", "OnExitRange" };
			for (var i = 0; i < fields.Length; i++)
			{
				var method = handler.GetMethods(Members).Single(m => m.Name.Contains("g__" + names[i] + "|", StringComparison.Ordinal));
				Set(component, fields[i], initial[i].CreateDelegate<Action<Actor>>(receiver) + method.CreateDelegate<Action<Actor>>(state));
			}

			var timer = power.GetNestedTypes(BindingFlags.NonPublic).Single(t => t.GetField("distanceTestActor", Members) != null);
			var progress = FormatterServices.GetUninitializedObject(timer);
			Set(progress, "distanceTestActor", other);
			timer.GetFields(Members).Single(f => f.FieldType == handler).SetValue(progress, state);
			var clock = timer.GetMethods(Members).Single(m => m.ReturnType == typeof(float)).CreateDelegate<Func<float>>(progress);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["plane"] = component, ["clock"] = clock });
			var restored = codec.Restore(snapshot);
			var progressAgain = ((Func<float>)restored["clock"]).Target;
			var stateAgain = timer.GetFields(Members).Single(f => f.FieldType == handler).GetValue(progressAgain);
			var actors = (List<Actor>)handler.GetField("aircraft", Members).GetValue(stateAgain);
			var active = (Dictionary<Actor, bool>)handler.GetField("aircraftInRange", Members).GetValue(stateAgain);
			Assert.That(actors[1], Is.SameAs(timer.GetField("distanceTestActor", Members).GetValue(progressAgain)));
			Assert.That(active[actors[0]], Is.True);
			Assert.That(active[actors[1]], Is.False);
			foreach (var name in fields)
			{
				var calls = ((Action<Actor>)trait.GetField(name, Members).GetValue(restored["plane"])).GetInvocationList();
				Assert.That(calls.Length, Is.EqualTo(2));
				Assert.That(calls[1].Target, Is.SameAs(stateAgain));
			}

			((Action<Actor>)trait.GetField(fields[2], Members).GetValue(restored["plane"]))(actors[0]);
			Assert.That(active[actors[0]], Is.False);
			Assert.DoesNotThrow(() => codec.Restore(codec.Capture(restored)));
		}

		[Test]
		public void BorisAirstrikeAircraftKeepsGuidance()
		{
			var plane = Empty<OpenRA.Mods.RA2.Traits.BorisAirstrikeAircraft>();
			var target = Empty<Actor>();
			Set(plane, "assignedTarget", target);
			Set(plane, "condition", 7);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["plane"] = plane, ["target"] = target });
			var restored = codec.Restore(snapshot);
			Assert.That(plane.GetType().GetField("assignedTarget", Members).GetValue(restored["plane"]), Is.SameAs(restored["target"]));
			Assert.That(plane.GetType().GetField("condition", Members).GetValue(restored["plane"]), Is.EqualTo(7));
			Assert.That(codec.Capture(restored), Is.EqualTo(snapshot));
		}

		[Test]
		public void CampaignScriptViewsRebuildFromSavedDictionary()
		{
			var scripts = new Dictionary<string, OpenRA.Mods.RA2.Missions.Ra2MissionScript>();
			var steps = new List<OpenRA.Mods.RA2.Missions.Ra2MissionScriptStep> { new(3, 11) };
			scripts.Add("Alpha", new("Alpha", steps.AsReadOnly(), "3,11"));
			var view = new System.Collections.ObjectModel.ReadOnlyDictionary<string, OpenRA.Mods.RA2.Missions.Ra2MissionScript>(scripts);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = new Dictionary<string, object> { ["scripts"] = view, ["source"] = scripts };
			var cold = codec.Capture(roots);
			for (var i = 0; i < 2; i++)
			{
				Assert.That(view.Values.Single().Steps.Single().Argument, Is.EqualTo(11));
				Assert.That(view.Keys.Single(), Is.EqualTo("Alpha"));
				var snapshot = codec.Capture(roots);
				Assert.That(snapshot, Is.EqualTo(cold));
				roots = new Dictionary<string, object>(codec.Restore(snapshot));
				view = (System.Collections.ObjectModel.ReadOnlyDictionary<string, OpenRA.Mods.RA2.Missions.Ra2MissionScript>)roots["scripts"];
				Assert.That(view["Alpha"], Is.SameAs(((System.Collections.IDictionary)roots["source"])["Alpha"]));
			}
		}

		[Test]
		public void OilDerrickCaptureRewardSurvivesRepeatedSnapshots()
		{
			var reward = Empty<GivesCashOnCapture>();
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = new Dictionary<string, object> { ["captureReward"] = reward, ["counter"] = new UpdatesDerrickCount() };
			var snapshot = codec.Capture(roots);
			var restored = codec.Restore(snapshot);
			Assert.That(restored["counter"], Is.TypeOf<UpdatesDerrickCount>());
			Assert.That(restored["captureReward"], Is.TypeOf<GivesCashOnCapture>());
			Assert.That(codec.Capture(restored), Is.EqualTo(snapshot));
		}

		sealed class CompletionScreen : OpenRA.Mods.Common.LoadScreens.BlankLoadScreen
		{
			public readonly InvalidOperationException Failure = new InvalidOperationException("Injected progress draw failure");
			public int FailAt = 100;
			public int Pumps;
			public readonly List<(int Percentage, bool Loading, bool Active, int Pumps)> Draws = new();

			public override void Display()
			{
				Draws.Add((GameSaveProgress.Percentage, GameSaveProgress.Loading, GameSaveProgress.Active, Pumps));
				if (GameSaveProgress.Percentage == FailAt)
					throw Failure;
			}
		}

		static void WithCompletionScreen(bool loading, Action<CompletionScreen> check)
		{
			var previousMod = Game.ModData;
			var previousPump = Game.ServiceSnapshotLoadEvents;
			// Cancel alone leaves the last percentage, mode and storage error in the shared state.
			var previousProgress = typeof(GameSaveProgress).GetProperties(BindingFlags.Public | BindingFlags.Static)
				.Where(property => property.GetSetMethod(true) != null)
				.Select(property => (Property: property, Value: property.GetValue(null))).ToArray();
			using var screen = new CompletionScreen();
			var mod = Empty<ModData>();
			Set(mod, "<LoadScreen>k__BackingField", screen);
			try
			{
				Game.ModData = mod;
				Game.ServiceSnapshotLoadEvents = () => screen.Pumps++;
				GameSaveProgress.Begin(loading);
				check(screen);
			}
			finally
			{
				Game.ServiceSnapshotLoadEvents = previousPump;
				Game.ModData = previousMod;
				foreach (var item in previousProgress)
					item.Property.SetValue(null, item.Value);
			}
		}

		static void CheckSnapshotCompletion(bool loading)
		{
			WithCompletionScreen(loading, screen =>
			{
				GameSaveProgress.Report(98);
				Assert.That(screen.Draws, Is.EqualTo(new[] { (98, loading, true, 1) }));
				Assert.DoesNotThrow(GameSaveProgress.Complete);
				Assert.That(GameSaveProgress.Active, Is.False);
				Assert.That(GameSaveProgress.Percentage, Is.EqualTo(100));
				Assert.That(GameSaveProgress.StorageFailure, Is.False);

				GameSaveProgress.Complete();
				GameSaveProgress.Report(99);
				Assert.That(GameSaveProgress.Percentage, Is.EqualTo(100));
				Assert.That(screen.Draws, Has.Count.EqualTo(1));
				Assert.That(screen.Pumps, Is.EqualTo(1));
			});
		}

		[NonParallelizable]
		[Test]
		public void SnapshotCompletionDoesNotDrawAfterSaveCommit() => CheckSnapshotCompletion(false);

		[NonParallelizable]
		[Test]
		public void SnapshotCompletionDoesNotDrawAfterLoadStart() => CheckSnapshotCompletion(true);

		[NonParallelizable]
		[Test]
		public void SnapshotCompletionStillPropagatesEarlierDrawFailures()
		{
			WithCompletionScreen(false, screen =>
			{
				screen.FailAt = 98;
				var error = Assert.Throws<InvalidOperationException>(() => GameSaveProgress.Report(98));
				Assert.That(error, Is.SameAs(screen.Failure));
				Assert.That(screen.Draws, Is.EqualTo(new[] { (98, false, true, 1) }));
				Assert.That(GameSaveProgress.Active, Is.True);
				GameSaveProgress.FailSave(error, true);
				Assert.That(GameSaveProgress.Active, Is.False);
				Assert.That(GameSaveProgress.StorageFailure, Is.False);
				GameSaveProgress.Complete();
				Assert.That(GameSaveProgress.Percentage, Is.EqualTo(98));
				Assert.That(screen.Draws, Has.Count.EqualTo(1));
				Assert.That(screen.Pumps, Is.EqualTo(1));
			});
		}

		[Test]
		public void SnapshotFailureOnlyReportsStorageErrorsDuringFileIo()
		{
			GameSaveProgress.Begin(false);
			GameSaveProgress.FailSave(new IOException(), false);
			Assert.That(GameSaveProgress.StorageFailure, Is.False);
			Assert.That(GameSaveProgress.Active, Is.False);
			GameSaveProgress.Begin(false);
			GameSaveProgress.FailSave(new InvalidDataException(), true);
			Assert.That(GameSaveProgress.StorageFailure, Is.False);
			GameSaveProgress.Begin(false);
			GameSaveProgress.FailSave(new IOException(), true);
			Assert.That(GameSaveProgress.StorageFailure, Is.True);
			GameSaveProgress.Begin(false);
			Assert.That(GameSaveProgress.StorageFailure, Is.False);
			GameSaveProgress.Cancel();
		}

		[Test]
		public void NeutralVehicleAndVeinTraitsKeepTheirBindingsAcrossSaves()
		{
			var info = new HiddenUnderShroudInfo();
			var bindings = EmptyBindings();
			typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members).Invoke(bindings, new object[] { "vein-info", info });
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object>
			{
				["truck"] = new OpenRA.Mods.RA2.Traits.RetailCargoCrate(),
				["vein"] = new HiddenUnderShroud(info)
			}, bindings);
			var restored = codec.Restore(snapshot, bindings);
			Assert.That(restored["truck"], Is.TypeOf<OpenRA.Mods.RA2.Traits.RetailCargoCrate>());
			Assert.That(typeof(HiddenUnderShroud).GetField("Info", Members).GetValue(restored["vein"]), Is.SameAs(info));
			Assert.That(codec.Capture(restored, bindings), Is.EqualTo(snapshot));
		}

		[TestCase(100)]
		[TestCase(200)]
		[TestCase(400)]
		public void OilDerrickIncomeRateSurvivesRepeatedSnapshots(int rate)
		{
			var oil = Empty<OpenRA.Mods.RA2.Traits.Ra2OilIncome>();
			Set(oil, "rate", rate);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["traits"] = new object[] { oil } });
			var restored = codec.Restore(snapshot);
			var income = (OpenRA.Mods.RA2.Traits.Ra2OilIncome)((object[])restored["traits"])[0];
			Assert.That(income.GetCashTricklerModifier(), Is.EqualTo(rate));
			Assert.That(codec.Capture(restored), Is.EqualTo(snapshot));
		}

		[Test]
		public void CashTricklerRetainsCountdownAcrossRepeatedSaves()
		{
			var trickler = Empty<CashTrickler>();
			Set(trickler, "<Ticks>k__BackingField", 37);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = new Dictionary<string, object> { ["income"] = trickler };
			var snapshot = codec.Capture(roots);
			var restored = codec.Restore(snapshot);
			Assert.That(((CashTrickler)restored["income"]).Ticks, Is.EqualTo(37));
			Assert.That(codec.Capture(restored), Is.EqualTo(snapshot));
		}

		[Test]
		public void NativeAudioHandlesRestoreAsCompletedWithoutLosingCueIdentity()
		{
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var bindings = EmptyBindings();
			var roots = new Dictionary<string, object>
			{
				["playing"] = ("campaign-cue", (ISound)new NativeSound()),
				["silent"] = ("idle-cue", (ISound)null)
			};
			var snapshot = codec.Capture(roots, bindings);
			var restored = codec.Restore(snapshot, bindings);
			var playing = ((string, ISound))restored["playing"];
			Assert.That(playing.Item1, Is.EqualTo("campaign-cue"));
			Assert.That(playing.Item2.Complete, Is.True);
			Assert.That(((ValueTuple<string, ISound>)restored["silent"]).Item2, Is.Null);
			Assert.That(codec.Capture(restored, bindings), Is.EqualTo(snapshot));
		}

		[Test]
		public void RestoredCuesNeedNoOpenAlDeviceWhenLeavingWorld()
		{
			var type = typeof(OpenRA.Platforms.Default.DummySoundEngine).Assembly
				.GetType("OpenRA.Platforms.Default.OpenAlSoundEngine", true);
			// These operations must not touch a native device or source pool.
			var engine = (ISoundEngine)FormatterServices.GetUninitializedObject(type);
			GC.SuppressFinalize(engine);
			var cue = (ISound)typeof(GameSaveSnapshotBindings)
				.GetField("CompletedSound", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
			engine.PauseSound(cue, true);
			engine.SetSoundLooping(false, cue);
			engine.SetSoundPosition(cue, WPos.Zero);
			engine.StopSound(cue);
			engine.StopSound(cue);
			Assert.That(cue.Complete, Is.True);
		}

		[Test]
		public void WeakTableReflectionAdapterRetainsSharedReferences()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterCollection("campaign.origins", 1,
				SnapshotCollectionContinuation.WeakTable(typeof(ConditionalWeakTable<object, object>)));
			registry.RegisterObject(typeof(object), "object", 1);
			var key = new object();
			var value = new object();
			var table = new ConditionalWeakTable<object, object>();
			table.Add(key, value);
			var codec = new SnapshotGraphCodec(registry);
			var restored = codec.Restore(codec.Capture(new Dictionary<string, object>
			{
				["table"] = table, ["key"] = key, ["value"] = value
			}));
			Assert.That(((ConditionalWeakTable<object, object>)restored["table"]).TryGetValue(restored["key"], out var actual), Is.True);
			Assert.That(actual, Is.SameAs(restored["value"]));
		}

		[Test]
		public void EveryTrustedCampaignCallbackHasSnapshotRegistration()
		{
			var registry = GameSaveSnapshotRegistry.Create();
			var callbacks = (Dictionary<MethodInfo, string>)typeof(SnapshotTypeRegistry).GetField("CallbackIds", Members).GetValue(registry);
			var campaign = Assembly.Load("OpenRA.Mods.RA2").GetType("OpenRA.Mods.RA2.Traits.RetailCampaignRuntime", true);
			var owners = campaign.GetNestedTypes(Members).Where(type => type.Name.StartsWith("<>c", StringComparison.Ordinal)).Prepend(campaign);
			foreach (var method in owners.SelectMany(type => type.GetMethods(Members | BindingFlags.Static | BindingFlags.DeclaredOnly))
				.Where(method => method.Name.StartsWith("<", StringComparison.Ordinal) && !method.ContainsGenericParameters))
				Assert.That(callbacks.ContainsKey(method), Is.True, method.DeclaringType.FullName + "." + method);
		}

		[TestCase(typeof(BaseAttackNotifier))]
		[TestCase(typeof(HarvesterAttackNotifier))]
		[TestCase(typeof(OpenRA.Mods.Common.Traits.Sound.AnnounceOnSeen))]
		[TestCase(typeof(PlaceBeacon))]
		[TestCase(typeof(SupportPower))]
		public void RadarNotificationClosuresHaveSnapshotRegistration(Type owner)
		{
			var registry = GameSaveSnapshotRegistry.Create();
			var callbacks = (Dictionary<MethodInfo, string>)typeof(SnapshotTypeRegistry).GetField("CallbackIds", Members).GetValue(registry);
			var owners = owner.GetNestedTypes(Members).Where(type => type.Name.StartsWith("<>c", StringComparison.Ordinal)).Prepend(owner);
			foreach (var method in owners.SelectMany(type => type.GetMethods(Members | BindingFlags.Static | BindingFlags.DeclaredOnly))
				.Where(method => method.Name.StartsWith("<", StringComparison.Ordinal) && !method.ContainsGenericParameters &&
					method.ReturnType == typeof(bool) && method.GetParameters().Length == 0))
			{
				Assert.That(callbacks.ContainsKey(method), Is.True, method.DeclaringType.FullName + "." + method);
				var target = method.IsStatic ? null : FormatterServices.GetUninitializedObject(method.DeclaringType);
				var callback = Delegate.CreateDelegate(typeof(Func<bool>), target, method);
				var codec = new SnapshotGraphCodec(registry);
				var roots = new Dictionary<string, object> { ["visibility"] = callback };
				var snapshot = codec.Capture(roots);
				var restored = codec.Restore(snapshot);
				Assert.That(((Delegate)restored["visibility"]).Method, Is.EqualTo(method));
				Assert.That(codec.Capture(restored), Is.EqualTo(snapshot));
			}
		}

		[Test]
		public void DiscardedShroudRendererUnsubscribesDuringSnapshotHandoff()
		{
			var world = Empty<World>();
			var fresh = Empty<ShroudRenderer>();
			var restored = Empty<ShroudRenderer>();
			Set(fresh, "world", world);
			Set(restored, "world", world);
			var method = typeof(ShroudRenderer).GetMethod("WorldOnRenderPlayerChanged", Members);
			var callback = (Action<Player>)Delegate.CreateDelegate(typeof(Action<Player>), fresh, method);
			Action<Player> other = _ => { };
			world.RenderPlayerChanged += callback;
			world.RenderPlayerChanged += other;
			Assert.That(fresh, Is.InstanceOf<OpenRA.Traits.IGameSaveSnapshotHostResource>());
			var handoff = (OpenRA.Traits.IGameSaveSnapshotHostResource)(object)fresh;
			handoff.ValidateSnapshotHostResource(restored);
			handoff.TransferSnapshotHostResource(restored);
			var listeners = (Action<Player>)typeof(World).GetField("RenderPlayerChanged", Members).GetValue(world);
			Assert.That(listeners.GetInvocationList(), Is.EqualTo(new Delegate[] { other }));
			Assert.DoesNotThrow(() => listeners(null));
			Assert.DoesNotThrow(() => handoff.TransferSnapshotHostResource(restored));
		}

		[Test]
		public void RadarCellListenerProjectionPreservesSimulationListenersAndLiveEvent()
		{
			var registry = GameSaveSnapshotRegistry.Create();
			var descriptors = (System.Collections.IDictionary)typeof(SnapshotTypeRegistry).GetField("ByType", Members).GetValue(registry);
			var descriptor = descriptors[typeof(CellLayer<TerrainTile>)];
			var fields = (SnapshotField[])descriptor.GetType().GetField("Fields").GetValue(descriptor);
			var field = fields.Single(f => f.Field.Name == "CellEntryChanged");
			var layer = Empty<CellLayer<TerrainTile>>();
			var radar = Empty<OpenRA.Mods.Common.Widgets.RadarWidget>();
			var method = radar.GetType().GetMethod("CellTerrainColorChanged", Members, null, new[] { typeof(CPos) }, null);
			var uiListener = (Action<CPos>)Delegate.CreateDelegate(typeof(Action<CPos>), radar, method);
			Action<CPos> simulationListener = _ => { };
			var live = simulationListener + uiListener;
			field.Field.SetValue(layer, live);
			var read = (Func<object, object>)typeof(SnapshotField).GetProperty("ReadValue", Members).GetValue(field);
			Assert.That(read(layer), Is.EqualTo(simulationListener));
			Assert.That(field.Field.GetValue(layer), Is.SameAs(live));
			field.Field.SetValue(layer, uiListener);
			Assert.That(read(layer), Is.Null);
		}

		[Test]
		public void DebugEliteIconCacheIsRecreatedRatherThanSerialized()
		{
			var overlay = Empty<OpenRA.Mods.RA2.Traits.DebugEliteProductionIconOverlay>();
			var sprite = Empty<Sprite>();
			Set(overlay, "sprite", sprite);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = new Dictionary<string, object> { ["overlay"] = overlay };
			var restored = codec.Restore(codec.Capture(roots));
			Assert.That(typeof(OpenRA.Mods.RA2.Traits.DebugEliteProductionIconOverlay).GetField("sprite", Members).GetValue(restored["overlay"]), Is.Null);
			Assert.That(typeof(OpenRA.Mods.RA2.Traits.DebugEliteProductionIconOverlay).GetField("sprite", Members).GetValue(overlay), Is.SameAs(sprite));
			Assert.DoesNotThrow(() => codec.Capture(restored));
		}

		[Test]
		public void RenderTraitAnimationCallbacksHaveSnapshotRegistration()
		{
			var registry = GameSaveSnapshotRegistry.Create();
			var callbacks = (Dictionary<MethodInfo, string>)typeof(SnapshotTypeRegistry).GetField("CallbackIds", Members).GetValue(registry);
			var owners = typeof(BaseAttackNotifier).Assembly.GetTypes()
				.Where(type => type.Namespace == "OpenRA.Mods.Common.Traits.Render");
			foreach (var method in owners.SelectMany(type => type.GetMethods(Members | BindingFlags.Static | BindingFlags.DeclaredOnly))
				.Where(method => method.Name.StartsWith("<", StringComparison.Ordinal) && !method.ContainsGenericParameters))
				Assert.That(callbacks.ContainsKey(method), Is.True, method.DeclaringType.FullName + "." + method);
		}

		const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object value, string name, object field) => value.GetType().GetField(name, Members).SetValue(value, field);

		public static IEnumerable<TestCaseData> EffectTypes()
		{
			foreach (var name in new[] { "OpenRA.Game", "OpenRA.Mods.Common", "OpenRA.Mods.Cnc", "OpenRA.Mods.RA2" })
				foreach (var type in Assembly.Load(name).GetTypes().Where(type => typeof(IEffect).IsAssignableFrom(type) &&
					!type.IsAbstract && !type.IsInterface && !type.ContainsGenericParameters))
					yield return new TestCaseData(type).SetName("EffectSnapshot_" + type.FullName);
		}

		[TestCaseSource(nameof(EffectTypes))]
		public void EveryTrustedEffectHasSnapshotRegistration(Type type)
		{
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var effect = FormatterServices.GetUninitializedObject(type);
			var snapshot = codec.Capture(new Dictionary<string, object> { ["effect"] = effect });
			var restored = codec.Restore(snapshot)["effect"];
			Assert.That(restored.GetType(), Is.EqualTo(type));
			Assert.That(codec.Capture(new Dictionary<string, object> { ["effect"] = restored }), Is.EqualTo(snapshot));
		}

		public static IEnumerable<TestCaseData> SquadStateTypes()
		{
			var assembly = typeof(GameSaveSnapshotRegistry).Assembly;
			var stateType = assembly.GetType("OpenRA.Mods.Common.Traits.BotModules.Squads.IState", true);
			foreach (var type in assembly.GetTypes().Where(type => stateType.IsAssignableFrom(type) &&
				!type.IsAbstract && !type.IsInterface))
				yield return new TestCaseData(type).SetName("SquadStateSnapshot_" + type.Name);
		}

		public static IEnumerable<TestCaseData> RenderableTypes()
		{
			foreach (var name in new[] { "OpenRA.Game", "OpenRA.Mods.Common", "OpenRA.Mods.Cnc", "OpenRA.Mods.RA2" })
				foreach (var type in Assembly.Load(name).GetTypes().Where(type => typeof(IRenderable).IsAssignableFrom(type) &&
					!type.IsAbstract && !type.IsInterface && !type.ContainsGenericParameters))
					yield return new TestCaseData(type).SetName("RenderableSnapshot_" + type.FullName);
		}

		static IEnumerable<MethodInfo> ActivityCallbacks()
		{
			foreach (var name in new[] { "OpenRA.Game", "OpenRA.Mods.Common", "OpenRA.Mods.Cnc", "OpenRA.Mods.RA2" })
				foreach (var activity in Assembly.Load(name).GetTypes().Where(type => typeof(Activity).IsAssignableFrom(type)))
					foreach (var owner in activity.GetNestedTypes(Members).Where(type => type.Name.StartsWith("<>c", StringComparison.Ordinal)).Prepend(activity))
						foreach (var method in owner.GetMethods(Members | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(method =>
							method.Name.StartsWith("<", StringComparison.Ordinal) && !method.ContainsGenericParameters))
							yield return method;
		}

		[Test]
		public void ExpansionConditionObserversRetainTheirRegisteredCallbacks()
		{
			var registry = GameSaveSnapshotRegistry.Create();
			var callbacks = (Dictionary<MethodInfo, string>)typeof(SnapshotTypeRegistry).GetField("CallbackIds", Members).GetValue(registry);
			foreach (var info in new[]
			{
				"OpenRA.Mods.Cnc.Traits.ResourcePurifierInfo, OpenRA.Mods.Cnc",
				"OpenRA.Mods.Common.Traits.CashTricklerInfo, OpenRA.Mods.Common",
				"OpenRA.Mods.Common.Traits.GivesBuildableAreaInfo, OpenRA.Mods.Common",
				"OpenRA.Mods.Common.Traits.ProximityExternalConditionInfo, OpenRA.Mods.Common",
				"OpenRA.Mods.Common.Traits.Render.WithBuildingPlacedAnimationInfo, OpenRA.Mods.Common",
				"OpenRA.Mods.Common.Traits.Render.WithDockedOverlayInfo, OpenRA.Mods.Common",
				"OpenRA.Mods.Common.Traits.RenderShroudCircleInfo, OpenRA.Mods.Common",
				"OpenRA.Mods.EastAsia.Traits.SupplyRecoveryInfo, OpenRA.Mods.RA2",
				"OpenRA.Mods.Common.Traits.SpinsTurretInfo, OpenRA.Mods.Common"
			})
			{
				var type = Type.GetType(info, true);
				var pause = type.Name == "SpinsTurretInfo";
				var owner = (pause ? typeof(PausableConditionalTrait<>) : typeof(ConditionalTrait<>)).MakeGenericType(type);
				var method = owner.GetMethod(pause ? "PauseConditionsChanged" : "RequiredConditionsChanged", Members);
				Assert.That(callbacks.ContainsKey(method), Is.True, info);
			}
		}

		[Test]
		public void EveryTrustedActivityCallbackHasSnapshotRegistration()
		{
			var registry = GameSaveSnapshotRegistry.Create();
			var callbacks = (Dictionary<MethodInfo, string>)typeof(SnapshotTypeRegistry).GetField("CallbackIds", Members).GetValue(registry);
			foreach (var method in ActivityCallbacks())
				Assert.That(callbacks.ContainsKey(method), Is.True, method.DeclaringType.FullName + "." + method);
		}

		[Test]
		public void DeferredActivityFactoriesRetainTheirTargetsAcrossRepeatedSaves()
		{
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var factories = ActivityCallbacks().Where(method => method.ReturnType == typeof(Activity) && method.GetParameters().Length == 0).ToArray();
			Assert.That(factories, Is.Not.Empty);
			foreach (var method in factories)
			{
				var target = method.IsStatic ? null : FormatterServices.GetUninitializedObject(method.DeclaringType);
				var callback = Delegate.CreateDelegate(typeof(Func<Activity>), target, method);
				var snapshot = codec.Capture(new Dictionary<string, object> { ["factory"] = callback, ["target"] = target });
				var restored = codec.Restore(snapshot);
				var restoredFactory = (Func<Activity>)restored["factory"];
				Assert.That(restoredFactory.Method, Is.EqualTo(method));
				Assert.That(restoredFactory.Target, Is.SameAs(restored["target"]));
				Assert.That(codec.Capture(restored), Is.EqualTo(snapshot));
			}
		}

		[TestCaseSource(nameof(RenderableTypes))]
		public void RememberedFogRenderablesHaveSnapshotRegistration(Type type)
		{
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var renderable = FormatterServices.GetUninitializedObject(type);
			var snapshot = codec.Capture(new Dictionary<string, object> { ["renderable"] = renderable });
			var restored = codec.Restore(snapshot);
			Assert.That(restored["renderable"].GetType(), Is.EqualTo(type));
			Assert.That(codec.Capture(restored), Is.EqualTo(snapshot));
		}

		[Test]
		public void RememberedBuildingRetainsSpriteAndPaletteAcrossRepeatedSaves()
		{
			var sprite = Empty<Sprite>();
			var bindings = EmptyBindings();
			typeof(GameSaveSnapshotBindings).GetMethod("Bind", Members)
				.Invoke(bindings, new object[] { "test/building-sprite", sprite, null });
			var renderable = new SpriteRenderable(sprite, new WPos(3000, 4000, 512), new WVec(12, 34, 56), 200,
				new PaletteReference("playerMulti0", 3, null, null), 1.5f, 0.8f, float3.Ones, TintModifiers.IgnoreWorldTint, false);
			var frozen = Empty<OpenRA.Traits.FrozenActor>();
			frozen.Renderables = new IRenderable[] { renderable };
			frozen.ScreenBounds = new[] { new Rectangle(10, 20, 30, 40) };
			Set(frozen, "<Visible>k__BackingField", true);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["frozen"] = frozen }, bindings);
			var roots = codec.Restore(snapshot, bindings);
			var restored = (OpenRA.Traits.FrozenActor)roots["frozen"];
			var restoredSprite = (SpriteRenderable)restored.Renderables.Single();
			Assert.That(restored.Visible, Is.True);
			Assert.That(restored.NeedRenderables, Is.False);
			Assert.That(restored.ScreenBounds, Is.EqualTo(frozen.ScreenBounds));
			Assert.That(restoredSprite.Pos, Is.EqualTo(renderable.Pos));
			Assert.That(restoredSprite.Alpha, Is.EqualTo(renderable.Alpha));
			Assert.That(restoredSprite.Palette.Name, Is.EqualTo("playerMulti0"));
			Assert.That(typeof(SpriteRenderable).GetField("sprite", Members).GetValue(restoredSprite), Is.SameAs(sprite));
			Assert.That(codec.Capture(roots, bindings), Is.EqualTo(snapshot));
		}

		[TestCaseSource(nameof(SquadStateTypes))]
		public void EveryTrustedSquadStateRetainsStateMachineIdentity(Type type)
		{
			var machineType = typeof(GameSaveSnapshotRegistry).Assembly.GetType("OpenRA.Mods.Common.Traits.BotModules.Squads.StateMachine", true);
			var machine = FormatterServices.GetUninitializedObject(machineType);
			var state = FormatterServices.GetUninitializedObject(type);
			Set(machine, "currentState", state);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["machine"] = machine, ["state"] = state });
			var roots = codec.Restore(snapshot);
			Assert.That(roots["state"].GetType(), Is.EqualTo(type));
			Assert.That(machineType.GetField("currentState", Members).GetValue(roots["machine"]), Is.SameAs(roots["state"]));
			Assert.That(codec.Capture(roots), Is.EqualTo(snapshot));
		}

		public static IEnumerable<TestCaseData> BridgeTypes()
		{
			foreach (var name in new[]
			{
				"BridgeLayer", "ElevatedBridgeLayer", "ElevatedBridgePlaceholder", "BridgePlaceholder",
				"ElevatedBridgeSegment", "GroundLevelBridge", "Render.WithBridgeSpriteBody", "Render.WithDeadBridgeSpriteBody"
			})
				yield return new TestCaseData(typeof(GameSaveSnapshotRegistry).Assembly.GetType("OpenRA.Mods.Common.Traits." + name, true))
					.SetName("BridgeSnapshot_" + name);
		}

		[TestCaseSource(nameof(BridgeTypes))]
		public void ActiveBridgeTerrainTraitsHaveSnapshotRegistration(Type type)
		{
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var bridge = FormatterServices.GetUninitializedObject(type);
			var snapshot = codec.Capture(new Dictionary<string, object> { ["bridge"] = bridge });
			var restored = codec.Restore(snapshot)["bridge"];
			Assert.That(restored.GetType(), Is.EqualTo(type));
			Assert.That(codec.Capture(new Dictionary<string, object> { ["bridge"] = restored }), Is.EqualTo(snapshot));
		}

		[Test]
		public void RetailTerrainObjectsRetainTheirMarkerAcrossSnapshot()
		{
			var type = Assembly.Load("OpenRA.Mods.RA2").GetType("OpenRA.Mods.RA2.Traits.RetailTerrainObject", true);
			var terrain = Activator.CreateInstance(type);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["terrain"] = terrain });
			var restored = codec.Restore(snapshot)["terrain"];
			Assert.That(restored.GetType(), Is.EqualTo(type));
			Assert.That(codec.Capture(new Dictionary<string, object> { ["terrain"] = restored }), Is.EqualTo(snapshot));
		}

		[TestCase("FallsToEarth")]
		[TestCase("Render.WithShadow")]
		[TestCase("ScaredyCat")]
		public void HistoricalCombatTraitsRetainSnapshotState(string name)
		{
			var type = typeof(GameSaveSnapshotRegistry).Assembly.GetType("OpenRA.Mods.Common.Traits." + name, true);
			var trait = FormatterServices.GetUninitializedObject(type);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["trait"] = trait });
			var restored = codec.Restore(snapshot)["trait"];
			Assert.That(restored.GetType(), Is.EqualTo(type));
			Assert.That(codec.Capture(new Dictionary<string, object> { ["trait"] = restored }), Is.EqualTo(snapshot));
		}

		[Test]
		public void FrontalAttackQueryRetainsItsPredicateAcrossSnapshot()
		{
			var attackType = typeof(Mods.Common.Activities.Attack);
			var predicateType = attackType.GetNestedType("<>c", BindingFlags.NonPublic);
			var method = predicateType.GetMethods(Members).Single(candidate => candidate.Name.StartsWith("<.ctor>", StringComparison.Ordinal) &&
				candidate.ReturnType == typeof(bool) && candidate.GetParameters().Select(parameter => parameter.ParameterType)
					.SequenceEqual(new[] { typeof(AttackFrontal) }));
			var predicate = (Func<AttackFrontal, bool>)Delegate.CreateDelegate(typeof(Func<AttackFrontal, bool>),
				FormatterServices.GetUninitializedObject(predicateType), method);
			var attack = Empty<Mods.Common.Activities.Attack>();
			var enabled = Empty<AttackFrontal>();
			var disabled = Empty<AttackFrontal>();
			var disabledField = typeof(ConditionalTrait<AttackBaseInfo>).GetField("<IsTraitDisabled>k__BackingField", Members);
			disabledField.SetValue(disabled, true);
			Set(attack, "attackTraits", SnapshotQuery.Where(new[] { enabled, disabled }, predicate));
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = codec.Restore(codec.Capture(new Dictionary<string, object>
			{
				["attack"] = attack, ["enabled"] = enabled, ["disabled"] = disabled
			}));
			var query = (IEnumerable<AttackFrontal>)attackType.GetField("attackTraits", Members).GetValue(roots["attack"]);
			Assert.That(query.GetType().Assembly, Is.EqualTo(typeof(SnapshotQuery).Assembly));
			Assert.That(query.ToArray(), Is.EqualTo(new[] { roots["enabled"] }));
			disabledField.SetValue(roots["disabled"], false);
			Assert.That(query.ToArray(), Is.EqualTo(new[] { roots["enabled"], roots["disabled"] }));
		}

		[Test]
		public void AttackMoveDeferredOrderRetainsDestination()
		{
			var owner = typeof(GameSaveSnapshotRegistry).Assembly.GetType("OpenRA.Mods.Common.Traits.AttackMove", true);
			var type = owner.GetNestedTypes(BindingFlags.NonPublic).Single(candidate => candidate.GetField("targetLocation", Members) != null);
			var closure = FormatterServices.GetUninitializedObject(type);
			Set(closure, "targetLocation", new CPos(7, 8));
			var method = type.GetMethods(Members).Single(candidate => candidate.Name.StartsWith("<ResolveOrder>", StringComparison.Ordinal));
			var callback = (Func<Activity>)Delegate.CreateDelegate(typeof(Func<Activity>), closure, method);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = codec.Restore(codec.Capture(new Dictionary<string, object> { ["move"] = callback }));
			var restored = (Func<Activity>)roots["move"];
			Assert.That(restored.Method, Is.EqualTo(method));
			Assert.That(type.GetField("targetLocation", Members).GetValue(restored.Target), Is.EqualTo(new CPos(7, 8)));
		}

		[Test]
		public void FlyingPositionHistoryRetainsDefaultComparerAndRingOrder()
		{
			var positions = new RingBuffer<WPos>(3);
			for (var index = 0; index < 5; index++)
				positions.Add(new WPos(index, index * 2, 3072));
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["positions"] = positions }, EmptyBindings());
			var restored = (RingBuffer<WPos>)codec.Restore(snapshot, EmptyBindings())["positions"];
			Assert.That(typeof(RingBuffer<WPos>).GetField("comparer", Members).GetValue(restored), Is.SameAs(Comparer<WPos>.Default));
			Assert.That(restored.Capacity, Is.EqualTo(3));
			Assert.That(restored.Count, Is.EqualTo(3));
			Assert.That(restored, Is.EqualTo(positions));
			restored.Add(new WPos(5, 10, 3072));
			Assert.That(restored.First(), Is.EqualTo(new WPos(3, 6, 3072)));
			Assert.That(restored.Last(), Is.EqualTo(new WPos(5, 10, 3072)));
		}

		[Test]
		public void BridgeLayerCallbackRestoresItsLiveSpriteBodyTarget()
		{
			var assembly = typeof(GameSaveSnapshotRegistry).Assembly;
			var layerType = assembly.GetType("OpenRA.Mods.Common.Traits.BridgeLayer", true);
			var bodyType = assembly.GetType("OpenRA.Mods.Common.Traits.Render.WithBridgeSpriteBody", true);
			var layer = FormatterServices.GetUninitializedObject(layerType);
			var body = FormatterServices.GetUninitializedObject(bodyType);
			var method = bodyType.GetMethod("CellChanged", Members);
			Set(layer, "CellChanged", Delegate.CreateDelegate(typeof(Action<CPos>), body, method));
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = codec.Restore(codec.Capture(new Dictionary<string, object>
			{
				["layer"] = layer,
				["body"] = body
			}));
			var callback = (Delegate)layerType.GetField("CellChanged", Members).GetValue(roots["layer"]);
			Assert.That(callback.Method, Is.EqualTo(method));
			Assert.That(callback.Target, Is.SameAs(roots["body"]));
		}

		[Test]
		public void MissileAnimationFacingCallbackRestoresItsLiveProjectileTarget()
		{
			var missile = Empty<Missile>();
			Set(missile, "renderFacing", new WAngle(256));
			var method = typeof(Missile).GetMethods(Members).Single(candidate =>
				candidate.Name.StartsWith("<.ctor>", StringComparison.Ordinal) && candidate.ReturnType == typeof(WAngle) &&
				candidate.GetParameters().Length == 0);
			var callback = (Func<WAngle>)Delegate.CreateDelegate(typeof(Func<WAngle>), missile, method);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = codec.Restore(codec.Capture(new Dictionary<string, object>
			{
				["projectile"] = missile,
				["facing"] = callback
			}));
			var restoredCallback = (Func<WAngle>)roots["facing"];
			Assert.That(restoredCallback.Target, Is.SameAs(roots["projectile"]));
			Assert.That(restoredCallback(), Is.EqualTo(new WAngle(256)));
			Set(roots["projectile"], "renderFacing", new WAngle(512));
			Assert.That(restoredCallback(), Is.EqualTo(new WAngle(512)));
		}

		[Test]
		public void UnevaluatedBodyOrientationRestoresItsFacingFactory()
		{
			var type = typeof(BodyOrientation).GetNestedType("<>c__DisplayClass4_0", BindingFlags.NonPublic);
			var closure = FormatterServices.GetUninitializedObject(type);
			var info = new BodyOrientationInfo();
			Set(info, "QuantizedFacings", 32);
			Set(closure, "info", info);
			Set(closure, "self", Empty<Actor>());
			Set(closure, "faction", "america");
			var factory = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), closure, type.GetMethod("<.ctor>b__0", Members));
			var body = Empty<BodyOrientation>();
			Set(body, "info", info);
			Set(body, "quantizedFacings", Exts.Lazy(factory));
			var bindings = EmptyBindings();
			typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members).Invoke(bindings, new object[] { "body-info", info });
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var snapshot = codec.Capture(new Dictionary<string, object> { ["body"] = body }, bindings);
			var restored = (BodyOrientation)codec.Restore(snapshot, bindings)["body"];
			Assert.That(restored.QuantizedFacings, Is.EqualTo(32));
			var second = codec.Restore(codec.Capture(new Dictionary<string, object> { ["body"] = restored }, bindings), bindings);
			Assert.That(((BodyOrientation)second["body"]).QuantizedFacings, Is.EqualTo(32));
		}

		[Test]
		public void DelayedShotRetainsItsFiringControllerAndBarrel()
		{
			var type = typeof(Armament).GetNestedType("<>c__DisplayClass43_0", BindingFlags.NonPublic);
			var closure = FormatterServices.GetUninitializedObject(type);
			var armament = Empty<Armament>();
			var controller = Empty<Actor>();
			var barrel = Empty<Barrel>();
			armament.AttackController = controller;
			Set(closure, "<>4__this", armament);
			Set(closure, "self", controller);
			Set(closure, "firingController", controller);
			Set(closure, "barrel", barrel);
			var method = type.GetMethod("<FireBarrel>b__2", Members);
			var callback = (Action<int>)Delegate.CreateDelegate(typeof(Action<int>), closure, method);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = codec.Restore(codec.Capture(new Dictionary<string, object>
			{
				["shot"] = callback, ["armament"] = armament, ["controller"] = controller, ["barrel"] = barrel
			}));
			var restored = (Action<int>)roots["shot"];
			Assert.That(restored.Method, Is.EqualTo(method));
			Assert.That(type.GetField("<>4__this", Members).GetValue(restored.Target), Is.SameAs(roots["armament"]));
			Assert.That(type.GetField("barrel", Members).GetValue(restored.Target), Is.SameAs(roots["barrel"]));
			Assert.That(type.GetField("firingController", Members).GetValue(restored.Target), Is.SameAs(roots["controller"]));
			Assert.That(((Armament)roots["armament"]).AttackController, Is.SameAs(roots["controller"]));
			Assert.DoesNotThrow(() => codec.Capture(roots));
		}

		[Test]
		public void MuzzleAnimationCompletionClearsItsRestoredBarrel()
		{
			var owner = typeof(Armament).Assembly.GetType("OpenRA.Mods.Common.Traits.Render.WithMuzzleOverlay", true);
			var type = owner.GetNestedType("<>c__DisplayClass5_0", BindingFlags.NonPublic);
			var overlay = FormatterServices.GetUninitializedObject(owner);
			var closure = FormatterServices.GetUninitializedObject(type);
			var barrel = Empty<Barrel>();
			Set(overlay, "visible", new Dictionary<Barrel, bool> { [barrel] = true });
			Set(closure, "<>4__this", overlay);
			Set(closure, "barrel", barrel);
			var method = type.GetMethods(Members).Single(candidate => candidate.Name.EndsWith("Attacking>b__0", StringComparison.Ordinal));
			var callback = (Action)Delegate.CreateDelegate(typeof(Action), closure, method);
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var roots = codec.Restore(codec.Capture(new Dictionary<string, object>
			{
				["overlay"] = overlay, ["barrel"] = barrel, ["complete"] = callback
			}));
			var visible = (Dictionary<Barrel, bool>)owner.GetField("visible", Members).GetValue(roots["overlay"]);
			Assert.That(visible[(Barrel)roots["barrel"]], Is.True);
			((Action)roots["complete"])();
			Assert.That(visible[(Barrel)roots["barrel"]], Is.False);
			Assert.DoesNotThrow(() => codec.Capture(roots));
		}

		sealed class MutableActivity : Activity { }

		static World ScriptedWorld()
		{
			var world = Empty<World>();
			var actor = Empty<Actor>();
			var traits = Activator.CreateInstance(typeof(World).Assembly.GetType("OpenRA.TraitDictionary"), true);
			Set(world, "TraitDict", traits);
			Set(world, "WorldActor", actor);
			Set(actor, "World", world);
			traits.GetType().GetMethod("AddTrait").Invoke(traits, new object[] { actor, new LuaScript(new LuaScriptInfo()) });
			return world;
		}

		[Test]
		public void CaptureRejectsLuaNativeStateBeforeBindingOrSerialization()
		{
			var error = Assert.Throws<InvalidDataException>(() => new GameSaveSnapshotProvider().Capture(ScriptedWorld()));
			Assert.That(error.Message, Does.Contain("Lua native script state"));
		}

		[Test]
		public void RestoreRejectsLuaNativeStateBeforeBindingOrPayloadDecoding()
		{
			var error = Assert.Throws<InvalidDataException>(() => new GameSaveSnapshotProvider().Restore(ScriptedWorld(), Array.Empty<byte>()));
			Assert.That(error.Message, Does.Contain("Lua native script state"));
		}

		static GameSaveSnapshotBindings EmptyBindings(params object[] liveTraits)
		{
			var bindings = Empty<GameSaveSnapshotBindings>();
			Set(bindings, "keys", new Dictionary<object, string>(ReferenceEqualityComparer.Instance));
			Set(bindings, "values", new Dictionary<string, object>(StringComparer.Ordinal));
			Set(bindings, "palettes", new Dictionary<string, PaletteReference>(StringComparer.Ordinal));
			Set(bindings, "traversed", new HashSet<object>(ReferenceEqualityComparer.Instance));
			Set(bindings, "fieldCache", new Dictionary<Type, FieldInfo[]>());
			Set(bindings, "mutableTraits", new HashSet<object>(liveTraits, ReferenceEqualityComparer.Instance));
			return bindings;
		}

		[TestCase(24)]
		[TestCase(1024)]
		[TestCase(1200)]
		public void ResourceKeysMatchLegacyUtf8PathsAcrossSiblingsAliasesAndDeepArrays(int length)
		{
			var bindings = EmptyBindings();
			var shared = new object();
			var other = new object();
			var nested = new object[] { null, 17, "skip", shared, new object[] { shared, other } };
			var root = "sequence/山谷🔥/".PadRight(length, 'x');
			typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members).Invoke(bindings, new object[] { root, nested });
			foreach (var (value, suffix) in new[] { ((object)nested, ""), (shared, "/item/3"),
				(nested[4], "/item/4"), (other, "/item/4/item/1") })
			{
				var bytes = System.Text.Encoding.UTF8.GetBytes(root + suffix);
				var expected = "resource/" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
				Assert.That(bindings.TryGetKey(value, out var actual), Is.True);
				Assert.That(actual, Is.EqualTo(expected));
				Assert.That(bindings.Resolve(expected), Is.SameAs(value));
			}
		}

		[Test]
		public void FirstDictionaryKeyKeepsSharedFieldIdentity()
		{
			var first = new object();
			var value = new KeyValuePair<object, object>(first, first);
			var entries = new Dictionary<string, object> { ["z"] = value, ["a"] = value };
			var bindings = EmptyBindings();
			typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members).Invoke(bindings, new object[] { "root", entries });
			var field = GameSaveSnapshotBindings.GetResourceFields(value.GetType()).First();
			var path = "root/value/a/field/" + field.DeclaringType.FullName + "/" + field.Name;
			var digest = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path));
			Assert.That(bindings.TryGetKey(first, out var actual), Is.True);
			Assert.That(actual, Is.EqualTo("resource/" + Convert.ToHexString(digest).ToLowerInvariant()));
			Assert.That(bindings.Resolve(actual), Is.SameAs(first));
		}

		[Test]
		public void ResourceTraversalSkipsTemporaryStringsForPrimitiveLeaves()
		{
			var entries = new object[4096];
			Array.Fill(entries, (object)23);
			var bindings = EmptyBindings();
			var bind = typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members);
			var args = new object[] { new string('z', 1024), entries };
			var before = GC.GetAllocatedBytesForCurrentThread();
			bind.Invoke(bindings, args);
			Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(512 * 1024));
		}

		[Test]
		public void RestoredPaletteAndNewRenderablesShareIdentityWhenSavingAgain()
		{
			var codec = new SnapshotGraphCodec(new SnapshotTypeRegistry());
			var firstSnapshot = codec.Capture(new Dictionary<string, object>
			{
				["existing"] = new PaletteReference("terrain", 1, null, null)
			}, EmptyBindings());
			var bindings = EmptyBindings();
			var restoredPalette = (PaletteReference)codec.Restore(firstSnapshot, bindings)["existing"];
			var palette = Empty<ImmutablePalette>();
			var hardwarePalette = Empty<HardwarePalette>();
			var renderer = Empty<WorldRenderer>();
			Set(renderer, "palettes", new Dictionary<string, PaletteReference>
			{
				["terrain"] = new PaletteReference("terrain", 7, palette, hardwarePalette)
			});

			bindings.CompletePresentation(renderer);
			var newRenderablePalette = renderer.Palette("terrain");
			var secondSnapshot = codec.Capture(new Dictionary<string, object>
			{
				["existing"] = restoredPalette,
				["new"] = newRenderablePalette
			}, EmptyBindings());

			Assert.That(newRenderablePalette, Is.SameAs(restoredPalette));
			Assert.That(restoredPalette.Palette, Is.SameAs(palette));
			Assert.That(restoredPalette.TextureIndex, Is.EqualTo(7));
			Assert.That(typeof(PaletteReference).GetField("hardwarePalette", Members).GetValue(restoredPalette), Is.SameAs(hardwarePalette));
			var restoredAgain = codec.Restore(secondSnapshot, EmptyBindings());
			Assert.That(restoredAgain["new"], Is.SameAs(restoredAgain["existing"]));
		}

		public static IEnumerable<TestCaseData> CachedClosureCallbacks()
		{
			using var stream = typeof(GameSaveSnapshotRegistry).Assembly.GetManifestResourceStream("OpenRA.Mods.Common.Saves.snapshot-schema-v1.json");
			using var schema = JsonDocument.Parse(stream);
			foreach (var record in schema.RootElement.GetProperty("types").EnumerateArray())
			{
				foreach (var savedField in record.GetProperty("fields").EnumerateArray())
				{
					var name = savedField.GetProperty("name").GetString();
					if (!name.StartsWith("<>9__", StringComparison.Ordinal))
						continue;
					var type = Type.GetType(record.GetProperty("runtimeType").GetString(), true);
					var field = type.GetField(name, Members);
					var invoke = field.FieldType.GetMethod("Invoke");
					var method = type.GetMethods(Members | BindingFlags.DeclaredOnly).Single(candidate =>
						candidate.Name.EndsWith("b__" + name.Substring("<>9__".Length), StringComparison.Ordinal) &&
						candidate.ReturnType == invoke.ReturnType && candidate.GetParameters().Select(parameter => parameter.ParameterType)
							.SequenceEqual(invoke.GetParameters().Select(parameter => parameter.ParameterType)));
					yield return new TestCaseData(type, field, method).SetName("CachedClosureCallback_" + type.FullName + "." + name);
				}
			}
		}

		[TestCaseSource(nameof(CachedClosureCallbacks))]
		public void CachedClosureCallbacksRoundTripAfterLazyInitialization(Type type, FieldInfo field, MethodInfo method)
		{
			var codec = new SnapshotGraphCodec(GameSaveSnapshotRegistry.Create());
			var initial = FormatterServices.GetUninitializedObject(type);
			var restored = codec.Restore(codec.Capture(new Dictionary<string, object> { ["closure"] = initial }))["closure"];
			field.SetValue(restored, Delegate.CreateDelegate(field.FieldType, restored, method));
			var restoredAgain = codec.Restore(codec.Capture(new Dictionary<string, object> { ["closure"] = restored }))["closure"];
			var callback = (Delegate)field.GetValue(restoredAgain);
			Assert.That(callback.Method, Is.EqualTo(method));
			Assert.That(callback.Target, Is.SameAs(restoredAgain));
			Assert.DoesNotThrow(() => codec.Capture(new Dictionary<string, object> { ["closure"] = restoredAgain }));
		}

		[TestCase(typeof(ArmamentInfo), "ForceFireOnly")]
		[TestCase(typeof(LocomotorInfo), "UseMapTerrainBounds")]
		public void ScalarRuleSwitchesPreservePublishedResourcePaths(Type type, string name)
		{
			var field = type.GetField(name);
			Assert.That(field, Is.Not.Null);
			Assert.That(field.IsInitOnly, Is.True);
			Assert.That(field.FieldType, Is.EqualTo(typeof(bool)).Or.EqualTo(typeof(bool?)));
			Assert.That(GameSaveSnapshotBindings.GetResourceFields(type), Does.Not.Contain(field));
		}

		[Test]
		public void ResourcePolicyExcludesLiveMobileCachesAndRetainsRules()
		{
			var fields = GameSaveSnapshotBindings.GetResourceFields(typeof(MobileInfo));
			Assert.That(fields.Select(field => field.Name), Does.Not.Contain("locomotor"));
			Assert.That(fields.Select(field => field.Name), Does.Not.Contain("locomotorWorldActor"));
			Assert.That(fields.Select(field => field.Name), Does.Contain("<LocomotorInfo>k__BackingField"));
			Assert.That(fields.Select(field => field.Name), Does.Contain(nameof(MobileInfo.Locomotor)));
			Assert.That(fields, Is.EqualTo(SnapshotResourceFields.GetFields(typeof(MobileInfo))));
			var identities = fields.Select(field => field.DeclaringType.FullName + "/" + field.Name).ToArray();
			Assert.That(identities, Is.EqualTo(identities.OrderBy(value => value, StringComparer.Ordinal)));
		}

		[TestCase(typeof(Actor))]
		[TestCase(typeof(Player))]
		[TestCase(typeof(MutableActivity))]
		[TestCase(typeof(MersenneTwister))]
		public void MutableSimulationObjectsCannotBecomeResourceBindings(Type type)
		{
			AssertRejected(EmptyBindings(), FormatterServices.GetUninitializedObject(type));
		}

		[Test]
		public void LiveMutableTraitCannotBecomeResourceBinding()
		{
			var trait = Empty<Locomotor>();
			AssertRejected(EmptyBindings(trait), trait);
		}

		static void AssertRejected(GameSaveSnapshotBindings bindings, object value)
		{
			var bindTree = typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members);
			for (var attempt = 0; attempt < 2; attempt++)
			{
				var failure = Assert.Throws<TargetInvocationException>(() => bindTree.Invoke(bindings, new[] { "resource-test", value }));
				Assert.That(failure.InnerException, Is.TypeOf<InvalidDataException>());
				Assert.That(failure.InnerException.Message, Does.Contain("resource-test"));
				Assert.That(bindings.TryGetKey(value, out _), Is.False);
			}
		}

		[Test]
		public void PopulatedMobileCacheDoesNotBindItsMutableContents()
		{
			var locomotor = Empty<Locomotor>();
			var actor = Empty<Actor>();
			var info = new MobileInfo();
			Set(info, "locomotor", locomotor);
			Set(info, "locomotorWorldActor", actor);
			var bindings = EmptyBindings(locomotor);
			typeof(GameSaveSnapshotBindings).GetMethod("BindTree", Members).Invoke(bindings, new object[] { "mobile-info", info });
			Assert.That(bindings.TryGetKey(info, out _), Is.True);
			Assert.That(bindings.TryGetKey(locomotor, out _), Is.False);
			Assert.That(bindings.TryGetKey(actor, out _), Is.False);
		}

		sealed class WorldFixture
		{
			readonly object traits = Activator.CreateInstance(typeof(World).Assembly.GetType("OpenRA.TraitDictionary"), true);
			public readonly World World = Empty<World>();
			uint nextActorId;

			public WorldFixture() { Set(World, "TraitDict", traits); }

			public Locomotor ReplaceWorldActor()
			{
				var actor = Empty<Actor>();
				Set(actor, "World", World);
				Set(actor, "ActorID", nextActorId++);
				Set(World, "WorldActor", actor);
				var locomotor = Empty<Locomotor>();
				Set(locomotor, "Info", new LocomotorInfo());
				traits.GetType().GetMethod("AddTrait").Invoke(traits, new object[] { actor, locomotor });
				return locomotor;
			}
		}

		[Test]
		public void MobileCacheFollowsWorldAndRestoredWorldActorIdentity()
		{
			var info = new MobileInfo();
			Set(info, nameof(MobileInfo.Locomotor), "default");
			var resolve = typeof(MobileInfo).GetMethod("GetLocomotor", Members);
			var original = new WorldFixture();
			var originalLocomotor = original.ReplaceWorldActor();
			Assert.That(resolve.Invoke(info, new object[] { original.World }), Is.SameAs(originalLocomotor));
			Assert.That(resolve.Invoke(info, new object[] { original.World }), Is.SameAs(originalLocomotor));
			var candidate = new WorldFixture();
			var candidateLocomotor = candidate.ReplaceWorldActor();
			Assert.That(resolve.Invoke(info, new object[] { candidate.World }), Is.SameAs(candidateLocomotor));
			var restoredLocomotor = candidate.ReplaceWorldActor();
			Assert.That(resolve.Invoke(info, new object[] { candidate.World }), Is.SameAs(restoredLocomotor));
			Assert.That(resolve.Invoke(info, new object[] { original.World }), Is.SameAs(originalLocomotor));
		}
	}
}
