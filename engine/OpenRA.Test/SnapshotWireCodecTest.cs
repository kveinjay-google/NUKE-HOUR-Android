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
	internal static class SnapshotWireTestFormat
	{
		static readonly Type Format = typeof(SnapshotGraphCodec).Assembly.GetType("OpenRA.Saves.SnapshotJson", true);
		static readonly Func<byte[], SnapshotLimits, JsonObject> Reader = Format.GetMethod("Parse").CreateDelegate<Func<byte[], SnapshotLimits, JsonObject>>();
		static readonly Func<JsonObject, SnapshotLimits, byte[]> Writer = Format.GetMethod("Write").CreateDelegate<Func<JsonObject, SnapshotLimits, byte[]>>();
		public static JsonObject Parse(byte[] bytes, SnapshotLimits limits = null) => Reader(bytes, limits ?? new SnapshotLimits());
		public static byte[] Write(JsonObject document, SnapshotLimits limits = null) => Writer(document, limits ?? new SnapshotLimits());
	}

	[TestFixture]
	public class SnapshotWireCodecTest
	{
		static readonly byte[] Header = { (byte)'O', (byte)'R', (byte)'A', (byte)'S', (byte)'N', (byte)'P', (byte)'B', 1 };
		sealed class State { public int Count; }
		sealed class TextState { public string Text; }

		static JsonObject RepeatedDocument(int count)
		{
			var records = new JsonArray();
			for (var index = 0; index < count; index++)
				records.Add(new JsonObject
				{
					["type"] = "simulation.actor.field.identity.0123456789abcdef",
					["schema"] = 1,
					["id"] = index + 1,
					["fields"] = new JsonArray(new JsonObject
					{
						["name"] = "simulation.position.field.identity.0123456789abcdef",
						["value"] = new JsonObject { ["kind"] = "scalar", ["type"] = "i32", ["value"] = (index % 7).ToString() }
					})
				});
			return new JsonObject { ["objects"] = records };
		}

		static byte[] Wire(params byte[] tokens) => Header.Concat(tokens).ToArray();

		[Test]
		public void CompactsRepeatedSchemaMetadataAndRetainsEveryValue()
		{
			var document = RepeatedDocument(2048);
			var json = document.ToJsonString();
			var bytes = SnapshotWireTestFormat.Write(document);
			Assert.That(bytes.Take(Header.Length), Is.EqualTo(Header));
			Assert.That(bytes.Length, Is.LessThan(Encoding.UTF8.GetByteCount(json) / 4));
			Assert.That(SnapshotWireTestFormat.Parse(bytes).ToJsonString(), Is.EqualTo(json));
		}

		[Test]
		public void EncodedByteLimitDoesNotRequireAnExpandedJsonBuffer()
		{
			var document = RepeatedDocument(64);
			var limits = new SnapshotLimits { MaxBytes = 4096 };
			Assert.That(Encoding.UTF8.GetByteCount(document.ToJsonString()), Is.GreaterThan(limits.MaxBytes));
			var bytes = SnapshotWireTestFormat.Write(document, limits);
			Assert.That(bytes.Length, Is.LessThan(limits.MaxBytes));
			Assert.That(SnapshotWireTestFormat.Parse(bytes, limits).ToJsonString(), Is.EqualTo(document.ToJsonString()));
		}

		[Test]
		public void PreservesUnicodeRawNumbersNullsAndBooleans()
		{
			var document = new JsonObject
			{
				["text"] = "中文 🚀 \n \" \\",
				["numbers"] = JsonNode.Parse("[-2147483648,2147483647,-0,1.2500,1e-30,18446744073709551615]"),
				["values"] = new JsonArray(null, true, false, "")
			};
			var bytes = SnapshotWireTestFormat.Write(document);
			Assert.That(SnapshotWireTestFormat.Parse(bytes).ToJsonString(), Is.EqualTo(document.ToJsonString()));
		}

		[Test]
		public void ReadsLegacyJsonWithExistingValidation()
		{
			var json = Encoding.UTF8.GetBytes(" {\"items\":[1,\"中文\",null]} ");
			Assert.That(SnapshotWireTestFormat.Parse(json).ToJsonString(), Is.EqualTo("{\"items\":[1,\"\\u4E2D\\u6587\",null]}"));
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(Encoding.UTF8.GetBytes("{\"a\":1,\"a\":2}")));
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(json, new SnapshotLimits { MaxBytes = 8 }));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RetainsTrustedSchemaMigrationForBothWireFormats(bool legacy)
		{
			var field = typeof(State).GetField(nameof(State.Count));
			var old = new SnapshotTypeRegistry();
			old.RegisterObject(typeof(State), "state", 1, new SnapshotField("old-count", field));
			var bytes = new SnapshotGraphCodec(old).Capture(new Dictionary<string, object> { ["world"] = new State { Count = 42 } });
			if (legacy)
				bytes = Encoding.UTF8.GetBytes(SnapshotWireTestFormat.Parse(bytes).ToJsonString());
			var current = new SnapshotTypeRegistry();
			current.RegisterObject(typeof(State), "state", 2, new SnapshotField("count", field));
			current.AddMigration("state", 1, record => record["fields"][0]["name"] = "count");
			var restored = (State)new SnapshotGraphCodec(current).Restore(bytes)["world"];
			Assert.That(restored.Count, Is.EqualTo(42));
		}

		[Test]
		public void BinaryInputStillRequiresRegisteredTypesAndFields()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(State), "state", 1, new SnapshotField("count", typeof(State).GetField(nameof(State.Count))));
			var codec = new SnapshotGraphCodec(registry);
			var source = codec.Capture(new Dictionary<string, object> { ["world"] = new State { Count = 7 } });
			var unknownType = SnapshotWireTestFormat.Parse(source);
			unknownType["objects"][0]["type"] = "unregistered";
			Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(unknownType)));
			var unknownField = SnapshotWireTestFormat.Parse(source);
			unknownField["objects"][0]["fields"][0]["name"] = "unregistered";
			Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(unknownField)));
		}

		[Test]
		public void RejectsEveryTruncationAndTrailingBytes()
		{
			var bytes = SnapshotWireTestFormat.Write(RepeatedDocument(2));
			for (var length = 0; length < bytes.Length; length++)
				Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(bytes.Take(length).ToArray()), "Truncation at " + length);
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(bytes.Concat(new byte[] { 0 }).ToArray()));
			bytes[7] = 2;
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(bytes));
		}

		[TestCase(new byte[] { 255 })]
		[TestCase(new byte[] { 7, 1, 0, 0 })]
		[TestCase(new byte[] { 7, 2, 3, 120, 0, 0, 0 })]
		[TestCase(new byte[] { 7, 1, 3, 255, 0 })]
		[TestCase(new byte[] { 7, 1, 128, 0, 0 })]
		[TestCase(new byte[] { 7, 255, 255, 255, 255, 16 })]
		[TestCase(new byte[] { 7, 255, 255, 255, 255, 15 })]
		[TestCase(new byte[] { 7, 1, 131, 128, 128, 1 })]
		[TestCase(new byte[] { 7, 1, 3, 120, 4, 2, 48, 49 })]
		public void RejectsMalformedTokensReferencesCountsStringsAndNumbers(byte[] tokens)
		{
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(Wire(tokens)));
		}

		[Test]
		public void RepeatedStringReferencesShareBoundedInternedStorage()
		{
			var document = new JsonObject { ["values"] = new JsonArray("repeat", "repeat") };
			var bytes = SnapshotWireTestFormat.Write(document);
			var interned = new SnapshotLimits { MaxTotalStringBytes = 12 };
			Assert.That(SnapshotWireTestFormat.Write(document, interned), Is.EqualTo(bytes));
			Assert.That(SnapshotWireTestFormat.Parse(bytes, interned).ToJsonString(), Is.EqualTo(document.ToJsonString()));
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(Encoding.UTF8.GetBytes(document.ToJsonString()), interned));
			var limits = new SnapshotLimits { MaxTotalStringBytes = 11 };
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Write(document, limits));
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(bytes, limits));
			var shortStrings = new SnapshotLimits { MaxStringBytes = 5 };
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Write(document, shortStrings));
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(bytes, shortStrings));
		}

		[Test]
		public void RepeatedReferencesStillObeyTokenAndContainerBounds()
		{
			var values = new JsonArray();
			for (var index = 0; index < 256; index++)
				values.Add("repeat");
			var document = new JsonObject { ["values"] = values };
			var limits = new SnapshotLimits { MaxTotalStringBytes = 12, MaxJsonTokens = 100 };
			var bytes = SnapshotWireTestFormat.Write(document);
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Write(document, limits));
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(bytes, limits));
		}

		[TestCase(126)]
		[TestCase(127)]
		[TestCase(128)]
		public void StreamingCaptureHandlesObjectCountAndExactByteBoundaries(int count)
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(State), "state", 1, new SnapshotField("count", typeof(State).GetField(nameof(State.Count))));
			registry.RegisterArray<State>("states");
			var values = Enumerable.Range(0, count).Select(index => new State { Count = index }).ToArray();
			var roots = new Dictionary<string, object> { ["world"] = values };
			var bytes = new SnapshotGraphCodec(registry).Capture(roots);
			var bounded = new SnapshotGraphCodec(registry, new SnapshotLimits { MaxBytes = bytes.Length });
			Assert.That(bounded.Capture(roots), Is.EqualTo(bytes));
			var restored = (State[])bounded.Restore(bytes)["world"];
			Assert.That(restored.Select(value => value.Count), Is.EqualTo(Enumerable.Range(0, count)));
			Assert.That(SnapshotWireTestFormat.Parse(bytes)["objects"].AsArray().Count, Is.EqualTo(count + 1));
		}

		[Test]
		public void StreamingRestoreBoundsObjectsRootsAndMigrationsBeforeFactories()
		{
			var allocations = 0;
			var field = typeof(State).GetField(nameof(State.Count));
			var old = new SnapshotTypeRegistry();
			old.RegisterObject(typeof(State), "state", 1, new SnapshotField("old-count", field));
			old.RegisterArray<State>("states");
			var roots = new Dictionary<string, object> { ["world"] = new[] { new State(), new State() }, ["second"] = null };
			var bytes = new SnapshotGraphCodec(old).Capture(roots);
			var current = new SnapshotTypeRegistry();
			current.RegisterObject(typeof(State), "state", 2, new SnapshotField("count", field));
			current.RegisterArray(typeof(State[]), "states", 1, (lengths, lower) => { allocations++; return new State[lengths[0]]; });
			current.AddMigration("state", 1, record => record["fields"][0]["name"] = "count");
			foreach (var limits in new[]
			{
				new SnapshotLimits { MaxObjects = 2 },
				new SnapshotLimits { MaxRoots = 1 },
				new SnapshotLimits { MaxMigrations = 1 }
			})
				Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(current, limits).Restore(bytes));
			Assert.That(allocations, Is.Zero);
		}

		[Test]
		public void EnforcesDepthTokenAndByteBoundsInBothDirections()
		{
			var document = new JsonObject { ["values"] = new JsonArray(new JsonArray((JsonNode)null)) };
			var bytes = SnapshotWireTestFormat.Write(document);
			foreach (var limits in new[]
			{
				new SnapshotLimits { MaxJsonDepth = 2 },
				new SnapshotLimits { MaxJsonTokens = 7 },
				new SnapshotLimits { MaxBytes = bytes.Length - 1 }
			})
			{
				Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Write(document, limits));
				Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Parse(bytes, limits));
			}
		}

		[Test]
		public void RejectsInvalidUnicodeBeforeEncoding()
		{
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Write(new JsonObject { ["text"] = "\ud800" }));
		}

		[Test]
		public void StreamingMigrationRejectsInvalidUnicodeAsInvalidData()
		{
			var field = new SnapshotField("text", typeof(TextState).GetField(nameof(TextState.Text)));
			var previous = new SnapshotTypeRegistry();
			previous.RegisterObject(typeof(TextState), "text-state", 1, field);
			var bytes = new SnapshotGraphCodec(previous).Capture(new Dictionary<string, object>
			{
				["world"] = new TextState { Text = "valid" }
			});
			var current = new SnapshotTypeRegistry();
			current.RegisterObject(typeof(TextState), "text-state", 2, field);
			current.AddMigration("text-state", 1, record => record["fields"][0]["value"]["value"] = "\ud800");
			Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(current).Restore(bytes));
		}

		[Test]
		public void LateMigrationIncludesUnchangedPrefixInDocumentBudget()
		{
			var field = new SnapshotField("text", typeof(TextState).GetField(nameof(TextState.Text)));
			var old = new SnapshotTypeRegistry();
			old.RegisterObject(typeof(TextState), "text-state", 1, field);
			old.RegisterArray<TextState>("texts");
			var source = new SnapshotGraphCodec(old).Capture(new Dictionary<string, object>
			{
				["world"] = Enumerable.Range(0, 32).Select(i => new TextState { Text = i + new string('x', 128) }).ToArray()
			});
			var document = SnapshotWireTestFormat.Parse(source);
			var records = document["objects"].AsArray();
			foreach (var record in records.Take(records.Count - 1))
				if (record["type"].GetValue<string>() == "text-state")
					record["schema"] = 2;
			var bytes = SnapshotWireTestFormat.Write(document);
			var current = new SnapshotTypeRegistry();
			current.RegisterObject(typeof(TextState), "text-state", 2, field);
			current.RegisterArray<TextState>("texts");
			var calls = 0;
			current.AddMigration("text-state", 1, record =>
			{
				calls++;
				record["fields"][0]["value"]["value"] = new string('y', 1024);
			});
			Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(current,
				new SnapshotLimits { MaxBytes = bytes.Length + 100 }).Restore(bytes));
			Assert.That(calls, Is.EqualTo(1));
			var restored = (TextState[])new SnapshotGraphCodec(current).Restore(bytes)["world"];
			Assert.That(restored[0].Text, Is.EqualTo("0" + new string('x', 128)));
			Assert.That(restored[31].Text, Is.EqualTo(new string('y', 1024)));
		}

		[Test]
		public void CurrentSchemaRestoreAllocationBudget()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(TextState), "text-state", 1,
				new SnapshotField("text", typeof(TextState).GetField(nameof(TextState.Text))));
			registry.RegisterArray<TextState>("texts");
			var codec = new SnapshotGraphCodec(registry);
			var values = Enumerable.Range(0, 4096).Select(i => new TextState { Text = i + new string('x', 256) }).ToArray();
			var bytes = codec.Capture(new Dictionary<string, object> { ["world"] = values });
			codec.Restore(bytes);
			var before = GC.GetAllocatedBytesForCurrentThread();
			var restored = (TextState[])codec.Restore(bytes)["world"];
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine("Restore allocated bytes: " + allocated);
			Assert.That(restored.Select(v => v.Text), Is.EqualTo(values.Select(v => v.Text)));
			Assert.That(allocated, Is.LessThan(22000000L));
		}

		[Test]
		public void MigrationsCannotChangeIndexedInputByMutatingTheCallerBuffer()
		{
			var field = new SnapshotField("count", typeof(State).GetField(nameof(State.Count)));
			var previous = new SnapshotTypeRegistry();
			previous.RegisterObject(typeof(State), "state", 1, field);
			previous.RegisterArray<State>("states");
			var bytes = new SnapshotGraphCodec(previous).Capture(new Dictionary<string, object>
			{
				["world"] = new[] { new State { Count = 42 }, new State { Count = 7 } }
			});
			var current = new SnapshotTypeRegistry();
			current.RegisterObject(typeof(State), "state", 2, field);
			current.RegisterArray<State>("states");
			current.AddMigration("state", 1, _ => Array.Clear(bytes, 0, bytes.Length));
			var restored = (State[])new SnapshotGraphCodec(current).Restore(bytes)["world"];
			Assert.That(restored.Select(state => state.Count), Is.EqualTo(new[] { 42, 7 }));
		}

		sealed class Pair
		{
			public int Left;
			public int Right;
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RestoreAcceptsMixedFieldOrderButRejectsDuplicateAndUnknownNames(bool legacy)
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(Pair), "pair", 1,
				new SnapshotField("x", typeof(Pair).GetField(nameof(Pair.Left))),
				new SnapshotField("X", typeof(Pair).GetField(nameof(Pair.Right))));
			registry.RegisterArray<Pair>("pairs");
			var codec = new SnapshotGraphCodec(registry);
			var original = Enumerable.Range(0, 4).Select(i => new Pair { Left = i, Right = i + 20 }).ToArray();
			var document = SnapshotWireTestFormat.Parse(codec.Capture(new Dictionary<string, object> { ["world"] = original }));
			byte[] Encode() => legacy ? Encoding.UTF8.GetBytes(document.ToJsonString()) : SnapshotWireTestFormat.Write(document);
			var groups = document["objects"].AsArray().Where(o => o["type"].GetValue<string>() == "pair")
				.Select(o => o["fields"].AsArray()).ToArray();
			for (var i = 1; i < groups.Length; i += 2)
			{
				var first = groups[i][0];
				groups[i].RemoveAt(0);
				groups[i].Add(first);
			}

			var restored = (Pair[])codec.Restore(Encode())["world"];
			Assert.That(restored.Select(p => (p.Left, p.Right)), Is.EqualTo(original.Select(p => (p.Left, p.Right))));
			// The second field now matches its ordinal position, but the first field already claimed it.
			groups[3][1]["name"] = "X";
			Assert.Throws<InvalidDataException>(() => codec.Restore(Encode()));
			groups[3][1]["name"] = "other";
			Assert.Throws<InvalidDataException>(() => codec.Restore(Encode()));
		}

		[TestCase(3)]
		[TestCase(70)]
		public void IndexRejectsRepeatedPropertyAcrossNestedChildBeforeRecordValidation(int width)
		{
			// "objects" is first. Inside its first record, "fields" appears both before
			// and after a nested object. Its second occurrence references string #1.
			var bytes = new List<byte>(Wire(7, 4));
			void Name(string name)
			{
				bytes.Add((byte)(2 * name.Length + 1));
				bytes.AddRange(Encoding.ASCII.GetBytes(name));
			}

			Name("objects");
			bytes.AddRange(new byte[] { 6, 1, 7, (byte)width });
			Name("fields");
			bytes.Add(0);
			Name("nested");
			bytes.AddRange(new byte[] { 7, 1, 0, 0 }); // Child uses a different name from the repeated parent field.
			for (var i = 3; i < width; i++)
			{
				Name("extra" + i);
				bytes.Add(0);
			}

			bytes.AddRange(new byte[] { 2, 0 });
			var codec = new SnapshotGraphCodec(new SnapshotTypeRegistry());
			var error = Assert.Throws<InvalidDataException>(() => codec.Restore(bytes.ToArray()));
			Assert.That(error.Message, Does.Contain("Duplicate snapshot JSON property"));
		}

		[Test]
		public void RecordHeadersRetainExactTokenBudgetAndStrictTypes()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(State), "state", 1, new SnapshotField("count", typeof(State).GetField(nameof(State.Count))));
			var codec = new SnapshotGraphCodec(registry);
			var source = codec.Capture(new Dictionary<string, object> { ["world"] = new State { Count = 5 } });
			var document = SnapshotWireTestFormat.Parse(source);
			var reader = new System.Text.Json.Utf8JsonReader(Encoding.UTF8.GetBytes(document.ToJsonString()));
			var tokens = 0;
			while (reader.Read())
				tokens++;
			var exact = new SnapshotGraphCodec(registry, new SnapshotLimits { MaxJsonTokens = tokens });
			Assert.That(((State)exact.Restore(source)["world"]).Count, Is.EqualTo(5));
			var shortBudget = new SnapshotGraphCodec(registry, new SnapshotLimits { MaxJsonTokens = tokens - 1 });
			Assert.Throws<InvalidDataException>(() => shortBudget.Restore(source));
			foreach (var property in new[] { "id", "schema", "type" })
			{
				var malformed = SnapshotWireTestFormat.Parse(source);
				malformed["objects"][0][property] = property == "type" ? JsonValue.Create(1) : JsonValue.Create("1");
				Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(malformed)));
			}
		}

		[Test]
		public void IndexAllocationStaysBoundedAcrossManySmallRecords()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(State), "state", 1, new SnapshotField("count", typeof(State).GetField(nameof(State.Count))));
			registry.RegisterArray<State>("states");
			var bytes = new SnapshotGraphCodec(registry).Capture(new Dictionary<string, object>
			{
				["world"] = Enumerable.Range(0, 4096).Select(i => new State { Count = i % 5 }).ToArray()
			});
			var wire = typeof(SnapshotGraphCodec).Assembly.GetType("OpenRA.Saves.SnapshotWireCodec", true);
			var index = wire.GetMethod("IndexGraph");
			var args = new object[] { bytes, new SnapshotLimits(), null, null };
			index.Invoke(null, args);
			var before = GC.GetAllocatedBytesForCurrentThread();
			var document = index.Invoke(null, args);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine("Wire index allocated bytes: " + allocated);
			Assert.That(document, Is.Not.Null);
			// Include the immutable wire copy, the record headers and bounded scratch storage.
			Assert.That(allocated, Is.LessThan(bytes.Length + 4097L * 40 + 65536));
		}

		enum Status : short { Moving = -2 }
		struct Position { public int X; public Status State; }
		sealed class Unit { public Position Location; public Unit Next; public string Name; }

		static SnapshotGraphCodec UnitCodec(SnapshotLimits limits = null)
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterEnum(typeof(Status), "status");
			registry.RegisterStruct(typeof(Position), "position", 1,
				new SnapshotField("x", typeof(Position).GetField(nameof(Position.X))),
				new SnapshotField("state", typeof(Position).GetField(nameof(Position.State))));
			registry.RegisterObject(typeof(Unit), "unit", 1,
				new SnapshotField("pos", typeof(Unit).GetField(nameof(Unit.Location))),
				new SnapshotField("next", typeof(Unit).GetField(nameof(Unit.Next))),
				new SnapshotField("name", typeof(Unit).GetField(nameof(Unit.Name))));
			registry.RegisterArray<Unit>("units");
			return new SnapshotGraphCodec(registry, limits);
		}

		[Test]
		public void FieldEncodingMatchesPriorSnapshotBytesAndRetainsLimits()
		{
			var unit = new Unit { Location = new Position { X = -7, State = Status.Moving }, Name = "基地" };
			unit.Next = unit;
			var roots = new Dictionary<string, object> { ["world"] = unit };
			var bytes = UnitCodec().Capture(roots);
			// Fixture generated by the pre-optimization wire writer.
			const string Prior =
				"T1JBU05QQgEHBA1mb3JtYXQFK09wZW5SQS5EaXJlY3RTbmFwc2hvdA92ZXJzaW9uAwILcm9vdHMGAQcC" +
				"CW5hbWUFC3dvcmxkC3ZhbHVlBwIJa2luZAUTcmVmZXJlbmNlBWlkAwIPb2JqZWN0cwYBBwQJdHlwZQUJ" +
				"dW5pdA1zY2hlbWEDAhIDAg1maWVsZHMGAwcCCAUHcG9zDAcEFgURcG9zaXRpb24aAwIOBQ1zdHJ1Y3Qc" +
				"BgIHAggFA3gMBwMOBQ1zY2FsYXIWBQdpMzIMBQUtNwcCCAULc3RhdGUMBwQWBQ1zdGF0dXMaAwIOBQll" +
				"bnVtDAcDDgUmFgUHaTE2DAUFLTIHAggFCW5leHQMBwIOBRASAwIHAggFCAwHAg4FDXN0cmluZwwFDeWf" +
				"uuWcsA==";
			Assert.That(bytes, Is.EqualTo(Convert.FromBase64String(Prior)));
			var restored = (Unit)UnitCodec().Restore(bytes)["world"];
			Assert.That(restored.Next, Is.SameAs(restored));
			Assert.That(restored.Location.State, Is.EqualTo(Status.Moving));
			Assert.That(restored.Name, Is.EqualTo(unit.Name));
			foreach (var limits in new[]
			{
				new SnapshotLimits { MaxJsonDepth = 8 },
				new SnapshotLimits { MaxDepth = 2 },
				new SnapshotLimits { MaxJsonTokens = 39 },
				new SnapshotLimits { MaxBytes = bytes.Length - 1 }
			})
				Assert.Throws<InvalidDataException>(() => UnitCodec(limits).Capture(roots));
		}

		[Test]
		public void CaptureManyFieldsWithoutBuildingTemporaryJsonTrees()
		{
			var codec = UnitCodec();
			var units = Enumerable.Range(0, 4096).Select(i =>
				new Unit { Location = new Position { X = i % 16, State = Status.Moving }, Name = "test" }).ToArray();
			var roots = new Dictionary<string, object> { ["world"] = units };
			var expected = codec.Capture(roots);
			var before = GC.GetAllocatedBytesForCurrentThread();
			var actual = codec.Capture(roots);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.That(actual, Is.EqualTo(expected));
			Assert.That(allocated, Is.LessThan(8500000L));
		}

		sealed class Link
		{
			public Link Next;
			public int Id;
			public string Name;
		}

		[Test]
		public void FlatFieldsRestoreCyclesWithoutBuildingTemporaryJsonTrees()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(Link), "link", 1,
				new SnapshotField("id", typeof(Link).GetField(nameof(Link.Id))),
				new SnapshotField("name", typeof(Link).GetField(nameof(Link.Name))),
				new SnapshotField("next", typeof(Link).GetField(nameof(Link.Next))));
			registry.RegisterArray<Link>("links");
			var codec = new SnapshotGraphCodec(registry);
			var values = Enumerable.Range(0, 4096).Select(i => new Link { Id = i, Name = i % 2 == 0 ? "基地" : null }).ToArray();
			for (var i = 0; i < values.Length; i++)
				values[i].Next = values[(i + 1) % values.Length];

			var bytes = codec.Capture(new Dictionary<string, object> { ["world"] = values });
			codec.Restore(bytes);
			var before = GC.GetAllocatedBytesForCurrentThread();
			var restored = (Link[])codec.Restore(bytes)["world"];
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			for (var i = 0; i < restored.Length; i++)
			{
				Assert.That(restored[i].Id, Is.EqualTo(i));
				Assert.That(restored[i].Name, Is.EqualTo(values[i].Name));
				Assert.That(restored[i].Next, Is.SameAs(restored[(i + 1) % values.Length]));
			}

			Assert.That(allocated, Is.LessThan(12000000L));
			var document = SnapshotWireTestFormat.Parse(bytes);
			var last = document["objects"].AsArray().Last()["fields"].AsArray();
			last[2]["value"]["id"] = values.Length + 2;
			Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(document)));
			last[2]["value"]["id"] = 2;
			last[2]["value"]["extra"] = 1;
			Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(document)));
			last[2]["value"].AsObject().Remove("extra");
			last[1]["name"] = "id";
			Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(document)));
		}

		[Test]
		public void SegmentedWireWriterBoundsLargeDocumentAllocation()
		{
			var fields = new JsonArray();
			var prefix = new string('a', 4091);
			for (var i = 0; i < 512; i++)
				fields.Add(prefix + "山🚀" + i.ToStringInvariant());

			var document = new JsonObject { ["fields"] = fields };
			var expected = SnapshotWireTestFormat.Write(document);
			var before = GC.GetAllocatedBytesForCurrentThread();
			var bytes = SnapshotWireTestFormat.Write(document);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			TestContext.WriteLine($"wire bytes={bytes.Length} allocated={allocated}");
			Assert.That(bytes.AsSpan().SequenceEqual(expected), Is.True);
			Assert.That(SnapshotWireTestFormat.Parse(bytes).ToJsonString(), Is.EqualTo(document.ToJsonString()));
			// One staging copy plus the result, with room for the table, tail and spanning strings.
			Assert.That(allocated, Is.LessThan(bytes.Length * 2L + 512 * 1024));
		}

		[TestCase(126)]
		[TestCase(127)]
		[TestCase(16382)]
		[TestCase(16383)]
		public void SegmentedWireWriterPreservesRecordCountAndByteLimits(int units)
		{
			// The array itself is one more record. Cross both variable-length count boundaries.
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(State), "state", 1, new SnapshotField("count", typeof(State).GetField(nameof(State.Count))));
			registry.RegisterArray<State>("states");
			var roots = new Dictionary<string, object>
			{
				["world"] = Enumerable.Range(0, units).Select(i => new State { Count = i % 19 }).ToArray()
			};
			var codec = new SnapshotGraphCodec(registry);
			var bytes = codec.Capture(roots);
			var document = SnapshotWireTestFormat.Parse(bytes);
			Assert.That(document["objects"].AsArray().Count, Is.EqualTo(units + 1));
			Assert.That(SnapshotWireTestFormat.Write(document).AsSpan().SequenceEqual(bytes), Is.True);
			var exact = new SnapshotGraphCodec(registry, new SnapshotLimits { MaxBytes = bytes.Length });
			Assert.That(exact.Capture(roots).AsSpan().SequenceEqual(bytes), Is.True);
			var shortBudget = new SnapshotGraphCodec(registry, new SnapshotLimits { MaxBytes = bytes.Length - 1 });
			Assert.Throws<InvalidDataException>(() => shortBudget.Capture(roots));
			var restored = (State[])exact.Restore(bytes)["world"];
			Assert.That(restored.Length, Is.EqualTo(units));
			Assert.That(restored[units - 1].Count, Is.EqualTo((units - 1) % 19));
		}

		[Test]
		public void SegmentedWireWriterHandlesLargeUnicodeRootsAndNoRecords()
		{
			var value = new string('界', 90001) + "🚀";
			var roots = new Dictionary<string, object> { ["名称"] = value, ["别名"] = value };
			var codec = new SnapshotGraphCodec(new SnapshotTypeRegistry());
			var bytes = codec.Capture(roots);
			var document = SnapshotWireTestFormat.Parse(bytes);
			Assert.That(document["objects"].AsArray().Count, Is.Zero);
			Assert.That(SnapshotWireTestFormat.Write(document).AsSpan().SequenceEqual(bytes), Is.True);
			var restored = codec.Restore(bytes);
			Assert.That(restored["名称"], Is.EqualTo(value));
			Assert.That(restored["别名"], Is.EqualTo(value));
			var shortBudget = new SnapshotLimits { MaxBytes = bytes.Length - 1 };
			Assert.Throws<InvalidDataException>(() => SnapshotWireTestFormat.Write(document, shortBudget));
		}

		[TestCase(1023)]
		[TestCase(1024)]
		public void SegmentedWireWriterSplicesCountAtPageEdge(int offset)
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(State), "state", 1, new SnapshotField("count", typeof(State).GetField(nameof(State.Count))));
			registry.RegisterArray<State>("states");
			var codec = new SnapshotGraphCodec(registry);
			var states = Enumerable.Range(0, 127).Select(i => new State { Count = i }).ToArray();
			byte[] Capture(int length) => codec.Capture(new Dictionary<string, object> { [new string('x', length)] = states });
			var marker = Encoding.ASCII.GetBytes("objects\u0006");
			int CountOffset(byte[] bytes) => bytes.AsSpan().IndexOf(marker) + marker.Length;
			var length = 256 + offset - CountOffset(Capture(256));
			var result = Capture(length);
			Assert.That(CountOffset(result), Is.EqualTo(offset));
			Assert.That(result[offset], Is.EqualTo(128));
			Assert.That(result[offset + 1], Is.EqualTo(1));
			var restored = (State[])codec.Restore(result)[new string('x', length)];
			Assert.That(restored[126].Count, Is.EqualTo(126));
		}
	}
}
