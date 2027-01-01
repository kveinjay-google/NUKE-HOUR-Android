using System;
using System.IO;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using OpenRA.FileSystem;
using OpenRA.GameRules;
using OpenRA.Mods.Common.AudioLoaders;
using OpenRA.Primitives;

namespace OpenRA.Test
{
	[TestFixture]
	[NonParallelizable]
	public class StreamingMusicIntegrationTest
	{
		[TestCase(1, 8)]
		[TestCase(2, 8)]
		[TestCase(1, 16)]
		[TestCase(2, 16)]
		public void OpenAlStreamingStartsWithOneSilentPcmFrame(int channels, int bits)
		{
			var type = typeof(OpenRA.Platforms.Default.DummySoundEngine).Assembly
				.GetType("OpenRA.Platforms.Default.OpenAlAsyncLoadSound", true);
			var method = type.GetMethod("SilentFrame", BindingFlags.Static | BindingFlags.NonPublic);
			Assert.That(method, Is.Not.Null);
			var data = (byte[])method.Invoke(null, new object[] { channels, bits });
			Assert.That(data.Length, Is.EqualTo(channels * bits / 8));
			Assert.That(data, Is.All.EqualTo((byte)(bits == 8 ? 128 : 0)));
		}

		sealed class Files : IReadOnlyFileSystem
		{
			readonly byte[] wav;
			public bool Closed;
			public Files(byte[] wav) { this.wav = wav; }
			public Stream Open(string filename)
			{
				if (Closed) throw new ObjectDisposedException(nameof(Files));
				return new MemoryStream(wav, false);
			}
			public bool TryOpen(string filename, out Stream stream) { stream = Open(filename); return true; }
			public bool Exists(string filename) => true;
			public bool IsExternalFile(string filename) => false;
			public bool TryGetPackageContaining(string path, out IReadOnlyPackage package, out string filename)
			{ package = null; filename = null; return false; }
		}

		sealed class PlatformStub : IPlatform
		{
			readonly ISoundEngine engine;
			public PlatformStub(ISoundEngine engine) { this.engine = engine; }
			public ISoundEngine CreateSound(string device) => engine;
			public IPlatformWindow CreateWindow(Size size, WindowMode mode, float scale, int vertex, int index, int display, GLProfile profile) => throw new NotSupportedException();
			public IHapticEngine CreateHaptics() => throw new NotSupportedException();
			public IFont CreateFont(byte[] data) => throw new NotSupportedException();
		}

		class LegacyEngine : ISoundEngine
		{
			public int LegacyCalls;
			public byte[] LegacyPcm;
			public Handle Last;
			public bool Looped;
			public bool Dummy => false;
			public float Volume { get; set; }
			public SoundDevice[] AvailableDevices() => Array.Empty<SoundDevice>();
			public ISoundSource AddSoundSourceFromMemory(byte[] data, int channels, int bits, int rate) => null;
			public ISound Play2D(ISoundSource source, bool loop, bool relative, WPos pos, float volume, bool attenuate) => null;
			public ISound Play2DStream(Stream stream, int channels, int bits, int rate, bool loop, bool relative, WPos pos, float volume)
			{
				LegacyCalls++;
				Looped = loop;
				LegacyPcm = stream.ReadAllBytes();
				return Last = new Handle();
			}
			public void PauseSound(ISound sound, bool paused) { }
			public void StopSound(ISound sound) { }
			public void SetAllSoundsPaused(bool paused) { }
			public void StopAllSounds() { }
			public void SetListenerPosition(WPos position) { }
			public void SetSoundVolume(float volume, ISound music, ISound video) { }
			public void SetSoundLooping(bool looping, ISound sound) { }
			public void SetSoundPosition(ISound sound, WPos position) { }
			public void Dispose() { }
		}

		sealed class StreamingEngine : LegacyEngine, IStreamingSoundEngine
		{
			public Func<Stream> Open;
			public ISound Play2DStream(Func<Stream> open, int channels, int bits, int rate, bool loop, bool relative, WPos pos, float volume)
			{ Open = open; return new Handle(); }
		}

		sealed class Handle : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0;
			public bool Complete { get; set; }
			public void SetPosition(WPos position) { }
		}

