using System;
using System.Collections.Generic;
using System.IO;

using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

using HarmonyLib;

namespace GHPhaz42.InstantPickup;

/// <summary>
/// Reduces or eliminates the hold time required to pick up items.
/// </summary>
[BepInPlugin(ModGuid, ModName, ModVersion)]
public class InstantPickupMod : BaseUnityPlugin
{
	public const String ModGuid = "GHPhaz42.InstantPickup";
	public const String ModName = "Instant Pickup";
	public const String ModVersion = "1.1.0";

	private readonly Harmony _harmony = new(ModGuid);

	public static ConfigEntry<Boolean> ModEnabled;
	public static ConfigEntry<Single> HoldDuration;
	public static ConfigEntry<Boolean> DebugMode;

	private static ConfigFile _customConfig;
	public static ManualLogSource StaticLogger;

	private void Awake()
	{
		StaticLogger = Logger;

		String configPath = Path.Combine(Paths.ConfigPath, "InstantPickup.cfg");

		_customConfig = new ConfigFile(configPath, true);

		DebugMode = _customConfig.Bind("General", "EnableDebug", true, "Enables debug logging.");

		DebugLog($"Initializing... (Version {ModVersion})");

		try
		{
			ModEnabled = _customConfig.Bind("General", "ModEnabled", true, "Enables or disables the mod.");
			HoldDuration = _customConfig.Bind("General", "HoldDuration", 0.05f,
			"The duration in seconds to hold the button for pickup.\nMod Default: 0.05 | Base Game: Variable (usually 1.0+)\nValid Range: 0.0 to 5.0");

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
		if (DebugMode.Value && StaticLogger != null)
			StaticLogger.LogInfo(message);
	}
}

[HarmonyPatch(typeof(InputsManager), "Awake")]
public static class InputsManagerPatches
{
	private static readonly HashSet<TriggerAction.TYPE> ActionsToAccelerate =
	[
		TriggerAction.TYPE.TakeHold
        // TriggerAction.TYPE.PickUpHold (Excluded; mechanics unclear/unverified)

    ];

	static void Postfix(InputsManager __instance)
	{
		if (!InstantPickupMod.ModEnabled.Value)
			return;

		Dictionary<Int32, InputActionData[]> dictionary = Traverse.Create(__instance)
								 .Field("m_ActionsByInputAction")
								 .GetValue<Dictionary<Int32, InputActionData[]>>();

		if (dictionary == null)
			return;

		Int32 count = 0;
		Single targetDuration = InstantPickupMod.HoldDuration.Value;

		foreach (InputActionData[] actionArray in dictionary.Values)
		{
			if (actionArray == null)
				continue;

			foreach (InputActionData actionData in actionArray)
			{
				if (actionData == null)
					continue;

				if (ActionsToAccelerate.Contains(actionData.m_TriggerAction))
				{
					if (actionData.m_Hold > 0f)
					{
						Single oldVal = actionData.m_Hold;
						actionData.m_Hold = targetDuration;
						count++;

						InstantPickupMod.DebugLog($"Modified Action '{actionData.m_TriggerAction}': {oldVal:F2}s -> {targetDuration:F2}s");
					}
				}
			}
		}

		InstantPickupMod.DebugLog($"Adjusted {count} input actions to {targetDuration}s hold time.");
	}
}