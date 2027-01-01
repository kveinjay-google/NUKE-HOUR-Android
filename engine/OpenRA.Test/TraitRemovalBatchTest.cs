#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Network;

namespace OpenRA.Test
{
	[TestFixture]
	[NonParallelizable]
	public sealed class TraitRemovalBatchTest
	{
		interface ITag { int Key { get; } }

		sealed class Tag : ITag
		{
			public int Key { get; }
			public Tag(int key) { Key = key; }
		}

		sealed class Scenario
		{
			const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
			public readonly World World = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
			public readonly List<string> Events = new();
			public readonly Actor[] Units;
			readonly Action<Actor> remove;
			readonly Action begin;
			readonly Action end;

			public Scenario(bool batch, int count)
			{
				var field = typeof(World).GetField("TraitDict", Fields);
				var type = field.FieldType;
				var dict = Activator.CreateInstance(type, true);
				field.SetValue(World, dict);
				remove = (Action<Actor>)type.GetMethod("RemoveActor").CreateDelegate(typeof(Action<Actor>), dict);
				if (batch)
				{
					begin = (Action)type.GetMethod("BeginActorRemovalBatch").CreateDelegate(typeof(Action), dict);
					end = (Action)type.GetMethod("EndActorRemovalBatch").CreateDelegate(typeof(Action), dict);
				}

				Units = new Actor[count + 1];
				for (var i = count; i > 0; i--)
				{
					var actor = Units[i] = (Actor)RuntimeHelpers.GetUninitializedObject(typeof(Actor));
					typeof(Actor).GetField("ActorID", Fields).SetValue(actor, (uint)i);
					typeof(Actor).GetField("World", Fields).SetValue(actor, World);
					typeof(Actor).GetField("Info", Fields).SetValue(actor, new ActorInfo("probe"));
					actor.AddTrait(new Tag(i * 10 + 1));
					if (i % 3 == 0)
					{
						actor.AddTrait(new Tag(i * 10 + 2));
						actor.AddTrait(new Tag(i * 10 + 3));
					}
				}
			}

			public void Batch(Action run)
			{
				begin?.Invoke();
				try { run(); }
				finally { end?.Invoke(); }
			}

			public void Remove(int id) => remove(Units[id]);

			public void CheckBalanced()
			{
				if (end != null)
					Assert.Throws<InvalidOperationException>(() => end());
			}

			public void PreparePausedTick(OrderManager orders)
			{
				typeof(World).GetField("actors", Fields).SetValue(World, new SortedDictionary<uint, Actor>());
				typeof(World).GetField("frameEndActions", Fields).SetValue(World, new Queue<Action<World>>());
				typeof(World).GetField("OrderManager", Fields).SetValue(World, orders);
				orders.World = World;
				World.SetLocalPauseState(true);
				World.ActorAdded += _ => { };
				foreach (var unit in Units.Skip(1))
					World.Add(unit);
			}

			// A query could compact the lists and hide a missing flush at batch exit.
			// Inspect the concrete, interface and base containers without calling any getter.
			public void AssertStored(params int[] ids)
			{
				var dict = typeof(World).GetField("TraitDict", Fields).GetValue(World);
				var containers = (IDictionary)dict.GetType().GetField("traits", Fields).GetValue(dict);
				var keys = ids.SelectMany(id => Enumerable.Range(id * 10 + 1, id % 3 == 0 ? 3 : 1)).ToArray();
				foreach (var type in new[] { typeof(Tag), typeof(ITag), typeof(object) })
				{
					var container = containers[type];
					var actors = (List<Actor>)container.GetType().GetField("actors", Fields).GetValue(container);
					var traits = (IEnumerable)container.GetType().GetField("traits", Fields).GetValue(container);
					Assert.That(actors.Select(a => a.ActorID), Is.EqualTo(keys.Select(k => (uint)(k / 10))), type.Name);
					Assert.That(traits.Cast<Tag>().Select(t => t.Key), Is.EqualTo(keys), type.Name);
				}
			}

			public void Capture()
			{
				Events.Add(string.Join(",", World.ActorsWithTrait<ITag>().Select(p => $"{p.Actor.ActorID}:{p.Trait.Key}")));
				Events.Add(string.Join(",", World.ActorsHavingTrait<Tag>().Select(a => a.ActorID)));
				Events.Add(string.Join(",", World.ActorsHavingTrait<ITag>(t => t.Key % 2 == 0).Select(a => a.ActorID)));
				foreach (var actor in Units.Skip(1))
				{
					var tags = actor.TraitsImplementing<Tag>().ToArray();
					Events.Add(string.Join(",", tags.Select(t => t.Key)));
					Events.Add(actor.AnyTrait<ITag, int>(2, (t, a, n) => t.Key % 10 == n).ToString());
					if (tags.Length > 1)
						Assert.Throws<InvalidOperationException>(() => actor.TraitOrDefault<ITag>());
					else
						Assert.That(actor.TraitOrDefault<ITag>(), Is.SameAs(tags.SingleOrDefault()));
				}
			}
		}

