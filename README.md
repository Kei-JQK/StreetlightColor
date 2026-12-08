# Streetlight Color — street lamp RGB colours for The Long Drive (RevaMP / BepInEx)

Version **0.3.0** · Target: The Long Drive beta **2024.11.26b_test**, TLD RevaMP **0.69.5**, BepInEx **5.4.23.5**  
Plugin GUID: `keijqk.streetlightcolor` · Licence: GPL-3.0 · [Changelog](CHANGELOG.md)

Recolour every street lamp on the road with three 0–255 RGB sliders. The bulb, the light cast on the road, and
the bloom halo around the bulb all follow the colour; a preview swatch on the right shows the mixed colour and its
hex value. Changes apply live, no restart.

![Comparison](screenshots/comparison.png)

![Settings](screenshots/settings.png)

| Vanilla warm white | Cyan 0,200,255 | Red 255,40,0 |
| --- | --- | --- |
| ![](screenshots/vanilla.png) | ![](screenshots/cyan.png) | ![](screenshots/red.png) |

## Settings

Open **Mods → Streetlight Color → Settings** (in the main menu's mods list).

| Setting | Meaning | Vanilla | Default |
| --- | --- | --- | --- |
| `Enabled` | Whole mod on/off; turning it off restores the game's colours immediately | on | on |
| `Red` | Red channel, 0–255 slider | 231 | 231 |
| `Green` | Green channel, 0–255 slider | 217 | 217 |
| `Blue` | Blue channel, 0–255 slider | 171 | 171 |

The defaults (231/217/171) are the vanilla warm sodium white, so a fresh install looks unchanged. The three rows
are real sliders with a gradient track, a value readout, and one preview swatch on the right of the section; drag a
slider and the lamp colour and preview update immediately. The preview also shows the current hex value.

The slider rows are drawn by a small Harmony prefix on RevaMP's private `ModsScreen.Control` method, and the
section preview by a postfix on `OpenModSettings`. The card is recognised by this mod's id, and every patch is bound
by parameter position, not by parameter name. They only change this mod's three entries; every other mod's settings
use RevaMP's normal controls. If a future RevaMP renames those methods, the patch is skipped, a warning is logged,
and the rows fall back to the normal BepInEx config fields; the lamp recolouring itself keeps working. Without
RevaMP there is no mods settings card at all, but the mod still recolours lamps from its config file. The values are
saved in `BepInEx\config\keijqk.streetlightcolor.cfg`; a slider drag writes the file once, when the drag ends.

## What it changes

In the TEST save's 2023-terrain map there are 54 street lamps, each laid out as:

```
Map_Test(Clone)/.../villanyoszlop/villanyoszlop 1/Lamp/Spot Light
```

The mod writes only:

```
Light.color             = the configured RGB
material._EmissionColor = original emission * (configured RGB / original light colour)
```

At the default RGB the emission matches the vanilla value per channel to 8-bit rounding. For custom colours the
bulb keeps its original HDR brightness, so cyan/red/purple still glow instead of turning muddy.

Every bulb that uses the same source material shares **one** private copy (`Izzo (StreetlightColor)`), not one per
lamp, and no other mesh using `Izzo` is tinted. The copy is destroyed when the lamps go away, when the mod is
disabled, or when a scene loads; the mod also releases copies left behind by an unloaded road chunk. No game files
are changed and no save data is touched.

### When new lamps are picked up

Street lamps run no per-frame script of their own, so nothing reports a road chunk that just loaded. The mod looks at
the lamps instead of polling the whole scene every second:

- **at nightfall:** a Harmony postfix on `mainscript.ChLights`, the game's day/night switch for the lamps;
- **a few times a second:** a small sample of the scene's lights, which leaves the work over a lamp's materials to
  the walk that only runs when an untracked street lamp turned up;
- **after a scene load:** the runner is rebuilt from the `sceneLoaded` callback and the sample starts again at once.

A lamp is painted in the frame it comes on, so there is no dusk delay and the periodic work is one question about
the lights, not a 54-lamp pass.

Turning `Enabled` off restores the original light colour, puts the original materials back and destroys the copies.

## Install

Unzip `StreetlightColor-0.3.0.zip` into the game root (the folder containing `TheLongDrive.exe`). It adds:

```
<game folder>\BepInEx\plugins\StreetlightColor\StreetlightColor.dll
```

You can also drop the DLL into any one subfolder of `BepInEx\plugins\`. Do not install two copies.
No separate Harmony download is needed: the patches use the `0Harmony.dll` that ships with BepInEx 5.

Check `BepInEx\LogOutput.log` for:

```
[Info   :Streetlight Color] hooked mainscript.ChLights: new lamps are tinted as night falls
[Info   :Streetlight Color] RGB sliders and colour preview installed into the RevaMP settings card
[Info   :Streetlight Color] Streetlight Color 0.3.0 loaded: RGB 0,200,255
[Info   :Streetlight Color] applied RGB 0,200,255 to 54 street lamps (1 shared bulb material(s))
```

## Multiplayer

Local visual mod: every player changes only their own lamps. It sends nothing, registers no RevaMP multiplayer
API, and is not required for joining. Agree on the same RGB if everyone wants the same look.

## Limits

- Recognises `villanyoszlop`, `streetlight`, `street lamp`, `lamp post` hierarchies, or a `Lamp` parent whose bulb
  uses the `Izzo` material. A custom map with a completely different lamp prefab/material needs another rule.
- Colour only: intensity, range, shadows and flicker stay vanilla.
- Lamps are recoloured even while the game has them switched off during the day; you see the colour at night.

## Build

```
powershell -ExecutionPolicy Bypass -File build.ps1 -Deploy
```

Uses the .NET Framework `csc.exe` (C# 5), references the game's `Managed` assemblies, BepInEx and Harmony. `-Deploy`
stops a running The Long Drive first (it keeps the installed DLL locked). Source: `Plugin.cs` and `SettingsUi.cs`;
the diagnostic/screenshot harness is `test\TestHarness.cs` (not shipped).

## Uninstall

Delete `BepInEx\plugins\StreetlightColor` and optionally `BepInEx\config\keijqk.streetlightcolor.cfg`.
