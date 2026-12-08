using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StreetlightColor
{
    /// <summary>
    /// Streetlight Color - recolour every street lamp in The Long Drive (beta 2024.11.26b),
    /// running under TLD RevaMP / BepInEx 5.
    ///
    /// The street lamp is the kozlampa component: LLight is the spotlight under the pole's
    /// "Lamp" bulb (the object carrying the bulb mesh), GLight is the whole lamp, and the
    /// game switches the lamps with the night cycle. Recolouring one means two things:
    ///
    ///   LLight.color             the colour of the light cast on the road and shoulders;
    ///   material._EmissionColor  the HDR glow of the bulb itself, which the game's bloom
    ///                            turns into the bright halo around the lamp.
    ///
    /// Street lamps run no per-frame script of their own, so nothing reports a newly loaded
    /// road chunk: the mod looks at the lamps that are switched on at three moments instead
    /// of once every second - after a scene load (inside the load, before the first frame is
    /// drawn), at every change from day to night (mainscript.ChLights, which the game calls
    /// when the lamps come on), and in a cheap check a few times a second that walks the
    /// game's own lamp list and only works when that list has grown. Every bulb that uses the
    /// same source material shares one private copy of it, released with the lamps. No game
    /// files and no save data are touched.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "keijqk.streetlightcolor";
        public const string Name = "Streetlight Color";
        public const string Version = "0.3.0";

        internal static Plugin Instance;

        /// <summary>
        /// Our own log source: the game destroys BepInEx's manager object when a scene loads,
        /// and this plugin's Unity object with it. A plain static source keeps logging.
        /// </summary>
        internal static readonly ManualLogSource Log = BepInEx.Logging.Logger.CreateLogSource(Name);

        internal static ConfigEntry<bool> Enabled;

        // No AcceptableValueRange on purpose: this mod replaces RevaMP's control with sliders
        // (SettingsUi.cs). The default is the vanilla warm sodium colour (the game's light is
        // 0.906, 0.850, 0.671), so installing the mod changes nothing until the colour changes.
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
                "Drag the slider; the preview in the section header shows the mixed colour.");

            Green = Config.Bind<int>(
                "Streetlight", "Green", 217,
                "Green part of the lamp colour, 0-255. Changes are applied to every street lamp already in the " +
                "world, and to new ones as the road loads. Drag the slider (0-255).");

            Blue = Config.Bind<int>(
                "Streetlight", "Blue", 171,
                "Blue part of the lamp colour, 0-255. The bulb's glow (bloom) follows the same colour. " +
                "Drag the slider (0-255).");

            LampTinter.Install();
            RgbSettingsUi.Install();
            Log.LogInfo(Name + " " + Version + " loaded: RGB " + Red.Value + "," + Green.Value + "," + Blue.Value);
        }
    }

    /// <summary>
    /// Tints the street lamps: known ones when the colour changes, and each new one at the
    /// moments the lamps come on. The game clears BepInEx's manager object and ordinary
    /// DontDestroyOnLoad objects on a scene load, so the runner also rebuilds itself from a
    /// static sceneLoaded callback.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public class LampTinter : MonoBehaviour
    {
        private static LampTinter _instance;
        private static bool _sceneHooked;
        private static bool _patched;
        private static readonly List<int> Dead = new List<int>();

        private sealed class Lamp
        {
            public Light Light;
            public Color BaseLightColour;
            public Renderer[] Renderers;
            public Material[][] Originals;
            public readonly List<int> CloneIds = new List<int>();
        }

        private readonly List<Lamp> _lamps = new List<Lamp>();
        private readonly Dictionary<int, Lamp> _byLight = new Dictionary<int, Lamp>();

        // One private copy per source bulb material, shared by every lamp that uses it.
        // Keyed by the source material's instance id.
        private readonly Dictionary<int, Material> _clones = new Dictionary<int, Material>();
        private readonly Dictionary<int, Color> _cloneEmissions = new Dictionary<int, Color>();
        private readonly Dictionary<int, Color> _cloneBaseLights = new Dictionary<int, Color>();

        private int _lastR = -1, _lastG = -1, _lastB = -1;
        private bool _lastEnabled = true;
        private float _nextCheck;
        private bool _loggedApply;
        private int _copiesFor = -1;       // lamp count the copies were last pruned for

        private static readonly BindingFlags AnyMember =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static void Install()
        {
            if (!_sceneHooked)
            {
                _sceneHooked = true;
                SceneManager.sceneLoaded += OnSceneLoaded;
            }
            PatchLamps();
            Ensure();
        }

        /// <summary>
        /// mainscript.ChLights(bool) is the game's day/night switch for the street lamps: the
        /// postfix is where a newly lit road is picked up.
        /// </summary>
        private static void PatchLamps()
        {
            if (_patched) return;
            _patched = true;
            try
            {
                var chLights = FindMethod(typeof(mainscript), "ChLights", 1);
                if (chLights == null)
                {
                    Plugin.Log.LogWarning("mainscript.ChLights not found; street lamps are found by the periodic check");
                    return;
                }

                var harmony = new Harmony(Plugin.Guid + ".lamps");
                harmony.Patch(chLights, postfix: PatchMethod(typeof(LampTinter), "OnChLights"));
                Plugin.Log.LogInfo("hooked mainscript.ChLights: new lamps are tinted as night falls");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("could not hook mainscript.ChLights (" + e.GetType().Name + ": " + e.Message +
                    "); street lamps are found by the periodic check");
            }
        }

        /// <summary>The instance method of `type` with this name and parameter count (-1 = any).</summary>
        internal static MethodInfo FindMethod(Type type, string name, int parameters)
        {
            var all = type.GetMethods(AnyMember);
            for (int i = 0; i < all.Length; i++)
                if (all[i].Name == name && (parameters < 0 || all[i].GetParameters().Length == parameters)) return all[i];
            return null;
        }

        /// <summary>A private static method of `type` by name, as a Harmony patch.</summary>
        private static HarmonyMethod PatchMethod(Type type, string name)
        {
            var found = FindMethod(type, name, -1);
            if (found == null) throw new MissingMethodException(type.FullName + "." + name);
            return new HarmonyMethod(found);
        }

        /// <summary>Harmony postfix of mainscript.ChLights: the lamps have just been switched.</summary>
        private static void OnChLights()
        {
            var tinter = _instance;
            if (tinter == null || !Plugin.Enabled.Value) return;
            tinter.QueueLampsTonight();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RgbSettingsUi.Install();   // RevaMP may have loaded after this plugin's Awake
            PatchLamps();
            if (_instance != null) _instance.ForgetScene();
            Ensure();
        }

        /// <summary>The old scene's lamps are gone; drop them and their material copies.</summary>
        private void ForgetScene()
        {
            DestroyCopies();
            _lamps.Clear();
            _byLight.Clear();
            _lastR = _lastG = _lastB = -1;
            _nextCheck = 0f;
        }

        private static void Ensure()
        {
            if (_instance != null) return;
            var host = new GameObject("StreetlightColor");
            host.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(host);
            _instance = host.AddComponent<LampTinter>();
        }

        private void Awake()
        {
            _instance = this;
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(_instance, this))
            {
                DestroyCopies();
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
                _nextCheck = 0f;   // a world that loaded while the mod was off has lamps to find
            }

            if (r != _lastR || g != _lastG || b != _lastB)
            {
                _lastR = r; _lastG = g; _lastB = b;
                ApplyAll(r, g, b);
            }

            // A few times a second, sample the scene's lights. This map's lamps never register in
            // mainscript.lights, so the lamps themselves are the signal: the sample reads each
            // light's transform chain and leaves the work over a lamp's materials to the walk
            // below, which only runs when an untracked street lamp turned up.
            if (Time.unscaledTime >= _nextCheck)
            {
                _nextCheck = Time.unscaledTime + 0.25f;
                QueueLampsTonight();
            }
        }

        /// <summary>
        /// Adds every street lamp that is switched on now: the game's own list first, then any
        /// active street lamp light it does not contain (a map that does not register them).
        /// </summary>
        private void QueueLampsTonight()
        {
            var game = mainscript.s;
            if (game != null && game.lights != null)
            {
                for (int i = 0; i < game.lights.Count; i++)
                {
                    var go = game.lights[i];
                    if (go == null || !go.activeInHierarchy) continue;
                    var lamp = go.GetComponent<kozlampa>();
                    if (lamp == null || lamp.LLight == null) continue;
                    Add(lamp.LLight);
                }
            }

            var lights = UnityEngine.Object.FindObjectsOfType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                var light = lights[i];
                if (light == null || !light.gameObject.activeInHierarchy) continue;
                if (!IsStreetlight(light)) continue;
                Add(light);
            }
        }

        /// <summary>Tracks one lamp's light, if it is a street lamp not tracked yet.</summary>
        private bool Add(Light light)
        {
            if (light == null) return false;
            int lightId = light.GetInstanceID();
            if (_byLight.ContainsKey(lightId)) return false;

            Transform bulb = light.transform.parent;
            if (bulb == null) return false;

            var lamp = new Lamp { Light = light, BaseLightColour = light.color };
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
                    Material copy;
                    if (!_clones.TryGetValue(key, out copy) || copy == null)
                    {
                        copy = new Material(source);
                        copy.name = source.name + " (StreetlightColor)";
                        _clones[key] = copy;
                        _cloneEmissions[key] = source.GetColor("_EmissionColor");
                        _cloneBaseLights[key] = light.color;
                    }

                    materials[k] = copy;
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
            _lamps.Add(lamp);
            _byLight[lightId] = lamp;

            // Paint the new lamp at once, with the colour in use.
            if (_lastR >= 0 && _lastR <= 255) Paint(lamp);
            return true;
        }

        /// <summary>
        /// A street lamp is a light under the "Lamp" bulb of a "villanyoszlop" pole. The check
        /// walks up a few parents so a renamed or re-parented copy still counts.
        /// </summary>
        internal static bool IsStreetlight(Light light)
        {
            Transform t = light.transform;
            if (t == null) return false;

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

        /// <summary>Writes the colour in use onto one lamp's light and its bulb material.</summary>
        private void Paint(Lamp lamp)
        {
            if (lamp.Light == null) return;
            Color tint = new Color(_lastR / 255f, _lastG / 255f, _lastB / 255f, 1f);
            lamp.Light.color = tint;
            for (int i = 0; i < lamp.CloneIds.Count; i++)
            {
                int key = lamp.CloneIds[i];
                var copy = _clones[key];
                if (copy == null) continue;
                copy.SetColor("_EmissionColor", Emission(key, tint));
            }
        }

        private void ApplyAll(int r, int g, int b)
        {
            Color tint = new Color(r / 255f, g / 255f, b / 255f, 1f);
            for (int i = 0; i < _lamps.Count; i++)
            {
                var lamp = _lamps[i];
                if (lamp.Light != null) lamp.Light.color = tint;
            }

            foreach (var pair in _clones)
            {
                var copy = pair.Value;
                if (copy != null) copy.SetColor("_EmissionColor", Emission(pair.Key, tint));
            }

            // Lamps destroyed with their chunk leave the lists; copies nobody uses go with them.
            for (int i = _lamps.Count - 1; i >= 0; i--)
                if (_lamps[i].Light == null) _lamps.RemoveAt(i);
            if (_byLight.Count != _lamps.Count)
            {
                _byLight.Clear();
                for (int i = 0; i < _lamps.Count; i++) _byLight[_lamps[i].Light.GetInstanceID()] = _lamps[i];
            }
            if (_lamps.Count != _copiesFor) ReleaseUnusedCopies();

            if (!_loggedApply && _lamps.Count > 0)
            {
                _loggedApply = true;
                Plugin.Log.LogInfo("applied RGB " + r + "," + g + "," + b + " to " + _lamps.Count +
                    " street lamps (" + _clones.Count + " shared bulb material(s))");
            }
        }

        /// <summary>
        /// The bulb's HDR emission divided by the game's base light colour. At the default
        /// RGB this gives the original emission to 8-bit rounding, so the vanilla look is
        /// preserved; for a custom tint the bulb keeps its original brightness per channel.
        /// </summary>
        private Color Emission(int cloneKey, Color tint)
        {
            Color baseEmission = _cloneEmissions[cloneKey];
            Color baseLight = _cloneBaseLights[cloneKey];
            return new Color(
                baseEmission.r * Gain(tint.r, baseLight.r),
                baseEmission.g * Gain(tint.g, baseLight.g),
                baseEmission.b * Gain(tint.b, baseLight.b),
                baseEmission.a);
        }

        private static float Gain(float tint, float baseColor)
        {
            if (baseColor <= 0.0001f) return 1f;
            return tint / baseColor;
        }

        private void RestoreAll()
        {
            for (int i = 0; i < _lamps.Count; i++)
            {
                var lamp = _lamps[i];
                if (lamp.Light != null) lamp.Light.color = lamp.BaseLightColour;
                if (lamp.Renderers == null) continue;
                for (int j = 0; j < lamp.Renderers.Length; j++)
                    if (lamp.Renderers[j] != null) lamp.Renderers[j].sharedMaterials = lamp.Originals[j];
            }
            // A material copy may still sit on a lamp whose renderer is already destroyed; its
            // emission is shared, so put the vanilla colour back on the copy itself.
            foreach (var pair in _clones)
            {
                var copy = pair.Value;
                if (copy != null) copy.SetColor("_EmissionColor", _cloneEmissions[pair.Key]);
            }

            DestroyCopies();
            _lamps.Clear();
            _byLight.Clear();
            _loggedApply = false;
            Plugin.Log.LogInfo("disabled: restored the game's lamp colours and released the material copies");
        }

        /// <summary>Drops copies no tracked lamp refers to.</summary>
        private void ReleaseUnusedCopies()
        {
            _copiesFor = _lamps.Count;
            var used = new List<int>();
            for (int i = 0; i < _lamps.Count; i++)
                foreach (int id in _lamps[i].CloneIds) if (!used.Contains(id)) used.Add(id);

            Dead.Clear();
            foreach (var pair in _clones)
                if (!used.Contains(pair.Key)) Dead.Add(pair.Key);
            for (int i = 0; i < Dead.Count; i++)
            {
                int key = Dead[i];
                if (_clones[key] != null) UnityEngine.Object.Destroy(_clones[key]);
                _clones.Remove(key);
                _cloneEmissions.Remove(key);
                _cloneBaseLights.Remove(key);
            }
        }

        private void DestroyCopies()
        {
            foreach (var pair in _clones)
                if (pair.Value != null) UnityEngine.Object.Destroy(pair.Value);
            _clones.Clear();
            _cloneEmissions.Clear();
            _cloneBaseLights.Clear();
            _copiesFor = -1;
        }

        private static int Clamp(int value)
        {
            if (value < 0) return 0;
            if (value > 255) return 255;
            return value;
        }
    }
}
