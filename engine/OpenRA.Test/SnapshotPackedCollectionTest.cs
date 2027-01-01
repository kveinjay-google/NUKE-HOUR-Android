using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using NUnit.Framework;
using OpenRA.Saves;

namespace OpenRA.Test
{
	[TestFixture]
	public class SnapshotPackedCollectionTest
	{
		struct Position { public int X; public int Y; }
		sealed class State { public int Count; }
		sealed class StatefulList : List<int> { public int Cursor; }

		sealed class ValueBinding : ISnapshotExternalReferences
		{
			public bool TryGetKey(object value, out string key)
			{
				key = value is int number && number == 17 ? "bound-value" : null;
				return key != null;
			}
			public object Resolve(string key) => key == "bound-value" ? 42 : throw new InvalidOperationException();
		}

		static Dictionary<string, object> Roots(object value) => new Dictionary<string, object> { ["world"] = value };

		static SnapshotTypeRegistry Registry()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterStruct(typeof(Position), "position", 1, typeof(Position).GetFields(BindingFlags.Instance | BindingFlags.Public)
				.Select(field => new SnapshotField(field.Name, field)).ToArray());
			registry.RegisterObject(typeof(State), "state", 1, new SnapshotField("count", typeof(State).GetField(nameof(State.Count))));
			registry.RegisterList<int>("integers");
			registry.RegisterQueue<int?>("nullable-queue");
			registry.RegisterDictionary<Position, State>("positions");
			return registry;
		}

