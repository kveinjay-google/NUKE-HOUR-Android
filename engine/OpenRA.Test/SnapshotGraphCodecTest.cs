using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using NUnit.Framework;
using OpenRA.Saves;

namespace OpenRA.Test
{
	[TestFixture]
	public class SnapshotGraphCodecTest
	{
		[Test]
		public void CaptureAndRestoreReportWorkWithoutChangingSavedBytes()
		{
			var registry = Registry();
			registry.RegisterList<Node>("test.progress.nodes");
			var codec = new SnapshotGraphCodec(registry);
			var nodes = Enumerable.Range(0, 1024).Select(index => new Node(index)).ToList();
			var roots = Roots(nodes);
			var captureProgress = new List<int>();
			var bytes = codec.Capture(roots, progress: captureProgress.Add);
			Assert.That(bytes, Is.EqualTo(codec.Capture(roots)));
			Assert.That(captureProgress.Count, Is.GreaterThan(2));
			Assert.That(captureProgress.Last(), Is.EqualTo(75));
			var restoreProgress = new List<int>();
			var restored = codec.Restore(bytes, progress: restoreProgress.Add);
			Assert.That(((List<Node>)restored["world"]).Count, Is.EqualTo(nodes.Count));
			Assert.That(restoreProgress.Distinct().Count(), Is.GreaterThan(5));
			Assert.That(restoreProgress.Last(), Is.EqualTo(85));
		}

		[Test]
		public void WeakTableRestoresActorAliasesAndSharedIdentity()
		{
			var registry = Registry();
			registry.RegisterWeakTable<Node, Node>("test.weak-table");
			var key = new Node(7);
			var value = new Node(9);
			var table = new ConditionalWeakTable<Node, Node>();
			table.Add(key, value);
			var codec = new SnapshotGraphCodec(registry);
			var restored = codec.Restore(codec.Capture(new Dictionary<string, object>
			{
				["key"] = key, ["value"] = value, ["aliases"] = table
			}));
			var aliases = (ConditionalWeakTable<Node, Node>)restored["aliases"];
			Assert.That(aliases.TryGetValue((Node)restored["key"], out var alias), Is.True);
			Assert.That(alias, Is.SameAs(restored["value"]));
			aliases.Remove((Node)restored["key"]);
			Assert.That(aliases.TryGetValue((Node)restored["key"], out _), Is.False);
		}

		[Test]
		public void CaptureServicesHostWithoutChangingSnapshotAndCanCancel()
		{
			var registry = Registry();
			registry.RegisterList<Node>("test.nodes");
			var codec = new SnapshotGraphCodec(registry);
			var nodes = Enumerable.Range(0, 260).Select(index => new Node(index)).ToList();
			var roots = Roots(nodes);
			var expected = codec.Capture(roots);
			var calls = 0;
			Assert.That(codec.Capture(roots, checkpoint: () => calls++), Is.EqualTo(expected));
			Assert.That(calls, Is.GreaterThanOrEqualTo(3));
			Assert.Throws<OperationCanceledException>(() => codec.Capture(roots,
				checkpoint: () => throw new OperationCanceledException()));
			Assert.That(codec.Capture(roots), Is.EqualTo(expected));
			Assert.That(nodes[259].Number, Is.EqualTo(259));
		}

		[Test]
		public void RestoreServicesHostBetweenPrivateGraphBatches()
		{
			var registry = Registry();
			registry.RegisterList<Node>("test.nodes");
			var codec = new SnapshotGraphCodec(registry);
			var nodes = Enumerable.Range(0, 130).Select(index => new Node(index)).ToList();
			var bytes = codec.Capture(Roots(nodes));
			var calls = 0;
			var restored = (List<Node>)codec.Restore(bytes, checkpoint: () => calls++)["world"];
			Assert.That(calls, Is.GreaterThan(4));
			for (var index = 0; index < 130; index++)
				Assert.That(restored[index].Number, Is.EqualTo(index));
			Assert.Throws<OperationCanceledException>(() => codec.Restore(bytes,
				checkpoint: () => throw new OperationCanceledException()));
			Assert.That(((List<Node>)codec.Restore(bytes)["world"])[0].Number, Is.Zero);
		}

		sealed class Node
		{
			public readonly int Number;
			public Node Next;
			public object Shared;
			public Action Callback;
			public Node(int number) { Number = number; }
			public void Increment() { Calls++; }
			public int Calls;
		}

		struct Sample
		{
			public double Double;
			public float Single;
			public decimal Decimal;
			public Code Code;
			public Node Node;
			public int? Optional;
		}

		enum Code : ulong { High = ulong.MaxValue }
		static int staticCalls;
		static void StaticCallback() { staticCalls++; }

