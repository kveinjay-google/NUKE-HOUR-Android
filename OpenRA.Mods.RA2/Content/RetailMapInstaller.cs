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
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using OpenRA.Mods.RA2.UtilityCommands;
using OpenRA.Network;

namespace OpenRA.Mods.RA2.Content
{
	/// <summary>
	/// Converts maps from the player's locally imported retail archives into
	/// OpenRA map packages in writable user storage before MapCache starts.
	/// Retail bytes remain user data and are never added to an application build.
	/// </summary>
	public static class RetailMapInstaller
	{
		const string GeneratedStarterMap = "nukehour-starter-v1.oramap";
		const string LegacyMapConversionVersion = "v7";

		static readonly HashSet<string> MultiplayerArchives = new(StringComparer.OrdinalIgnoreCase)
		{
			"multi.mix", "multimd.mix",
		};

		static readonly HashSet<string> LegacyMapExtensions = new(StringComparer.OrdinalIgnoreCase)
		{
			".map", ".mpr", ".yrm",
		};
		static readonly HashSet<string> OpenRaMapPackageExtensions = new(StringComparer.OrdinalIgnoreCase)
		{
			".oramap", ".zip",
		};

		public static bool IsMultiplayerArchive(string name)
			=> MultiplayerArchives.Contains(LeafName(name));

		public static bool IsOpenRaMapPackage(string path)
			=> OpenRaMapPackageExtensions.Contains(Path.GetExtension(path));

