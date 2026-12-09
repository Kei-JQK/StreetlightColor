using System;
using System.Collections;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StreetlightColor
{
    /// <summary>
    /// RevaMP draws a mod's BepInEx config as a row per entry. A ranged number becomes a
    /// -/+ stepper and a plain number a typed field, neither of which is a slider. This
    /// class patches the private static Control(RectTransform, ConfigEntryBase, float)
    /// method of TLDRevamp.Net.ModsScreen and, for this mod's three RGB entries only,
    /// replaces that control with a gradient slider and a value readout. The one colour
    /// preview + hex goes into the STREETLIGHT section header, at the right.
    ///
    /// Patches are made by parameter position (types declared in order), not by parameter
    /// name, and the settings card is recognised by this mod's id rather than its title
    /// text. Everything is looked up by reflection, so the mod does not need TLDRevamp at
    /// load time and falls back to RevaMP's normal rows if a method is missing. No RevaMP
    /// file is modified; only the in-memory settings card is drawn differently.
    /// </summary>
    internal static class RgbSettingsUi
    {
        private static bool _installed;
        private static bool _warned;
        private static Type _screenType;
        private static Sprite[] _gradients;

        internal static void Install()
        {
            if (_installed) return;
            try
            {
                Type screen = null;
                var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length && screen == null; i++)
                    screen = assemblies[i].GetType("TLDRevamp.Net.ModsScreen", false);
                if (screen == null)
                {
                    if (!_warned)
                    {
                        _warned = true;
                        Plugin.Log.LogInfo("RevaMP mods screen not loaded; RGB rows use the normal config fields");
                    }
                    return;
                }

                // Methods are found by shape (parameter count, and for Control its parameter
                // types) rather than by name, so a renamed argument cannot break the patch;
                // the result is a plain MethodInfo and the patch is bound by position.
                var control = FindMethod(screen, "Control", 3, "RectTransform	ConfigEntryBase	Single");
                if (control == null)
                {
                    if (!_warned)
                    {
                        _warned = true;
                        Plugin.Log.LogWarning("RevaMP ModsScreen.Control not found; RGB rows use the normal config fields");
                    }
                    return;
                }

                _screenType = screen;
                var harmony = new Harmony(Plugin.Guid + ".ui");
                try
                {
                    harmony.Patch(control,
                        prefix: new HarmonyMethod(FindPatch(typeof(RgbSettingsUi), "ControlPrefix")));
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("slider patch failed (" + e.Message + "); RGB rows use the normal fields");
                }

                // The card's open method takes the catalog entry; the postfix takes it as object.
                var openMethod = FindMethod(screen, "OpenModSettings", 1, null);
                if (openMethod == null)
                {
                    Plugin.Log.LogWarning("RevaMP ModsScreen.OpenModSettings not found; the preview stays out of the card");
                }
                else
                {
                    try
                    {
                        harmony.Patch(openMethod,
                            postfix: new HarmonyMethod(FindPatch(typeof(RgbSettingsUi), "OpenModSettingsPostfix")));
                    }
                    catch (Exception e2)
                    {
                        Plugin.Log.LogWarning("preview patch failed (" + e2.Message + "); the card keeps its sliders");
                    }
                }

                _installed = true;
                Plugin.Log.LogInfo("RGB sliders and colour preview installed into the RevaMP settings card");
            }
            catch (Exception e)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Log.LogWarning("RGB slider UI unavailable (" + e.GetType().Name + ": " + e.Message +
                        "); RGB rows use the normal config fields");
                }
            }
        }

        private static readonly BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>
        /// A static method of `type` by name, parameter count and, when given, its parameter
        /// type names ("RectTransform\tConfigEntryBase\tSingle").
        /// </summary>
        private static MethodInfo FindMethod(Type type, string name, int parameters, string signature)
        {
            var all = type.GetMethods(AnyStatic);
            for (int i = 0; i < all.Length; i++)
            {
                var m = all[i];
                if (m.Name != name || m.GetParameters().Length != parameters) continue;
                if (signature == null) return m;
                var names = new System.Text.StringBuilder();
                var ps = m.GetParameters();
                for (int p = 0; p < ps.Length; p++)
                {
                    if (p > 0) names.Append('\t');
                    names.Append(ps[p].ParameterType.Name);
                }
                if (names.ToString() == signature) return m;
            }
            return null;
        }

        private static MethodInfo FindPatch(Type type, string name)
        {
            var all = type.GetMethods(AnyStatic);
            for (int i = 0; i < all.Length; i++) if (all[i].Name == name) return all[i];
            return null;
        }

        // Field names of the catalog entry whose id identifies this mod in the card.
        private static readonly string[] IdFields = { "Id", "id", "ID" };

        private static string EntryId(object entry)
        {
            if (entry == null) return null;
            var type = entry.GetType();
            for (int i = 0; i < IdFields.Length; i++)
            {
                var field = type.GetField(IdFields[i], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null && field.FieldType == typeof(string)) return (string)field.GetValue(entry);
                var property = type.GetProperty(IdFields[i], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (property != null && property.PropertyType == typeof(string)) return (string)property.GetValue(entry, null);
            }

            // Older/newer card entries may hide the id behind a release record.
            try
            {
                var offered = AccessTools.Method(type, "Offered");
                if (offered != null && offered.GetParameters().Length == 1)
                {
                    var release = offered.Invoke(null, new[] { entry });
                    var idField = release != null ? release.GetType().GetField("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                    if (idField != null) return (string)idField.GetValue(release);
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Runs instead of ModsScreen.Control for our three entries; true lets the original run.
        /// The arguments arrive as objects (the attribute lists only tell Harmony their count,
        /// not their types), so they are cast here.
        /// </summary>
        private static bool ControlPrefix(object __0, object __1, object __2)
        {
            var rt = __0 as RectTransform;
            var e = __1 as ConfigEntryBase;
            if (rt == null || e == null) return true;

            int channel = ReferenceEquals(e, Plugin.Red) ? 0
                : ReferenceEquals(e, Plugin.Green) ? 1
                : ReferenceEquals(e, Plugin.Blue) ? 2 : -1;
            if (channel < 0) return true;

            var config = e as ConfigEntry<int>;
            if (config == null) return true;
            float w = __2 is float ? (float)__2 : 0f;

            try
            {
                Build(rt, config, w, channel);
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("RGB slider row failed (" + ex.GetType().Name + ": " + ex.Message +
                    "); falling back to the normal field");
                return true;
            }
        }

        private static void Build(RectTransform row, ConfigEntry<int> config, float width, int channel)
        {
            const float valueWidth = 46f;
            float valueRight = 16f;
            // Leave room for the 18 px handle at the end of the track, so it never touches the number.
            float sliderRight = valueRight + valueWidth + 15f;
            float sliderWidth = width - sliderRight;

            // --- the gradient slider ---
            var sliderGo = new GameObject("RgbSlider", typeof(RectTransform), typeof(Slider));
            sliderGo.transform.SetParent(row, false);
            var sliderRt = (RectTransform)sliderGo.transform;
            Place(sliderRt, sliderRight, 14f, sliderWidth, 64f);

            var trackGo = new GameObject("Track", typeof(RectTransform), typeof(Image));
            trackGo.transform.SetParent(sliderRt, false);
            var trackRt = (RectTransform)trackGo.transform;
            trackRt.anchorMin = new Vector2(0f, .5f);
            trackRt.anchorMax = new Vector2(1f, .5f);
            trackRt.pivot = new Vector2(.5f, .5f);
            trackRt.sizeDelta = new Vector2(0f, 18f);
            trackRt.anchoredPosition = Vector2.zero;
            var track = trackGo.GetComponent<Image>();
            track.color = new Color32(0x3C, 0x3C, 0x3C, 0xB0);
            track.raycastTarget = true;

            var gradientGo = new GameObject("Gradient", typeof(RectTransform), typeof(Image));
            gradientGo.transform.SetParent(trackRt, false);
            var gradientRt = (RectTransform)gradientGo.transform;
            gradientRt.anchorMin = Vector2.zero;
            gradientRt.anchorMax = Vector2.one;
            gradientRt.offsetMin = new Vector2(2f, 2f);
            gradientRt.offsetMax = new Vector2(-2f, -2f);
            var gradient = gradientGo.GetComponent<Image>();
            gradient.sprite = GradientSprite(channel);
            gradient.type = Image.Type.Filled;
            gradient.fillMethod = Image.FillMethod.Horizontal;
            gradient.fillOrigin = (int)Image.OriginHorizontal.Left;
            gradient.fillAmount = config.Value / 255f;
            gradient.color = Color.white;
            gradient.raycastTarget = false;

            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleGo.transform.SetParent(sliderRt, false);
            var handleRt = (RectTransform)handleGo.transform;
            handleRt.anchorMin = handleRt.anchorMax = new Vector2(0f, .5f);
            handleRt.pivot = new Vector2(.5f, .5f);
            // Slider stretches the handle's vertical anchors to 0..1; the -28 keeps the visible
            // grip 36 px tall inside the 64 px slider root.
            handleRt.sizeDelta = new Vector2(18f, -28f);
            var handle = handleGo.GetComponent<Image>();
            handle.color = new Color32(0x28, 0x28, 0x28, 0xFF);
            handle.raycastTarget = true;

            var innerGo = new GameObject("HandleInner", typeof(RectTransform), typeof(Image));
            innerGo.transform.SetParent(handleRt, false);
            var innerRt = (RectTransform)innerGo.transform;
            innerRt.anchorMin = innerRt.anchorMax = new Vector2(.5f, .5f);
            innerRt.pivot = new Vector2(.5f, .5f);
            innerRt.sizeDelta = new Vector2(10f, 28f);
            var inner = innerGo.GetComponent<Image>();
            inner.color = new Color32(0xE7, 0xDC, 0xAD, 0xFF);
            inner.raycastTarget = false;

            var slider = sliderGo.GetComponent<Slider>();
            slider.fillRect = null;
            slider.handleRect = handleRt;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0f;
            slider.maxValue = 255f;
            slider.wholeNumbers = true;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.value = config.Value;

            var valueText = NewText(row, "Value", valueRight, 14f, valueWidth, 64f);
            valueText.fontSize = 32f;
            valueText.fontSizeMax = 32f;
            valueText.fontSizeMin = 18f;
            valueText.enableAutoSizing = true;
            valueText.alignment = TextAlignmentOptions.Center;
            valueText.color = new Color32(0x28, 0x28, 0x28, 0xFF);
            valueText.text = config.Value.ToString();

            var sync = sliderGo.AddComponent<RgbSliderSync>();
            sync.Entry = config;
            sync.Slider = slider;
            sync.Value = valueText;
            sync.Fill = gradient;
            sync.LastValue = config.Value;

            var saver = sliderGo.AddComponent<RgbSliderSaver>();
            saver.Entry = config;

            slider.onValueChanged.AddListener(v =>
            {
                int i = Mathf.RoundToInt(v);
                if (config.Value != i) config.BoxedValue = i;
                sync.Refresh(i);
                Preview.RefreshSoon();
            });
        }

        /// <summary>
        /// Adds the one live preview to the STREETLIGHT section header, at its right side.
        /// Typed on the catalog entry's type; the card is identified by this mod's id.
        /// </summary>
        private static void OpenModSettingsPostfix(object __0)
        {
            try
            {
                if (__0 is Type) return;   // Harmony's __0 fallback pass-through: no entry this time
                if (_screenType == null || !_installed) return;
                if (EntryId(__0) != Plugin.Guid) return;

                var flags = BindingFlags.Static | BindingFlags.NonPublic;
                var rowsField = _screenType.GetField("_modSettingsRows", flags);
                var rows = rowsField != null ? rowsField.GetValue(null) as RectTransform : null;
                if (rows == null) return;

                var section = rows.Find("Section Streetlight");
                if (section == null) return;

                var old = section.Find("HeaderPreviewFrame");
                if (old != null) UnityEngine.Object.Destroy(old.gameObject);

                var frameGo = new GameObject("HeaderPreviewFrame", typeof(RectTransform), typeof(Image));
                frameGo.transform.SetParent(section, false);
                var frameRt = (RectTransform)frameGo.transform;
                Place(frameRt, 16f, 6f, 52f, 52f);
                var frame = frameGo.GetComponent<Image>();
                frame.color = new Color32(0x28, 0x28, 0x28, 0xFF);
                frame.raycastTarget = false;

                var fillGo = new GameObject("HeaderPreviewFill", typeof(RectTransform), typeof(Image));
                fillGo.transform.SetParent(frameRt, false);
                var fillRt = (RectTransform)fillGo.transform;
                fillRt.anchorMin = Vector2.zero;
                fillRt.anchorMax = Vector2.one;
                fillRt.offsetMin = new Vector2(3f, 3f);
                fillRt.offsetMax = new Vector2(-3f, -3f);
                var fill = fillGo.GetComponent<Image>();
                fill.color = CurrentColour();
                fill.raycastTarget = false;

                var hex = NewText(section, "HeaderPreviewHex", 74f, 12f, 112f, 40f);
                hex.fontSize = 18f;
                hex.alignment = TextAlignmentOptions.MidlineRight;
                hex.color = new Color32(0x6E, 0x66, 0x50, 0xFF);
                hex.text = HexOf(CurrentColour());

                var preview = fillGo.AddComponent<Preview>();
                preview.Image = fill;
                preview.Hex = hex;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("RGB section preview failed (" + e.GetType().Name + ": " + e.Message + ")");
            }
        }

        internal static Color CurrentColour()
        {
            return new Color(Plugin.Red.Value / 255f, Plugin.Green.Value / 255f, Plugin.Blue.Value / 255f, 1f);
        }

        private static string HexOf(Color colour)
        {
            return "#" + ColorUtility.ToHtmlStringRGB(colour);
        }

        private static TextMeshProUGUI NewText(Transform parent, string name, float right, float top, float w, float h)
        {
            var label = parent.Find("Label");
            var style = label != null
                ? label.GetComponent<TextMeshProUGUI>()
                : parent.GetComponentInChildren<TextMeshProUGUI>(true);

            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            if (style != null)
            {
                text.font = style.font;
                text.fontSharedMaterial = style.fontSharedMaterial;
            }
            text.raycastTarget = false;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            text.richText = false;
            Place((RectTransform)go.transform, right, top, w, h);
            return text;
        }

        private static void Place(RectTransform rt, float right, float top, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-right, -top);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static Sprite GradientSprite(int channel)
        {
            if (_gradients == null) _gradients = new Sprite[3];
            if (_gradients[channel] != null) return _gradients[channel];

            const int width = 128;
            var texture = new Texture2D(width, 1, TextureFormat.RGBA32, false);
            texture.name = "StreetlightColorSlider" + channel;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;

            Color target = channel == 0 ? new Color(0.95f, 0.10f, 0.05f)
                : channel == 1 ? new Color(0.05f, 0.80f, 0.10f)
                : new Color(0.05f, 0.28f, 1.00f);
            Color dark = new Color(0.12f, 0.12f, 0.12f);
            for (int i = 0; i < width; i++)
                texture.SetPixel(i, 0, Color.Lerp(dark, target, i / (float)(width - 1)));
            texture.Apply();

            var sprite = Sprite.Create(texture, new Rect(0f, 0f, width, 1f), new Vector2(.5f, .5f), 100f);
            sprite.name = texture.name;
            _gradients[channel] = sprite;
            return sprite;
        }

        /// <summary>
        /// Keeps the slider, its number and its gradient fill in step with the config. The
        /// text is written only when the value differs from the one last shown.
        /// </summary>
        private sealed class RgbSliderSync : MonoBehaviour
        {
            public ConfigEntry<int> Entry;
            public Slider Slider;
            public TMP_Text Value;
            public Image Fill;
            public int LastValue = int.MinValue;

            internal void Refresh(int v)
            {
                if (v == LastValue) return;
                LastValue = v;
                if (Value != null) Value.text = v.ToString();
                if (Fill != null) Fill.fillAmount = v / 255f;
            }

            private void Update()
            {
                if (Entry == null || Slider == null) return;
                int v = Entry.Value;
                if (Mathf.Abs(Slider.value - v) > 0.01f) Slider.SetValueWithoutNotify(v);
                Refresh(v);
            }
        }

        /// <summary>
        /// A dragged slider changes the value many times a second. BepInEx saves the config file on
        /// every set by default; hold that save until the drag ends, then write once.
        /// </summary>
        private sealed class RgbSliderSaver : MonoBehaviour, IBeginDragHandler, IEndDragHandler
        {
            public ConfigEntry<int> Entry;
            private bool _dragging;

            public void OnBeginDrag(PointerEventData eventData)
            {
                if (Entry == null) return;
                _dragging = true;
                Entry.ConfigFile.SaveOnConfigSet = false;
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                Flush();
            }

            private void OnDisable()
            {
                Flush();
            }

            private void Flush()
            {
                if (!_dragging) return;
                _dragging = false;
                if (Entry == null) return;
                try
                {
                    Entry.ConfigFile.SaveOnConfigSet = true;
                    Entry.ConfigFile.Save();
                }
                catch { /* the card is going away; the value is already in memory */ }
            }
        }

        /// <summary>
        /// The swatch and hex in the section header. A slider asks it to redraw on the next frame
        /// (one redraw per frame no matter how many sliders moved); it never polls.
        /// </summary>
        private sealed class Preview : MonoBehaviour
        {
            public Image Image;
            public TMP_Text Hex;

            private static readonly System.Collections.Generic.List<Preview> Shown = new System.Collections.Generic.List<Preview>();
            private static bool _queued;

            /// <summary>Called by a slider: redraw once, next frame.</summary>
            internal static void RefreshSoon()
            {
                if (_queued || Shown.Count == 0) return;
                _queued = true;
                var host = new GameObject("StreetlightColorPreviewRefresh");
                host.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(host);
                host.AddComponent<RefreshTicket>();
            }

            private void OnEnable()
            {
                if (!Shown.Contains(this)) Shown.Add(this);
                Plugin.Red.SettingChanged += OnSetting; Plugin.Green.SettingChanged += OnSetting; Plugin.Blue.SettingChanged += OnSetting;
                Redraw();
            }

            private void OnDisable()
            {
                Shown.Remove(this);
                Plugin.Red.SettingChanged -= OnSetting; Plugin.Green.SettingChanged -= OnSetting; Plugin.Blue.SettingChanged -= OnSetting;
            }

            /// <summary>A value changed anywhere (slider, config file, another mod): redraw next frame.</summary>
            private static void OnSetting(object sender, EventArgs e) { RefreshSoon(); }

            /// <summary>Writes the colour only when it differs from what the swatch shows.</summary>
            internal void Redraw()
            {
                var colour = CurrentColour();
                if (Image != null && Image.color != colour) Image.color = colour;
                if (Hex != null)
                {
                    string hex = HexOf(colour);
                    if (Hex.text != hex) Hex.text = hex;
                }
            }

            internal static void RedrawAll()
            {
                _queued = false;
                for (int i = 0; i < Shown.Count; i++) Shown[i].Redraw();
            }
        }

        /// <summary>One-shot: waits one frame (after the slider's drag event), then redraws the previews.</summary>
        private sealed class RefreshTicket : MonoBehaviour
        {
            private IEnumerator Start()
            {
                yield return null;
                Preview.RedrawAll();
                Destroy(gameObject);
            }
        }
    }
}