		// Run exactly the same callbacks on the immediate and frame-end paths.
		static void Compare(Action<Scenario> script, int count = 7)
		{
			var immediate = new Scenario(false, count);
			var batched = new Scenario(true, count);
			script(immediate);
			script(batched);
			Assert.That(batched.Events, Is.EqualTo(immediate.Events));
		}

		[Test]
		public void NonMonotoneRemovalsAndReinsertionsAreVisibleAtEachStep()
		{
			Compare(s =>
			{
				var deferred = s.Units[3].TraitsImplementing<Tag>();
				s.Batch(() =>
				{
					foreach (var id in new[] { 7, 3, 1, 3, 6 })
					{
						s.Remove(id);
						s.Capture();
					}

					Assert.Throws<InvalidOperationException>(() => s.Units[3].Trait<Tag>());
					s.Units[3].AddTrait(new Tag(34));
					Assert.That(s.Units[3].Trait<Tag>().Key, Is.EqualTo(34));
					s.Capture();
					s.Units[3].AddTrait(new Tag(35));
					s.Remove(2);
					s.Capture();
					s.Events.Add(string.Join(",", deferred.Select(t => t.Key)));
					s.Remove(3);
					s.Units[3].AddTrait(new Tag(36));
					s.Capture();
				});
				s.Capture();
			});
		}