		static SnapshotField Field(Type type, string field) => new SnapshotField(field,
			type.GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
		static SnapshotField[] Fields(Type type) => type.GetFields(BindingFlags.Instance | BindingFlags.Public).Select(f => new SnapshotField(f.Name, f)).ToArray();
		static SnapshotTypeRegistry Registry()
		{
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(Node), "test.node", 1, Fields(typeof(Node)));
			registry.RegisterStruct(typeof(Sample), "test.sample", 1, Fields(typeof(Sample)));
			registry.RegisterEnum(typeof(Code), "test.code");
			registry.RegisterDelegate(typeof(Action), "test.action");
			registry.RegisterCallback("node.increment", typeof(Node).GetMethod(nameof(Node.Increment)));
			registry.RegisterCallback("test.static", typeof(SnapshotGraphCodecTest).GetMethod(nameof(StaticCallback), BindingFlags.NonPublic | BindingFlags.Static));
			return registry;
		}

		static Dictionary<string, object> Roots(object value) => new Dictionary<string, object> { ["world"] = value };
		static byte[] Modify(byte[] bytes, Action<JsonObject> change)
		{
			var json = SnapshotWireTestFormat.Parse(bytes);
			change(json);
			return Encoding.UTF8.GetBytes(json.ToJsonString());
		}

		[Test]
		public void RestoresReadonlyFieldsCyclesAndSharedIdentityPrivately()
		{
			var node = new Node(7);
			node.Next = node;
			node.Shared = node;
			var codec = new SnapshotGraphCodec(Registry());
			var restored = (Node)codec.Restore(codec.Capture(Roots(node)))["world"];
			Assert.That(restored, Is.Not.SameAs(node));
			Assert.That(restored.Number, Is.EqualTo(7));
			Assert.That(restored.Next, Is.SameAs(restored));
			Assert.That(restored.Shared, Is.SameAs(restored));
			Assert.That(node.Next, Is.SameAs(node));
		}

		[Test]
		public void DenseReferenceAndNullPlansAvoidPerItemObjects()
		{
			var registry = Registry();
			registry.RegisterArray<object>("test.plan-array");
			var values = new object[8192];
			for (var index = 1; index < values.Length; index += 2)
				values[index] = values;
			var codec = new SnapshotGraphCodec(registry);
			var bytes = codec.Capture(Roots(values));
			var document = SnapshotWireTestFormat.Parse(bytes);
			Assert.That(document["objects"][0]["items"].AsArray().Count, Is.EqualTo(values.Length));

			// Measure only the plans and reachability checks. Parsing and creating
			// the restored world have separate allocation costs.
			var type = typeof(SnapshotGraphCodec).Assembly.GetType("OpenRA.Saves.SnapshotGraphReader", true);
			var read = type.GetMethod("Read", BindingFlags.Instance | BindingFlags.NonPublic);
			object NewReader() => Activator.CreateInstance(type, registry, new SnapshotLimits(), null, null);
			var args = new object[] { document };
			read.Invoke(NewReader(), args);
			var reader = NewReader();
			var start = GC.GetAllocatedBytesForCurrentThread();
			read.Invoke(reader, args);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
			Assert.That(allocated, Is.LessThan(48L * values.Length));

			var restored = (object[])codec.Restore(bytes)["world"];
			Assert.That(restored.Length, Is.EqualTo(values.Length));
			Assert.That(restored.Where((item, index) => !ReferenceEquals(item, index % 2 == 0 ? null : restored)), Is.Empty);
		}

