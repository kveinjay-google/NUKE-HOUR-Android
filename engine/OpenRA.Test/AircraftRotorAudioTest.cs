using System.Collections.Generic;
using NUnit.Framework;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class AircraftRotorAudioTest
	{
		sealed class Sound : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0;
			public bool Complete { get; set; }
			public WPos Position;
			public void SetPosition(WPos position) => Position = position;
		}

		[Test]
		public void IntroLoopsDecayAndDisposalHaveSingleOwners()
		{
			var clips = new List<string>(); var sounds = new List<Sound>(); var stops = 0;
			var audio = new AircraftRotorAudio("intro", () => "loop", "decay", (clip, pos) =>
			{
				clips.Add(clip); var sound = new Sound(); sounds.Add(sound); return sound;
			}, sound => stops++);
			audio.Update(true, WPos.Zero);
			audio.Update(true, WPos.Zero);
			Assert.That(clips, Is.EqualTo(new[] { "intro" }));
			sounds[0].Complete = true;
			audio.Update(true, new WPos(10, 20, 30));
			Assert.That(clips, Is.EqualTo(new[] { "intro", "loop" }));
			audio.Update(true, new WPos(20, 30, 40));
			Assert.That(sounds[1].Position, Is.EqualTo(new WPos(20, 30, 40)));
			audio.Update(false, WPos.Zero);
			audio.Update(false, WPos.Zero);
			Assert.That(clips, Is.EqualTo(new[] { "intro", "loop", "decay" }));
			Assert.That(stops, Is.EqualTo(1));
			audio.Update(true, WPos.Zero);
			Assert.That(stops, Is.EqualTo(2), "Restart must stop the previous decay.");
			audio.Dispose(); audio.Dispose();
			Assert.That(stops, Is.EqualTo(3));
			audio.Update(true, WPos.Zero);
			Assert.That(clips.Count, Is.EqualTo(4), "Disposed actors must not start sounds.");
		}

		[Test]
		public void LosingVisibilityStopsWithoutPlayingDecayAtHiddenPosition()
		{
			var clips = new List<string>(); var stops = 0;
			var audio = new AircraftRotorAudio("intro", () => "loop", "decay", (clip, pos) => { clips.Add(clip); return new Sound(); }, sound => stops++);
			audio.Update(true, WPos.Zero);
			audio.Update(true, new WPos(100, 200, 0), false);
			Assert.That(clips, Is.EqualTo(new[] { "intro" }));
			Assert.That(stops, Is.EqualTo(1));
			audio.Update(true, WPos.Zero);
			Assert.That(clips, Is.EqualTo(new[] { "intro", "intro" }));
			audio.Dispose();
		}

		[Test]
		public void MutedOrUnavailableSoundDoesNotRetryEveryRenderFrame()
		{
			var requests = 0;
			var audio = new AircraftRotorAudio("intro", () => "loop", "decay", (clip, pos) => { requests++; return null; }, sound => Assert.Fail());
			for (var i = 0; i < 1000; i++) audio.Update(true, WPos.Zero);
			Assert.That(requests, Is.EqualTo(1));
			audio.Dispose();
		}
	}
}
