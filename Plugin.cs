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
    /// This plugin only writes those two things. Every bulb that uses the same source
    /// material shares one private copy of it, so recolouring does not tint other meshes
    /// and does not create 54 material objects. The copies and the renderer references are
    /// released when the lamps go away, when the mod is disabled, or when the scene loads.
    /// No Harmony patches, no game files, no save data.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "keijqk.streetlightcolor";
        public const string Name = "Streetlight Color";
        public const string Version = "0.2.0";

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
                "Drag the slider; the preview on the right shows the mixed colour.");

            Green = Config.Bind<int>(
                "Streetlight", "Green", 217,
                "Green part of the lamp colour, 0-255. Changes are applied to every street lamp already in the " +
                "world, and to new ones as the road loads. Drag the slider (0-255).");

            Blue = Config.Bind<int>(
                "Streetlight", "Blue", 171,
                "Blue part of the lamp colour, 0-255. The bulb's glow (bloom) follows the same colour. " +
                "Drag the slider (0-255).");

            ColorTicker.Install();
            RgbSettingsUi.Install();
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
            public Renderer[] Renderers;
            public Material[][] Originals;
            public readonly List<int> CloneIds = new List<int>();
        }

        private readonly Dictionary<int, Lamp> _lamps = new Dictionary<int, Lamp>();
        private readonly List<int> _dead = new List<int>();

        // One private copy per source bulb material, shared by every lamp that uses it.
        // Keyed by the source material's instance id.
        private readonly Dictionary<int, Material> _clones = new Dictionary<int, Material>();
        private readonly Dictionary<int, Color> _cloneEmissions = new Dictionary<int, Color>();
        private readonly Dictionary<int, Color> _cloneBaseLights = new Dictionary<int, Color>();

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
            RgbSettingsUi.Install();   // RevaMP may have loaded after this plugin's Awake
            if (_instance != null) _instance.ForgetScene();
            Ensure();
        }

        /// <summary>The old scene's lamps are gone; drop the material copies with them.</summary>
        private void ForgetScene()
        {
            DestroyClones();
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
            if (ReferenceEquals(_instance, this))
            {
                DestroyClones();
                _instance = null;
            }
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
                var usedRenderers = new List<Renderer>();
                var originals = new List<Material[]>();

                for (int j = 0; j < renderers.Length; j++)
                {
                    var renderer = renderers[j];
                    if (renderer == null) continue;
                    var original = renderer.sharedMaterials;
                    if (original == null || original.Length == 0) continue;
                    var materials = (Material[])original.Clone();

                    bool changed = false;
                    for (int k = 0; k < materials.Length; k++)
                    {
                        var source = materials[k];
                        if (source == null || !source.HasProperty("_EmissionColor")) continue;

                        int key = source.GetInstanceID();
                        Material clone;
                        if (!_clones.TryGetValue(key, out clone) || clone == null)
                        {
                            clone = new Material(source);
                            clone.name = source.name + " (StreetlightColor)";
                            _clones[key] = clone;
                            _cloneEmissions[key] = source.GetColor("_EmissionColor");
                            _cloneBaseLights[key] = light.color;
                        }

                        materials[k] = clone;
                        if (!lamp.CloneIds.Contains(key)) lamp.CloneIds.Add(key);
                        changed = true;
                    }

                    if (changed)
                    {
                        originals.Add(original);
                        renderer.sharedMaterials = materials;
                        usedRenderers.Add(renderer);
                    }
                }

                lamp.Renderers = usedRenderers.ToArray();
                lamp.Originals = originals.ToArray();
                _lamps[id] = lamp;
                added++;
            }

            if (added > 0 && !_loggedApply)
                Plugin.Log.LogInfo("tracking " + _lamps.Count + " street lamps");

            // Drop references to lamps destroyed by a scene change or an unloaded road chunk.
            _dead.Clear();
            foreach (var pair in _lamps)
                if (pair.Value.Light == null) _dead.Add(pair.Key);
            for (int i = 0; i < _dead.Count; i++) _lamps.Remove(_dead[i]);

            if (_dead.Count > 0) ReleaseUnusedClones();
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
                applied++;
            }

            foreach (var pair in _clones)
            {
                var clone = pair.Value;
                if (clone == null) continue;
                Color baseEmission = _cloneEmissions[pair.Key];
                Color baseLight = _cloneBaseLights[pair.Key];
                Color hdr = new Color(
                    baseEmission.r * Gain(tint.r, baseLight.r),
                    baseEmission.g * Gain(tint.g, baseLight.g),
                    baseEmission.b * Gain(tint.b, baseLight.b),
                    baseEmission.a);
                clone.SetColor("_EmissionColor", hdr);
            }

            if (!_loggedApply && applied > 0)
            {
                _loggedApply = true;
                Plugin.Log.LogInfo("applied RGB " + r + "," + g + "," + b + " to " + applied +
                    " street lamps (" + _clones.Count + " shared bulb material(s))");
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
                if (lamp.Renderers == null) continue;
                for (int i = 0; i < lamp.Renderers.Length; i++)
                    if (lamp.Renderers[i] != null) lamp.Renderers[i].sharedMaterials = lamp.Originals[i];
            }

            DestroyClones();
            _lamps.Clear();
            _loggedApply = false;
            Plugin.Log.LogInfo("disabled: restored the game's lamp colours and released the material copies");
        }

        /// <summary>Drops clones no active lamp refers to (a road chunk unloaded, or a lamp changed prefab).</summary>
        private void ReleaseUnusedClones()
        {
            var used = new List<int>();
            foreach (var pair in _lamps)
                foreach (int id in pair.Value.CloneIds) if (!used.Contains(id)) used.Add(id);

            _dead.Clear();
            foreach (var pair in _clones)
                if (!used.Contains(pair.Key)) _dead.Add(pair.Key);
            for (int i = 0; i < _dead.Count; i++)
            {
                int key = _dead[i];
                if (_clones[key] != null) UnityEngine.Object.Destroy(_clones[key]);
                _clones.Remove(key);
                _cloneEmissions.Remove(key);
                _cloneBaseLights.Remove(key);
            }
        }

        private void DestroyClones()
        {
            foreach (var pair in _clones)
                if (pair.Value != null) UnityEngine.Object.Destroy(pair.Value);
            _clones.Clear();
            _cloneEmissions.Clear();
            _cloneBaseLights.Clear();
        }

        private static int Clamp(int value)
        {
            if (value < 0) return 0;
            if (value > 255) return 255;
            return value;
        }
    }
}