		[Test]
		public void RejectsDuplicateFieldsEvenWhenTheFirstValueIsNull()
		{
			var codec = new SnapshotGraphCodec(Registry());
			var document = SnapshotWireTestFormat.Parse(codec.Capture(Roots(new Node(9))));
			var fields = document["objects"][0]["fields"].AsArray();
			fields.Single(f => f["name"].GetValue<string>() == nameof(Node.Shared))["name"] = nameof(Node.Next);
			Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(document)));
			Assert.Throws<InvalidDataException>(() => codec.Restore(Encoding.UTF8.GetBytes(document.ToJsonString())));
		}

		[TestCase(0)]
		[TestCase(-1)]
		[TestCase(-2)]
		[TestCase(-3)]
		[TestCase(-4)]
		[TestCase(int.MinValue)]
		public void RejectsNonpositiveReferenceIds(int id)
		{
			var codec = new SnapshotGraphCodec(Registry());
			var node = new Node(9);
			node.Next = node;
			var document = SnapshotWireTestFormat.Parse(codec.Capture(Roots(node)));
			var fields = document["objects"][0]["fields"].AsArray();
			fields.Single(f => f["name"].GetValue<string>() == nameof(Node.Next))["value"]["id"] = id;
			Assert.Throws<InvalidDataException>(() => codec.Restore(SnapshotWireTestFormat.Write(document)));
			Assert.Throws<InvalidDataException>(() => codec.Restore(Encoding.UTF8.GetBytes(document.ToJsonString())));
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RestoresExternalEnumNumbersOnlyWithTheCorrectUnderlyingType(bool legacy)
		{
			var codec = new SnapshotGraphCodec(Registry());
			var roots = Roots(Code.High);
			roots.Add("literal", "code-max");
			var document = SnapshotWireTestFormat.Parse(codec.Capture(roots));
			var root = document["roots"].AsArray().Single(r => r["name"].GetValue<string>() == "world");
			root["value"]["value"] = new JsonObject { ["kind"] = "external", ["key"] = "code-max" };
			var bytes = legacy ? Encoding.UTF8.GetBytes(document.ToJsonString()) : SnapshotWireTestFormat.Write(document);
			var resolver = new Externals();
			resolver.Values["code-max"] = ulong.MaxValue;
			var restored = codec.Restore(bytes, resolver);
			Assert.That(restored["world"], Is.EqualTo(Code.High));
			Assert.That(restored["literal"], Is.EqualTo("code-max"));
			resolver.Values["code-max"] = -1L;
			Assert.Throws<InvalidDataException>(() => codec.Restore(bytes, resolver));
		}

		[Test]
		public void PreservesFloatBitsEnumWidthDecimalAndNullableStructFields()
		{
			var sample = new Sample { Double = BitConverter.Int64BitsToDouble(unchecked((long)0xfff8000000000037)),
				Single = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)), Decimal = new decimal(1, 2, 3, true, 7), Code = Code.High, Node = new Node(5), Optional = 4 };
			var codec = new SnapshotGraphCodec(Registry());
			var restored = (Sample)codec.Restore(codec.Capture(Roots(sample)))["world"];
			Assert.That(BitConverter.DoubleToInt64Bits(restored.Double), Is.EqualTo(BitConverter.DoubleToInt64Bits(sample.Double)));
			Assert.That(BitConverter.SingleToInt32Bits(restored.Single), Is.EqualTo(BitConverter.SingleToInt32Bits(sample.Single)));
			Assert.That(decimal.GetBits(restored.Decimal), Is.EqualTo(decimal.GetBits(sample.Decimal)));
			Assert.That(restored.Code, Is.EqualTo(Code.High));
			Assert.That(restored.Optional, Is.EqualTo(4));
			Assert.That(restored.Node.Number, Is.EqualTo(5));
		}

		[Test]
		public void RestoresRegisteredCollectionsAndArrayCycles()
		{
			var registry = Registry();
			registry.RegisterArray<object>("objects");
			registry.RegisterList<Node>("nodes");
			registry.RegisterDictionary<string, Node>("lookup");
			registry.RegisterHashSet<Node>("set");
			registry.RegisterQueue<Node>("queue");
			registry.RegisterSortedDictionary<int, Node>("sorted-lookup");
			registry.RegisterSortedSet<int>("sorted-set");
			var node = new Node(8);
			var array = new object[7];
			array[0] = array;
			array[1] = new List<Node> { node, node };
			array[2] = new Dictionary<string, Node> { ["甲"] = node };
			array[3] = new HashSet<Node> { node };
			array[4] = new Queue<Node>(new[] { node, node });
			array[5] = new SortedDictionary<int, Node> { [3] = node };
			array[6] = new SortedSet<int> { 3, 1 };
			var codec = new SnapshotGraphCodec(registry);
			var restored = (object[])codec.Restore(codec.Capture(Roots(array)))["world"];
			var list = (List<Node>)restored[1];
			Assert.That(restored[0], Is.SameAs(restored));
			Assert.That(list[0], Is.SameAs(list[1]));
			Assert.That(((Dictionary<string, Node>)restored[2])["甲"], Is.SameAs(list[0]));
			Assert.That(((HashSet<Node>)restored[3]).Single(), Is.SameAs(list[0]));
			Assert.That(((Queue<Node>)restored[4]).ToArray(), Is.EqualTo(new[] { list[0], list[0] }));
			Assert.That(((SortedDictionary<int, Node>)restored[5])[3], Is.SameAs(list[0]));
			Assert.That(((SortedSet<int>)restored[6]).ToArray(), Is.EqualTo(new[] { 1, 3 }));
		}

		[Test]
		public void RestoresNonZeroLowerBoundsThroughTrustedArrayFactory()
		{
			var registry = Registry();
			registry.RegisterArray(typeof(int[,]), "matrix", 1, (lengths, lower) => Array.CreateInstance(typeof(int), lengths, lower));
			var original = Array.CreateInstance(typeof(int), new[] { 2, 3 }, new[] { -4, 7 });
			original.SetValue(29, -3, 9);
			var codec = new SnapshotGraphCodec(registry);
			var restored = (Array)codec.Restore(codec.Capture(Roots(original)))["world"];
			Assert.That(restored.GetLowerBound(0), Is.EqualTo(-4));
			Assert.That(restored.GetValue(-3, 9), Is.EqualTo(29));
		}

		[Test]
		public void SupportsPrivateCollectionTypeThroughExplicitAdapter()
		{
			var registry = Registry();
			registry.RegisterCollection("private-list", 1, new SnapshotCollectionAdapter(typeof(List<Node>), new[] { typeof(Node) },
				value => ((IList)value).Count, value => ((IList)value).Cast<object>().Select(x => new[] { x }),
				(count, comparer) => new List<Node>(count), (value, item) => ((IList)value).Add(item[0])));
			var codec = new SnapshotGraphCodec(registry);
			var restored = (List<Node>)codec.Restore(codec.Capture(Roots(new List<Node> { new Node(4) })))["world"];
			Assert.That(restored[0].Number, Is.EqualTo(4));
		}

		[Test]
		public void RestoresStaticMulticastAndClosureCycleWithoutInvokingCallbacks()
		{
			staticCalls = 0;
			var node = new Node(3);
			node.Callback = node.Increment;
			node.Callback += StaticCallback;
			node.Callback += node.Increment;
			var codec = new SnapshotGraphCodec(Registry());
			var restored = (Node)codec.Restore(codec.Capture(Roots(node)))["world"];
			Assert.That(restored.Calls, Is.Zero);
			Assert.That(staticCalls, Is.Zero);
			restored.Callback();
			Assert.That(restored.Calls, Is.EqualTo(2));
			Assert.That(staticCalls, Is.EqualTo(1));
			Assert.That(node.Calls, Is.Zero);
			Assert.That(restored.Callback.GetInvocationList()[0].Target, Is.SameAs(restored));
		}

		sealed class PresentationListener
		{
			public int Calls;
			public void Present() { Calls++; }
		}

		[Test]
		public void TrustedFieldProjectionPreservesGameCallbacksWithoutChangingTheLiveField()
		{
			staticCalls = 0;
			var registry = new SnapshotTypeRegistry();
			var fields = typeof(Node).GetFields(BindingFlags.Instance | BindingFlags.Public)
				.Select(field => field.Name == nameof(Node.Callback)
					? new SnapshotField(field.Name, field, value => Delegate.Combine(((Node)value).Callback.GetInvocationList()
						.Where(callback => !(callback.Target is PresentationListener)).ToArray()))
					: new SnapshotField(field.Name, field)).ToArray();
			registry.RegisterObject(typeof(Node), "test.node", 1, fields);
			registry.RegisterDelegate(typeof(Action), "test.action");
			registry.RegisterCallback("node.increment", typeof(Node).GetMethod(nameof(Node.Increment)));
			registry.RegisterCallback("test.static", typeof(SnapshotGraphCodecTest).GetMethod(nameof(StaticCallback), BindingFlags.NonPublic | BindingFlags.Static));
			var node = new Node(31);
			var presentation = new PresentationListener();
			node.Callback = node.Increment;
			node.Callback += presentation.Present;
			node.Callback += StaticCallback;
			node.Callback += node.Increment;
			var originalCallback = node.Callback;
			var codec = new SnapshotGraphCodec(registry);
			var restored = (Node)codec.Restore(codec.Capture(Roots(node)))["world"];
			Assert.That(node.Callback, Is.SameAs(originalCallback));
			Assert.That(node.Callback.GetInvocationList().Length, Is.EqualTo(4));
			Assert.That(restored.Number, Is.EqualTo(31));
			Assert.That(restored.Callback.GetInvocationList().Length, Is.EqualTo(3));
			Assert.That(restored.Callback.GetInvocationList()[0].Target, Is.SameAs(restored));
			restored.Callback();
			Assert.That(restored.Calls, Is.EqualTo(2));
			Assert.That(staticCalls, Is.EqualTo(1));
			Assert.That(node.Calls, Is.Zero);
			Assert.That(presentation.Calls, Is.Zero);
		}

		[TestCase("incompatible-field")]
		[TestCase("unregistered-object")]
		[TestCase("unregistered-callback")]
		public void RejectsIncompatibleOrUnregisteredTrustedFieldProjection(string scenario)
		{
			var registry = new SnapshotTypeRegistry();
			var name = scenario == "unregistered-object" ? nameof(Node.Shared) : nameof(Node.Callback);
			object projected = scenario == "incompatible-field" ? "wrong type" :
				scenario == "unregistered-object" ? new object() : (object)new Action(new PresentationListener().Present);
			registry.RegisterObject(typeof(Node), "test.node", 1,
				new SnapshotField(name, typeof(Node).GetField(name), value => projected));
			registry.RegisterDelegate(typeof(Action), "test.action");
			var codec = new SnapshotGraphCodec(registry);
			Assert.Throws<InvalidDataException>(() => codec.Capture(Roots(new Node(1))));
		}

		sealed class Externals : ISnapshotExternalReferences
		{
			public readonly Dictionary<string, object> Values = new Dictionary<string, object>();
			public int ResolveCalls;
			public bool TryGetKey(object value, out string key)
			{
				key = Values.FirstOrDefault(pair => ReferenceEquals(pair.Value, value)).Key;
				return key != null;
			}
			public object Resolve(string key) { ResolveCalls++; return Values.TryGetValue(key, out var value) ? value : null; }
		}

		[Test]
		public void BindsExternalRootsAndComparerWithoutMutatingThem()
		{
			var registry = Registry();
			registry.RegisterDictionary<string, Node>("lookup");
			var resolver = new Externals();
			resolver.Values.Add("comparer/case-insensitive", StringComparer.OrdinalIgnoreCase);
			var external = new Node(81);
			resolver.Values.Add("resource", external);
			var codec = new SnapshotGraphCodec(registry);
			var roots = Roots(new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase) { ["ABC"] = external });
			roots.Add("external", external);
			var restored = codec.Restore(codec.Capture(roots, resolver), resolver);
			Assert.That(((Dictionary<string, Node>)restored["world"])["abc"], Is.SameAs(external));
			Assert.That(restored["external"], Is.SameAs(external));
			Assert.That(external.Number, Is.EqualTo(81));
		}

		[Test]
		public void RejectsUnregisteredObjectsCallbacksAndCustomComparers()
		{
			var registry = Registry();
			registry.RegisterDictionary<string, int>("lookup");
			var codec = new SnapshotGraphCodec(registry);
			Assert.Throws<InvalidDataException>(() => codec.Capture(Roots(new object())));
			Assert.Throws<InvalidDataException>(() => codec.Capture(Roots(new Action(() => { }))));
			Assert.Throws<InvalidDataException>(() => codec.Capture(Roots(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase))));
		}

		[TestCase("missing-type")]
		[TestCase("schema")]
		[TestCase("unknown-field")]
		[TestCase("missing-field")]
		[TestCase("duplicate-field")]
		[TestCase("invalid-reference")]
		[TestCase("duplicate-id")]
		[TestCase("wrong-scalar")]
		[TestCase("unreachable")]
		public void RejectsMalformedGraphsBeforeExternalResolution(string mutation)
		{
			var codec = new SnapshotGraphCodec(Registry());
			var node = new Node(9);
			node.Next = node;
			var bytes = Modify(codec.Capture(Roots(node)), json =>
			{
				var record = json["objects"][0].AsObject();
				var fields = record["fields"].AsArray();
				switch (mutation)
				{
					case "missing-type": record["type"] = "unknown"; break;
					case "schema": record["schema"] = 2; break;
					case "unknown-field": fields[0]["name"] = "unknown"; break;
					case "missing-field": fields.RemoveAt(0); break;
					case "duplicate-field": fields.Add(JsonNode.Parse(fields[0].ToJsonString())); break;
					case "invalid-reference": fields[1]["value"]["id"] = 999; break;
					case "duplicate-id": json["objects"].AsArray().Add(JsonNode.Parse(record.ToJsonString())); break;
					case "wrong-scalar": fields[0]["value"]["type"] = "string"; break;
					case "unreachable": json["roots"][0]["value"] = new JsonObject { ["kind"] = "null" }; break;
				}
			});
			var resolver = new Externals();
			Assert.Throws<InvalidDataException>(() => codec.Restore(bytes, resolver));
			Assert.That(resolver.ResolveCalls, Is.Zero);
		}

		[Test]
		public void RejectsDuplicateJsonPropertiesAndUnknownCallbacks()
		{
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(new Action(StaticCallback)));
			Assert.Throws<InvalidDataException>(() => codec.Restore(Encoding.UTF8.GetBytes(SnapshotWireTestFormat.Parse(bytes).ToJsonString().Replace("\"version\":1", "\"version\":1,\"version\":1"))));
			Assert.Throws<InvalidDataException>(() => codec.Restore(Modify(bytes, json => json["objects"][0]["invocations"][0]["callback"] = "unknown")));
		}

		[Test]
		public void AppliesOnlyRegisteredSchemaMigrationsAndChecksTheirOutput()
		{
			var old = new SnapshotTypeRegistry();
			old.RegisterObject(typeof(Node), "test.node", 1, new SnapshotField("old-number", Field(typeof(Node), "Number").Field));
			var bytes = new SnapshotGraphCodec(old).Capture(Roots(new Node(42)));
			var current = new SnapshotTypeRegistry();
			current.RegisterObject(typeof(Node), "test.node", 2, Field(typeof(Node), "Number"));
			current.AddMigration("test.node", 1, json => json["fields"][0]["name"] = "Number");
			var restored = (Node)new SnapshotGraphCodec(current).Restore(bytes)["world"];
			Assert.That(restored.Number, Is.EqualTo(42));
			var invalid = new SnapshotTypeRegistry();
			invalid.RegisterObject(typeof(Node), "test.node", 2, Field(typeof(Node), "Number"));
			invalid.AddMigration("test.node", 1, json => json["fields"][0]["name"] = "wrong");
			Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(invalid).Restore(bytes));
		}

		[Test]
		public void BoundsCaptureAndRestoreBeforeArrayAllocation()
		{
			var allocations = 0;
			var registry = Registry();
			registry.RegisterArray(typeof(int[]), "ints", 1, (lengths, lower) => { allocations++; return new int[lengths[0]]; });
			var codec = new SnapshotGraphCodec(registry, new SnapshotLimits { MaxCollectionItems = 4, MaxTotalItems = 4 });
			Assert.Throws<InvalidDataException>(() => codec.Capture(Roots(new int[5])));
			var bytes = codec.Capture(Roots(new int[2]));
			Assert.Throws<InvalidDataException>(() => codec.Restore(Modify(bytes, json => json["objects"][0]["lengths"][0] = int.MaxValue)));
			Assert.That(allocations, Is.Zero);
		}

		[Test]
		public void DefaultLimitsRestoreLargeWorldEventSubscriptions()
		{
			Action callbacks = null;
			for (var index = 0; index < 2048; index++)
				callbacks += StaticCallback;
			var codec = new SnapshotGraphCodec(Registry());
			var restored = (Action)codec.Restore(codec.Capture(Roots(callbacks)))["world"];
			Assert.That(restored.GetInvocationList(), Has.Length.EqualTo(2048));
			staticCalls = 0;
			restored();
			Assert.That(staticCalls, Is.EqualTo(2048));
		}

		[Test]
		public void BoundsStringsNodesDepthInvocationListsAndMigrationGrowth()
		{
			var registry = Registry();
			Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(registry, new SnapshotLimits { MaxStringBytes = 16 }).Capture(Roots(new string('x', 17))));
			var node = new Node(1) { Next = new Node(2) };
			Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(registry, new SnapshotLimits { MaxObjects = 1 }).Capture(Roots(node)));
			Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(registry, new SnapshotLimits { MaxDepth = 1 }).Capture(Roots(node)));
			Action callbacks = StaticCallback;
			callbacks += StaticCallback;
			Assert.Throws<InvalidDataException>(() => new SnapshotGraphCodec(registry, new SnapshotLimits { MaxInvocations = 1 }).Capture(Roots(callbacks)));
		}


		struct Counter
		{
			public int Count;
			public Action Callback;
			public void Increment() { Count++; }
		}

		sealed class CounterContainer
		{
			public Counter Counter;
		}

		[Test]
		public void PreservesBoxedStructIdentityAndItsOwnDelegateCycle()
		{
			var registry = Registry();
			registry.RegisterStruct(typeof(Counter), "counter", 1, Fields(typeof(Counter)));
			registry.RegisterCallback("counter.increment", typeof(Counter).GetMethod(nameof(Counter.Increment)));
			object original = new Counter();
			var callback = (Action)Delegate.CreateDelegate(typeof(Action), original, typeof(Counter).GetMethod(nameof(Counter.Increment)));
			typeof(Counter).GetField(nameof(Counter.Callback)).SetValue(original, callback);
			var roots = Roots(original);
			roots.Add("same", original);
			var codec = new SnapshotGraphCodec(registry);
			var restored = codec.Restore(codec.Capture(roots));
			Assert.That(restored["same"], Is.SameAs(restored["world"]));
			var counter = (Counter)restored["world"];
			Assert.That(counter.Callback.Target, Is.SameAs(restored["world"]));
			counter.Callback();
			Assert.That(((Counter)restored["world"]).Count, Is.EqualTo(1));
			Assert.That(((Counter)original).Count, Is.Zero);
		}

		[Test]
		public void RejectsInlineStructDelegateTargetsBeforeExternalResolution()
		{
			var registry = Registry();
			registry.RegisterStruct(typeof(Counter), "counter", 1, Fields(typeof(Counter)));
			registry.RegisterCallback("counter.increment", typeof(Counter).GetMethod(nameof(Counter.Increment)));
			object counter = new Counter();
			var callback = (Action)Delegate.CreateDelegate(typeof(Action), counter, typeof(Counter).GetMethod(nameof(Counter.Increment)));
			typeof(Counter).GetField(nameof(Counter.Callback)).SetValue(counter, callback);
			var resource = new Node(81);
			var resolver = new Externals();
			resolver.Values.Add("resource", resource);
			var roots = Roots(counter);
			roots.Add("external", resource);
			var codec = new SnapshotGraphCodec(registry);
			var bytes = Modify(codec.Capture(roots, resolver), json =>
			{
				var objects = json["objects"].AsArray();
				var boxed = objects.Single(node => node["type"].GetValue<string>() == "counter");
				var action = objects.Single(node => node["type"].GetValue<string>() == "test.action");
				var target = JsonNode.Parse(boxed.ToJsonString()).AsObject();
				target.Remove("id");
				target["kind"] = "struct";
				action["invocations"][0]["target"] = target;
			});
			Assert.Throws<InvalidDataException>(() => codec.Restore(bytes, resolver));
			Assert.That(resolver.ResolveCalls, Is.Zero);
		}

		[Test]
		public void RejectsBoxedStructReferencesInValueFieldsBeforeAllocation()
		{
			var allocations = 0;
			var registry = Registry();
			registry.RegisterStruct(typeof(Counter), "counter", 1, Fields(typeof(Counter)));
			registry.RegisterObject(typeof(CounterContainer), "counter-container", 1, Fields(typeof(CounterContainer)));
			registry.RegisterArray(typeof(object[]), "objects", 1, (lengths, lower) => { allocations++; return new object[lengths[0]]; });
			var counter = new Counter { Count = 19 };
			var codec = new SnapshotGraphCodec(registry);
			var bytes = Modify(codec.Capture(Roots(new object[] { new CounterContainer { Counter = counter }, counter })), json =>
			{
				var objects = json["objects"].AsArray();
				var boxed = objects.Single(node => node["type"].GetValue<string>() == "counter");
				var container = objects.Single(node => node["type"].GetValue<string>() == "counter-container");
				container["fields"][0]["value"] = new JsonObject { ["kind"] = "reference", ["id"] = boxed["id"].GetValue<int>() };
			});
			Assert.Throws<InvalidDataException>(() => codec.Restore(bytes));
			Assert.That(allocations, Is.Zero);
		}

		[Test]
		public void RestoresCollectionStateAfterGraphPopulationAndBeforeMembershipChecks()
		{
			var registry = Registry();
			var stateRestored = false;
			var adapter = new SnapshotCollectionAdapter(typeof(List<Node>), new[] { typeof(Node) },
				value => ((List<Node>)value).Count, value => ((List<Node>)value).Select(item => new object[] { item }),
				(count, comparer) => new List<Node>(count), (value, row) => ((List<Node>)value).Add((Node)row[0]),
				populateAfterItems: true, contains: (value, row) => stateRestored && ((List<Node>)value).Contains((Node)row[0]),
				stateType: typeof(int), readState: value => ((List<Node>)value)[0].Number + 100,
				restoreState: (value, state) =>
				{
					Assert.That(((List<Node>)value)[0].Number, Is.EqualTo(19));
					Assert.That(state, Is.EqualTo(119));
					stateRestored = true;
				}, preservesContinuation: true);
			registry.RegisterCollection("stateful-list", 1, adapter);
			var codec = new SnapshotGraphCodec(registry);
			codec.Restore(codec.Capture(Roots(new List<Node> { new Node(19) })));
			Assert.That(stateRestored, Is.True);
			Assert.That(adapter.PreservesContinuation, Is.True);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void RejectsDuplicateDictionaryOrSetEntries(bool set)
		{
			var registry = Registry();
			registry.RegisterDictionary<int, int>("dictionary");
			registry.RegisterHashSet<int>("set");
			var codec = new SnapshotGraphCodec(registry);
			var source = set ? (object)new HashSet<int> { 1, 2 } : new Dictionary<int, int> { [1] = 3, [2] = 4 };
			var bytes = Modify(codec.Capture(Roots(source)), json =>
				json["objects"][0]["items"][1][0] = JsonNode.Parse(json["objects"][0]["items"][0][0].ToJsonString()));
			Assert.Throws<InvalidDataException>(() => codec.Restore(bytes));
		}

		[Test]
		public void RejectsExternalTypeMismatchBeforeCollectionFactoryRuns()
		{
			var allocations = 0;
			var registry = Registry();
			registry.RegisterCollection("nodes", 1, new SnapshotCollectionAdapter(typeof(List<Node>), new[] { typeof(Node) },
				value => ((List<Node>)value).Count, value => ((List<Node>)value).Select(item => new object[] { item }),
				(count, comparer) => { allocations++; return new List<Node>(count); }, (value, row) => ((List<Node>)value).Add((Node)row[0])));
			var resolver = new Externals();
			var resource = new Node(3);
			resolver.Values.Add("resource", resource);
			var codec = new SnapshotGraphCodec(registry);
			var bytes = codec.Capture(Roots(new List<Node> { resource }), resolver);
			resolver.Values["resource"] = "wrong-type";
			Assert.Throws<InvalidDataException>(() => codec.Restore(bytes, resolver));
			Assert.That(allocations, Is.Zero);
		}

		[Test]
		public void RejectsFactoriesThatReturnBoundExternalObjectsBeforePopulation()
		{
			var registry = Registry();
			var live = new List<Node>();
			registry.RegisterCollection("nodes", 1, new SnapshotCollectionAdapter(typeof(List<Node>), new[] { typeof(Node) },
				value => ((List<Node>)value).Count, value => ((List<Node>)value).Select(item => new object[] { item }),
				(count, comparer) => live, (value, row) => ((List<Node>)value).Add((Node)row[0])));
			var resolver = new Externals();
			resolver.Values.Add("live", live);
			var codec = new SnapshotGraphCodec(registry);
			var roots = Roots(new List<Node> { new Node(1) });
			roots.Add("external", live);
			Assert.Throws<InvalidDataException>(() => codec.Restore(codec.Capture(roots, resolver), resolver));
			Assert.That(live.Count, Is.Zero);
		}

		[Test]
		public void RechecksByteAndStringLimitsAfterTrustedMigration()
		{
			var old = new SnapshotTypeRegistry();
			old.RegisterObject(typeof(Node), "node", 1, Field(typeof(Node), "Number"));
			var bytes = new SnapshotGraphCodec(old).Capture(Roots(new Node(1)));
			var registry = new SnapshotTypeRegistry();
			registry.RegisterObject(typeof(Node), "node", 2, Field(typeof(Node), "Number"));
			registry.AddMigration("node", 1, json => json["unbounded"] = new string('x', 10000));
			var codec = new SnapshotGraphCodec(registry, new SnapshotLimits { MaxBytes = 2000, MaxStringBytes = 1000 });
			Assert.Throws<InvalidDataException>(() => codec.Restore(bytes));
		}

		[Test]
		public void RejectsNegativeAndExtremeAllocationLimits()
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotGraphCodec(Registry(), new SnapshotLimits { MaxObjects = -1 }));
			Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotGraphCodec(Registry(), new SnapshotLimits { MaxObjects = int.MaxValue }));
			Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotGraphCodec(Registry(), new SnapshotLimits { MaxDepth = int.MaxValue }));
			Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotGraphCodec(Registry(), new SnapshotLimits { MaxJsonTokens = 192000001 }));
			Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotGraphCodec(Registry(), new SnapshotLimits { MaxValues = 32000001 }));
			Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotGraphCodec(Registry(), new SnapshotLimits { MaxTotalItems = 16000001 }));
		}

		[Test]
		public void RejectsCallbackSignatureMismatchDuringPreflight()
		{
			var registry = Registry();
			registry.RegisterDelegate(typeof(Func<int>), "int-function");
			var codec = new SnapshotGraphCodec(registry);
			var bytes = Modify(codec.Capture(Roots(new Action(StaticCallback))), json => json["objects"][0]["type"] = "int-function");
			Assert.Throws<InvalidDataException>(() => codec.Restore(bytes));
		}

		[Test]
		public void ValidatorFailureDoesNotMutateOriginalOrExternalResources()
		{
			var original = new Node(4);
			var codec = new SnapshotGraphCodec(Registry());
			var bytes = codec.Capture(Roots(original));
			Assert.Throws<InvalidOperationException>(() => codec.Restore(bytes, validate: roots =>
			{
				Assert.That(roots["world"], Is.Not.SameAs(original));
				throw new InvalidOperationException("Rejected checkpoint");
			}));
			Assert.That(original.Number, Is.EqualTo(4));
			Assert.That(original.Next, Is.Null);
		}
	}
}
