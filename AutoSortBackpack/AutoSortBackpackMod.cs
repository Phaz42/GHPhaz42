using System;
using System.IO;

using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;

using Enums;

using HarmonyLib;

using UnityEngine;

namespace GHPhaz42.AutoSortBackpack;

/// <summary>
/// Automatically sorts the backpack content and adjusts weight limits.
/// </summary>
[BepInPlugin(ModGuid, ModName, ModVersion)]
public class AutoSortBackpackMod : BaseUnityPlugin
{
	public const String ModGuid = "GHPhaz42.AutoSortBackpack";
	public const String ModName = "Auto Sort Backpack";
	public const String ModVersion = "1.1.0";

	private readonly Harmony _harmony = new(ModGuid);

	public static ConfigEntry<Single> BackpackMaxWeight;
	public static ConfigEntry<Boolean> SortBackpackOnOpen;
	public static ConfigEntry<Boolean> SortBackpackOnInsert;
	public static ConfigEntry<Boolean> DebugMode;

	private static ConfigFile _customConfig;
	public static ManualLogSource StaticLogger;
	public static AutoSortBackpackMod Instance;

	// State Tracking
	public static Boolean IsSorting = false;
	public static Boolean BackpackIsOpen = false;
	public static Boolean LoadingComplete = false;
	public static Int32 LoadingStage = 0;

	// Dragging State
	public static Boolean IsDragging = false;
	public static Boolean DraggedFromExternalSource = false;
	public static Single LastDragTime = 0f;

	private Boolean _timerRunning = false;
	private Single _timerElapsed = 0f;

	private void Awake()
	{
		Instance = this;
		StaticLogger = Logger;

		String configPath = Path.Combine(Paths.ConfigPath, "AutoSortBackpack.cfg");
		_customConfig = new ConfigFile(configPath, true);

		DebugMode = _customConfig.Bind("Debug", "EnableDebugLog", false, "Enables detailed logging.");
		DebugLog($"Initializing... (Version {ModVersion})");

		try
		{
			// Backpack Configuration
			BackpackMaxWeight = _customConfig.Bind("Backpack", "MaxWeight", 75f, "Maximum carry weight.");
			SortBackpackOnOpen = _customConfig.Bind("Backpack", "SortOnOpen", true, "Automatically sort the Player Backpack when opening or switching tabs.");
			SortBackpackOnInsert = _customConfig.Bind("Backpack", "SortOnInsert", false, "Automatically sort the Backpack when adding items from outside (Ground/Chests).");

			LogConfig();

			_harmony.PatchAll();
			DebugLog("Logging Hooks Installed.");
		}
		catch (Exception ex)
		{
			Logger.LogError($"CRITICAL STARTUP ERROR: {ex.Message}");
		}
	}

	private void LogConfig()
	{
		DebugLog("=== Current Configuration ===");
		DebugLog($"BackpackMaxWeight: {BackpackMaxWeight.Value}");
		DebugLog($"SortBackpackOnOpen: {SortBackpackOnOpen.Value}");
		DebugLog($"SortBackpackOnInsert: {SortBackpackOnInsert.Value}");
		DebugLog("=============================");
	}

	private void Update()
	{
		if (_timerRunning && !LoadingComplete)
		{
			_timerElapsed += Time.deltaTime;
			if (_timerElapsed >= 5.0f)
			{
				LoadingComplete = true;
				_timerRunning = false;

				StaticLogger?.LogInfo($"[{DateTime.Now:HH:mm:ss.fff}] Loading Complete (5s Timer Finished). Mod Functionality Enabled.");

				ApplyGameplaySettings();
				this.enabled = false;
			}
		}
	}

	public void StartPostLoadTimer()
	{
		_timerElapsed = 0f;
		_timerRunning = true;
	}

	private void ApplyGameplaySettings()
	{
		if (InventoryBackpack.Get() != null)
		{
			Single newWeight = BackpackMaxWeight.Value;
			InventoryBackpack backpack = InventoryBackpack.Get();

			backpack.m_MaxWeight = newWeight;

			// Adjust critical/overload thresholds relative to new max weight
			Traverse t = Traverse.Create(backpack);
			_ = t.Field("m_CriticalWeight").SetValue(0.9f * newWeight);
			_ = t.Field("m_OverloadWeight").SetValue(0.7f * newWeight);

			DebugLog($"Applied Backpack Weight: {newWeight}");
		}
	}

