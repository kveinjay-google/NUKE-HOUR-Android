using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Test
{
	[TestFixture]
	public class DiagnosticLogExporterTest
	{
		[Test]
		public void IncludesBothSessionLogsEvenWithMoreThanTwentyFiveNewerFiles()
		{
			var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
			try
			{
				var logs = Enumerable.Range(0, 26).Select(i => "debug-" + i + ".log")
					.Concat(new[] { "ios-session.log", "ios-session-previous.log" }).Select(name => Path.Combine(root, name)).ToArray();
				foreach (var file in logs)
				{
					File.WriteAllText(file, "evidence");
					if (file.Contains("ios-session"))
						File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-1));
				}

				using var output = new MemoryStream();
				using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
					DiagnosticLogExporter.Export(zip, root, logs);
				output.Position = 0;
				using var result = new ZipArchive(output, ZipArchiveMode.Read);
				Assert.That(result.GetEntry("ios-session.log"), Is.Not.Null);
				Assert.That(result.GetEntry("ios-session-previous.log"), Is.Not.Null);
				Assert.That(result.Entries.Count, Is.EqualTo(26));
			}
			finally { Directory.Delete(root, true); }
		}

		[Test]
		public void KeepsLargeSyncReportHeaderAndReportsTruncation()
		{
			var root = Path.Combine(Path.GetTempPath(), "sync-export-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(root);
			try
			{
				var sync = Path.Combine(root, "syncreport-game.log");
				File.WriteAllText(sync, "GAME-UID\n" + new string('s', 2 * 1024 * 1024));
				var log = Path.Combine(root, "debug.log");
				File.WriteAllText(log, new string('d', 2 * 1024 * 1024));
				using (var stream = new MemoryStream())
				{
					using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
						DiagnosticLogExporter.Export(zip, root, new[] { log, sync });
					stream.Position = 0;
					using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
					{
						Assert.That(zip.Entries[0].Name, Is.EqualTo("syncreport-game.log"));
						using (var reader = new StreamReader(zip.Entries[0].Open()))
							Assert.That(reader.ReadLine(), Is.EqualTo("GAME-UID"));
						Assert.That(zip.GetEntry("debug.log").Length, Is.EqualTo(1024 * 1024));
						using (var reader = new StreamReader(zip.GetEntry("log-export-index.txt").Open()))
						{
							var index = reader.ReadToEnd();
							Assert.That(index, Does.Contain("offset=0, truncated=False"));
							Assert.That(index, Does.Contain("offset=1048576, truncated=True"));
						}
					}
				}
			}
			finally { Directory.Delete(root, true); }
		}
	}
}
