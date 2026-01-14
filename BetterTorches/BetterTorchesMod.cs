using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

using Enums;

using HarmonyLib;

using UnityEngine;

namespace GHPhaz42.BetterTorches;

/// <summary>
/// Improves torch mechanics by allowing runtime adjustment of range/intensity and preventing input conflicts.
/// </summary>
[BepInPlugin(ModGuid, ModName, ModVersion)]
public class BetterTorchesMod : BaseUnityPlugin
{
	public const String ModGuid = "GHPhaz42.BetterTorches";
	public const String ModName = "Better Torches";
	public const String ModVersion = "1.0.0";

	private readonly Harmony _harmony = new(ModGuid);

	public static ConfigEntry<Boolean> ModEnabled;
	public static ConfigEntry<Boolean> DebugMode;

	// Handheld Settings
	public static ConfigEntry<Single> HandheldRange;
	public static ConfigEntry<Single> HandheldIntensity;

	// Holder/Placed Settings
	public static ConfigEntry<Single> HolderRange;
	public static ConfigEntry<Single> HolderIntensity;

	private static ConfigFile _customConfig;
	public static ManualLogSource StaticLogger;

	// Global State
	public static Boolean IsModConsumingInput = false;
	public static Boolean IsInternalCheck = false;

	// Reflection Cache
	private static MethodInfo _hudAddMessageMethod;
	private static Type _hudIconEnum;

	// Input State Tracking
	private HashSet<InputsManager.InputAction> _activeActionsLastFrame = [];
	private Single _lastInputTime = 0f;
	private Boolean _wasBlockingLastFrame = false;

	private void Awake()
	{
		StaticLogger = Logger;
		DebugLog($"Initializing... (Version {ModVersion})");

		try
		{
			String configPath = Path.Combine(Paths.ConfigPath, "BetterTorches.cfg");
			_customConfig = new ConfigFile(configPath, true);

			ModEnabled = _customConfig.Bind("General", "ModEnabled", true, "Enables or disables the mod.");
			DebugMode = _customConfig.Bind("Debug", "EnableDebugLog", false, "Enables detailed logging.");

			// Handheld Defaults
			HandheldRange = _customConfig.Bind("Handheld", "HandheldRange", 3.0f,
				"Radius multiplier for torches held by the player.\nBase Game Default: 1.0\nMod Default: 3.0\nValid Range: 0.0 to 5.0");

			HandheldIntensity = _customConfig.Bind("Handheld", "HandheldIntensity", 1.2f,
				"Brightness multiplier for torches held by the player.\nBase Game Default: 1.0\nMod Default: 1.2\nValid Range: 0.0 to 5.0");

			// Holder Defaults
			HolderRange = _customConfig.Bind("Holder", "HolderRange", 1.4f,
				"Radius multiplier for torches in wall holders or stands.\nBase Game Default: 1.0\nMod Default: 1.4\nValid Range: 0.0 to 5.0");

			HolderIntensity = _customConfig.Bind("Holder", "HolderIntensity", 0.8f,
				"Brightness multiplier for torches in wall holders or stands.\nBase Game Default: 1.0\nMod Default: 0.8\nValid Range: 0.0 to 5.0");

			ValidateConfig();

			_harmony.PatchAll();
			DebugLog("Patching complete.");

			InitializeReflection();
		}
		catch (Exception ex)
		{
			Logger.LogError($"Startup Error: {ex.Message}");
		}
	}

	private void ValidateConfig()
	{
		Boolean changed = false;

		void Check(ConfigEntry<Single> entry, Single def, String name)
		{
			if (Single.IsNaN(entry.Value) || entry.Value < 0.0f || entry.Value > 5.0f)
			{
				StaticLogger.LogWarning($"Invalid {name} value '{entry.Value}'. Resetting to default {def}.");
				entry.Value = def;
				changed = true;
			}
		}

		Check(HandheldRange, 1.4f, "Handheld Range");
		Check(HandheldIntensity, 0.8f, "Handheld Intensity");
		Check(HolderRange, 1.4f, "Holder Range");
		Check(HolderIntensity, 0.8f, "Holder Intensity");

		if (changed)
			_customConfig.Save();
	}

	private void InitializeReflection()
	{
		try
		{
			_hudIconEnum = AccessTools.TypeByName("HUDMessageIcon") ?? AccessTools.TypeByName("Enums.HUDMessageIcon");
			if (_hudIconEnum == null)
				return;

			Type nullableColor = typeof(Nullable<>).MakeGenericType(typeof(Color));

			_hudAddMessageMethod = AccessTools.Method(typeof(HUDMessages), "AddMessage", new Type[] {
				typeof(String), nullableColor, _hudIconEnum, typeof(String), typeof(List<Int32>)
			});
		}
		catch (Exception ex)
		{
			StaticLogger.LogError($"[UI INIT] Reflection setup failed: {ex.Message}");
		}
	}