		[Test]
		public void PackedKeysRetainMixedReferenceColumnsAndEnumerationOrder()
		{
			var shared = new State { Count = 37 };
			var original = Enumerable.Range(0, 128).ToDictionary(index => new Position { X = 127 - index, Y = index * 3 }, _ => shared);
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original));
			var record = SnapshotWireTestFormat.Parse(bytes)["objects"][0];
			Assert.That(record["columns"][0]["packed"], Is.Not.Null);
			Assert.That(record["columns"][1]["items"], Is.Not.Null);
			var restored = (Dictionary<Position, State>)codec.Restore(bytes)["world"];
			Assert.That(restored.Keys, Is.EqualTo(original.Keys));
			Assert.That(restored.Values.All(value => ReferenceEquals(value, restored.Values.First())), Is.True);
			Assert.That(restored.Values.First(), Is.Not.SameAs(shared));
			Assert.That(restored.Values.First().Count, Is.EqualTo(37));
		}

		[Test]
		public void PackedNullableQueueRetainsNullsDuplicatesAndFutureOperations()
		{
			var original = new Queue<int?>(Enumerable.Range(0, 128).Select(index => index % 3 == 0 ? (int?)null : index % 7));
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original));
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"][0]["columns"][0]["packed"], Is.Not.Null);
			var restored = (Queue<int?>)codec.Restore(bytes)["world"];
			Assert.That(restored, Is.EqualTo(original));
			Assert.That(restored.Dequeue(), Is.EqualTo(original.Dequeue()));
			restored.Enqueue(73);
			original.Enqueue(73);
			Assert.That(restored, Is.EqualTo(original));
		}

		[Test]
		public void ColumnCaptureCopiesReusedAdapterRowsAndRestoresContinuationState()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterCollection("stateful-list", 1, new SnapshotCollectionAdapter(typeof(StatefulList), new[] { typeof(int) },
				value => ((StatefulList)value).Count, ReusedRows, (count, comparer) => new StatefulList(),
				(value, row) => ((StatefulList)value).Add((int)row[0]), stateType: typeof(int),
				readState: value => ((StatefulList)value).Cursor, restoreState: (value, state) => ((StatefulList)value).Cursor = (int)state,
				preservesContinuation: true));
			var original = new StatefulList { Cursor = 15 };
			original.AddRange(Enumerable.Range(0, 64));
			var codec = new SnapshotGraphCodec(registry);
			var restored = (StatefulList)codec.Restore(codec.Capture(Roots(original)))["world"];
			Assert.That(restored, Is.EqualTo(original));
			Assert.That(restored.Cursor, Is.EqualTo(15));
		}

		static IEnumerable<object[]> ReusedRows(object value)
		{
			var row = new object[1];
			foreach (var number in (StatefulList)value)
			{
				row[0] = number;
				yield return row;
			}
		}

		[Test]
		public void ExternallyBoundValuesFallBackToOrdinaryColumnValues()
		{
			var codec = new SnapshotGraphCodec(Registry());
			var binding = new ValueBinding();
			var original = Enumerable.Range(0, 64).ToList();
			var bytes = codec.Capture(Roots(original), binding);
			var column = SnapshotWireTestFormat.Parse(bytes)["objects"][0]["columns"][0];
			Assert.That(column["packed"], Is.Null);
			Assert.That(column["items"][17]["kind"].GetValue<string>(), Is.EqualTo("external"));
			Assert.That(((List<int>)codec.Restore(bytes, binding)["world"])[17], Is.EqualTo(42));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void ContinuesToReadLegacyRowsWithBothStorageEncodings(bool legacyJson)
		{
			var codec = new SnapshotGraphCodec(Registry());
			var document = SnapshotWireTestFormat.Parse(codec.Capture(Roots(new List<int> { 0 })));
			var rows = new JsonArray();
			for (var index = 0; index < 64; index++)
				rows.Add(new JsonArray(new JsonObject { ["kind"] = "scalar", ["type"] = "i32", ["value"] = index.ToString() }));
			document["objects"][0]["items"] = rows;
			var bytes = legacyJson ? Encoding.UTF8.GetBytes(document.ToJsonString()) : SnapshotWireTestFormat.Write(document);
			Assert.That((List<int>)codec.Restore(bytes)["world"], Is.EqualTo(Enumerable.Range(0, 64)));
		}

		[Test]
		public void PackedColumnsFitTokenBudgetsWithoutChangingGraphValueOrItemBounds()
		{
			var registry = Registry();
			var original = Enumerable.Range(0, 4096).ToList();
			var limits = new SnapshotLimits { MaxJsonTokens = 150, MaxValues = 4100, MaxCollectionItems = 4096, MaxTotalItems = 4096 };
			var codec = new SnapshotGraphCodec(registry, limits);
			var bytes = codec.Capture(Roots(original));
			Assert.That((List<int>)codec.Restore(bytes)["world"], Is.EqualTo(original));
			foreach (var bounded in new[]
			{
				new SnapshotLimits { MaxValues = 4096 },
				new SnapshotLimits { MaxCollectionItems = 4095 },
				new SnapshotLimits { MaxTotalItems = 4095 }
			})
			{
				Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(registry, bounded).Capture(Roots(original)));
				Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(registry, bounded).Restore(bytes));
			}
		}

		[TestCase("negative-count")]
		[TestCase("huge-count")]
		[TestCase("column-count")]
		[TestCase("missing-data")]
		[TestCase("wrong-layout")]
		[TestCase("truncated-data")]
		[TestCase("nonpacked-count")]
		public void RejectsMalformedColumnsBeforeCollectionFactories(string mutation)
		{
			var allocations = 0;
			var registry = new SnapshotTypeRegistry();
			registry.RegisterCollection("integers", 1, new SnapshotCollectionAdapter(typeof(List<int>), new[] { typeof(int) },
				value => ((List<int>)value).Count, value => ((List<int>)value).Select(item => new object[] { item }),
				(count, comparer) => { allocations++; return new List<int>(count); }, (value, row) => ((List<int>)value).Add((int)row[0])));
			var codec = new SnapshotGraphCodec(registry);
			var document = SnapshotWireTestFormat.Parse(codec.Capture(Roots(Enumerable.Range(0, 64).ToList())));
			var record = document["objects"][0];
			var columns = record["columns"].AsArray();
			switch (mutation)
			{
				case "negative-count": record["count"] = -1; break;
				case "huge-count": record["count"] = int.MaxValue; break;
				case "column-count": columns.Add(new JsonObject()); break;
				case "missing-data": columns[0] = new JsonObject(); break;
				case "wrong-layout": columns[0]["packed"]["layout"]["scalar"] = "u32"; break;
				case "truncated-data": columns[0]["packed"]["chunks"][0] = "AA=="; break;
				case "nonpacked-count": columns[0] = new JsonObject { ["items"] = new JsonArray() }; break;
			}
			Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(document)));
			Assert.That(allocations, Is.Zero);
		}
	}
}
