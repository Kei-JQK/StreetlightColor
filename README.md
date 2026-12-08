# Streetlight Color — street lamp RGB colours for The Long Drive (RevaMP / BepInEx)

Version **0.1.1** · Target: The Long Drive beta **2024.11.26b_test**, TLD RevaMP **0.69.5**, BepInEx **5.4.23.5**  
Plugin GUID: `keijqk.streetlightcolor` · Licence: GPL-3.0 · [Changelog](CHANGELOG.md)

Recolour every street lamp on the road with three 0–255 RGB numbers. The pole's bulb, the light cast on the road,
and the bloom halo around the bulb all follow the colour. Changes apply live, no restart.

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
| `Red` | Red channel, 0–255 | 231 | 231 |
| `Green` | Green channel, 0–255 | 217 | 217 |
| `Blue` | Blue channel, 0–255 | 171 | 171 |

The defaults (231/217/171) are the vanilla warm sodium white, so a fresh install looks unchanged. Values outside
0–255 are clamped; non-numbers are rejected by the settings field and the old value returns.

The keys deliberately have no `AcceptableValueRange`: RevaMP's settings card then draws a typed input field instead
of a `− value +` stepper, which makes entering an arbitrary 0–255 value practical. The config lives at
`BepInEx\config\keijqk.streetlightcolor.cfg`.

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
disabled, or when a scene loads; the mod also releases copies left behind by an unloaded road chunk. No Harmony
patches, no game files, no saves.

New road chunks: a once-a-second scan finds new lamps and colours them. Scene loads rebuild the runner through a
static `sceneLoaded` callback and drop the old world's lamps and material copies. Turning `Enabled` off restores
the original light colour, puts the original materials back and destroys the copies.

## Install

Unzip `StreetlightColor-0.1.1.zip` into the game root (the folder containing `TheLongDrive.exe`). It adds:

```
<game folder>\BepInEx\plugins\StreetlightColor\StreetlightColor.dll
```

You can also drop the DLL into any one subfolder of `BepInEx\plugins\`. Do not install two copies.

Check `BepInEx\LogOutput.log` for:

```
[Info   :Streetlight Color] Streetlight Color 0.1.1 loaded: RGB 0,200,255
[Info   :Streetlight Color] tracking 54 street lamps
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

Uses the .NET Framework `csc.exe` (C# 5), references the game's `Managed` assemblies and BepInEx. Source:
`Plugin.cs`; the diagnostic/screenshot harness is `test\TestHarness.cs` (not shipped).

## Uninstall

Delete `BepInEx\plugins\StreetlightColor` and optionally `BepInEx\config\keijqk.streetlightcolor.cfg`.