	private void Update()
	{
		IsModConsumingInput = false;

		if (!ModEnabled.Value)
			return;

		if (MainLevel.Instance == null || MainLevel.Instance.IsPause() || Player.Get() == null)
			return;

		// 1. Analyze Hands to determine context
		Item rightItem = Player.Get().GetCurrentItem(Hand.Right);
		Item leftItem = Player.Get().GetCurrentItem(Hand.Left);

		Boolean isHoldingTorch = rightItem != null && rightItem.m_Info.IsTorch();
		Boolean isStrictlyEmptyHanded = rightItem == null && leftItem == null;

		// 2. Logic Gate: Must hold torch OR be completely empty handed to configure
		if (!isHoldingTorch && !isStrictlyEmptyHanded)
		{
			_wasBlockingLastFrame = false;
			_activeActionsLastFrame.Clear();
			return;
		}

		// 3. Activation Check (Block Button)
		Boolean isBlocking = InputsManager.Get().IsActionActive(InputsManager.InputAction.Block);

		if (!isBlocking)
		{
			_wasBlockingLastFrame = false;
			_activeActionsLastFrame.Clear();
			return;
		}

		// === MOD ACTIVE ===
		IsModConsumingInput = true;

		if (!_wasBlockingLastFrame)
		{
			SeedInputCache();
			_wasBlockingLastFrame = true;
			return;
		}

		if (Time.time - _lastInputTime < 0.15f)
			return;

		IsInternalCheck = true;

		// Capture Inputs
		Boolean isModifierHeld = InputsManager.Get().IsActionActive(TriggerAction.TYPE.Expand);
		Boolean dRight = CheckActionDown(InputsManager.InputAction.DPadRight);
		Boolean dLeft = CheckActionDown(InputsManager.InputAction.DPadLeft);
		Boolean sUp = CheckActionDown(InputsManager.InputAction.ScrollUp);
		Boolean sDown = CheckActionDown(InputsManager.InputAction.ScrollDown);
		Boolean prev = CheckActionDown(InputsManager.InputAction.PrevItem);
		Boolean next = CheckActionDown(InputsManager.InputAction.NextItem);

		IsInternalCheck = false;

		Single direction = 0f;

		if (dRight)
			direction = 0.2f;
		else if (dLeft)
			direction = -0.2f;
		else if (sUp)
			direction = 0.2f;
		else if (sDown)
			direction = -0.2f;
		else if (prev)
			direction = 0.2f;
		else if (next)
			direction = -0.2f;

		if (direction != 0f)
		{
			_lastInputTime = Time.time;

			// Determine which settings to modify
			ConfigEntry<Single> targetRange = isHoldingTorch ? HandheldRange : HolderRange;
			ConfigEntry<Single> targetIntensity = isHoldingTorch ? HandheldIntensity : HolderIntensity;

			String modeText = isHoldingTorch ? "Handheld" : "Global";

			if (isModifierHeld)
			{
				// Adjust Intensity
				Single rawValue = targetIntensity.Value + direction;
				Single roundedValue = (Single)Math.Round(rawValue * 5.0f) / 5.0f;
				Single newValue = Mathf.Clamp(roundedValue, 0.0f, 5.0f);

				if (Mathf.Abs(newValue - targetIntensity.Value) > 0.001f)
				{
					targetIntensity.Value = newValue;
					DebugLog($"[{modeText}] Intensity changed to {newValue:F1}x");
					ShowHUDMessage($"{modeText} Intensity: {newValue:F1}x");
					_customConfig.Save();
				}
			}
			else
			{
				// Adjust Range
				Single rawValue = targetRange.Value + direction;
				Single roundedValue = (Single)Math.Round(rawValue * 5.0f) / 5.0f;
				Single newValue = Mathf.Clamp(roundedValue, 0.0f, 5.0f);

				if (Mathf.Abs(newValue - targetRange.Value) > 0.001f)
				{
					targetRange.Value = newValue;
					DebugLog($"[{modeText}] Range changed to {newValue:F1}x");
					ShowHUDMessage($"{modeText} Range: {newValue:F1}x");
					_customConfig.Save();
				}
			}
		}

		CleanupInputCache();
	}

	private void SeedInputCache()
	{
		IsInternalCheck = true;
		_activeActionsLastFrame.Clear();
		foreach (InputsManager.InputAction action in Enum.GetValues(typeof(InputsManager.InputAction)))
		{
			if (InputsManager.Get().IsActionActive(action))
				_ = _activeActionsLastFrame.Add(action);
		}

		IsInternalCheck = false;
	}

	private Boolean CheckActionDown(InputsManager.InputAction action)
	{
		Boolean isActive = InputsManager.Get().IsActionActive(action);
		if (isActive)
		{
			if (_activeActionsLastFrame.Contains(action))
				return false;
			_ = _activeActionsLastFrame.Add(action);
			return true;
		}
		else
		{
			_ = _activeActionsLastFrame.Remove(action);
			return false;
		}
	}

	private void CleanupInputCache()
	{
		IsInternalCheck = true;
		_ = _activeActionsLastFrame.RemoveWhere(a => !InputsManager.Get().IsActionActive(a));
		IsInternalCheck = false;
	}