		[Test]
		public void PendingRunsAcrossNestedBatchesCompactInActorOrder()
		{
			Compare(s =>
			{
				s.Batch(() =>
				{
					for (var i = 2; i <= 256; i += 2)
						s.Remove(i);
					s.Batch(() =>
					{
						for (var i = 255; i > 64; i--)
							s.Remove(i);
					});
					s.Remove(1);
					s.Remove(4);
				});
				s.AssertStored(Enumerable.Range(1, 31).Select(i => 2 * i + 1).ToArray());
				s.Capture();
				s.Batch(() =>
				{
					for (var i = 1; i <= 64; i++)
						s.Remove(i);
				});
				s.AssertStored();
				Assert.That(s.World.ActorsWithTrait<Tag>(), Is.Empty);
			}, 256);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RetainedCursorsKeepLiveIndicesAndYieldedActors(bool readCurrentFirst)
		{
			Compare(s =>
			{
				using var all = s.World.ActorsWithTrait<ITag>().GetEnumerator();
				using var one = s.Units[3].TraitsImplementing<Tag>().GetEnumerator();
				using var unique = s.World.ActorsHavingTrait<Tag>().GetEnumerator();
				using var filtered = s.World.ActorsHavingTrait<Tag>(t => t.Key % 2 == 0).GetEnumerator();
				for (var i = 0; i < 3; i++)
					Assert.That(all.MoveNext(), Is.True);
				Assert.That(one.MoveNext() && unique.MoveNext() && filtered.MoveNext(), Is.True);

				void Step()
				{
					if (readCurrentFirst)
						s.Events.Add($"{all.Current.Actor.ActorID}:{all.Current.Trait.Key},{one.Current.Key},{unique.Current.ActorID},{filtered.Current.ActorID}");
					s.Events.Add($"{all.MoveNext()},{one.MoveNext()},{unique.MoveNext()},{filtered.MoveNext()}");
				}

				s.Batch(() =>
				{
					s.Remove(1);
					Step();
					s.Remove(3);
					Step();
					all.Reset();
					one.Reset();
					s.Events.Add($"{all.MoveNext()},{one.MoveNext()}");
					s.Units[3].AddTrait(new Tag(34));
					s.Remove(2);
					one.Reset();
					s.Events.Add(one.MoveNext().ToString());
				});
				s.Events.Add($"{all.Current.Trait.Key},{one.Current.Key}");
				s.Remove(3);
				s.Events.Add($"{all.Current.Trait.Key},{one.Current.Key}");
			});
		}

		[TestCase("yield")]
		[TestCase("apply")]
		[TestCase("timed")]
		public void MutationDuringCallbacksUsesTheNextLiveIndex(string mode)
		{
			var previous = Game.Settings;
			try
			{
				if (mode == "timed")
					Game.Settings = new Settings(null, Arguments.Empty);

				Compare(s =>
				{
					void Visit(Tag tag)
					{
						s.Events.Add("visit " + tag.Key);
						if (tag.Key == 11)
							s.Remove(1);
						if (tag.Key == 31)
							s.Remove(2);
						if (tag.Key == 41)
							s.Units[7].AddTrait(new Tag(72));
					}

					s.Batch(() =>
					{
						s.Remove(5);
						if (mode == "yield")
						{
							foreach (var a in s.World.ActorsHavingTrait<Tag>(t => { Visit(t); return t.Key != 31; }))
								s.Events.Add("actor " + a.ActorID);
						}
						else if (mode == "timed")
							s.World.ApplyToActorsWithTraitTimed<Tag>((a, t) => Visit(t), "Trait");
						else
							s.World.ApplyToActorsWithTrait<Tag>((a, t) => Visit(t));

						var expectedVisits = mode == "yield"
							? new[] { 11, 31, 33, 41, 61, 71 }
							: new[] { 11, 31, 33, 41, 61, 62, 63, 71, 72 };
						Assert.That(s.Events.Where(e => e.StartsWith("visit ", StringComparison.Ordinal)),
							Is.EqualTo(expectedVisits.Select(key => "visit " + key)));

						var beforeAny = s.Events.Count;
						var matched = s.Units[6].AnyTrait<Tag, int>(63, (t, a, key) =>
						{
							s.Events.Add("any " + t.Key);
							if (t.Key == 61)
								s.Remove(4);
							return t.Key == key;
						});
						Assert.That(s.Events.Skip(beforeAny), Is.EqualTo(new[] { "any 61", "any 63" }));
						Assert.That(matched, Is.True);
						s.Events.Add(matched.ToString());
					});
					s.Capture();
				});
			}
			finally { Game.Settings = previous; }
		}

		[Test]
		public void PausedWorldTickFlushesDisposalsOnFailureAndResumesQueuedWork()
		{
			using var orders = new OrderManager(new EchoConnection());
			var s = new Scenario(true, 7);
			s.PreparePausedTick(orders);
			var removed = new List<uint>();
			s.World.ActorRemoved += actor =>
			{
				removed.Add(actor.ActorID);
				Assert.That(actor.Disposed, Is.False);
				Assert.That(actor.TraitsImplementing<ITag>().First().Key, Is.EqualTo((int)actor.ActorID * 10 + 1));
				if (actor.ActorID == 5)
					s.Units[3].Dispose();
				if (actor.ActorID == 1)
					s.Units[6].Dispose();
			};

			s.Units[5].Dispose();
			s.World.AddFrameEndTask(w =>
			{
				Assert.That(s.Units[5].Disposed, Is.True);
				Assert.That(s.Units[3].WillDispose, Is.True);
				Assert.That(s.Units[3].Disposed, Is.False);

				// Tick must have opened a real batch. The queued removal is already
				// visible to a query even though storage still contains actor 5.
				s.AssertStored(1, 2, 3, 4, 5, 6, 7);
				Assert.That(w.ActorsHavingTrait<ITag>().Select(a => a.ActorID), Is.EqualTo(new uint[] { 1, 2, 3, 4, 6, 7 }));
				w.AddFrameEndTask(_ =>
				{
					s.Units[1].Dispose();
					throw new FormatException();
				});
			});

			Assert.Throws<FormatException>(() => s.World.Tick());
			s.AssertStored(1, 2, 4, 6, 7);
			s.CheckBalanced();
			Assert.That(removed, Is.EqualTo(new uint[] { 5, 3 }));
			Assert.That(s.Units[3].Disposed, Is.True);
			Assert.That(s.Units[1].WillDispose, Is.True);
			Assert.That(s.Units[1].Disposed, Is.False);

			s.World.Tick();
			s.AssertStored(2, 4, 7);
			s.CheckBalanced();
			Assert.That(removed, Is.EqualTo(new uint[] { 5, 3, 1, 6 }));
			Assert.That(s.World.Actors.Select(a => a.ActorID), Is.EqualTo(new uint[] { 2, 4, 7 }));
			Assert.That(s.Units[6].Disposed, Is.True);
			Assert.That(s.World.WorldTick, Is.Zero);
		}

		[Test]
		public void FailedNestedCallbackLeavesTheNextPassUsable()
		{
			Compare(s =>
			{
				Assert.Throws<FormatException>(() => s.Batch(() =>
				{
					s.Remove(5);
					s.Batch(() => s.World.ApplyToActorsWithTrait<Tag>((actor, tag) =>
					{
						s.Events.Add("visit " + tag.Key);
						if (tag.Key != 31)
							return;
						s.Remove(3);
						throw new FormatException();
					}));
				}));

				s.AssertStored(1, 2, 4, 6, 7);
				s.CheckBalanced();
				s.Capture();
				s.Remove(1);
				s.Batch(() => s.Remove(6));
				s.AssertStored(2, 4, 7);
				s.Capture();
			});
		}
	}
}
