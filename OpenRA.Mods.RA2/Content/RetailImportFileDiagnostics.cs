using System;
using System.IO;

namespace OpenRA.Mods.RA2.Content
{
	public static class RetailImportFileDiagnostics
	{
		public static string Check(string path)
		{
			try
			{
				if (path.EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
					return "INCOMPLETE: partial copy; content validation not performed";
				if (RetailMapInstaller.IsUnrelatedZipArchive(path))
					return "SKIPPED: readable non-map ZIP; no map.yaml/map.bin markers. Not extracted or published; other valid game resources can still import. Extract first if this is a game installation archive.";
				var safety = PublicContentSafetyPolicy.ValidateImportFile(path);
				if (safety != ContentSafetyViolation.None)
					return "FAIL: import policy=" + safety;
				if (!RetailArchiveCompatibility.TryValidate(path, out var archiveReason))
					return "FAIL: MIX validation: " + archiveReason;
				if (RetailMapInstaller.IsOpenRaMapPackage(path))
					return RetailMapInstaller.TryValidateOpenRaMapPackage(path, out var mapReason)
						? "PASS: map entries, override policy and multiplayer slots/spawns"
						: "FAIL: map validation: " + mapReason;
				return Path.GetExtension(path).Equals(".mix", StringComparison.OrdinalIgnoreCase)
					? "PASS: readable MIX index and expected archive role; every payload is not decoded"
					: "ACCEPTED: extension and executable-content policy; runtime decoding not checked";
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
			{
				return "READ_ERROR: " + e.GetType().Name + ": " + e.Message;
			}
		}
	}
}