	public static void DebugLog(String message)
	{
		if (DebugMode.Value && StaticLogger != null)
			StaticLogger.LogInfo(message);
	}

	private void ShowHUDMessage(String text)
	{
		// Try reflection method first
		if (_hudAddMessageMethod != null && _hudIconEnum != null)
		{
			try
			{
				HUDMessages hudInstance = HUDMessages.Get();
				if (hudInstance != null)
				{
					System.Object iconValue = Enum.ToObject(_hudIconEnum, 0);
					_ = _hudAddMessageMethod.Invoke(hudInstance, new System.Object[] { text, null, iconValue, "", null });
					return;
				}
			}
			catch { }
		}

		// Fallback to simple HUDInfoLog
		try
		{
			HUDInfoLog infoLog = HUDInfoLog.Get();
			if (infoLog != null)
				_ = Traverse.Create(infoLog).Method("AddMessage", new System.Object[] { text }).GetValue();
		}
		catch { }
	}
}

// === PATCHES ===

// Applies the custom range/intensity values to Torch lights
[HarmonyPatch(typeof(Torch), "UpdateLightNoise")]
public static class TorchLightPatch
{
	private static FieldInfo _lightsListField;
	private static FieldInfo _defaultRangeField;
	private static FieldInfo _lightField;

	static void Postfix(Torch __instance)
	{
		if (!BetterTorchesMod.ModEnabled.Value)
			return;

		// Cache reflection fields lazily
		if (_lightsListField == null)
		{
			_lightsListField = AccessTools.Field(typeof(Torch), "m_Lights");
			Type torchLightDataType = typeof(Torch).Assembly.GetType("TorchLightData");
			if (torchLightDataType != null)
			{
				_lightField = AccessTools.Field(torchLightDataType, "m_Light");
				_defaultRangeField = AccessTools.Field(torchLightDataType, "m_DefaultRange");
			}
		}

		if (_lightsListField.GetValue(__instance) is not IList lightsList)
			return;

		// Check if this torch is currently held by the player
		Boolean isHandheld = false;
		if (Player.Get() != null)
		{
			Item playerItem = Player.Get().GetCurrentItem(Hand.Right);
			if (playerItem != null && playerItem == __instance)
			{
				isHandheld = true;
			}
		}

		// Apply settings based on state
		Single rangeMult = isHandheld ? BetterTorchesMod.HandheldRange.Value : BetterTorchesMod.HolderRange.Value;
		Single intensityMult = isHandheld ? BetterTorchesMod.HandheldIntensity.Value : BetterTorchesMod.HolderIntensity.Value;

		foreach (System.Object lightData in lightsList)
		{
			if (lightData == null)
				continue;
			Light light = _lightField.GetValue(lightData) as Light;
			if (light != null)
			{
				Single defaultRange = (Single)_defaultRangeField.GetValue(lightData);
				light.range += defaultRange * (rangeMult - 1.0f);
				light.intensity *= intensityMult;
			}
		}
	}
}

// Blocks game inputs when the mod is configuring settings
[HarmonyPatch(typeof(InputsManager))]
public static class InputBlockerPatch
{
	private static readonly HashSet<InputsManager.InputAction> BlockedActions =
	[
		InputsManager.InputAction.NextItem,
		InputsManager.InputAction.PrevItem,
		InputsManager.InputAction.WheelSelect,
		InputsManager.InputAction.ScrollUp,
		InputsManager.InputAction.ScrollDown,
		InputsManager.InputAction.DPadLeft,
		InputsManager.InputAction.DPadRight
	];

	private static readonly HashSet<InputsManager.InputAction> AttackActions =
	[
		InputsManager.InputAction.ItemSwing,
		InputsManager.InputAction.MeleeAttack,
		InputsManager.InputAction.ItemThrow
	];

	[HarmonyPatch("GetActionValue", new Type[] { typeof(InputsManager.InputAction) })]
	[HarmonyPrefix]
	static Boolean PrefixGetActionValue(InputsManager.InputAction action, ref Single __result)
	{
		if (!BetterTorchesMod.ModEnabled.Value)
			return true;
		if (BetterTorchesMod.IsInternalCheck)
			return true;

		if (BetterTorchesMod.IsModConsumingInput && BlockedActions.Contains(action))
		{
			__result = 0f;
			return false;
		}

		if (AttackActions.Contains(action) && InputsManager.IsMouseOverUI())
		{
			__result = 0f;
			return false;
		}

		return true;
	}

	[HarmonyPatch("OnAction")]
	[HarmonyPrefix]
	static Boolean PrefixOnAction(InputActionData action)
	{
		if (!BetterTorchesMod.ModEnabled.Value)
			return true;
		if (BetterTorchesMod.IsInternalCheck)
			return true;

		if (BetterTorchesMod.IsModConsumingInput && action != null && BlockedActions.Contains(action.m_Action))
		{
			return false;
		}

		if (action != null && AttackActions.Contains(action.m_Action) && InputsManager.IsMouseOverUI())
		{
			return false;
		}

		return true;
	}
}