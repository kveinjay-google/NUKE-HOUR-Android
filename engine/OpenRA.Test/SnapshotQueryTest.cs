#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made available
 * to you under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version. For more information, see COPYING.
 */
#endregion

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRA.Mods.Common.Saves;
using OpenRA.Saves;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SnapshotQueryTest
	{
		internal sealed class Modifier
		{
			public int Value;
			public bool Enabled = true;
		}

		internal sealed class QueryState
		{
			public int Multiplier = 2;
			public Modifier[] Items;
			public Dictionary<int, Modifier> Dictionary;
			public IEnumerable<int> Query;
			public IEnumerable<Modifier> Filter;
			public IEnumerator<int> Enumerator;
			public IEnumerator<int> SecondEnumerator;
			public int Select(Modifier item) => item.Value * Multiplier;
			public bool Include(Modifier item) => item.Enabled;
			public int SelectPair(KeyValuePair<int, Modifier> pair) => Select(pair.Value);
			public bool IncludePair(KeyValuePair<int, Modifier> pair) => Include(pair.Value);
		}

		internal static QueryState Create(int shape, int length = 5)
		{
			var state = new QueryState { Items = Enumerable.Range(1, length).Select(value => new Modifier { Value = value }).ToArray() };
			state.Dictionary = state.Items.Select((item, index) => new KeyValuePair<int, Modifier>(index, item)).ToDictionary(pair => pair.Key, pair => pair.Value);
			state.Query = shape switch
			{
				0 => SnapshotQuery.Select(state.Items, state.Select),
				1 => SnapshotQuery.WhereSelect(state.Items, state.Include, state.Select),
				2 => SnapshotQuery.WhereSelect(state.Dictionary, state.IncludePair, state.SelectPair),
				_ => throw new ArgumentOutOfRangeException(nameof(shape))
			};
			state.Filter = SnapshotQuery.Where(state.Items, state.Include);
			return state;
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		public void FoldUsesLiveValuesWithoutAdvancingAnExistingCursor(int shape)
		{
			var state = Create(shape);
			int Sum() => SnapshotQuery.Fold<Modifier, int, int>(state.Query, 0, (a, b) => a + b);
			using (var cursor = state.Query.GetEnumerator())
			{
				Assert.That(cursor.MoveNext(), Is.True);
				Assert.That(Sum(), Is.EqualTo(30));
				Assert.That(cursor.Current, Is.EqualTo(2));
				Assert.That(cursor.MoveNext(), Is.True);
				Assert.That(cursor.Current, Is.EqualTo(4));
			}

			state.Items[0].Value = 20;
			state.Items[2].Enabled = false;
			state.Multiplier = 3;
			Assert.That(Sum(), Is.EqualTo(state.Query.Sum()));
			Assert.That(SnapshotQuery.Fold<Modifier, int, int>(state.Query, 0, (a, b) => a + b + Sum()),
				Is.EqualTo(Sum() * (1 + state.Query.Count())));
			if (shape < 2)
			{
				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 1000; i++)
					Sum();
				var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
				Assert.That(allocated, Is.Zero);
			}
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		public void CopySelectionPreservesAnActiveCursorAndIndependentShotValues(int shape)
		{
			var state = Create(shape);
			int[] Copy() => SnapshotQuery.CopySelection<Modifier, int>(state.Query);
			state.Enumerator = state.Query.GetEnumerator();
			Assert.That(state.Enumerator, Is.SameAs(state.Query));
			Assert.That(Copy(), Is.EqualTo(new[] { 2, 4, 6, 8, 10 }));
			Assert.That(state.Enumerator.Current, Is.Zero);
			Assert.That(state.Enumerator.MoveNext(), Is.True);
			Assert.That(state.Enumerator.Current, Is.EqualTo(2));
			Assert.That(Copy(), Is.EqualTo(new[] { 2, 4, 6, 8, 10 }));
			state = Restore(state);
			Assert.That(state.Enumerator.Current, Is.EqualTo(2));
			Assert.That(Copy(), Is.EqualTo(new[] { 2, 4, 6, 8, 10 }));
			Assert.That(state.Enumerator.MoveNext(), Is.True);
			Assert.That(state.Enumerator.Current, Is.EqualTo(4));
			state.Enumerator.Dispose();

			var initial = Copy();
			state.Multiplier = 3;
			state.Items[1].Value = 20;
			state.Items[2].Enabled = false;
			var later = Copy();
			Assert.That(later, Is.Not.SameAs(initial));
			Assert.That(initial, Is.EqualTo(new[] { 2, 4, 6, 8, 10 }));
			Assert.That(later, Is.EqualTo(shape == 0 ? new[] { 3, 60, 9, 12, 15 } : new[] { 3, 60, 12, 15 }));
			Assert.That(Restore(state).Query.ToArray(), Is.EqualTo(later));
		}

		[Test]
		public void CopySelectionKeepsSelectorOrderAndRecoversFromExceptions()
		{
			var items = new[] { 1, 2, 3 };
			var calls = new List<int>();
			var nest = false;
			var fail = false;
			int[] nested = null;
			IEnumerable<int> query = null;
			int[] Copy() => SnapshotQuery.CopySelection<int, int>(query);
			query = SnapshotQuery.Select(items, x =>
			{
				calls.Add(x);
				if (x == 1 && nest)
				{
					nest = false;
					nested = Copy();
					items[1] = 7;
				}

				if (x == 7 && fail)
					throw new FormatException();

				return x * 2;
			});

			Assert.That(Copy(), Is.EqualTo(new[] { 2, 4, 6 }));
			Assert.That(calls, Is.EqualTo(new[] { 1, 2, 3 }));
			// MoveNext alone returns false both before GetEnumerator and after Dispose.
			using (var reopened = query.GetEnumerator())
				Assert.That(reopened, Is.Not.SameAs(query));
			calls.Clear();
			nest = true;
			Assert.That(Copy(), Is.EqualTo(new[] { 2, 14, 6 }));
			Assert.That(nested, Is.EqualTo(new[] { 2, 4, 6 }));
			Assert.That(calls, Is.EqualTo(new[] { 1, 1, 2, 3, 7, 3 }));
			calls.Clear();
			fail = true;
			Assert.Throws<FormatException>(() => Copy());
			Assert.That(calls, Is.EqualTo(new[] { 1, 7 }));
			fail = false;
			Assert.That(Copy(), Is.EqualTo(new[] { 2, 14, 6 }));
		}

		[TestCase(0)]
		[TestCase(3)]
		public void RepeatedSelectionAllocatesOnlyTheResultArray(int count)
		{
			var state = Create(0, count);
			int[] Copy() => SnapshotQuery.CopySelection<Modifier, int>(state.Query);
			Assert.That(Copy(), Is.EqualTo(state.Items.Select(state.Select)));
			const int Repeats = 256;
			var results = new int[Repeats][];
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < results.Length; i++)
				results[i] = count == 0 ? Array.Empty<int>() : new int[count];

			var budget = GC.GetAllocatedBytesForCurrentThread() - start;
			start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < results.Length; i++)
				results[i] = Copy();

			var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
			Assert.That(allocated, Is.LessThanOrEqualTo(budget));
			Assert.That(results[0], Is.EqualTo(state.Items.Select(state.Select)));
			if (count > 0)
				Assert.That(results[0], Is.Not.SameAs(results[1]));
		}

		internal static SnapshotGraphCodec Codec(QueryState state)
		{
			var registry = new SnapshotTypeRegistry();
			SnapshotCollectionContinuation.RegisterState(registry);
			registry.RegisterArray<int>("array.i32");
			registry.RegisterArray<Modifier>("array.modifier");
			registry.RegisterCollection("dictionary.i32.modifier", 1, SnapshotCollectionContinuation.Dictionary<int, Modifier>());
			foreach (var type in new[] { typeof(Func<Modifier, int>), typeof(Func<Modifier, bool>),
				typeof(Func<KeyValuePair<int, Modifier>, int>), typeof(Func<KeyValuePair<int, Modifier>, bool>) })
				registry.RegisterDelegate(type, type.ToString());
			foreach (var method in typeof(QueryState).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
				registry.RegisterCallback(method.Name, method);
			foreach (var type in new[] { typeof(Modifier), typeof(QueryState), state.Query.GetType(), state.Filter.GetType(),
				typeof(Dictionary<int, Modifier>.Enumerator), typeof(KeyValuePair<int, Modifier>) }.Distinct())
			{
				var fields = new List<SnapshotField>();
				for (var declaring = type; declaring != null; declaring = declaring.BaseType)
					foreach (var field in declaring.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
						fields.Add(new SnapshotField(declaring.Name + "." + field.Name, field));
				if (type.IsValueType)
					registry.RegisterStruct(type, type.ToString(), 1, fields.ToArray());
				else
					registry.RegisterObject(type, type.ToString(), 1, fields.ToArray());
			}
			return new SnapshotGraphCodec(registry);
		}

		internal static QueryState Restore(QueryState state)
		{
			var codec = Codec(state);
			return (QueryState)codec.Restore(codec.Capture(new Dictionary<string, object> { ["state"] = state }))["state"];
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		public void EmptyQueriesRemainApplicationOwnedAndRepeatable(int shape)
		{
			var source = Create(shape, 0);
			Assert.That(source.Query.GetType().Assembly, Is.EqualTo(typeof(SnapshotQuery).Assembly));
			var restored = Restore(source);
			Assert.That(restored.Query, Is.Empty);
			Assert.That(restored.Query, Is.Empty);
			Assert.That(restored.Filter, Is.Empty);
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		public void RepeatedEnumerationReevaluatesMutableSelectorsAndPredicates(int shape)
		{
			var restored = Restore(Create(shape));
			Assert.That(restored.Query.ToArray(), Is.EqualTo(new[] { 2, 4, 6, 8, 10 }));
			restored.Multiplier = 3;
			restored.Items[1].Value = 20;
			restored.Items[2].Enabled = false;
			Assert.That(restored.Query.ToArray(), Is.EqualTo(shape == 0 ? new[] { 3, 60, 9, 12, 15 } : new[] { 3, 60, 12, 15 }));
			Assert.That(restored.Filter.ToArray(), Is.EqualTo(new[] { restored.Items[0], restored.Items[1], restored.Items[3], restored.Items[4] }));
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		public void ActiveEnumeratorResumesAtEveryPosition(int shape)
		{
			for (var advanced = 0; advanced <= 7; advanced++)
			{
				var source = Create(shape);
				source.Enumerator = source.Query.GetEnumerator();
				for (var index = 0; index < advanced; index++)
					source.Enumerator.MoveNext();
				var restored = Restore(source);
				Assert.That(restored.Enumerator.Current, Is.EqualTo(source.Enumerator.Current));
				source.Multiplier = restored.Multiplier = 7;
				source.Items[3].Enabled = restored.Items[3].Enabled = false;
				Assert.That(Remaining(restored.Enumerator), Is.EqualTo(Remaining(source.Enumerator)));
				Assert.That(restored.Query.ToArray(), Is.EqualTo(source.Query.ToArray()));
			}
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		public void TwoEnumeratorsRetainIndependentProgressAndSharedSource(int shape)
		{
			var source = Create(shape);
			source.Enumerator = source.Query.GetEnumerator();
			source.SecondEnumerator = source.Query.GetEnumerator();
			source.Enumerator.MoveNext();
			source.SecondEnumerator.MoveNext();
			source.SecondEnumerator.MoveNext();
			var restored = Restore(source);
			restored.Multiplier = 4;
			Assert.That(Remaining(restored.Enumerator), Is.EqualTo(new[] { 8, 12, 16, 20 }));
			Assert.That(Remaining(restored.SecondEnumerator), Is.EqualTo(new[] { 12, 16, 20 }));
		}

		[TestCase(0)]
		[TestCase(1)]
		[TestCase(2)]
		public void DisposedEnumeratorsStayDisposedAndQueryCanRestart(int shape)
		{
			var source = Create(shape);
			source.Enumerator = source.Query.GetEnumerator();
			source.Enumerator.MoveNext();
			source.Enumerator.Dispose();
			var restored = Restore(source);
			Assert.That(restored.Enumerator.MoveNext(), Is.False);
			Assert.That(restored.Enumerator.Current, Is.Zero);
			Assert.That(restored.Query.ToArray(), Is.EqualTo(new[] { 2, 4, 6, 8, 10 }));
			Assert.Throws<NotSupportedException>(() => ((IEnumerator)restored.Enumerator).Reset());
		}

		[Test]
		public void ActiveDictionaryEnumeratorRetainsMutationChecks()
		{
			var source = Create(2);
			source.Enumerator = source.Query.GetEnumerator();
			source.Enumerator.MoveNext();
			var restored = Restore(source);
			restored.Dictionary.Add(12, new Modifier { Value = 12 });
			Assert.Throws<InvalidOperationException>(() => restored.Enumerator.MoveNext());
		}

		[Test]
		public void NullSourcesAndCallbacksFailAtQueryCreation()
		{
			Assert.Throws<ArgumentNullException>(() => SnapshotQuery.Select<int, int>(null, value => value));
			Assert.Throws<ArgumentNullException>(() => SnapshotQuery.Select<int, int>(Array.Empty<int>(), null));
			Assert.Throws<ArgumentNullException>(() => SnapshotQuery.Where<int>(null, value => true));
			Assert.Throws<ArgumentNullException>(() => SnapshotQuery.Where(Array.Empty<int>(), null));
			Assert.Throws<ArgumentNullException>(() => SnapshotQuery.WhereSelect<int, int>(Array.Empty<int>(), null, value => value));
			Assert.Throws<ArgumentNullException>(() => SnapshotQuery.WhereSelect<int, int>((IEnumerable<int>)Array.Empty<int>(), value => true, null));
		}

		internal static int[] Remaining(IEnumerator<int> iterator)
		{
			var result = new List<int>();
			while (iterator.MoveNext())
				result.Add(iterator.Current);
			return result.ToArray();
		}
	}
}