	// === BACKPACK SORT ===
	public static void TriggerBackpackSort(Boolean force = false)
	{
		if (!LoadingComplete || !BackpackIsOpen || IsSorting)
			return;

		// Validation: Should we sort?
		if (!force)
		{
			if (IsDragging)
				return;

			Boolean isPostDropEvent = Time.time - LastDragTime < 0.5f;

			if (isPostDropEvent)
			{
				if (!SortBackpackOnInsert.Value || !DraggedFromExternalSource)
					return;
			}
			else
			{
				if (!SortBackpackOnOpen.Value)
					return;
			}
		}
		else
		{
			if (!SortBackpackOnOpen.Value)
				return;
		}

		InventoryBackpack backpack = InventoryBackpack.Get();
		if (backpack == null)
			return;

		// We rely on the SortSafetyPatches (below) to toggle IsSorting.
		// This ensures that whether we call it, or the Game calls it (Manual Sort),
		// the flag is always correct and prevents recursion.
		DebugLog(">>> TriggerBackpackSort: Start");
		backpack.SortItemsBySize();
		DebugLog("<<< TriggerBackpackSort: End");
	}

	public static void DebugLog(String message)
	{
		if (LoadingStage >= 1 && !LoadingComplete)
			return;

		// FILTER: Suppress logging while a sort is active to avoid spamming 
		if (IsSorting)
			return;

		if (StaticLogger != null && DebugMode != null && DebugMode.Value)
		{
			String timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
			StaticLogger.LogInfo($"[{timestamp}] {message}");
		}
	}
}

// === SORTING SAFETY ===
// These patches ensure we know when a sort is happening, regardless of who triggered it (Mod or Player).
// This breaks the recursion loop: Manual Sort -> UI Refresh -> Mod Sort -> Manual Sort...
[HarmonyPatch(typeof(InventoryBackpack))]
public static class SortSafetyPatches
{
	[HarmonyPatch("SortItemsBySize")]
	[HarmonyPrefix]
	public static void SortPrefix()
	{
		AutoSortBackpackMod.IsSorting = true;
	}

	[HarmonyPatch("SortItemsBySize")]
	[HarmonyPostfix]
	public static void SortPostfix()
	{
		AutoSortBackpackMod.IsSorting = false;
	}
}

// === BACKPACK UI LOGGING & SORTING ===
[HarmonyPatch(typeof(HUDBackpack))]
public static class BackpackUILogger
{
	[HarmonyPatch("OnShow")]
	[HarmonyPostfix]
	public static void OnShowPostfix()
	{
		AutoSortBackpackMod.DebugLog(">>> [Backpack UI] OPEN");
		AutoSortBackpackMod.BackpackIsOpen = true;
		AutoSortBackpackMod.TriggerBackpackSort(true);
	}

	[HarmonyPatch("OnHide")]
	[HarmonyPostfix]
	public static void OnHidePostfix()
	{
		AutoSortBackpackMod.DebugLog("<<< [Backpack UI] CLOSE");
		AutoSortBackpackMod.BackpackIsOpen = false;
	}

	[HarmonyPatch("SetupPocket")]
	[HarmonyPostfix]
	public static void SetupPocketPostfix(BackpackPocket pocket)
	{
		// If a sort is already running (e.g. Manual 'Y' press), IsSorting will be true.
		// TriggerBackpackSort will see that and exit immediately, preventing the bug.
		AutoSortBackpackMod.DebugLog($"=== [Backpack UI] Switched Tab to: {pocket}");
		AutoSortBackpackMod.TriggerBackpackSort(false);
	}
}

// === INVENTORY LOGIC LOGGING ===
[HarmonyPatch(typeof(InventoryBackpack))]
public static class BackpackInventoryLogger
{
	[HarmonyPatch("InsertItem")]
	[HarmonyPostfix]
	public static void InsertItemPostfix(Item item, InsertResult __result)
	{
		if (__result == InsertResult.Ok && item != null)
		{
			String itemName = item.m_Info != null ? item.m_Info.m_ID.ToString() : item.name;
			AutoSortBackpackMod.DebugLog($"+++ [Inventory] Added Item: {itemName}");
		}
	}

