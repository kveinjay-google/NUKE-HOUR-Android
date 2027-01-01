#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OpenRA.Mods.RA2.Content
{
	// Scoped to one sequential installer pass. No references to mod data, packages or streams survive it.
	sealed class RetailInstallPass
	{
#if NUKEHOUR_STARTUP_TIMING_ONLY
		public static readonly bool TimingOnly = true;
#else
		public static readonly bool TimingOnly = false;
#endif
		// Bump when either validator or the package safety policy changes.
		const string Schema = "retail-validation-v2";
		const int MaximumRecords = 4096;
		const int DigestChars = 64;
		const int RecordChars = 2 * DigestChars;
		readonly string cachePath;
		readonly Dictionary<string, string> receipts = new(StringComparer.Ordinal);
		readonly Dictionary<string, string> accepted = new(StringComparer.Ordinal);
		readonly HashSet<string> rejected = new(StringComparer.Ordinal);
		readonly Stopwatch total = Stopwatch.StartNew();
		readonly Stopwatch sources = new();
		readonly Stopwatch fingerprints = new();
		readonly Stopwatch validation = new();
		public readonly Stopwatch Conversion = new();
		public readonly Stopwatch ThirdParty = new();
		int sourceCount, checks, scans, previousHits, currentHits, mismatches, cacheErrors;
		long sourceBytes, packageBytes;
		bool dirty;

		public RetailInstallPass(string cachePath)
		{
			this.cachePath = cachePath;
			if (!TimingOnly)
				LoadReceipts();
		}

		public Stream ReadSource(Stream input, out string hash)
		{
			sources.Start();
			try
			{
				sourceCount++;
				if (TimingOnly)
				{
					using var buffer = new MemoryStream();
					input.CopyTo(buffer);
					var bytes = buffer.ToArray();
					hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
					sourceBytes += bytes.Length;
					return new MemoryStream(bytes, writable: false);
				}

				if (!input.CanSeek)
				{
					var bytes = input.ReadAllBytes();
					hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
					sourceBytes += bytes.Length;
					return new MemoryStream(bytes, writable: false);
				}

				// MIX entries are stable, seekable slices. Hash the slice directly and only
				// let the converter materialize bytes if a package must actually be built.
				var start = input.Position;
				var length = input.Length;
				hash = Digest(input).ToLowerInvariant();
				if (input.Position != length)
					throw new EndOfStreamException("Incomplete retail map source.");
				sourceBytes += length - start;
				input.Position = start;
				return input;
			}
			finally { sources.Stop(); }
		}

		// A null identity is a final inventory check. It can only reuse a package
		// confirmed in this pass. Third-party and offline-only files always get
		// the complete original validator and never populate the persistent cache.
		public bool Check(string path, string identity, Func<Stream, bool> validate)
		{
			checks++;
			if (!File.Exists(path) || (identity == null && rejected.Contains(path)))
				return false;

			try
			{
				using var file = File.OpenRead(path);
				if (TimingOnly || (identity == null && !accepted.ContainsKey(path)))
				{
					var valid = Scan(file, validate);
					if (!valid && identity != null)
						rejected.Add(path);
					return valid;
				}

				var digest = Fingerprint(file);
				if (identity == null)
				{
					if (accepted[path] != digest)
					{
						mismatches++;
						return false;
					}

					currentHits++;
					return true;
				}

				var key = Key(path);
				if (receipts.TryGetValue(key, out var proof))
				{
					if (proof != Proof(key, identity, digest))
					{
						mismatches++;
						rejected.Add(path);
						return false;
					}

					if (accepted.ContainsKey(path))
						currentHits++;
					else
						previousHits++;
					rejected.Remove(path);
					accepted[path] = digest;
				}
				else
				{
					file.Position = 0;
					if (!Scan(file, validate))
					{
						rejected.Add(path);
						return false;
					}

					Confirm(path, identity, digest);
				}

				return true;
			}
			catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
			{
				return false;
			}
		}

		public bool CheckStaging(string path, Func<Stream, bool> validate, out string digest)
		{
			digest = null;
			using var file = File.OpenRead(path);
			if (!Scan(file, validate))
				return false;
			if (!TimingOnly)
			{
				file.Position = 0;
				digest = Fingerprint(file);
			}

			return true;
		}

		// Only published packages may be recorded. Never store the staging path.
		public void Confirm(string path, string identity, string digest)
		{
			rejected.Remove(path);
			if (TimingOnly)
				return;

			accepted[path] = digest;
			var key = Key(path);
			if (receipts.Count < MaximumRecords || receipts.ContainsKey(key))
			{
				receipts[key] = Proof(key, identity, digest);
				dirty = true;
			}
		}

		bool Scan(Stream file, Func<Stream, bool> validate)
		{
			scans++;
			validation.Start();
			try { return validate(file); }
			finally { validation.Stop(); }
		}

		string Fingerprint(Stream file)
		{
			fingerprints.Start();
			try
			{
				var length = file.Length;
				var hash = Digest(file);
				if (file.Position != length)
					throw new EndOfStreamException("Incomplete retail map package.");
				packageBytes += length;
				return hash;
			}
			finally { fingerprints.Stop(); }
		}

		static string Digest(Stream file)
		{
			using var sha = SHA256.Create();
			return Convert.ToHexString(sha.ComputeHash(file));
		}

		static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
		static string Key(string path) => Hash(Path.GetFileName(path));
		static string Proof(string key, string identity, string digest) => Hash(key + ":" + identity + ":" + digest);

		// Only fixed-width digests are persisted. A torn file, unknown schema or a
		// storage error falls back to the full validator, never a positive result.
		void LoadReceipts()
		{
			if (!File.Exists(cachePath))
				return;
			try
			{
				using var file = File.OpenRead(cachePath);
				var count = file.Length - DigestChars;
				if (count <= 0 || count > MaximumRecords * RecordChars || count % RecordChars != 0)
					throw new InvalidDataException();

				var checksum = file.ReadASCII(DigestChars);
				var body = file.ReadASCII((int)count);
				if (checksum != Hash(Schema + body) || body.Any(c => !Uri.IsHexDigit(c)))
					throw new InvalidDataException();

				for (var i = 0; i < body.Length; i += RecordChars)
					if (!receipts.TryAdd(body.Substring(i, DigestChars), body.Substring(i + DigestChars, DigestChars)))
						throw new InvalidDataException();
			}
			catch (Exception e) when (e is InvalidDataException || e is IOException || e is UnauthorizedAccessException)
			{
				receipts.Clear();
				cacheErrors++;
			}
		}

		void SaveReceipts()
		{
			var staging = cachePath + ".staging-" + Guid.NewGuid().ToString("N");
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(cachePath));
				var body = string.Concat(receipts.Select(kv => kv.Key + kv.Value));
				File.WriteAllText(staging, Hash(Schema + body) + body);
				File.Move(staging, cachePath, true);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				cacheErrors++;
				try { File.Delete(staging); }
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
			}
		}

		public void Finish(string stage)
		{
			if (dirty)
				SaveReceipts();

			Log.Write("debug", $"Retail startup {stage}: totalMs={total.ElapsedMilliseconds}, sourceMs={sources.ElapsedMilliseconds}, " +
				$"hashMs={fingerprints.ElapsedMilliseconds}, verifyMs={validation.ElapsedMilliseconds}, convertMs={Conversion.ElapsedMilliseconds}, " +
				$"thirdPartyMs={ThirdParty.ElapsedMilliseconds}, sources={sourceCount}, checks={checks}, zipScans={scans}, " +
				$"warmHits={previousHits}, localHits={currentHits}, mismatches={mismatches}, cacheErrors={cacheErrors}");
#if NUKEHOUR_STARTUP_TRACE
			Log.Write("debug", $"Retail startup {stage} trace: timingOnly={TimingOnly}, sourceBytes={sourceBytes}, packageBytes={packageBytes}, records={receipts.Count}");
#endif
		}
	}
}
