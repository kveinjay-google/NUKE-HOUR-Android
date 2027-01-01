// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, licensed under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRA.FileSystem;

namespace OpenRA.Test
{
	internal static class Ra2TestRules
	{
		public static string SourceRoot()
		{
			var configuredRoot = Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT");
			if (!string.IsNullOrEmpty(configuredRoot) && File.Exists(Path.Combine(configuredRoot, "OpenRA.Mods.RA2/OpenRA.Mods.RA2.csproj")))
				return configuredRoot;
			var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (dir != null && !File.Exists(Path.Combine(dir.FullName, "OpenRA.Mods.RA2/OpenRA.Mods.RA2.csproj"))) dir = dir.Parent;
			return dir?.FullName ?? throw new InvalidOperationException("RA2 repository not found");
		}

		public static List<MiniYamlNode> LoadWeapons()
		{
			var path = Path.Combine(SourceRoot(), "mods/ra2");
			// Read the full manifest independently of the active game mode. Packs outside
			// weapons/ define parents that later balance overrides need, in this order.
			using var manifest = new Manifest("weapon-test", new Folder(path));
			const string Prefix = "ra2|";
			return MiniYaml.Merge(manifest.Weapons.Select(file =>
			{
				if (!file.StartsWith(Prefix, StringComparison.Ordinal))
					throw new InvalidDataException($"Unsupported RA2 weapon source: {file}");

				return MiniYaml.FromFile(Path.Combine(path, file.Substring(Prefix.Length)));
			}));
		}
	}
}
