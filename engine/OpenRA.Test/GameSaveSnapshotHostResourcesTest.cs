using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class GameSaveSnapshotHostResourcesTest
	{
		const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static T Empty<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
		static void Set(object instance, string name, object value) => instance.GetType().GetField(name, Members).SetValue(instance, value);

		sealed class Fixture
		{
			readonly object traits = Activator.CreateInstance(typeof(World).Assembly.GetType("OpenRA.TraitDictionary"), true);
			public readonly World World = Empty<World>();

			public Fixture() { Set(World, "TraitDict", traits); }

			public Actor Actor(uint id)
			{
				var actor = Empty<Actor>();
				Set(actor, "World", World);
				Set(actor, "ActorID", id);
				return actor;
			}

			public void Add(Actor actor, object trait) => traits.GetType().GetMethod("AddTrait").Invoke(traits, new[] { actor, trait });
		}

		sealed class ResourceOwner : IGameSaveSnapshotHostResource, INotifyActorDisposing
		{
			public object Validated;
			public object Transferred;
			public int TransferCalls;
			public int DisposalCalls;
			public bool RejectValidation;
			public bool RejectTransfer;

			void IGameSaveSnapshotHostResource.ValidateSnapshotHostResource(object restoredTrait)
			{
				Validated = restoredTrait;
				if (RejectValidation)
					throw new InvalidDataException("Rejected resource identity.");
			}

			void IGameSaveSnapshotHostResource.TransferSnapshotHostResource(object restoredTrait)
			{
				Transferred = restoredTrait;
				TransferCalls++;
				if (RejectTransfer)
					throw new InvalidOperationException("Resource release failed.");
			}

			void INotifyActorDisposing.Disposing(Actor self) { DisposalCalls++; }
		}

		[Test]
		public void HandoffMatchesActorsAndSameTypeOrdinalsBeforeTransferring()
		{
			var fixture = new Fixture();
			var worldActor = fixture.Actor(0);
			var playerActor = fixture.Actor(2);
			var fresh = new[] { new ResourceOwner(), new ResourceOwner(), new ResourceOwner() };
			var restored = new[] { new ResourceOwner(), new ResourceOwner(), new ResourceOwner() };
			fixture.Add(playerActor, fresh[2]);
			fixture.Add(worldActor, fresh[0]);
			fixture.Add(worldActor, new object());
			fixture.Add(worldActor, fresh[1]);

			var handoff = GameSaveSnapshotHostResources.Prepare(fixture.World, new[]
			{
				new GameSaveSnapshotActor { Actor = fixture.Actor(2), Traits = new object[] { restored[2] } },
				new GameSaveSnapshotActor { Actor = fixture.Actor(0), Traits = new object[] { restored[0], new object(), restored[1] } }
			});
			for (var i = 0; i < fresh.Length; i++)
			{
				Assert.That(fresh[i].Validated, Is.SameAs(restored[i]));
				Assert.That(fresh[i].TransferCalls, Is.Zero);
			}

			handoff.Complete();
			handoff.Complete();
			for (var i = 0; i < fresh.Length; i++)
			{
				Assert.That(fresh[i].Transferred, Is.SameAs(restored[i]));
				Assert.That(fresh[i].TransferCalls, Is.EqualTo(1));
				Assert.That(fresh[i].DisposalCalls, Is.Zero);
			}
		}

		[Test]
		public void ValidationFailureKeepsEveryFreshOwnerUnchanged()
		{
			var fixture = new Fixture();
			var actor = fixture.Actor(0);
			var first = new ResourceOwner();
			var second = new ResourceOwner { RejectValidation = true };
			fixture.Add(actor, first);
			fixture.Add(actor, second);

			Assert.Throws<InvalidDataException>(() => GameSaveSnapshotHostResources.Prepare(fixture.World, new[]
			{
				new GameSaveSnapshotActor { Actor = fixture.Actor(0), Traits = new object[] { new ResourceOwner(), new ResourceOwner() } }
			}));
			Assert.That(first.TransferCalls, Is.Zero);
			Assert.That(second.TransferCalls, Is.Zero);
		}

		[Test]
		public void RetainedHostTraitsAreValidatedAndKeepTheirResources()
		{
			var fixture = new Fixture();
			var actor = fixture.Actor(0);
			var owner = new ResourceOwner();
			fixture.Add(actor, owner);
			var handoff = GameSaveSnapshotHostResources.Prepare(fixture.World, new[]
			{
				new GameSaveSnapshotActor { Actor = fixture.Actor(0), Traits = new object[] { owner } }
			});
			handoff.Complete();
			Assert.That(owner.Validated, Is.SameAs(owner));
			Assert.That(owner.TransferCalls, Is.Zero);
			Assert.That(owner.DisposalCalls, Is.Zero);
		}

		[Test]
		public void MissingOwnerIsRejectedBeforeAnyTransfer()
		{
			var fixture = new Fixture();
			var owner = new ResourceOwner();
			fixture.Add(fixture.Actor(0), owner);
			Assert.Throws<InvalidDataException>(() => GameSaveSnapshotHostResources.Prepare(fixture.World, Array.Empty<GameSaveSnapshotActor>()));
			Assert.That(owner.TransferCalls, Is.Zero);
		}

		[Test]
		public void CleanupFailureStillReleasesTheOtherDiscardedOwnersOnce()
		{
			var fixture = new Fixture();
			var actor = fixture.Actor(0);
			var first = new ResourceOwner { RejectTransfer = true };
			var second = new ResourceOwner();
			fixture.Add(actor, first);
			fixture.Add(actor, second);
			var handoff = GameSaveSnapshotHostResources.Prepare(fixture.World, new[]
			{
				new GameSaveSnapshotActor { Actor = fixture.Actor(0), Traits = new object[] { new ResourceOwner(), new ResourceOwner() } }
			});

			var error = Assert.Throws<AggregateException>(handoff.Complete);
			Assert.That(error.InnerExceptions.Count, Is.EqualTo(1));
			handoff.Complete();
			Assert.That(first.TransferCalls, Is.EqualTo(1));
			Assert.That(second.TransferCalls, Is.EqualTo(1));
		}
	}
}
