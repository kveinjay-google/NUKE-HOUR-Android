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
using System.Linq;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class AndroidContentImportContractTest
	{
		static string RepositoryRoot([CallerFilePath] string sourceFile = "")
		{
			var directory = new FileInfo(sourceFile).Directory;
			while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "android", "OpenRA.Android")))
				directory = directory.Parent;

			return directory?.FullName ?? throw new InvalidOperationException("Could not locate repository root.");
		}

		static string AndroidSource(string file) =>
			File.ReadAllText(Path.Combine(RepositoryRoot(), "android", "OpenRA.Android", file));

		[Test]
		public void LauncherRoutesToFourResourceActionsAndKeepsThanksAndLicenseAccessible()
		{
			var activity = AndroidSource("MainActivity.cs");
			var home = AndroidSource("MainActivityLauncherHome.cs");
			var shell = AndroidSource("MainActivityImporterShell.cs");

			StringAssert.Contains("ShowLauncherHome();", activity);
			StringAssert.Contains("PopulateResourceHome(panel, false);", activity);
			StringAssert.Contains("status.CanEnterGame || CanValidatePendingMaps(status)) EnterGame();", home);
			StringAssert.Contains("else ShowLauncherResources();", home);

			static void AssertAction(string source, string control, string callback)
			{
				Assert.That(source.Split('\n').Any(line => line.Contains(control) && line.Contains(callback)),
					Is.True, $"{control} must invoke {callback}.");
			}

			AssertAction(shell, "Nav(\"resources\",", "ShowLauncherResources);");
			AssertAction(shell, "Nav(\"thanks\",", "ShowThanksPage()");
			AssertAction(shell, "Nav(\"about\",", "ShowLauncherAbout);");
			AssertAction(home, "AddLauncherTile(row,", "ShowLicensePage);");
			AssertAction(shell, "AddResourceImportTile(cards, 0,", "ShowGameImportSources);");
			AssertAction(shell, "AddResourceImportTile(cards, 1,", "LaunchMapImportPicker);");
			AssertAction(shell, "AddResourceImportTile(cards, 2,", "LaunchImportPicker(false, savesOnly: true)");
			AssertAction(shell, "AddResourceImportTile(cards, 3,", "ShowResourceImportHelp);");
			StringAssert.DoesNotContain("var bodyText = NoticeText(copy.Body", activity);
		}

		[Test]
		public void SteamFolderImportFiltersNoiseAndPublishesToTheMountedContentRoot()
		{
			var source = AndroidSource("MainActivity.cs");
			var selectedFiles = AndroidSource("MainActivityImportProgress.cs");

			StringAssert.Contains("var accepted = PublicContentSafetyPolicy.IsSupportedDataFileName(name);", source);
			StringAssert.Contains("if (accepted) sources.Add(new ImportSource(", source);
			StringAssert.Contains("!PublicContentSafetyPolicy.IsSupportedDataFileName(name)", selectedFiles);
			StringAssert.Contains(".Where(PublicContentSafetyPolicy.IsSupportedDataFileName)", source);
			StringAssert.Contains("Path.Combine(SupportPath, \"Content\")", source);
			StringAssert.Contains("MigrateLegacyImportRoot();", source);
			StringAssert.Contains("RetailContentImporter.NormalizeInstalledContent(ContentRoot)", source);
			StringAssert.Contains("var contentRoot = ContentRoot;", source);
			StringAssert.Contains("new RetailImportRequest(files, contentRoot, availableBytes)", source);
			StringAssert.DoesNotContain("new RetailImportRequest(files, support)", source);
		}
	}
}
