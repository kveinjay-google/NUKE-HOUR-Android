using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class GameSaveSnapshotPresentationTest
	{
		const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object instance, string name, object value) => instance.GetType().GetField(name, Members).SetValue(instance, value);
		static T Get<T>(object instance, string name) => (T)instance.GetType().GetField(name, Members).GetValue(instance);

		sealed class Fixture
		{
			public readonly World World = Empty<World>();
			public readonly WorldRenderer Renderer = Empty<WorldRenderer>();
			public readonly Actor WorldActor;
			readonly object traits = Activator.CreateInstance(typeof(World).Assembly.GetType("OpenRA.TraitDictionary"), true);

			public Fixture()
			{
				Set(World, "TraitDict", traits);
				Set(Renderer, "World", World);
				WorldActor = Actor(0);
				Set(World, "WorldActor", WorldActor);
			}

			public Actor Actor(uint id)
			{
				var actor = Empty<Actor>();
				Set(actor, "ActorID", id);
				Set(actor, "Info", new ActorInfo("snapshot-test"));
				Set(actor, "World", World);
				return actor;
			}

			public void Add(Actor actor, object trait) => traits.GetType().GetMethod("AddTrait").Invoke(traits, new[] { actor, trait });
			public void Restore() => GameSaveSnapshotPresentation.Restore(World, Renderer);
		}

		sealed class PresentationHook : IGameSaveSnapshotPresentation, IWorldLoaded
		{
			readonly GameSaveSnapshotPresentationStage stage;
			readonly Action restore;
			public int StartupCalls;

			public PresentationHook(GameSaveSnapshotPresentationStage stage, Action restore)
			{
				this.stage = stage;
				this.restore = restore;
			}

			GameSaveSnapshotPresentationStage IGameSaveSnapshotPresentation.SnapshotPresentationStage => stage;
			void IGameSaveSnapshotPresentation.RestoreSnapshotPresentation(World world, WorldRenderer renderer) => restore();
			void IWorldLoaded.WorldLoaded(World world, WorldRenderer renderer) => StartupCalls++;
		}

		sealed class StartupHook : IWorldLoaded, IPostWorldLoaded, INotifyCreated
		{
			public int Calls;
			void IWorldLoaded.WorldLoaded(World world, WorldRenderer renderer) => Calls++;
			void IPostWorldLoaded.PostWorldLoaded(World world, WorldRenderer renderer) => Calls++;
			void INotifyCreated.Created(Actor self) => Calls++;
		}

		sealed class TargetTrait : ITargetablePositions, IDisabledTrait, ISync, INotifyCreated
		{
			[Sync]
			public int Value;
			public bool Disabled;
			public int PositionQueries;
			public int CreatedCalls;
			public Actor QueriedActor;
			bool IDisabledTrait.IsTraitDisabled => Disabled;
			IEnumerable<WPos> ITargetablePositions.TargetablePositions(Actor self)
			{
				PositionQueries++;
				QueriedActor = self;
				return new[] { new WPos(Value, 0, 0) };
			}

			void INotifyCreated.Created(Actor self) => CreatedCalls++;
		}

		[Test]
		public void ExplicitHooksRunInPhaseActorAndTraitOrder()
		{
			var fixture = new Fixture();
			var calls = new List<string>();
			var player = fixture.Actor(5);
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.UserInterfaceBindings, () => calls.Add("ui-bind")));
			fixture.Add(player, new PresentationHook(GameSaveSnapshotPresentationStage.RenderLayers, () => calls.Add("player-render")));
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.UserInterface, () => calls.Add("ui")));
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.RenderLayers, () => calls.Add("world-render")));
			fixture.Add(player, new PresentationHook(GameSaveSnapshotPresentationStage.RendererBindings, () => calls.Add("bind-1")));
			fixture.Add(player, new PresentationHook(GameSaveSnapshotPresentationStage.RendererBindings, () => calls.Add("bind-2")));

			fixture.Restore();

			Assert.That(calls, Is.EqualTo(new[] { "bind-1", "bind-2", "world-render", "player-render", "ui", "ui-bind" }));
		}

		[Test]
		public void StartupHooksRemainUncalled()
		{
			var fixture = new Fixture();
			var calls = 0;
			var presentation = new PresentationHook(GameSaveSnapshotPresentationStage.RenderLayers, () => calls++);
			var startup = new StartupHook();
			fixture.Add(fixture.WorldActor, presentation);
			fixture.Add(fixture.WorldActor, startup);

			fixture.Restore();

			Assert.That(calls, Is.EqualTo(1));
			Assert.That(presentation.StartupCalls, Is.Zero);
			Assert.That(startup.Calls, Is.Zero);
		}

		[Test]
		public void InvalidPhaseIsRejectedBeforeAnyCallback()
		{
			var fixture = new Fixture();
			var calls = 0;
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.RendererBindings, () => calls++));
			fixture.Add(fixture.WorldActor, new PresentationHook((GameSaveSnapshotPresentationStage)999, () => calls++));

			Assert.Throws<InvalidDataException>(fixture.Restore);
			Assert.That(calls, Is.Zero);
		}

		[Test]
		public void CallbackFailureStopsSubsequentHooks()
		{
			var fixture = new Fixture();
			var calls = 0;
			var failure = new InvalidOperationException("presentation restore failed");
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.RenderLayers, () => throw failure));
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.UserInterface, () => calls++));

			Assert.That(Assert.Throws<InvalidOperationException>(fixture.Restore), Is.SameAs(failure));
			Assert.That(calls, Is.Zero);
		}

		[Test]
		public void HookPlanIsCapturedBeforeCallbacks()
		{
			var fixture = new Fixture();
			var calls = new List<string>();
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.RendererBindings, () =>
			{
				calls.Add("initial");
				fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.UserInterface, () => calls.Add("added")));
			}));
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.UserInterface, () => calls.Add("existing")));

			fixture.Restore();

			Assert.That(calls, Is.EqualTo(new[] { "initial", "existing" }));
		}

		[Test]
		public void RendererMustBelongToRestoredWorld()
		{
			var fixture = new Fixture();
			var calls = 0;
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.RendererBindings, () => calls++));
			Set(fixture.Renderer, "World", Empty<World>());

			Assert.Throws<ArgumentException>(fixture.Restore);
			Assert.That(calls, Is.Zero);
		}

		[Test]
		public void NullInputsAreRejected()
		{
			var fixture = new Fixture();
			Assert.Throws<ArgumentNullException>(() => GameSaveSnapshotPresentation.Restore(null, fixture.Renderer));
			Assert.Throws<ArgumentNullException>(() => GameSaveSnapshotPresentation.Restore(fixture.World, null));
		}

		[Test]
		public void ScreenMapBindsBeforeOtherRendererBindings()
		{
			var fixture = new Fixture();
			var screenMap = Empty<ScreenMap>();
			Set(fixture.World, "ScreenMap", screenMap);
			var checkedBinding = false;
			fixture.Add(fixture.WorldActor, new PresentationHook(GameSaveSnapshotPresentationStage.RendererBindings, () =>
			{
				Assert.That(Get<WorldRenderer>(screenMap, "worldRenderer"), Is.SameAs(fixture.Renderer));
				checkedBinding = true;
			}));
			fixture.Add(fixture.WorldActor, screenMap);

			fixture.Restore();

			Assert.That(checkedBinding, Is.True);
		}

		[Test]
		public void RendererBindingsPreserveSavedShakeState()
		{
			var fixture = new Fixture();
			var shaker = new ScreenShaker(new ScreenShakerInfo());
			var viewport = new GameSaveViewportManager();
			Set(shaker, "ticks", 37);
			shaker.AddEffect(10, WPos.Zero, 3);
			var effects = Get<IList>(shaker, "shakeEffects");
			fixture.Add(fixture.WorldActor, shaker);
			fixture.Add(fixture.Actor(1), viewport);

			fixture.Restore();

			Assert.That(Get<WorldRenderer>(shaker, "worldRenderer"), Is.SameAs(fixture.Renderer));
			Assert.That(Get<WorldRenderer>(viewport, "worldRenderer"), Is.SameAs(fixture.Renderer));
			Assert.That(Get<int>(shaker, "ticks"), Is.EqualTo(37));
			Assert.That(Get<IList>(shaker, "shakeEffects"), Is.SameAs(effects));
			Assert.That(effects.Count, Is.EqualTo(1));
		}

		[Test]
		public void WidgetHooksDeclareTheirDependencyOrder()
		{
			var widget = Empty<LoadWidgetAtGameStart>();
			var timer = Empty<TimeLimitManager>();
			Assert.That(widget, Is.InstanceOf<IGameSaveSnapshotPresentation>());
			Assert.That(timer, Is.InstanceOf<IGameSaveSnapshotPresentation>());
			Assert.That(((IGameSaveSnapshotPresentation)widget).SnapshotPresentationStage, Is.EqualTo(GameSaveSnapshotPresentationStage.UserInterface));
			Assert.That(((IGameSaveSnapshotPresentation)timer).SnapshotPresentationStage, Is.EqualTo(GameSaveSnapshotPresentationStage.UserInterfaceBindings));
		}

		[Test]
		public void ActorDerivedCachesRebindWithoutCreatedOrActivityChanges()
		{
			var fixture = new Fixture();
			var actor = fixture.Actor(9);
			var first = new TargetTrait { Value = 11 };
			var second = new TargetTrait { Value = 23 };
			fixture.Add(actor, first);
			fixture.Add(actor, second);
			var activity = new Wait(7);
			Set(actor, "currentActivity", activity);
			Set(actor, "created", true);
			var restore = typeof(Actor).GetMethod("RestoreSnapshotDerivedCaches", Members);
			Assert.That(restore, Is.Not.Null);

			restore.Invoke(actor, null);

			Assert.That(first.PositionQueries, Is.Zero);
			Assert.That(actor.GetTargetablePositions().ToArray(), Is.EqualTo(new[] { new WPos(11, 0, 0), new WPos(23, 0, 0) }));
			Assert.That(first.QueriedActor, Is.SameAs(actor));
			second.Disabled = true;
			first.Value = 31;
			Assert.That(actor.GetTargetablePositions().ToArray(), Is.EqualTo(new[] { new WPos(31, 0, 0) }));
			Assert.That(first.CreatedCalls + second.CreatedCalls, Is.Zero);
			Assert.That(actor.CurrentActivity, Is.SameAs(activity));
			Assert.That(Get<bool>(actor, "created"), Is.True);

			var hashes = (Array)typeof(Actor).GetProperty("SyncHashes", Members).GetValue(actor);
			Assert.That(hashes.Length, Is.EqualTo(2));
			var firstHash = hashes.GetValue(0);
			Assert.That(firstHash.GetType().GetField("Trait", Members).GetValue(firstHash), Is.SameAs(first));
			var hashMethod = firstHash.GetType().GetMethod("Hash", Members);
			var before = hashMethod.Invoke(firstHash, null);
			first.Value++;
			Assert.That(hashMethod.Invoke(firstHash, null), Is.Not.EqualTo(before));
		}
	}
}