		static byte[] Wav(byte[] pcm, bool adpcm = false)
		{
			using var output = new MemoryStream();
			using var writer = new BinaryWriter(output);
			writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + pcm.Length + (adpcm ? 12 : 0));
			writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
			writer.Write((short)(adpcm ? 17 : 1)); writer.Write((short)1); writer.Write(48000); writer.Write(96000);
			writer.Write((short)(adpcm ? 8 : 2)); writer.Write((short)(adpcm ? 4 : 16));
			if (adpcm)
			{
				writer.Write(System.Text.Encoding.ASCII.GetBytes("fact")); writer.Write(4); writer.Write(9);
			}
			writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(pcm.Length); writer.Write(pcm);
			return output.ToArray();
		}

		static MusicInfo Music()
		{
			var music = new MusicInfo("test", new MiniYaml("Synthetic", new[] { new MiniYamlNode("Extension", "wav") }));
			typeof(MusicInfo).GetProperty("Exists").SetValue(music, true);
			return music;
		}

		[TestCase("stop")]
		[TestCase("world-dispose")]
		[TestCase("reinitialize")]
		[TestCase("dispose")]
		[TestCase("replace")]
		[TestCase("finish")]
		public void MusicCompletionDoesNotKeepAnInactivePlaylist(string transition)
		{
			var oldSettings = Game.Settings;
			var engine = new LegacyEngine();
			var files = new Files(Wav(new byte[] { 0, 64 }));
			var loaders = new ISoundLoader[] { new WavLoader() };
			var callback = typeof(Sound).GetField("onMusicComplete", BindingFlags.Instance | BindingFlags.NonPublic);
			Sound sound = null;
			try
			{
				Game.Settings = new Settings(null, new Arguments());
				Log.AddChannel("sound", null);
				sound = new Sound(new PlatformStub(engine), new SoundSettings());
				sound.Initialize(loaders, files);
				var calls = 0;
				sound.PlayMusicThen(Music(), () => calls++);
				Assert.That(callback.GetValue(sound), Is.Not.Null);
				switch (transition)
				{
					case "stop": sound.StopMusic(); break;
					case "world-dispose": sound.StopAudio(); break;
					case "reinitialize": sound.Initialize(loaders, files); break;
					case "dispose": sound.Dispose(); break;
					case "replace":
						sound.PlayMusic(Music());
						engine.Last.Complete = true;
						sound.Tick();
						break;
					case "finish":
						engine.Last.Complete = true;
						sound.Tick();
						sound.Tick();
						break;
				}

				Assert.That(callback.GetValue(sound), Is.Null);
				Assert.That(sound.CurrentMusic, Is.Null);
				Assert.That(sound.MusicPlaying, Is.False);
				Assert.That(calls, Is.EqualTo(transition == "finish" ? 1 : 0));
			}
			finally
			{
				if (transition != "dispose")
					sound?.Dispose();
				Game.Settings = oldSettings;
			}
		}

		[Test]
		public void CompletionCanStartAnotherSongAndPauseRetainsItsCallback()
		{
			var oldSettings = Game.Settings;
			var engine = new LegacyEngine();
			try
			{
				Game.Settings = new Settings(null, new Arguments());
				Log.AddChannel("sound", null);
				using var sound = new Sound(new PlatformStub(engine), new SoundSettings());
				sound.Initialize(new ISoundLoader[] { new WavLoader() }, new Files(Wav(new byte[] { 0, 64 })));
				sound.PlayMusic(Music());
				engine.Last.Complete = true;
				Assert.DoesNotThrow(sound.Tick);
				var first = Music();
				var second = Music();
				var calls = 0;
				sound.PlayMusicThen(first, () => Assert.Fail("Obsolete callback"));
				sound.PlayMusicThen(first, () =>
				{
					calls++;
					sound.PlayMusicThen(second, () => calls++);
				});
				sound.PauseMusic();
				engine.Last.Complete = true;
				sound.Tick();
				Assert.That(calls, Is.Zero);
				sound.PlayMusic();
				sound.Tick();
				Assert.That(calls, Is.EqualTo(1));
				Assert.That(sound.CurrentMusic, Is.SameAs(second));
				engine.Last.Complete = true;
				sound.Tick();
				Assert.That(calls, Is.EqualTo(2));
				Assert.That(sound.MusicPlaying, Is.False);
				sound.PlayMusic(first);
				engine.Last.Complete = true;
				Assert.DoesNotThrow(sound.Tick);
				Assert.That(calls, Is.EqualTo(2));
			}
			finally { Game.Settings = oldSettings; }
		}

		[TestCase(false)]
		[TestCase(true)]
		public void StreamingMusicUsesIndependentDecoderFactoriesAfterOriginalLoadScopeCloses(bool adpcm)
		{
			var oldSettings = Game.Settings;
			var engine = new StreamingEngine();
			var pcm = adpcm ? new byte[] { 0, 64, 0, 64, 0, 64, 0, 64, 0, 64, 0, 64, 0, 64, 0, 64, 0, 64 } : new byte[] { 0, 64, 0, 192 };
			var files = new Files(Wav(adpcm ? new byte[] { 0, 64, 0, 0, 0, 0, 0, 0 } : pcm, adpcm));
			try
			{
				Game.Settings = new Settings(null, new Arguments());
				Log.AddChannel("sound", null);
				using var sound = new Sound(new PlatformStub(engine), new SoundSettings());
				sound.Initialize(new ISoundLoader[] { new WavLoader() }, files);
				sound.PlayMusic(Music(), true);
				Assert.That(engine.Open, Is.Not.Null);
				Assert.That(engine.LegacyCalls, Is.Zero, "iOS music must bypass whole-recording preload.");
				Assert.That(sound.MusicPlaying, Is.True);
				files.Closed = true;
				using var first = engine.Open();
				using var second = engine.Open();
				Assert.That(first.ReadByte(), Is.Zero);
				Assert.That(second.ReadAllBytes(), Is.EqualTo(pcm));
				Assert.That(first.ReadByte(), Is.EqualTo(64), "Reopening must not share a cursor.");
			}
			finally { Game.Settings = oldSettings; }
		}

		[TestCase(false, false, false)]
		[TestCase(true, false, false)]
		[TestCase(false, true, false)]
		[TestCase(true, true, false)]
		[TestCase(false, true, true)]
		[TestCase(true, true, true)]
		public void MusicFallsBackFromInvalidModOverrideButPreservesValidOverride(bool validOverride, bool streaming, bool throughMap)
		{
			var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
			var baseline = Path.Combine(root, "base");
			var mod = Path.Combine(root, "mod");
			Directory.CreateDirectory(baseline); Directory.CreateDirectory(mod);
			var oldSettings = Game.Settings;
			LegacyEngine engine = streaming ? new StreamingEngine() : new LegacyEngine();
			try
			{
				File.WriteAllBytes(Path.Combine(baseline, "test.wav"), Wav(new byte[] { 1, 2 }));
				File.WriteAllBytes(Path.Combine(mod, "test.wav"), validOverride ? Wav(new byte[] { 3, 4 }) : new byte[16]);
				var fs = new OpenRA.FileSystem.FileSystem("test", new System.Collections.Generic.Dictionary<string, Manifest>(), Array.Empty<IPackageLoader>());
				fs.Mount(new Folder(baseline)); fs.Mount(new Folder(mod));
				try
				{
					Game.Settings = new Settings(null, new Arguments()); Log.AddChannel("sound", null);
					using var sound = new Sound(new PlatformStub(engine), new SoundSettings());
					// Isolate Map's production filesystem delegation from terrain/rules setup.
					IReadOnlyFileSystem source = fs;
					if (throughMap)
					{
						source = MapFiles(fs, new Folder(root));
					}
					sound.Initialize(new ISoundLoader[] { new WavLoader() }, source);
					sound.PlayMusic(Music());
					Assert.That(sound.MusicPlaying, Is.True);
					using var decoded = (engine as StreamingEngine)?.Open();
					Assert.That(decoded != null ? decoded.ReadAllBytes() : engine.LegacyPcm, Is.EqualTo(validOverride ? new byte[] { 3, 4 } : new byte[] { 1, 2 }));
				}
				finally { fs.UnmountAll(); }
			}
			finally { Game.Settings = oldSettings; Directory.Delete(root, true); }
		}

		static Map MapFiles(OpenRA.FileSystem.FileSystem fs, IReadOnlyPackage package)
		{
			// Exercise the real Map resource methods without unrelated terrain initialization.
			var modData = (ModData)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ModData));
			modData.ModFiles = fs;
			var map = (Map)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Map));
			typeof(Map).GetField("modData", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(map, modData);
			typeof(Map).GetProperty("Package").SetValue(map, package);
			return map;
		}

		[TestCase(false)]
		[TestCase(true)]
		public void DeviceImportedModOverrideRecoversFromRetailArchiveWhenProvided(bool throughMap)
		{
			var baseline = Environment.GetEnvironmentVariable("NUKEHOUR_AUDIO_ARCHIVE");
			var mod = Environment.GetEnvironmentVariable("NUKEHOUR_MOD_AUDIO_ARCHIVE");
			if (string.IsNullOrEmpty(baseline) || string.IsNullOrEmpty(mod)) Assert.Ignore("Optional device archives not supplied.");
			var fs = new OpenRA.FileSystem.FileSystem("test", new System.Collections.Generic.Dictionary<string, Manifest>(), Array.Empty<IPackageLoader>());
			var oldSettings = Game.Settings;
			try
			{
				fs.Mount(new OpenRA.Mods.Cnc.FileSystem.MixLoader.MixFile(File.OpenRead(baseline), baseline, new[] { "blowitup.wav" }));
				fs.Mount(new OpenRA.Mods.Cnc.FileSystem.MixLoader.MixFile(File.OpenRead(mod), mod, new[] { "blowitup.wav" }));
				Game.Settings = new Settings(null, new Arguments()); Log.AddChannel("sound", null);
				using var sound = new Sound(new PlatformStub(new LegacyEngine()), new SoundSettings());
				sound.Initialize(new ISoundLoader[] { new WavLoader() }, throughMap ? MapFiles(fs, new Folder(Path.GetDirectoryName(baseline))) : fs);
				var song = new MusicInfo("blowitup", new MiniYaml("Music", new[] { new MiniYamlNode("Extension", "wav") }));
				typeof(MusicInfo).GetProperty("Exists").SetValue(song, true);
				sound.PlayMusic(song);
				Assert.That(sound.MusicPlaying, Is.True);
			}
			finally { Game.Settings = oldSettings; fs.UnmountAll(); }
		}

		[Test]
		public void DeviceImportedMusicArchiveDecodesWhenProvided()
		{
			var path = Environment.GetEnvironmentVariable("NUKEHOUR_AUDIO_ARCHIVE");
			if (string.IsNullOrEmpty(path)) Assert.Ignore("Optional device-import archive not supplied.");
			using var file = File.OpenRead(path);
			using var reader = new BinaryReader(file, System.Text.Encoding.ASCII, true);
			var count = reader.ReadUInt16(); reader.ReadUInt32();
			var entries = new (uint Offset, uint Length)[count];
			for (var i = 0; i < count; i++) { reader.ReadUInt32(); entries[i] = (reader.ReadUInt32(), reader.ReadUInt32()); }
			var start = file.Position;
			foreach (var entry in entries)
			{
				using var segment = SegmentStream.CreateWithoutOwningStream(file, start + entry.Offset, checked((int)entry.Length));
				Assert.That(OpenRA.Mods.Common.FileFormats.WavReader.LoadSound(segment, out var open, out _, out _, out _, out _), Is.True);
				using var decoded = open();
				Assert.That(decoded.ReadByte(), Is.GreaterThanOrEqualTo(0));
			}
		}

		[TestCase(false)]
		[TestCase(true)]
		public void PlaylistSkipsInvalidImportedTrackAndStopsAfterBoundedAttempts(bool allInvalid)
		{
			var oldSettings = Game.Settings;
			var oldSound = Game.Sound;
			try
			{
				Game.Settings = new Settings(null, new Arguments());
				Log.AddChannel("sound", null);
				using var sound = new Sound(new PlatformStub(new LegacyEngine()), new SoundSettings());
				Game.Sound = sound;
				sound.Initialize(new ISoundLoader[] { new WavLoader() }, new TrackFiles(allInvalid));
				var bad = Music();
				var good = new MusicInfo("good", new MiniYaml("Good", new[] { new MiniYamlNode("Extension", "wav") }));
				typeof(MusicInfo).GetProperty("Exists").SetValue(good, true);
				var type = typeof(OpenRA.Mods.Common.Traits.MusicPlaylist);
				var list = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
				void Set(string name, object value) => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(list, value);
				Set("info", new OpenRA.Mods.Common.Traits.MusicPlaylistInfo());
				Set("playlist", new[] { bad, good });
				Set("random", new[] { bad, good });
				Set("currentSong", bad);
				type.GetField("IsMusicAvailable").SetValue(list, true);
				type.GetMethod("Play", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null).Invoke(list, null);
				Assert.That(sound.MusicPlaying, Is.EqualTo(!allInvalid));
				if (!allInvalid) Assert.That(sound.CurrentMusic, Is.SameAs(good));
			}
			finally { Game.Settings = oldSettings; Game.Sound = oldSound; }
		}

		[TestCase("playing")]
		[TestCase("stopped")]
		[TestCase("muted-background")]
		[TestCase("missing")]
		public void SnapshotRestoresOnlyTheActivePlaylist(string mode)
		{
			var oldSettings = Game.Settings;
			var oldSound = Game.Sound;
			try
			{
				Game.Settings = new Settings(null, new Arguments());
				Game.Settings.Sound.MuteBackgroundMusic = true;
				Log.AddChannel("sound", null);
				var engine = new LegacyEngine();
				using var sound = new Sound(new PlatformStub(engine), new SoundSettings());
				Game.Sound = sound;
				sound.Initialize(new ISoundLoader[] { new WavLoader() }, new Files(Wav(new byte[] { 0, 64 })));
				var track = Music();
				if (mode == "missing")
					typeof(MusicInfo).GetProperty("Exists").SetValue(track, false);

				var info = new OpenRA.Mods.Common.Traits.MusicPlaylistInfo();
				info.GetType().GetField("DisableWorldSounds").SetValue(info, true);
				var type = typeof(OpenRA.Mods.Common.Traits.MusicPlaylist);
				var list = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
				void Set(string name, object value) => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(list, value);
				Set("info", info);
				Set("playlist", new[] { track });
				Set("random", new[] { track });
				Set("currentSong", mode == "stopped" ? null : track);
				type.GetField("IsMusicAvailable").SetValue(list, true);
				type.GetField("AllowMuteBackgroundMusic").SetValue(list, true);
				type.GetProperty("CurrentSongIsBackground").SetValue(list, mode == "muted-background");

				Assert.That(list, Is.InstanceOf<Traits.IGameSaveSnapshotPresentation>());
				var presentation = (Traits.IGameSaveSnapshotPresentation)list;
				presentation.RestoreSnapshotPresentation(null, null);
				Assert.That(sound.DisableWorldSounds, Is.True);
				Assert.That(sound.MusicPlaying, Is.EqualTo(mode == "playing"));
				Assert.That(engine.LegacyCalls, Is.EqualTo(mode == "playing" ? 1 : 0));
				if (mode == "playing")
				{
					Assert.That(sound.CurrentMusic, Is.SameAs(track));
					engine.Last.Complete = true;
					sound.Tick();
					Assert.That(engine.LegacyCalls, Is.EqualTo(2));
					Assert.That(sound.CurrentMusic, Is.SameAs(track));
				}
			}
			finally { Game.Settings = oldSettings; Game.Sound = oldSound; }
		}

		[TestCase("active")]
		[TestCase("consecutive")]
		[TestCase("stopped")]
		[TestCase("paused")]
		[TestCase("foreign")]
		[TestCase("disposed")]
		public void MapThemeResumesOnlyItsActivePlaylist(string mode)
		{
			var oldSettings = Game.Settings;
			var oldSound = Game.Sound;
			try
			{
				Game.Settings = new Settings(null, new Arguments());
				Game.Settings.Sound.Repeat = true;
				Game.Settings.Sound.Shuffle = false;
				Log.AddChannel("sound", null);
				var engine = new LegacyEngine();
				using var sound = new Sound(new PlatformStub(engine), new SoundSettings());
				Game.Sound = sound;
				sound.Initialize(new ISoundLoader[] { new WavLoader() }, new Files(Wav(new byte[] { 0, 64 })));
				var first = Music();
				var next = Music();
				var theme = Music();
				var type = typeof(OpenRA.Mods.Common.Traits.MusicPlaylist);
				var list = (OpenRA.Mods.Common.Traits.MusicPlaylist)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
				type.GetField("playlist", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(list, new[] { first, next });
				type.GetField("IsMusicAvailable").SetValue(list, true);
				list.Play(first);
				if (mode == "foreign")
					sound.PlayMusicThen(Music(), () => Assert.Fail("Unexpected completion from another playlist"));
				if (mode == "paused")
					sound.PauseMusic();
				if (mode == "stopped")
					list.Stop();
				if (mode == "consecutive")
					list.PlayInterlude(Music());

				list.PlayInterlude(theme);
				Assert.That(sound.CurrentMusic, Is.SameAs(theme));
				Assert.That(engine.Looped, Is.False);
				Assert.That(list.CurrentSong(), Is.SameAs(mode == "stopped" ? null : first));
				if (mode == "disposed")
					sound.StopAudio();
				engine.Last.Complete = true;
				sound.Tick();
				if (mode == "active" || mode == "consecutive")
				{
					Assert.That(sound.CurrentMusic, Is.SameAs(next));
					Assert.That(list.CurrentSong(), Is.SameAs(next));
				}
				else
					Assert.That(sound.CurrentMusic, Is.Null);
			}
			finally { Game.Settings = oldSettings; Game.Sound = oldSound; }
		}

		sealed class TrackFiles : IReadOnlyFileSystem
		{
			readonly bool allInvalid;
			public TrackFiles(bool allInvalid) { this.allInvalid = allInvalid; }
			public Stream Open(string filename) => new MemoryStream(!allInvalid && filename == "good.wav" ? Wav(new byte[] { 0, 0 }) : new byte[16]);
			public bool TryOpen(string filename, out Stream stream) { stream = Open(filename); return true; }
			public bool Exists(string filename) => true;
			public bool IsExternalFile(string filename) => false;
			public bool TryGetPackageContaining(string path, out IReadOnlyPackage package, out string filename) { package = null; filename = null; return false; }
		}

		[Test]
		public void EnginesWithoutStreamingCapabilityKeepTheLegacyMusicPath()
		{
			var oldSettings = Game.Settings;
			var engine = new LegacyEngine();
			var pcm = new byte[] { 0, 64, 0, 192 };
			try
			{
				Game.Settings = new Settings(null, new Arguments());
				Log.AddChannel("sound", null);
				using var sound = new Sound(new PlatformStub(engine), new SoundSettings());
				sound.Initialize(new ISoundLoader[] { new WavLoader() }, new Files(Wav(pcm)));
				sound.PlayMusic(Music(), true);
				Assert.That(engine.LegacyCalls, Is.EqualTo(1));
				Assert.That(engine.LegacyPcm, Is.EqualTo(pcm));
			}
			finally { Game.Settings = oldSettings; }
		}

		[Test]
		public void NestedDiskSegmentsReopenTheExactMusicRangeAfterTheArchiveCloses()
		{
			var path = Path.GetTempFileName();
			try
			{
				File.WriteAllBytes(path, new byte[] { 99, 98, 97, 96, 95, 94, 0, 64, 0, 192, 93 });
				Func<Stream> open;
				using (var file = File.OpenRead(path))
				using (var outer = new SegmentStream(file, 4, 6))
				using (var inner = new SegmentStream(outer, 2, 4))
				{
					var before = file.Position;
					open = (Func<Stream>)typeof(Sound).GetMethod("IndependentMusicSource", BindingFlags.Static | BindingFlags.NonPublic)
						.Invoke(null, new object[] { inner });
					Assert.That(file.Position, Is.EqualTo(before), "Disk music setup must not read the entire archive.");
				}

				using var first = open();
				using var second = open();
				Assert.That(first, Is.TypeOf<SegmentStream>());
				Assert.That(first.ReadByte(), Is.Zero);
				Assert.That(second.ReadAllBytes(), Is.EqualTo(new byte[] { 0, 64, 0, 192 }));
				Assert.That(first.ReadByte(), Is.EqualTo(64));
			}
			finally { File.Delete(path); }
		}
	}
}
