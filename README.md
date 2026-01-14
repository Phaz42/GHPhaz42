# Green Hell Mods (GHPhaz42)

A collection of quality-of-life mods for the survival game **[Green Hell](https://store.steampowered.com/app/815370/Green_Hell/)**.

This repository contains the source code for the mods listed below. For installation instructions, binary downloads, and detailed user guides, please visit the respective Nexus Mods pages.

## 📂 The Mods

### 🎒 Auto Sort Backpack
Automatically organizes your backpack inventory by size and type to maximize space efficiency. Also allows for configuration of maximum carry weight.
* **Download:** [Nexus Mods - Auto Sort Backpack](https://www.nexusmods.com/greenhell/mods/73)

### 🔥 Better Torches
Better lighting for Handheld and Wall torches with separate settings. Adjust range and brightness on-the-fly using simple in-game controls.
* **Download:** [Nexus Mods - Better Torches](https://www.nexusmods.com/greenhell/mods/65)

### ⚡ Instant Liana Pickup
Removes the annoying hold delay when gathering Liana. Makes pickup nearly instant (0.05s) while keeping the animation.
* **Download:** [Nexus Mods - Instant Liana Pickup](https://www.nexusmods.com/greenhell/mods/64)

### ⏩ Straight Into Hell (Skip Intro and Auto Load)
Takes you Straight Into Hell, by skipping startup logos and (optionally) auto-loading your last save file, bypassing the main menu.
* **Download:** [Nexus Mods - Straight Into Hell](https://www.nexusmods.com/greenhell/mods/66)

---

## 🛠️ Developer Notes

This solution is built for **Visual Studio 2026** (or newer) and uses the modern `.slnx` solution format.

### 🧱 Building from Source

To comply with copyright regulations, proprietary game and library DLLs are **not included** in this repository.

1.  **Clone the repository.**
2.  Create a folder named **`Includes`** in the root directory.
3.  **Copy the following files** from your *Green Hell* installation (`GH_Data/Managed`) into `Includes`:
    * `Assembly-CSharp.dll`
    * `UnityEngine.dll`
    * `UnityEngine.CoreModule.dll`
    * `UnityEngine.InputLegacyModule.dll`
    * `UnityEngine.PhysicsModule.dll`
    * `UnityEngine.UI.dll`
    * `UnityEngine.UIModule.dll`
4.  **Copy the following files** from your BepInEx installation (`BepInEx/core`) into `Includes`:
    * `BepInEx.dll`
    * `0Harmony.dll`

Once these files are in place, open `GHPhaz42.slnx` in Visual Studio 2026 and build the solution.

### 🚀 Optional: Automatic Deployment

Developers can configure the project to automatically copy the compiled DLLs to their local game directory after a successful build.

1.  Create a new file named `LocalDeploy.props` in the root directory of the solution.
2.  Paste the following content, adjusting the path to your installation:

```xml
<Project>
  <PropertyGroup>
    <GreenHellModDir>C:\Steam\steamapps\common\Green Hell\BepInEx\plugins</GreenHellModDir>
  </PropertyGroup>
</Project>
```

## ⚖️ License

This project is licensed under the **Mozilla Public License 2.0**.

All source code files (`.cs`) in this repository are subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
