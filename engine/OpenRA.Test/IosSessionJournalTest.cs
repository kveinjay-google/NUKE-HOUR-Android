#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.IO;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class IosSessionJournalTest
	{
		[Test]
		public void ShortStuttersSurviveSamplingAndExcludeSuspension()
		{
			var state = new HangDiagnosticsState(4);
			state.Record("logic.sync-hash.enter", 0, 10, 20, 3, "local");
			state.Record("logic.sync-hash.exit", 52, 10, 20, 3, "local");
			state.Record("render.present.enter", 60, 10, 20, 3, "local");
			state.Record("render.present.exit", 144, 10, 20, 3, "local");
			state.Pause();
			state.Resume(100000);
			state.Record("render.prepare.exit", 100500, 10, 20, 3, "local");
			var summary = state.TakePerformanceWindow(100501);
			Assert.That(summary, Does.Contain("syncMaxMs=52"));
			Assert.That(summary, Does.Contain("slowStages=2"));
			Assert.That(summary, Does.Contain("peak=render.present.enter"));
			Assert.That(summary, Does.Contain("peakMs=84"));
			Assert.That(state.TakePerformanceWindow(100502), Does.Contain("slowStages=0"));
			Assert.That(state.TryCreateReport(100503, 8000, 30000, out _), Is.False);
		}

		[Test]
		public void SeparatesSaveWorkAndClearsWindowWhenSwitchingMaps()
		{
			var state = new HangDiagnosticsState(4);
			state.SetMap("map=one");
			state.Record("save.capture.enter", 100, 20, 30, 6, "local");
			state.Record("save.package.enter", 2080, 20, 30, 6, "local");
			state.Record("save.write.enter", 2100, 20, 30, 6, "local");
			state.Record("save.finished", 2250, 20, 30, 6, "local");
			var summary = state.TakePerformanceWindow(2300);
			Assert.That(summary, Does.Contain("peak=save.capture.enter"));
			Assert.That(summary, Does.Contain("peakMs=1980"));
			Assert.That(summary, Does.Contain("slowStages=2"));
			state.SetMap("map=two");
			Assert.That(state.TakePerformanceWindow(3000), Is.Null);
			state.Record("loop.started", 3100, 0, 1, 0, "local");
			Assert.That(state.TakePerformanceWindow(3101), Does.Contain("map=two"));
		}

		[Test]
		public void PreservesResourcesAcrossRelaunchAndDoesNotGuessAtMissingTermination()
		{
			var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
			try
			{
				var path = Path.Combine(root, "ios-session.log");
				var log = new IosSessionJournal(root);
				log.Record("active");
				log.Sample("map=abc", () => "nativeFootprintBytes=42");
				log.Record("background");
				log = new IosSessionJournal(root);
				Assert.That(File.ReadAllText(path), Does.Contain("previous=unknown"));
				log.Sample("map=def", () => throw new IOException());
				log.Record("will-terminate");
				log.Sample("ignored", null);
				log = new IosSessionJournal(root);
				var text = File.ReadAllText(path);
				Assert.That(text, Does.Contain("nativeFootprintBytes=42"));
				Assert.That(text, Does.Contain("event=background"));
				Assert.That(text, Does.Contain("previous=will-terminate"));
				Assert.That(text, Does.Contain("map=def"));
				Assert.That(text, Does.Contain("resources=unavailable"));
				Assert.That(text, Does.Not.Contain("ignored"));
				File.AppendAllText(path, new string('x', 512 * 1024));
				log.Record("active");
				Assert.That(File.Exists(Path.Combine(root, "ios-session-previous.log")), Is.True);
				Assert.That(new FileInfo(path).Length, Is.LessThan(4096));
			}
			finally { Directory.Delete(root, true); }
		}

		[Test]
		public void MissingLogDirectoryDoesNotInterruptTheGame()
		{
			var log = new IosSessionJournal(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
			Assert.DoesNotThrow(() => log.Sample("unavailable", null));
		}
	}
}
