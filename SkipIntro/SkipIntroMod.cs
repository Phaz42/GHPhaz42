using System;
using System.IO;

using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

using HarmonyLib;

using UnityEngine;
using UnityEngine.UI;

namespace GHPhaz42.SkipIntro;

/// <summary>
/// Skips introductory logos and optionally loads the save game automatically.
/// </summary>
[BepInPlugin(ModGuid, ModName, ModVersion)]
public class SkipIntroMod : BaseUnityPlugin
{
	public const String ModGuid = "GHPhaz42.SkipIntro";
	public const String ModName = "Skip Intro";
	public const String ModVersion = "1.0.1";

	private readonly Harmony _harmony = new(ModGuid);

	public static ConfigEntry<Boolean> ModEnabled;
	public static ConfigEntry<Boolean> SkipLogos;
	public static ConfigEntry<Boolean> AutoContinue;
	public static ConfigEntry<Boolean> DebugMode;

	private static ConfigFile _customConfig;
	public static ManualLogSource StaticLogger;

	public static Boolean HasAutoContinued = false;

	private void Awake()
	{
		StaticLogger = Logger;

		String configPath = Path.Combine(Paths.ConfigPath, "SkipIntro.cfg");
		_customConfig = new ConfigFile(configPath, true);

		DebugMode = _customConfig.Bind("Debug", "EnableDebugLog", false, "Enables detailed logging.");
		DebugLog($"Initializing... (Version {ModVersion})");

		try
		{
			ModEnabled = _customConfig.Bind("General", "ModEnabled", true, "Enables or disables the mod.");

			SkipLogos = _customConfig.Bind("General", "SkipLogos", true,
				"If true, skips the Company and Game logo animations on startup.");

			AutoContinue = _customConfig.Bind("General", "AutoContinue", false,
				"If true, automatically loads the last save (Continue) when the game starts.\nOnly applies to the first launch.");

			_harmony.PatchAll();
			DebugLog("Patching complete.");
		}
		catch (Exception ex)
		{
			Logger.LogError($"Startup Error: {ex.Message}");
		}
	}

	public static void DebugLog(String message)
	{
		if (StaticLogger != null && DebugMode != null && DebugMode.Value)
			StaticLogger.LogInfo(message);
	}
}

// === PATCHES ===

[HarmonyPatch(typeof(MainMenu))]
public static class MainMenuPatches
{
	// 1. SKIP LOGOS
	// Sets the company logo flag to true immediately to bypass the intro sequence.
	[HarmonyPatch("Awake")]
	[HarmonyPrefix]
	static void AwakePrefix(MainMenu __instance)
	{
		if (SkipIntroMod.ModEnabled == null || !SkipIntroMod.ModEnabled.Value)
			return;

		if (SkipIntroMod.SkipLogos.Value)
		{
			if (GreenHellGame.Instance != null && !GreenHellGame.Instance.m_WasCompanyLogo)
			{
				SkipIntroMod.DebugLog("Skipping Intro Logos...");
				GreenHellGame.Instance.m_WasCompanyLogo = true;
			}
		}
	}

	// 2. HIDE UI ELEMENTS
	// Hides banners and buttons if auto-continue is set, preventing visual flicker before load.
	[HarmonyPatch("Start")]
	[HarmonyPostfix]
	static void StartPostfix(MainMenu __instance)
	{
		if (SkipIntroMod.ModEnabled == null || !SkipIntroMod.ModEnabled.Value)
			return;

		if (SkipIntroMod.AutoContinue.Value && !SkipIntroMod.HasAutoContinued)
		{
			SkipIntroMod.DebugLog("Hiding UI for seamless transition...");

			// A. Hide Buttons (Standard Text Alpha)
			MenuScreen.s_ButtonsAlpha = 0f;
			MenuScreen.s_ButtonsHighlightedAlpha = 0f;
			MenuScreen.s_InactiveButtonsAlpha = 0f;

			// B. Hide Banners & Version
			SetObjActive(__instance.m_GameVersion, false);
			SetObjActive(__instance.m_WishlistBaner, false);
			SetObjActive(__instance.m_FollowUsBaner, false);
			SetObjActive(__instance.m_MiniBanerRotator, false);
		}
	}

	static void SetObjActive(Component component, Boolean active)
	{
		if (component != null && component.gameObject != null)
			component.gameObject.SetActive(active);
	}

	// 3. EXECUTE BYPASS & RESTORE
	// Checks every frame if the menu is ready, then triggers the Continue logic.
	[HarmonyPatch("Update")]
	[HarmonyPostfix]
	static void UpdatePostfix(MainMenu __instance)
	{
		if (SkipIntroMod.ModEnabled == null || !SkipIntroMod.ModEnabled.Value)
			return;
		if (!SkipIntroMod.AutoContinue.Value)
			return;
		if (SkipIntroMod.HasAutoContinued)
			return;

		Boolean internalButtonsActive = Traverse.Create(__instance).Field("m_ButtonsActive").GetValue<Boolean>();

		if (internalButtonsActive)
		{
			SkipIntroMod.HasAutoContinued = true; // Mark done

			// Setup SinglePlayer Mode context
			if (GreenHellGame.Instance != null && GreenHellGame.Instance.m_Settings != null)
			{
				GreenHellGame.Instance.m_OnlyTutorial = false;
				GreenHellGame.Instance.m_Settings.m_GameVisibility = P2PGameVisibility.Singleplayer;
				_ = Traverse.Create(typeof(MainMenuChooseMode))
						.Field("s_DisplayMode")
						.SetValue(MainMenuChooseMode.MainMenuChooseModeType.Singleplayer);
			}

			if (__instance.m_ContinueLogic != null)
			{
				// Force logic update to find save
				__instance.m_ContinueLogic.UpdateButton();

				// Immediately hide button to prevent frame flicker
				__instance.m_Continue?.gameObject.SetActive(false);

				// Check if save exists using reflection
				System.Object saveInfo = Traverse.Create(__instance.m_ContinueLogic).Field("m_LastSavedGameInfo").GetValue();
				Boolean hasSave = saveInfo != null;

				if (hasSave)
				{
					SkipIntroMod.DebugLog("Save found. Loading...");
					__instance.m_ContinueLogic.OnButtonPressed();
				}
				else
				{
					// Fallback: Restore UI if no save found
					SkipIntroMod.DebugLog("No save found. Restoring UI...");
					RestoreUI(__instance);
				}
			}
		}
	}

	static void RestoreUI(MainMenu menu)
	{
		// 1. Restore Button Alphas
		if (menu.m_StartStory != null)
		{
			Button btn = menu.m_StartStory.GetComponentInChildren<Button>();
			if (btn != null)
			{
				MenuScreen.s_ButtonsAlpha = btn.colors.normalColor.a;
				MenuScreen.s_ButtonsHighlightedAlpha = btn.colors.highlightedColor.a;
				MenuScreen.s_InactiveButtonsAlpha = MenuScreen.s_ButtonsAlpha * 0.5f;
			}
		}

		// 2. Re-enable Banners & Version
		SetObjActive(menu.m_GameVersion, true);
		SetObjActive(menu.m_WishlistBaner, true);
		SetObjActive(menu.m_FollowUsBaner, true);
		SetObjActive(menu.m_MiniBanerRotator, true);
	}
}