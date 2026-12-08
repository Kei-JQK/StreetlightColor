# Changelog

## 0.3.0

- New lamps are picked up through the game's own lamp systems instead of a full scan every second:
  a Harmony postfix on `mainscript.ChLights` (the day/night switch), and a small scene-light sample a few times a
  second that only does the per-lamp work when an untracked street lamp turned up. A lamp is painted in the frame it
  comes on, with no dusk delay.
- RevaMP card integration hardened: the settings card is recognised by this mod's id instead of its title text,
  and every patch is bound by parameter position instead of parameter name.
- README: corrected the "what it changes" section (it claimed no game code was patched) and described the new
  pickup path.
- `build.ps1 -Deploy` stops a running The Long Drive first, because the game keeps the installed DLL locked.

## 0.2.0

- The three RGB rows in the RevaMP settings card are now sliders with a gradient track and a numeric readout,
  replacing the typed input fields.
- Added a live colour preview at the right of the RGB section, with the current hex value under the swatch.
- The sliders and preview are drawn by a Harmony prefix on RevaMP's `ModsScreen.Control` method; other mods'
  settings are untouched. If the method is unavailable, the rows fall back to the normal config fields.
- Dragging a slider postpones the BepInEx config write until the drag ends, so a drag does not write the config
  file once per step.
- The lamp's material and scene cleanup from 0.1.1 is unchanged.

## 0.1.1

- Fixed the material leak: all street lamps that use the same source bulb material now share one private
  `Izzo (StreetlightColor)` copy instead of one copy per lamp.
- The copy is destroyed when the mod is disabled, when a scene loads, and when an unloaded road chunk leaves
  no lamp using it. Disabling also puts the original materials and light colours back.
- README is now the single English `README.md`; the install path is written as
  `<game folder>\BepInEx\plugins\StreetlightColor\StreetlightColor.dll` instead of a developer's `F:` path.
- Verified on the TEST save: 54 lamps -> 1 material copy; disable -> 0; reload the same save -> 1 (not 2).

## 0.1.0

- Initial release: RGB streetlight colour via `Light.color` and the bulb's `_EmissionColor`, live settings,
  automatic scan for new road chunks, and restore when disabled.
