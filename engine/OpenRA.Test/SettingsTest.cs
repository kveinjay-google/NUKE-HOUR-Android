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
using System.Globalization;
using System.IO;
using NUnit.Framework;

namespace OpenRA.Test
{
	[TestFixture]
	public sealed class SettingsTest
	{
		string temporaryDirectory;
		string settingsPath;

		[SetUp]
		public void SetUp()
		{
			temporaryDirectory = Path.Combine(Path.GetTempPath(), $"openra-settings-{Guid.NewGuid():N}");
			Directory.CreateDirectory(temporaryDirectory);
			settingsPath = Path.Combine(temporaryDirectory, "settings.yaml");
		}

		[TearDown]
		public void TearDown()
		{
			if (Directory.Exists(temporaryDirectory))
				Directory.Delete(temporaryDirectory, true);
		}

		[TestCase(PlatformType.Android, MobileUi.MobileLayoutProfile.CompactPhoneLandscape, WorldViewport.Close)]
		[TestCase(PlatformType.Android, MobileUi.MobileLayoutProfile.PhoneLandscape, WorldViewport.Close)]
		[TestCase(PlatformType.Android, MobileUi.MobileLayoutProfile.LargePhoneLandscape, WorldViewport.Close)]
		[TestCase(PlatformType.Android, MobileUi.MobileLayoutProfile.FoldableLandscape, WorldViewport.Close)]
		[TestCase(PlatformType.Android, MobileUi.MobileLayoutProfile.TabletLandscape, WorldViewport.Extended)]
		[TestCase(PlatformType.Android, MobileUi.MobileLayoutProfile.Desktop, WorldViewport.Extended)]
		[TestCase(PlatformType.iOS, MobileUi.MobileLayoutProfile.PhoneLandscape, WorldViewport.Extended)]
		[TestCase(PlatformType.OSX, MobileUi.MobileLayoutProfile.PhoneLandscape, WorldViewport.Extended)]
		[NonParallelizable]
		public void PhoneCameraDefaultsRespectStoredChoices(PlatformType host, MobileUi.MobileLayoutProfile layout, WorldViewport expected)
		{
			var platform = typeof(Platform).GetField("hostPlatformOverride",
				System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
			var previousPlatform = platform.GetValue(null);
			var service = MobileUi.MobileUiService.Instance;
			var previousProfile = service.Profile;
			var previousMobile = service.IsEnabledMobile;
			var profile = service.GetType().GetProperty(nameof(service.Profile));
			try
			{
				Platform.OverrideHostPlatform(host);
				profile.SetValue(service, layout);
				service.IsEnabledMobile = true;
				Assert.That(new Settings(settingsPath, Arguments.Empty).Graphics.ViewportDistance, Is.EqualTo(expected));
				File.WriteAllText(settingsPath, "Graphics:\n\tShowFogOverlay: False\n");
				var settings = new Settings(settingsPath, Arguments.Empty);
				Assert.That(settings.Graphics.ViewportDistance, Is.EqualTo(expected));
				foreach (var choice in new[] { WorldViewport.Medium, WorldViewport.Far, WorldViewport.Extended, WorldViewport.Close })
				{
					settings.Graphics.ViewportDistance = choice;
					settings.Save();
					settings = new Settings(settingsPath, Arguments.Empty);
					Assert.That(settings.Graphics.ViewportDistance, Is.EqualTo(choice));
					Assert.That(settings.Graphics.ShowFogOverlay, Is.False);
				}
			}
			finally
			{
				platform.SetValue(null, previousPlatform);
				profile.SetValue(service, previousProfile);
				service.IsEnabledMobile = previousMobile;
			}
		}

		[Test]
		public void QuickbarIconsOnlyKeepsLegacyRailAndPersistsBothChoices()
		{
			File.WriteAllText(settingsPath, "Game:\n\tShowTouchTrails: True\n");
			var settings = new Settings(settingsPath, new Arguments());
			Assert.That(settings.Game.QuickbarIconsOnly, Is.False);
			foreach (var choice in new[] { true, false })
			{
				settings.Game.QuickbarIconsOnly = choice;
				settings.Save();
				settings = new Settings(settingsPath, new Arguments());
				Assert.That(settings.Game.QuickbarIconsOnly, Is.EqualTo(choice));
				Assert.That(settings.Game.ShowTouchTrails, Is.True);
			}
		}

		[Test]
		public void CommandLineCanEnableClassicMouseStyle()
		{
			var settings = new Settings(settingsPath,
				new Arguments("Game.UseClassicMouseStyle=true"));

			Assert.That(settings.Game.UseClassicMouseStyle, Is.True);
		}

		[Test]
		public void MissingSettingsUseSystemLanguagePreference()
		{
			var settings = new Settings(settingsPath, new Arguments());

			Assert.That(settings.Game.Language, Is.EqualTo(LanguageSelectionPolicy.SystemPreference));
			Assert.That(settings.SystemLanguageTag, Is.EqualTo(CultureInfo.CurrentUICulture.Name));
		}

		[Test]
		public void InvalidStoredLanguageNormalizesToSystemAndUnknownYamlSurvivesSave()
		{
			File.WriteAllText(settingsPath,
				"Game:\n" +
				"\tLanguage: broken\n" +
				"\tFutureSetting: keep-me\n");

			var settings = new Settings(settingsPath, new Arguments());
			Assert.That(settings.Game.Language, Is.EqualTo(LanguageSelectionPolicy.SystemPreference));

			settings.Save();
			var saved = File.ReadAllText(settingsPath);
			StringAssert.DoesNotContain("Language:", saved);
			StringAssert.Contains("FutureSetting: keep-me", saved);
		}

		[TestCase("en")]
		[TestCase("zh-CN")]
		public void ManualStoredLanguagePreferencesArePreserved(string preference)
		{
			File.WriteAllText(settingsPath, $"Game:\n\tLanguage: {preference}\n");

			var settings = new Settings(settingsPath, new Arguments());

			Assert.That(settings.Game.Language, Is.EqualTo(preference));
		}

		[TestCase("broken", "en", "System")]
		[TestCase("ZH_cn", "broken", "zh-CN")]
		[TestCase("EN", "zh-CN", "en")]
		public void CommandLineLanguageIsCanonicalizedAfterFileLoading(
			string commandLinePreference, string storedPreference, string expected)
		{
			File.WriteAllText(settingsPath, $"Game:\n\tLanguage: {storedPreference}\n");

			var settings = new Settings(settingsPath,
				new Arguments($"Game.Language={commandLinePreference}"));

			Assert.That(settings.Game.Language, Is.EqualTo(expected));
		}

		[Test]
		public void ExplicitSystemLanguageTagIsReadOnlyStartupState()
		{
			var settings = new Settings(settingsPath,
				new Arguments("Engine.SystemLanguage=zh-Hans"));

			Assert.That(settings.SystemLanguageTag, Is.EqualTo("zh-Hans"));
			Assert.That(settings.Sections.ContainsKey("SystemLanguageTag"), Is.False);

			settings.Save();
			StringAssert.DoesNotContain("SystemLanguageTag", File.ReadAllText(settingsPath));
		}

		[TestCase("")]
		[TestCase("   ")]
		public void BlankSystemLanguageTagFallsBackToCurrentUiCulture(string systemLanguageTag)
		{
			var settings = new Settings(settingsPath,
				new Arguments($"Engine.SystemLanguage={systemLanguageTag}"));

			Assert.That(settings.SystemLanguageTag, Is.EqualTo(CultureInfo.CurrentUICulture.Name));
		}

		[TestCase("en", "en-US")]
		[TestCase("zh-CN", "zh-Hans")]
		public void ManualLanguageAlwaysRemainsSerialized(string preference, string systemLanguageTag)
		{
			var settings = new Settings(settingsPath, new Arguments(
				$"Game.Language={preference}",
				$"Engine.SystemLanguage={systemLanguageTag}"));

			settings.Save();

			StringAssert.Contains($"Language: {preference}", File.ReadAllText(settingsPath));
		}

		[Test]
		public void SystemLanguagePreferenceIsOmittedAsTheDefault()
		{
			var settings = new Settings(settingsPath, new Arguments(
				"Game.Language=System",
				"Engine.SystemLanguage=zh-Hans"));

			settings.Save();

			StringAssert.DoesNotContain("Language:", File.ReadAllText(settingsPath));
		}

		[Test]
		public void FluentInitializationIsSerializedAndInstallsBundlesTransactionally()
		{
			var source = File.ReadAllText(Path.Combine(RepositoryRoot(),
				"engine", "OpenRA.Game", "FluentProvider.cs"));

			StringAssert.Contains("static readonly object InitializeSyncObject = new();", source);
			StringAssert.Contains(
				"static string currentLanguage = LanguageSelectionPolicy.English;", source);
			Assert.That(CountOccurrences(source, "LanguageSelectionPolicy.Resolve("), Is.EqualTo(1));
			StringAssert.Contains("Game.Settings?.Game?.Language", source);
			StringAssert.Contains("Game.Settings?.SystemLanguageTag", source);
			StringAssert.Contains("var culture = resolvedLanguage;", source);
			StringAssert.Contains(
				"Prepare(modData.Manifest.FluentMessages, fileSystem)", source);
			StringAssert.Contains("WithLanguageOverrides(messages, resolvedLanguage, fileSystem)", source);

			var currentLanguageProperty = IndexOf(source, "public static string CurrentLanguage");
			var currentLanguageLock = IndexOf(source, "lock (SyncObject)", currentLanguageProperty);
			var currentLanguageReturn = IndexOf(source, "return currentLanguage;", currentLanguageLock);
			var currentLanguagePropertyEnd = MatchingBraceEnd(source,
				IndexOf(source, "{", currentLanguageProperty));
			Assert.That(currentLanguageLock, Is.LessThan(currentLanguageReturn));
			Assert.That(currentLanguageReturn, Is.LessThan(currentLanguagePropertyEnd));

			var initialize = IndexOf(source, "public static void Initialize(");
			var publish = IndexOf(source, "lock (InitializeSyncObject)", initialize);
			var publishCall = IndexOf(source, "Restore(Prepare(modData, fileSystem));", publish);
			Assert.That(source.Substring(publish, publishCall - publish).Trim(), Is.EqualTo("lock (InitializeSyncObject)"));
			Assert.That(publishCall, Is.LessThan(MatchingBraceEnd(source, IndexOf(source, "{", initialize))));

			var prepare = IndexOf(source, "public static Snapshot Prepare(string[] messages,");
			var initializeSync = IndexOf(source, "lock (InitializeSyncObject)", prepare);
			var initializeSyncEnd = MatchingBraceEnd(source, IndexOf(source, "{", initializeSync));
			var resolve = IndexOf(source, "var resolvedLanguage = LanguageSelectionPolicy.Resolve(", initializeSync);
			var buildMod = IndexOf(source, "var nextModFluentBundle = new FluentBundle(");
			var buildMap = IndexOf(source, "nextMapFluentBundle = new FluentBundle(");
			var snapshot = IndexOf(source,
				"return new Snapshot { ModBundle = nextModFluentBundle, MapBundle = nextMapFluentBundle, Language = resolvedLanguage };", buildMap);
			Assert.That(snapshot, Is.LessThan(initializeSyncEnd));
			var body = source.Substring(prepare, initializeSyncEnd - prepare);
			StringAssert.DoesNotContain("modFluentBundle =", body);
			StringAssert.DoesNotContain("mapFluentBundle =", body);
			StringAssert.DoesNotContain("currentLanguage =", body);

			var restore = IndexOf(source, "public static void Restore(Snapshot snapshot)");
			var installLock = IndexOf(source, "lock (SyncObject)", restore);
			var installMod = IndexOf(source, "modFluentBundle = snapshot.ModBundle;", installLock);
			var installMap = IndexOf(source, "mapFluentBundle = snapshot.MapBundle;", installMod);
			var installLanguage = IndexOf(source, "currentLanguage = snapshot.Language;", installMap);
			var installLockEnd = MatchingBraceEnd(source, IndexOf(source, "{", installLock));

			Assert.That(initializeSync, Is.LessThan(resolve));
			Assert.That(resolve, Is.LessThan(buildMod));
			Assert.That(buildMod, Is.LessThan(buildMap));
			Assert.That(buildMap, Is.LessThan(snapshot));
			Assert.That(installLock, Is.LessThan(installMod));
			Assert.That(installMod, Is.LessThan(installMap));
			Assert.That(installMap, Is.LessThan(installLanguage));
			Assert.That(installLanguage, Is.LessThan(installLockEnd));
			Assert.That(installLockEnd, Is.LessThan(MatchingBraceEnd(source, IndexOf(source, "{", restore))));
		}

		static int CountOccurrences(string source, string value)
		{
			var count = 0;
			var index = 0;
			while ((index = source.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
			{
				count++;
				index += value.Length;
			}

			return count;
		}

		static int IndexOf(string source, string value, int startIndex = 0)
		{
			var index = source.IndexOf(value, startIndex, StringComparison.Ordinal);
			Assert.That(index, Is.GreaterThanOrEqualTo(0), $"Missing source contract: {value}");
			return index;
		}

		static int MatchingBraceEnd(string source, int openingBrace)
		{
			var depth = 0;
			for (var index = openingBrace; index < source.Length; index++)
			{
				if (source[index] == '{')
					depth++;
				else if (source[index] == '}' && --depth == 0)
					return index;
			}

			Assert.Fail($"No matching closing brace for source index {openingBrace}.");
			return -1;
		}

		static string RepositoryRoot()
		{
			var configured = Environment.GetEnvironmentVariable("NUKEHOUR_SOURCE_ROOT");
			if (!string.IsNullOrEmpty(configured) && File.Exists(Path.Combine(configured, "engine", "OpenRA.Game", "FluentProvider.cs")))
				return configured;

			var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
			while (directory != null)
			{
				var gitPath = Path.Combine(directory.FullName, ".git");
				if ((Directory.Exists(gitPath) || File.Exists(gitPath)) &&
					Directory.Exists(Path.Combine(directory.FullName, "engine", "OpenRA.Game")))
					return directory.FullName;

				directory = directory.Parent;
			}

			throw new InvalidOperationException("Could not locate the repository root.");
		}
	}
}
