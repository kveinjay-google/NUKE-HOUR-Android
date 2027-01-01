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
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRA.Activities;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	[NonParallelizable]
	public sealed class TimedTraitDispatchTest
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		static readonly PerformanceCategoryProfiler Profiler = PerformanceCategoryProfiler.Global;
		Settings previousSettings;
		bool previousEnabled;
		World world;
		object dictionary;

		sealed class Probe { }
		sealed class First : Activity { }
		sealed class Next : Activity { }

		sealed class QueueOnIdle : INotifyBecomingIdle
		{
			public readonly Next Followup = new();

			void INotifyBecomingIdle.OnBecomingIdle(Actor self)
			{
				Profiler.Enabled = !Profiler.Enabled;
				self.QueueActivity(Followup);
			}
		}

		[SetUp]
		public void SetUp()
		{
			previousSettings = Game.Settings;
			previousEnabled = Profiler.Enabled;
			Game.Settings = new Settings(null, Arguments.Empty);
			Game.Settings.Debug.LongTickThresholdMs = 60000;
			Profiler.Enabled = false;
			Profiler.Reset();
			world = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
			var field = typeof(World).GetField("TraitDict", Fields);
			dictionary = Activator.CreateInstance(field.FieldType, true);
			field.SetValue(world, dictionary);
		}

		[TearDown]
		public void TearDown()
		{
			Profiler.Reset();
			Profiler.Enabled = previousEnabled;
			Game.Settings = previousSettings;
		}

		Actor Add(uint id)
		{
			var actor = (Actor)RuntimeHelpers.GetUninitializedObject(typeof(Actor));
			typeof(Actor).GetField("ActorID", Fields).SetValue(actor, id);
			typeof(Actor).GetField("Info", Fields).SetValue(actor, new ActorInfo("probe"));
			dictionary.GetType().GetMethod("AddTrait").Invoke(dictionary, new object[] { actor, new Probe() });
			return actor;
		}

		[TestCase(false, false)]
		[TestCase(false, true)]
		[TestCase(true, false)]
		[TestCase(true, true)]
		public void LiveListAndCategoryChangesTakeEffectAtTheNextTrait(bool logging, bool profiling)
		{
			Add(2);
			Add(1);
			Game.Settings.Debug.EnableSimulationPerfLogging = logging;
			Profiler.Enabled = profiling;
			var seen = new List<uint>();
			world.ApplyToActorsWithTraitTimed<Probe>((actor, trait) =>
			{
				seen.Add(actor.ActorID);
				if (actor.ActorID == 1)
					Add(3);

				Profiler.Enabled = !Profiler.Enabled;
			}, "Trait");

			Assert.That(seen, Is.EqualTo(new uint[] { 1, 2, 3 }));
			var calls = Profiler.SnapshotTop(10)
				.Where(e => e.Category == "Trait" && e.Detail == nameof(Probe)).Sum(e => e.CallCount);
			Assert.That(calls, Is.EqualTo(DiagnosticTrace.DetailedSimulationEnabled ? 0 : profiling ? 2 : 1));
		}

		[Test]
		public void DispatchStopsOnAnExceptionAndStartsFreshOnTheNextPass()
		{
			Add(1);
			Add(2);
			Add(3);
			var seen = new List<uint>();
			Assert.Throws<InvalidOperationException>(() => world.ApplyToActorsWithTraitTimed<Probe>((actor, trait) =>
			{
				seen.Add(actor.ActorID);
				if (actor.ActorID == 2)
					throw new InvalidOperationException();
			}, "Trait"));
			Assert.That(seen, Is.EqualTo(new uint[] { 1, 2 }));
			seen.Clear();
			world.ApplyToActorsWithTraitTimed<Probe>((actor, trait) => seen.Add(actor.ActorID), "Trait");
			Assert.That(seen, Is.EqualTo(new uint[] { 1, 2, 3 }));
			Assert.That(Profiler.SnapshotTop(10), Is.Empty);
		}

		[TestCase(false)]
		[TestCase(true)]
		public void IdleCallbackCanChangeProfilingBeforeTheSameTickFollowup(bool profiling)
		{
			var actor = Add(1);
			var idle = new QueueOnIdle();
			typeof(Actor).GetField("created", Fields).SetValue(actor, true);
			typeof(Actor).GetField("becomingIdles", Fields).SetValue(actor, new INotifyBecomingIdle[] { idle });
			Profiler.Enabled = profiling;
			var first = new First();
			actor.QueueActivity(first);
			actor.Tick();

			Assert.That(first.State, Is.EqualTo(ActivityState.Done));
			Assert.That(idle.Followup.State, Is.EqualTo(ActivityState.Done));
			Assert.That(actor.IsIdle, Is.True);
			var entry = Profiler.SnapshotTop(10).Single();
			Assert.That(entry.Category, Is.EqualTo("Actor Activity"));
			Assert.That(entry.Detail, Is.EqualTo(profiling ? nameof(First) : nameof(Next)));
			Assert.That(entry.CallCount, Is.EqualTo(1));
		}
	}
}
