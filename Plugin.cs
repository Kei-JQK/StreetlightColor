using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StreetlightColor
{
    /// <summary>
    /// Streetlight Color - recolour every street lamp in The Long Drive (beta 2024.11.26b),
    /// running under TLD RevaMP / BepInEx 5.
    ///
    /// The map's street lamps are prefabs named "villanyoszlop" (Hungarian for "electric
    /// pole"). Each one has a "Lamp" object carrying the bulb mesh, and a "Spot Light"
    /// child carrying the actual UnityEngine.Light. Recolouring one means two things:
    ///
    ///   Light.color          the colour of the light cast on the road and shoulders;
    ///   material._EmissionColor  the HDR glow of the bulb itself, which the game's bloom
    ///                        turns into the bright halo around the lamp.
    ///
    /// This plugin only writes those two things. It creates a private material instance
    /// for each bulb, so recolouring does not tint any other mesh that shares the original
    /// "Izzo" material. No Harmony patches, no game files, no save data.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "keijqk.streetlightcolor";
        public const string Name = "Streetlight Color";
        public const string Version = "0.1.0";

        internal static Plugin Instance;

        /// <summary>
        /// Our own log source: the game destroys BepInEx's manager object when a scene loads,
        /// and this plugin's Unity object with it. A plain static source keeps logging.
        /// </summary>
        internal static readonly ManualLogSource Log = BepInEx.Logging.Logger.CreateLogSource(Name);

        internal static ConfigEntry<bool> Enabled;

        // No AcceptableValueRange on purpose: RevaMP's settings card draws a +/- stepper
        // only for a ranged number, and a typed input field for a plain one. The limits
        // are applied in ColorTicker instead. Default is the vanilla warm sodium colour
        // (the game's light is 0.906, 0.850, 0.671), so installing the mod changes nothing
        // until you type new numbers.
        internal static ConfigEntry<int> Red;
        internal static ConfigEntry<int> Green;
        internal static ConfigEntry<int> Blue;

        private void Awake()
        {
            Instance = this;

            Enabled = Config.Bind<bool>(
                "General", "Enabled", true,
                "Turn the whole mod off without uninstalling it. The game's own lamp colours come back at once.");

            Red = Config.Bind<int>(
                "Streetlight", "Red", 231,
                "Red part of the lamp colour, 0-255. 231 with Green 217 and Blue 171 is the vanilla warm white. " +
                "255 0 0 is red, 0 255 255 is cyan. Type a number (0-255).");

            Green = Config.Bind<int>(
                "Streetlight", "Green", 217,
                "Green part of the lamp colour, 0-255. Changes are applied to every street lamp already in the " +
                "world, and to new ones as the road loads. Type a number (0-255).");

            Blue = Config.Bind<int>(
                "Streetlight", "Blue", 171,
                "Blue part of the lamp colour, 0-255. The bulb's glow (bloom) follows the same colour. " +
                "Type a number (0-255).");

            ColorTicker.Install();
            Log.LogInfo(Name + " " + Version + " loaded: RGB " + Red.Value + "," + Green.Value + "," + Blue.Value);
        }
    }

    /// <summary>
    /// Applies the configured RGB colour to every street lamp, now and as new road chunks
    /// stream in. The game clears BepInEx's manager object and ordinary DontDestroyOnLoad
    /// objects on a scene load, so this runner also rebuilds itself from a static
    /// sceneLoaded callback.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public class ColorTicker : MonoBehaviour
    {
        private static ColorTicker _instance;
        private static bool _hooked;

        private sealed class Lamp
        {
            public Light Light;
            public Color BaseLightColor;
            public readonly List<Material> Materials = new List<Material>();
            public readonly List<Color> BaseEmissions = new List<Color>();
        }

        private readonly Dictionary<int, Lamp> _lamps = new Dictionary<int, Lamp>();
        private readonly List<int> _dead = new List<int>();
        private int _lastR = -1, _lastG = -1, _lastB = -1;
        private bool _lastEnabled = true;
        private float _nextScan;
        private bool _loggedApply;

        internal static void Install()
        {
            if (!_hooked)
            {
                _hooked = true;
                SceneManager.sceneLoaded += OnSceneLoaded;
            }
            Ensure();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (_instance != null) _instance.ForgetScene();
            Ensure();
        }

        /// <summary>The old scene's lamps are gone; find the new scene's (and rebuild their material instances).</summary>
        private void ForgetScene()
        {
            _lamps.Clear();
            _lastR = _lastG = _lastB = -1;
            _nextScan = 0f;
        }

        private static void Ensure()
        {
            if (_instance != null) return;
            var host = new GameObject("StreetlightColor");
            host.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(host);
            _instance = host.AddComponent<ColorTicker>();
        }

        private void Awake()
        {
            _instance = this;
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(_instance, this)) _instance = null;
        }

        private void Update()
        {
            if (!Plugin.Enabled.Value)
            {
                if (_lastEnabled)
                {
                    RestoreAll();
                    _lastEnabled = false;
                }
                return;
            }

            int r = Clamp(Plugin.Red.Value);
            int g = Clamp(Plugin.Green.Value);
            int b = Clamp(Plugin.Blue.Value);

            if (!_lastEnabled)
            {
                _lastEnabled = true;
                _lastR = _lastG = _lastB = -1;
                _nextScan = 0f;   // a world that loaded while the mod was off has lamps to find
            }

            bool colorChanged = r != _lastR || g != _lastG || b != _lastB;
            if (colorChanged)
            {
                _lastR = r; _lastG = g; _lastB = b;
                ApplyAll(r, g, b);
            }

            // New road chunks arrive as the player drives. The light count is small, and a
            // once-a-second scan only creates work for lamps that are not tracked yet.
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 1f;
                int added = Scan();
                if (added > 0) ApplyAll(r, g, b);
            }
        }

        /// <summary>Finds street lamps not seen before. Returns how many were added.</summary>
        private int Scan()
        {
            int added = 0;
            var lights = UnityEngine.Object.FindObjectsOfType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                var light = lights[i];
                if (light == null) continue;
                int id = light.GetInstanceID();
                if (_lamps.ContainsKey(id)) continue;
                if (!IsStreetlight(light)) continue;

                Transform bulb = light.transform.parent;
                if (bulb == null) continue;
                var lamp = new Lamp { Light = light, BaseLightColor = light.color };
                var renderers = bulb.GetComponentsInChildren<Renderer>(true);
                for (int j = 0; j < renderers.Length; j++)
                {
                    var renderer = renderers[j];
                    if (renderer == null) continue;
                    var materials = renderer.materials;   // private instances, so other meshes keep their look
                    for (int k = 0; k < materials.Length; k++)
                    {
                        var material = materials[k];
                        if (material == null || !material.HasProperty("_EmissionColor")) continue;
                        lamp.Materials.Add(material);
                        lamp.BaseEmissions.Add(material.GetColor("_EmissionColor"));
                    }
                }

                _lamps[id] = lamp;
                added++;
            }

            if (added > 0 && !_loggedApply)
                Plugin.Log.LogInfo("tracking " + _lamps.Count + " street lamps");

            // Drop references to lamps destroyed by a scene change.
            _dead.Clear();
            foreach (var pair in _lamps)
                if (pair.Value.Light == null) _dead.Add(pair.Key);
            for (int i = 0; i < _dead.Count; i++) _lamps.Remove(_dead[i]);
            return added;
        }

        /// <summary>
        /// A street lamp is the Spot Light under the "Lamp" bulb of a "villanyoszlop" pole.
        /// The check walks up a few parents so a renamed or re-parented copy still counts.
        /// </summary>
        private static bool IsStreetlight(Light light)
        {
            Transform t = light.transform;
            if (t == null) return false;
            if (t.name.IndexOf("Spot Light", StringComparison.OrdinalIgnoreCase) < 0 &&
                t.name.IndexOf("Lamp", StringComparison.OrdinalIgnoreCase) < 0) return false;

            Transform p = t.parent;
            for (int depth = 0; p != null && depth < 6; depth++, p = p.parent)
            {
                if (p.name.IndexOf("villanyoszlop", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (p.name.IndexOf("streetlight", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.name.IndexOf("street light", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.name.IndexOf("streetlamp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.name.IndexOf("street lamp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.name.IndexOf("lamp post", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.name.IndexOf("lamppost", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (p.name == "Lamp" && HasBulbMaterial(p)) return true;
            }
            return false;
        }

        /// <summary>The game's street-lamp bulb material is "Izzo"; it identifies a lamp prefab even when its root has no pole name.</summary>
        private static bool HasBulbMaterial(Transform lamp)
        {
            var renderers = lamp.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var shared = renderers[i] != null ? renderers[i].sharedMaterial : null;
                if (shared != null && shared.name.IndexOf("Izzo", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private void ApplyAll(int r, int g, int b)
        {
            if (_lamps.Count == 0) Scan();
            Color tint = new Color(r / 255f, g / 255f, b / 255f, 1f);
            int applied = 0;
            foreach (var pair in _lamps)
            {
                var lamp = pair.Value;
                if (lamp.Light == null) continue;

                lamp.Light.color = tint;

                for (int i = 0; i < lamp.Materials.Count; i++)
                {
                    var material = lamp.Materials[i];
                    if (material == null) continue;
                    Color baseEmission = lamp.BaseEmissions[i];
                    Color hdr = new Color(
                        baseEmission.r * Gain(tint.r, lamp.BaseLightColor.r),
                        baseEmission.g * Gain(tint.g, lamp.BaseLightColor.g),
                        baseEmission.b * Gain(tint.b, lamp.BaseLightColor.b),
                        baseEmission.a);
                    material.SetColor("_EmissionColor", hdr);
                }
                applied++;
            }

            if (!_loggedApply && applied > 0)
            {
                _loggedApply = true;
                Plugin.Log.LogInfo("applied RGB " + r + "," + g + "," + b + " to " + applied + " street lamps");
            }
        }

        /// <summary>
        /// The bulb's HDR emission divided by the game's base light colour. At the default
        /// RGB this gives exactly the original emission, so the vanilla look is preserved;
        /// for a custom tint the bulb keeps its original brightness per channel.
        /// </summary>
        private static float Gain(float tint, float baseColor)
        {
            if (baseColor <= 0.0001f) return 1f;
            return tint / baseColor;
        }

        private void RestoreAll()
        {
            foreach (var pair in _lamps)
            {
                var lamp = pair.Value;
                if (lamp.Light != null) lamp.Light.color = lamp.BaseLightColor;
                for (int i = 0; i < lamp.Materials.Count; i++)
                    if (lamp.Materials[i] != null) lamp.Materials[i].SetColor("_EmissionColor", lamp.BaseEmissions[i]);
            }
            Plugin.Log.LogInfo("disabled: restored the game's lamp colours");
        }

        private static int Clamp(int value)
        {
            if (value < 0) return 0;
            if (value > 255) return 255;
            return value;
        }
    }
}