		public static int EnsureInstalled(ModData modData, Action<int, int, string> progress = null)
		{
			if (modData == null)
				throw new ArgumentNullException(nameof(modData));

			var destinationRoot = Path.Combine(
				Platform.SupportDir, "maps", modData.Manifest.Id, "nukehour-storage-v1");
			var failureRoot = Path.Combine(
				Platform.SupportDir, "Cache", modData.Manifest.Id + "-retail-map-v1");
			Directory.CreateDirectory(destinationRoot);
			Directory.CreateDirectory(failureRoot);
			var pass = new RetailInstallPass(Path.Combine(failureRoot, "validated.bin"));

			var discovered = 0;
			var installed = 0;
			var failures = new List<string>();
			var archives = modData.ModFiles.MountedPackages.Where(p => IsMultiplayerArchive(p.Name)).ToArray();
			var contentRoot = Path.Combine(Platform.SupportDir, "Content", modData.Manifest.Id);
			var roots = new[] { contentRoot, destinationRoot }.Distinct(StringComparer.Ordinal).ToArray();
			var looseMaps = roots.Where(Directory.Exists).SelectMany(EnumerateLooseMapPaths).ToArray();
			var total = archives.Sum(p => p.Contents.Count(n => LegacyMapExtensions.Contains(Path.GetExtension(n)))) +
				looseMaps.Count(p => LegacyMapExtensions.Contains(Path.GetExtension(p)) ||
					(p.StartsWith(contentRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal) && IsOpenRaMapPackage(p)));
			var completed = 0;
			progress?.Invoke(0, total, string.Empty);

			foreach (var package in archives)
			{
				var archiveName = LeafName(package.Name);
				foreach (var mapName in package.Contents
					.Where(name => LegacyMapExtensions.Contains(Path.GetExtension(name)))
					.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
				{
					discovered++;
					progress?.Invoke(completed, total, "");
					try
					{
						using var source = package.GetStream(mapName) ??
							throw new InvalidDataException("The map entry could not be opened.");
						if (InstallLegacyMap(modData, source, archiveName, mapName, destinationRoot, failureRoot, pass))
							installed++;
					}
					catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
					{
						failures.Add($"{archiveName}:{Path.GetFileName(mapName)} ({e.GetType().Name})");
					}
					finally { progress?.Invoke(++completed, total, string.Empty); }
				}
			}

			// Loose maps are third-party content even when selected through the generic
			// retail import picker. They must pass the same isolated admission gate.
			pass.ThirdParty.Start();
			var thirdPartySources = looseMaps.Where(path => LegacyMapExtensions.Contains(Path.GetExtension(path)) ||
				path.StartsWith(contentRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToArray();
			if (thirdPartySources.Length > 0)
				ThirdPartyMapImporter.Stage(thirdPartySources, Platform.SupportDir, refreshAccepted: false);
			ThirdPartyMapAdmission.ProcessPendingAtStartup(modData, Platform.SupportDir, progress);
			pass.ThirdParty.Stop();

			var available = Directory.EnumerateFiles(destinationRoot, "*.oramap", SearchOption.TopDirectoryOnly)
				.Where(path => !Path.GetFileName(path).Equals(GeneratedStarterMap, StringComparison.OrdinalIgnoreCase))
				.Count(path => pass.Check(path, null, IsRetailOutput(Path.GetFileName(path)) ? ValidatePackage : ValidateLoosePackage));
			pass.Finish("maps");
			Log.Write("debug", $"Retail map import: discovered={discovered}, installed={installed}, available={available}, failed={failures.Count}");
			foreach (var failure in failures.Take(20))
				Log.Write("debug", $"Retail map import skipped {failure}");

			if (discovered > 0 && available == 0 && !ThirdPartyMapImporter.HasPending(Platform.SupportDir))
				throw new InvalidDataException("Imported retail maps could not be converted into playable maps.");

			return available;
		}

		static bool InstallLegacyMap(
			ModData modData, Stream source, string archiveName, string mapName,
			string destinationRoot, string failureRoot, RetailInstallPass pass)
		{
			using var input = pass.ReadSource(source, out var sourceHash);
			var hash = sourceHash[..12];
			var identity = sourceHash + "-" + LegacyMapConversionVersion;
			var prefix = $"retail-{SafeStem(archiveName)}-{SafeStem(mapName)}-";
			var destination = Path.Combine(
				destinationRoot, prefix + hash + "-" + LegacyMapConversionVersion + ".oramap");
			var failureMarker = Path.Combine(
				failureRoot, prefix + hash + "-" + LegacyMapConversionVersion + ".failed");
			if (pass.Check(destination, identity, ValidatePackage))
				return false;
			var repairing = File.Exists(destination);
			if (!repairing && File.Exists(failureMarker))
				return false;

			var staging = destination + ".staging-" + Guid.NewGuid().ToString("N");
			try
			{
				pass.Conversion.Start();
				try { ImportRA2MapCommand.ConvertMap(modData, input, mapName, staging); }
				finally { pass.Conversion.Stop(); }

				if (!pass.CheckStaging(staging, ValidatePackage, out var digest))
					throw new InvalidDataException("The converted map package is invalid.");

				File.Move(staging, destination, true);
				pass.Confirm(destination, identity, digest);
				// Repairing a file at the current key says nothing about any
				// earlier UID. Leave every other generation untouched.
				if (repairing)
					return true;

				foreach (var stale in RetirableMaps(Platform.SupportDir, modData.Manifest.Id, archiveName, mapName, destination))
					File.Delete(stale);
				return true;
			}
			catch (Exception e) when (e is InvalidDataException || e is ArgumentException)
			{
				File.WriteAllText(failureMarker, "conversion-failed-" + LegacyMapConversionVersion);
				throw;
			}
			finally
			{
				if (File.Exists(staging))
					File.Delete(staging);
			}
		}

		static bool PlainDirectory(string path) =>
			(File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;

		// Only the exact names emitted by InstallLegacyMap are eligible. A longer map
		// stem, a future converter, a hand-named backup or a different archive is not.
		static bool IsGeneratedName(string name, string prefix)
		{
			if (!name.StartsWith(prefix, StringComparison.Ordinal))
				return false;

			var tail = name.AsSpan(prefix.Length);
			if (tail.Length != 22 || tail[12] != '-' || tail[13] != 'v' || tail[14] is < '1' or > '7' ||
				!tail[15..].SequenceEqual(".oramap".AsSpan()))
				return false;

			foreach (var ch in tail[..12])
				if (ch is not (>= 'a' and <= 'f' or >= '0' and <= '9'))
					return false;

			return true;
		}

		// Called only after a successful conversion. Do not infer permission to
		// discard an old UID from a preview, a filename or the current profile.
		// An absent or demonstrably empty save tree is the only clean case.
		internal static IReadOnlyList<string> RetirableMaps(string support, string mod, string archiveName,
			string mapName, string destination)
		{
			try
			{
				if (mod != "ra2" || !IsMultiplayerArchive(archiveName))
					return Array.Empty<string>();

				var stem = SafeStem(mapName);
				// SafeStem replaces punctuation and truncates at 48 characters.
				// Those outcomes cannot establish a unique source name.
				if (stem == "map" || stem.Length == 48 || stem.Contains('-') || LeafName(mapName) != mapName ||
					!stem.Equals(Path.GetFileNameWithoutExtension(mapName), StringComparison.OrdinalIgnoreCase))
					return Array.Empty<string>();

				var prefix = $"retail-{SafeStem(archiveName)}-{stem}-";
				var maps = Path.Combine(support, "maps");
				var group = Path.Combine(maps, mod);
				var root = Path.Combine(group, "nukehour-storage-v1");
				if (Path.GetDirectoryName(destination) != root || !IsGeneratedName(Path.GetFileName(destination), prefix) ||
					!PlainDirectory(support) || !PlainDirectory(maps) || !PlainDirectory(group) || !PlainDirectory(root) ||
					(File.GetAttributes(destination) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
					return Array.Empty<string>();

				var candidates = new List<string>();
				foreach (var path in Directory.EnumerateFiles(root, prefix + "*.oramap", SearchOption.TopDirectoryOnly))
				{
					if (path == destination || !IsGeneratedName(Path.GetFileName(path), prefix))
						continue;

					if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
						candidates.Count >= 64)
						return Array.Empty<string>();

					candidates.Add(path);
				}

				if (candidates.Count == 0)
					return Array.Empty<string>();

				var options = new EnumerationOptions
				{
					AttributesToSkip = 0, IgnoreInaccessible = false, MatchCasing = MatchCasing.CaseInsensitive,
				};
				foreach (var entry in new DirectoryInfo(support).EnumerateFileSystemInfos("Saves", options))
					if (entry is not DirectoryInfo || (entry.Attributes & FileAttributes.ReparsePoint) != 0 ||
						!SaveDirectory.IsEmptyTree(entry.FullName))
						return Array.Empty<string>();

				if (!IsValidOpenRaMap(destination) || candidates.Any(path => !IsValidOpenRaMap(path)))
					return Array.Empty<string>();

				return candidates;
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or
				ArgumentException or NotSupportedException or System.Security.SecurityException)
			{
				// Maintenance is optional. Never turn an uncertain scan into an empty list of references.
				return Array.Empty<string>();
			}
		}

		static bool InstallOpenRaMap(string source, string destinationRoot)
		{
			if (!TryValidateOpenRaMapPackage(source, out var reason))
				throw new InvalidDataException(reason);

			using var input = File.OpenRead(source);
			using var sha = SHA256.Create();
			var hash = Convert.ToHexString(sha.ComputeHash(input)).ToLowerInvariant()[..12];
			var destination = Path.Combine(destinationRoot,
				$"user-{SafeStem(source)}-{hash}.oramap");
			if (Path.GetFullPath(source).Equals(Path.GetFullPath(destination), StringComparison.Ordinal))
				return false;

			if (File.Exists(destination) && FilesEqual(source, destination))
				return false;

			var staging = destination + ".staging-" + Guid.NewGuid().ToString("N");
			try
			{
				File.Copy(source, staging);
				File.Move(staging, destination, true);
				return true;
			}
			finally
			{
				if (File.Exists(staging))
					File.Delete(staging);
			}
		}

		// Retail distributions may include editor source or documentation ZIPs. Inspect
		// names only, never extract them. Any map marker (even nested/partial) retains
		// strict validation, as does an explicit .oramap or an unreadable archive.
		public static bool IsUnrelatedZipArchive(string path)
		{
			if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
				return false;
			try
			{
				using var archive = ZipFile.OpenRead(path);
				return !archive.Entries.Any(entry =>
				{
					var name = Path.GetFileName(entry.FullName.Replace('\\', '/'));
					return name.Equals("map.yaml", StringComparison.OrdinalIgnoreCase) ||
						name.Equals("map.bin", StringComparison.OrdinalIgnoreCase);
				});
			}
			catch (Exception e) when (e is InvalidDataException || e is IOException || e is UnauthorizedAccessException)
			{
				return false;
			}
		}

		public static bool TryValidateOpenRaMapPackage(string path, out string reason)
		{
			reason = string.Empty;
			if (!File.Exists(path))
			{
				reason = "The selected map package does not exist.";
				return false;
			}

			try
			{
				using var input = File.OpenRead(path);
				return ValidatePackageContents(input, out reason);
			}
			catch (IOException e)
			{
				reason = "The selected map package could not be read: " + e.Message;
				return false;
			}
		}

		static bool IsRetailOutput(string name) => name.StartsWith("retail-multi-", StringComparison.Ordinal) ||
			name.StartsWith("retail-multimd-", StringComparison.Ordinal);

		static bool ValidateLoosePackage(Stream input) => ValidatePackageContents(input, out _);
		static bool ValidatePackage(Stream input) => ValidatePackageContents(input, out _, generated: true);

		static bool ValidatePackageContents(Stream input, out string reason, bool generated = false)
		{
			reason = string.Empty;
			try
			{
				using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
				var entries = archive.Entries.Select(entry => entry.FullName).ToArray();
				var yamlEntry = archive.Entries.FirstOrDefault(entry =>
					entry.FullName.Equals("map.yaml", StringComparison.OrdinalIgnoreCase));
				if (yamlEntry == null ||
					!entries.Contains("map.bin", StringComparer.OrdinalIgnoreCase))
				{
					reason = "不是可用地图包：缺少 map.yaml 或 map.bin / Not a supported map package: missing map.yaml or map.bin.";
					return false;
				}

				if (PublicContentSafetyPolicy.ValidateMapPackageEntries(entries) != ContentSafetyViolation.None)
				{
					reason = "地图包包含不安全的覆盖内容 / Map package contains unsafe overrides.";
					return false;
				}
				if (yamlEntry.Length > 2 * 1024 * 1024)
				{
					reason = "Map metadata exceeds the 2 MiB limit.";
					return false;
				}

				using var reader = new StreamReader(generated
					? new MemoryStream(RetailGeneratedPackage.Validate(archive, campaign: false), false)
					: yamlEntry.Open());
				var playableSlots = 0;
				var spawnPoints = 0;
				while (reader.ReadLine() is { } line)
				{
					var value = line.Trim();
					if (value.Equals("Playable: True", StringComparison.OrdinalIgnoreCase))
						playableSlots++;
					else if (value.EndsWith(": mpspawn", StringComparison.OrdinalIgnoreCase))
						spawnPoints++;
				}

				if (playableSlots < 2 || spawnPoints < 2)
				{
					reason = "The selected map package needs at least two playable slots and two spawn points.";
					return false;
				}

				return true;
			}
			catch (Exception e) when (e is InvalidDataException or YamlException or ArgumentException or OverflowException)
			{
				reason = "The selected map package is not a readable ZIP archive: " + e.Message;
				return false;
			}
			catch (IOException e)
			{
				reason = "The selected map package could not be read: " + e.Message;
				return false;
			}
		}

		static bool IsValidOpenRaMap(string path)
			=> TryValidateOpenRaMapPackage(path, out _);

		static IEnumerable<string> EnumerateLooseMapPaths(string root)
		{
			if (!Directory.Exists(root))
				yield break;

			var options = new EnumerationOptions
			{
				RecurseSubdirectories = true,
				AttributesToSkip = FileAttributes.ReparsePoint,
				IgnoreInaccessible = true,
			};
			foreach (var path in Directory.EnumerateFiles(root, "*", options))
			{
				var extension = Path.GetExtension(path);
				if (LegacyMapExtensions.Contains(extension) || OpenRaMapPackageExtensions.Contains(extension))
					yield return path;
			}
		}

		static bool FilesEqual(string left, string right)
		{
			using var leftStream = File.OpenRead(left);
			using var rightStream = File.OpenRead(right);
			if (leftStream.Length != rightStream.Length)
				return false;

			using var leftHash = SHA256.Create();
			using var rightHash = SHA256.Create();
			return leftHash.ComputeHash(leftStream).SequenceEqual(rightHash.ComputeHash(rightStream));
		}

		static string LeafName(string path)
		{
			var normalized = (path ?? string.Empty).Replace('\\', '/');
			var separator = Math.Max(normalized.LastIndexOf('/'), normalized.LastIndexOf('|'));
			return separator >= 0 ? normalized[(separator + 1)..] : normalized;
		}

		static string SafeStem(string name)
		{
			var stem = Path.GetFileNameWithoutExtension(LeafName(name));
			var safe = new string(stem.ToLowerInvariant()
				.Select(character => (character is >= 'a' and <= 'z' or >= '0' and <= '9') ? character : '-')
				.ToArray()).Trim('-');
			return string.IsNullOrEmpty(safe) ? "map" : safe[..Math.Min(safe.Length, 48)];
		}
	}
}