	[HarmonyPatch("RemoveItem", [typeof(Item), typeof(Boolean)])]
	[HarmonyPrefix]
	public static void RemoveItemPrefix(InventoryBackpack __instance, Item item)
	{
		if (item != null && __instance.m_Items.Contains(item))
		{
			String itemName = item.m_Info != null ? item.m_Info.m_ID.ToString() : item.name;
			AutoSortBackpackMod.DebugLog($"--- [Inventory] Removed Item: {itemName}");
		}
	}
}

// === INTERACTION LOGGING & DRAG DETECTION ===
[HarmonyPatch(typeof(Inventory3DManager))]
public static class HandInteractionLogger
{
	[HarmonyPatch("m_CarriedItem", MethodType.Setter)]
	[HarmonyPostfix]
	public static void CarriedItemSetterPostfix(Item value)
	{
		if (value != null)
		{
			AutoSortBackpackMod.IsDragging = true;
			String itemName = value.m_Info != null ? value.m_Info.m_ID.ToString() : value.name;
			String parentName = value.transform.parent != null ? value.transform.parent.name : "null";
			AutoSortBackpackMod.DraggedFromExternalSource = parentName != "InventoryBackpack";

			AutoSortBackpackMod.DebugLog($"[HAND] Started Dragging: {itemName} (Origin: {parentName})");
		}
		else
		{
			AutoSortBackpackMod.IsDragging = false;
			AutoSortBackpackMod.LastDragTime = Time.time;
			AutoSortBackpackMod.DebugLog("[HAND] Stopped Dragging (Placed or Dropped)");
		}
	}
}

// === LOAD SEQUENCE LOGGING ===
[HarmonyPatch(typeof(InventoryBackpack))]
public static class InventoryLoadLogger
{
	[HarmonyPatch("Awake")]
	[HarmonyPostfix]
	public static void AwakePostfix()
	{
		AutoSortBackpackMod.LoadingStage = 1;
		AutoSortBackpackMod.DebugLog("[LOAD SEQUENCE] 1. InventoryBackpack.Awake() - System Init");
	}

	[HarmonyPatch("Load")]
	[HarmonyPostfix]
	public static void LoadPostfix()
	{
		AutoSortBackpackMod.LoadingStage = 4;
		AutoSortBackpackMod.DebugLog("[LOAD SEQUENCE] 4. InventoryBackpack.Load() - Saved Data Populated");
	}

	[HarmonyPatch("OnPostLoadObjects")]
	[HarmonyPostfix]
	public static void PostLoadPostfix()
	{
		AutoSortBackpackMod.LoadingStage = 6;
		AutoSortBackpackMod.DebugLog("[LOAD SEQUENCE] 6. InventoryBackpack.OnPostLoadObjects() - Objects Ready. Starting Timer.");
		AutoSortBackpackMod.Instance?.StartPostLoadTimer();
	}
}

[HarmonyPatch(typeof(HUDManager))]
public static class HUDLoadLogger
{
	[HarmonyPatch("Init")]
	[HarmonyPostfix]
	public static void InitPostfix()
	{
		AutoSortBackpackMod.LoadingStage = 2;
		AutoSortBackpackMod.DebugLog("[LOAD SEQUENCE] 2. HUDManager.Init() - UI Initialized (Control imminent)");
	}
}

[HarmonyPatch(typeof(SaveGame))]
public static class LoadCycleLogger
{
	[HarmonyPatch("Load", [])]
	[HarmonyPrefix]
	public static void LoadPrefix()
	{
		AutoSortBackpackMod.LoadingStage = 3;
		AutoSortBackpackMod.DebugLog("[LOAD SEQUENCE] 3. SaveGame.Load() Initiated");
	}
}

[HarmonyPatch(typeof(Player))]
public static class PlayerLoadLogger
{
	[HarmonyPatch("OnPostLoadObjects")]
	[HarmonyPostfix]
	public static void PostLoadPostfix()
	{
		AutoSortBackpackMod.LoadingStage = 5;
		AutoSortBackpackMod.DebugLog("[LOAD SEQUENCE] 5. Player.OnPostLoadObjects()");
	}
}