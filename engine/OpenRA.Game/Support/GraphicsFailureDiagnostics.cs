#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software under the GNU General Public License.
 */
#endregion

#nullable enable

using System;
using System.Collections.Generic;
using System.Text;

namespace OpenRA.Support
{
	// Preserve the latest graphics.log error synchronously, before the async logger
	// can flush it. Reading the snapshot never calls GL or accesses the damaged world.
	public static class GraphicsFailureDiagnostics
	{
		public const int MaximumSnapshotCharacters = 81920;
		const int MaximumErrorCharacters = 16384;
		const int MaximumInformationCharacters = 32768;
		const int MaximumRecentCharacters = 16384;
		const int MaximumRecentEntries = 256;
		const string Truncated = "\n[graphics log truncated]\n";
		static readonly object Sync = new();
		static readonly StringBuilder Information = new(MaximumInformationCharacters);
		static readonly Queue<string> Recent = new();
		static int recentCharacters;
		static string? error;
		static string? capturedAt;
		static string? operation;
		static bool informationTruncated;
		static bool recentTruncated;
		[ThreadStatic] static bool uploadingFloatTexture;
		[ThreadStatic] static int textureWidth;
		[ThreadStatic] static int textureHeight;

		public static void Reset()
		{
			lock (Sync)
			{
				error = capturedAt = operation = null;
				Information.Clear();
				informationTruncated = false;
				Recent.Clear();
				recentCharacters = 0;
				recentTruncated = false;
			}
		}

		// Value-only context: do not allocate a diagnostic string on every palette upload.
		public static void BeginFloatTextureUpload(int width, int height)
		{
			textureWidth = width;
			textureHeight = height;
			uploadingFloatTexture = true;
		}

		public static void EndFloatTextureUpload() => uploadingFloatTexture = false;

		// Called by Log.TryWrite on the producer, including shader/SDL diagnostics
		// that do not use WriteGraphicsLog. Never capture chat or network channels.
		public static void AppendLog(string line)
		{
			lock (Sync)
			{
				line ??= "unavailable";
				// Keep prefixes on oversized entries, and evict whole entries. Cutting
				// arbitrary suffixes could remove token=/URI/path prefixes before redaction.
				var entry = Limit(line, MaximumRecentCharacters - 1) + "\n";
				while (Recent.Count > 0 && (recentCharacters + entry.Length > MaximumRecentCharacters || Recent.Count >= MaximumRecentEntries))
				{
					recentCharacters -= Recent.Dequeue().Length;
					recentTruncated = true;
				}
				Recent.Enqueue(entry);
				recentCharacters += entry.Length;
			}
		}

		public static void BeginError(string message)
		{
			lock (Sync)
			{
				error = Limit(message ?? "unavailable", MaximumErrorCharacters);
				capturedAt = DateTime.UtcNow.ToString("O");
				operation = uploadingFloatTexture
					? $"Texture.SetFloatData: width={textureWidth}; height={textureHeight}; internalFormat=GL_RGBA16F; format=GL_RGBA; type=GL_FLOAT"
					: "unavailable";
				Information.Clear();
				informationTruncated = false;
			}
		}

		public static void AppendInformation(string line)
		{
			lock (Sync)
			{
				if (error == null || informationTruncated)
					return;

				line ??= "unavailable";
				var remaining = MaximumInformationCharacters - Information.Length;
				if (line.Length < remaining)
				{
					Information.Append(line).Append('\n');
					return;
				}

				Information.Append(line.AsSpan(0, Math.Min(line.Length, remaining)));
				Information.Length = Math.Min(Information.Length, MaximumInformationCharacters - Truncated.Length);
				Information.Append(Truncated);
				informationTruncated = true;
			}
		}

		public static string? GetSnapshot()
		{
			lock (Sync)
			{
				if (error == null && Recent.Count == 0)
					return null;

				return $"Source: graphics.log (current session, captured before disk flush)\n" +
					$"Latest GL error captured UTC: {capturedAt ?? "unavailable"}\nActive operation: {operation ?? "unavailable"}\n" +
					$"Latest GL error: {error ?? "unavailable"}\n\nOpenGL Information:\n{(Information.Length == 0 ? "unavailable" : Information.ToString())}\n" +
					$"Recent graphics.log messages:\n{(recentTruncated ? "[older graphics.log messages omitted]\n" : string.Empty)}{string.Concat(Recent)}";
			}
		}

		static string Limit(string value, int maximum) => value.Length <= maximum
			? value : value.Substring(0, maximum - Truncated.Length) + Truncated;
	}
}
