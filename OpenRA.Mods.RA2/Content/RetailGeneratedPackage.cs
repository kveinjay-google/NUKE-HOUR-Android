// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, which is free software. It is
// made available under the terms of the GNU General Public License
// as published by the Free Software Foundation, either version 3 of
// the License, or (at your option) any later version.

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenRA.FileFormats;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.Content
{
	// Only for the private output of ImportRA2MapCommand. Loose maps and
	// third-party admission have different contracts. Never extract a ZIP.
	static class RetailGeneratedPackage
	{
		const int MiB = 1024 * 1024;

		static byte[] Read(ZipArchive zip, string name, int limit)
		{
			var entry = zip.GetEntry(name);
			if (entry == null || entry.Length <= 0 || entry.Length > limit)
				throw new InvalidDataException($"Missing or invalid {name} length.");

			using var input = entry.Open();
			var bytes = input.ReadBytes((int)entry.Length);
			if (input.ReadByte() != -1 || CRC32.Calculate(bytes) != entry.Crc32)
				throw new InvalidDataException($"Corrupt {name}.");

			return bytes;
		}

		static int[] Dimensions(string text, int expected)
		{
			var parts = text?.Split(',');
			if (parts == null || parts.Length != expected)
				throw new InvalidDataException("Missing map dimensions.");
			var result = new int[expected];
			for (var i = 0; i < expected; i++)
				if (!int.TryParse(parts[i], out result[i]) || result[i] < 0 || result[i] > 2048)
					throw new InvalidDataException("Invalid map dimensions.");

			return result;
		}

		// Map.SaveBinaryData writes TileFormat 2, including height for RA2.
		static void CheckTerrain(ZipArchive zip, int width, int height)
		{
			var cells = width * height;
			if (cells == 0 || cells > 1024 * 1024)
				throw new InvalidDataException("Invalid map cell count.");

			var expected = 17 + 6 * cells;
			var data = Read(zip, "map.bin", expected);
			using var file = new MemoryStream(data, false);
			if (data.Length != expected || file.ReadUInt8() != 2 ||
				file.ReadUInt16() != width || file.ReadUInt16() != height ||
				file.ReadUInt32() != 17 || file.ReadUInt32() != 17 + 3 * cells || file.ReadUInt32() != 17 + 4 * cells)
				throw new InvalidDataException("Invalid retail terrain layout.");
		}

		static void CheckPreview(ZipArchive zip)
		{
			var data = Read(zip, "map.png", 4 * MiB);
			uint Big(int p) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p, 4));
			if (data.Length < 33 || Big(16) is 0 or > 2048 || Big(20) is 0 or > 2048 || data[24] != 8 || data[25] != 6)
				throw new InvalidDataException("Invalid retail preview dimensions or format.");

			// The engine validates the PNG envelope and inflates all rows, but
			// skips chunk checksums. Verify those before allocating a pixel buffer.
			for (var p = 8; p < data.Length;)
			{
				if (data.Length - p < 12 || Big(p) > data.Length - p - 12)
					throw new InvalidDataException("Invalid preview chunk length.");
				var n = (int)Big(p);
				if (CRC32.Calculate(data.AsSpan(p + 4, n + 4)) != Big(p + 8 + n))
					throw new InvalidDataException("Corrupt preview chunk.");
				p += 12 + n;
			}

			using var preview = new MemoryStream(data, false);
			_ = new Png(preview);
			if (preview.Position != preview.Length)
				throw new InvalidDataException("Unexpected preview trailer.");
		}

		static void CheckMission(ZipArchive zip, string hash, int[] size, string tileset)
		{
			// The converter embeds an exact copy of its source. With a mounted
			// MIX we can verify this even when the validation cache was lost.
			var bytes = Read(zip, "mission.ini", 8 * MiB);
			if (hash != null && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase))
				throw new InvalidDataException("Wrong campaign source.");
			var ini = new IniFile(new MemoryStream(bytes, false));
			var map = ini.GetSection("Map", true);
			var source = Dimensions(map.GetValue("Size", ""), 4);
			if (source[2] != size[0] || 2 * source[3] != size[1] ||
				!map.GetValue("Theater", "").Equals(tileset, StringComparison.OrdinalIgnoreCase) ||
				!ini.GetSection("Basic", true).Any() || !ini.GetSection("IsoMapPack5", true).Any())
				throw new InvalidDataException("Incomplete or inconsistent mission data.");
		}

		public static byte[] Validate(ZipArchive zip, bool campaign, string sourceHash = null)
		{
			ThirdPartyMapImporter.ValidateArchive(zip);
			foreach (var entry in zip.Entries)
				if (entry.FullName == LegacyMapOverlayCompatibility.VeinOverlayMetadata)
				{
					if (Read(zip, entry.FullName, 10 * MiB).Length % 10 != 0)
						throw new InvalidDataException("Invalid vein metadata.");
				}
				else if (entry.FullName is not ("map.yaml" or "map.bin" or "map.png") &&
					!(campaign && entry.FullName == "mission.ini"))
					throw new InvalidDataException("Unexpected retail package entry.");

			var yaml = Read(zip, "map.yaml", 2 * MiB);
			var nodes = MiniYaml.FromString(new UTF8Encoding(false, true).GetString(yaml), "map.yaml");
			var fields = nodes.ToDictionary(node => node.Key, node => node.Value);
			string Field(string key) => fields.TryGetValue(key, out var field) ? field.Value : null;
			if (Field("MapFormat") != "12" || Field("RequiresMod") != "ra2" || string.IsNullOrEmpty(Field("Tileset")) ||
				Field("Visibility") != (campaign ? "MissionSelector" : "Lobby") || !fields.ContainsKey("Title") ||
				!fields.ContainsKey("Author") || !fields.ContainsKey("Categories") ||
				!fields.ContainsKey("Players") || !fields.ContainsKey("Actors"))
				throw new InvalidDataException("Incomplete retail map metadata.");

			var playable = fields["Players"].Nodes.Count(player => player.Value.Nodes.Any(n =>
				n.Key == "Playable" && string.Equals(n.Value.Value, "True", StringComparison.OrdinalIgnoreCase)));
			var spawns = fields["Actors"].Nodes.Count(actor => actor.Value.Value == "mpspawn");
			if (campaign ? playable != 1 || spawns != 0 : playable < 2 || spawns < 2)
				throw new InvalidDataException("Invalid player or spawn definitions.");

			var size = Dimensions(Field("MapSize"), 2);
			var bounds = Dimensions(Field("Bounds"), 4);
			if (bounds[2] == 0 || bounds[3] == 0 || bounds[0] + bounds[2] > size[0] || bounds[1] + bounds[3] > size[1])
				throw new InvalidDataException("Invalid retail map bounds.");

			CheckTerrain(zip, size[0], size[1]);
			CheckPreview(zip);
			if (campaign)
				CheckMission(zip, sourceHash, size, Field("Tileset"));
			return yaml;
		}
	}
}
