using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public class ObjectCreatorOptionalArgumentsTest
	{
		public enum Mode { Local, Online }
		public sealed class Sample
		{
			public readonly Mode InitialMode;
			public readonly string Label;
			public readonly int Count;
			public Sample(string required, Mode initialMode = Mode.Local, string label = null, int count = 7)
			{ InitialMode = initialMode; Label = label; Count = count; }
		}
		static ConstructorInfo Constructor => typeof(Sample).GetConstructors()[0];
		static ObjectCreator Creator => (ObjectCreator)FormatterServices.GetUninitializedObject(typeof(ObjectCreator));

		[Test]
		public void MissingOptionalArgumentsUseDefaultsWithoutMutatingCaller()
		{
			var args = new Dictionary<string, object> { ["required"] = "ok" };
			var result = (Sample)Creator.CreateUsingArgs(Constructor, args);
			Assert.That(result.InitialMode, Is.EqualTo(Mode.Local));
			Assert.That(result.Label, Is.Null);
			Assert.That(result.Count, Is.EqualTo(7));
			Assert.That(args.Count, Is.EqualTo(1));
		}

		[Test]
		public void ExplicitOnlineModeAndNullArePreserved()
		{
			var args = new Dictionary<string, object> { ["required"] = null, ["initialMode"] = Mode.Online, ["label"] = null, ["count"] = 0 };
			var result = (Sample)Creator.CreateUsingArgs(Constructor, args);
			Assert.That(result.InitialMode, Is.EqualTo(Mode.Online));
			Assert.That(result.Label, Is.Null);
			Assert.That(result.Count, Is.Zero);
		}

		[Test]
		public void GeneratedAotFactoryReceivesBoxedDefaults()
		{
			var original = new Dictionary<string, object> { ["required"] = "ok" };
			var complete = typeof(ObjectCreator).GetMethod("CompleteOptionalArguments", BindingFlags.Static | BindingFlags.NonPublic);
			var args = (Dictionary<string, object>)complete.Invoke(null, new object[] { Constructor, original });
			GeneratedAotObjectRegistry.RegisterWithArgs(typeof(Sample), values => new Sample(
				(string)values["required"], (Mode)values["initialMode"], (string)values["label"], (int)values["count"]));
			Assert.That(GeneratedAotObjectRegistry.TryCreateWithArgs(typeof(Sample), args, out var value), Is.True);
			Assert.That(((Sample)value).InitialMode, Is.EqualTo(Mode.Local));
			Assert.That(((Sample)value).Count, Is.EqualTo(7));
			Assert.That(original.ContainsKey("initialMode"), Is.False);
		}

		[Test]
		public void RealMultiplayerConstructorDefaultIsLocal()
		{
			var ctor = typeof(OpenRA.Mods.Common.Widgets.Logic.MultiplayerLogic).GetConstructors()[0];
			var args = new Dictionary<string, object>();
			foreach (var parameter in ctor.GetParameters())
				if (parameter.Name != "initialMode") args.Add(parameter.Name, null);
			var complete = typeof(ObjectCreator).GetMethod("CompleteOptionalArguments", BindingFlags.Static | BindingFlags.NonPublic);
			var normalized = (Dictionary<string, object>)complete.Invoke(null, new object[] { ctor, args });
			Assert.That(normalized["initialMode"], Is.EqualTo(OpenRA.Mods.Common.Widgets.Logic.MultiplayerServerMode.Local));
		}

		[Test]
		public void MissingRequiredArgumentsRemainAnError()
		{
			Assert.Throws<InvalidOperationException>(() => Creator.CreateUsingArgs(Constructor, new Dictionary<string, object>()));
		}
	}
}
