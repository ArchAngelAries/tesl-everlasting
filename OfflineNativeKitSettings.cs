using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using SPTESL;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OfflineEngine
{
    // ENG-20 native UI kit N4 (NATIVE-UI-EXTENSIONS.md §5b): option rows in the game's own Settings window (SettingsWin), in
    // its Video, Audio or Preferences tab. A row is cloned from one of that window's own rows (a toggle row from Subtitles, a
    // slider row from Music volume, a choice row from Quality), so it has the game's label font, art, sounds and gamepad
    // navigation; its value handlers are replaced. Values are floats: a toggle 0/1, a slider 0..1, a choice the option index.
    // Rows are placed the first time the window refreshes and re-read from Get each time it does. F10 stays for cheats and
    // developer toggles; these rows are for player options (an extension's or a mod's own settings).
    public static class OfflineNativeKitSettings
    {
        public sealed class Setting
        {
            public string Id, Owner, Tab, Label, Kind;   // Tab: video | audio | preferences; Kind: toggle | slider | choice
            public string[] Options;                     // choice texts (loc keys or plain text)
            public Func<float> Get;
            public Action<float> Set;
        }
        public static readonly string[] Tabs = { "video", "audio", "preferences" };
        public static readonly string[] Kinds = { "toggle", "slider", "choice" };
        private static readonly List<Setting> settings = new List<Setting>();
        private static readonly Dictionary<int, List<KeyValuePair<Setting, GameObject>>> placed = new Dictionary<int, List<KeyValuePair<Setting, GameObject>>>();
        private static bool refreshing;
        public static int RowsShown;

        public static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(SettingsWin), "UpdateUi"), null, new HarmonyMethod(typeof(OfflineNativeKitSettings).GetMethod("UpdateUiPostfix")), null, null, null);
        }

        public static string Validate(Setting s)
        {
            if (s == null || string.IsNullOrEmpty(s.Id) || string.IsNullOrEmpty(s.Label)) return "a setting needs an id and a label";
            if (Array.IndexOf(Tabs, s.Tab) < 0) return "unknown settings tab " + s.Tab + " (video, audio or preferences)";
            if (Array.IndexOf(Kinds, s.Kind) < 0) return "unknown setting kind " + s.Kind + " (toggle, slider or choice)";
            if (s.Kind == "choice" && (s.Options == null || s.Options.Length < 2)) return "a choice setting needs at least two options";
            if (s.Get == null || s.Set == null) return "a setting needs Get and Set";
            return null;
        }

        public static string Add(Setting s)
        {
            string why = Validate(s);
            if (why != null) return why;
            lock (settings) { settings.RemoveAll(delegate(Setting x) { return x.Id == s.Id; }); settings.Add(s); }
            return null;
        }
        public static void RemoveOwner(string owner) { lock (settings) settings.RemoveAll(delegate(Setting x) { return x.Owner == owner; }); }
        private static List<Setting> All() { lock (settings) return new List<Setting>(settings); }

        public static void UpdateUiPostfix(SettingsWin __instance)
        {
            if (refreshing) return;
            try
            {
                List<KeyValuePair<Setting, GameObject>> rows;
                int key = __instance.GetInstanceID();
                if (!placed.TryGetValue(key, out rows)) { rows = new List<KeyValuePair<Setting, GameObject>>(); placed[key] = rows; }
                foreach (Setting s in All())
                    if (!rows.Exists(delegate(KeyValuePair<Setting, GameObject> r) { return r.Key == s && r.Value != null; }))
                    {
                        GameObject go = Place(__instance, s);
                        if (go != null) rows.Add(new KeyValuePair<Setting, GameObject>(s, go));
                    }
                refreshing = true;
                List<Setting> live = All();
                foreach (KeyValuePair<Setting, GameObject> r in rows)
                {
                    if (r.Value == null) continue;
                    bool on = live.Contains(r.Key);
                    r.Value.SetActive(on);
                    if (on) Show(r.Key, r.Value);
                }
            }
            catch (Exception e) { Debug.LogWarning("OFFLINE KIT: settings rows: " + e); }
            finally { refreshing = false; }
        }

        private static string TemplateField(string kind) { return kind == "toggle" ? "_subtitlesToggle" : kind == "slider" ? "_musicSlider" : "_qualityDropdown"; }

        private static GameObject Place(SettingsWin win, Setting s)
        {
            GameObject[] panels = AccessTools.Field(typeof(SettingsWin), "_tabPanels").GetValue(win) as GameObject[];
            int tab = Array.IndexOf(Tabs, s.Tab);
            if (panels == null || tab >= panels.Length || panels[tab] == null) { Debug.LogWarning("OFFLINE KIT: settings tab " + s.Tab + " missing"); return null; }
            Component control = AccessTools.Field(typeof(SettingsWin), TemplateField(s.Kind)).GetValue(win) as Component;
            if (control == null) return null;
            // the template's row (its ancestor directly under a layout container or a tab panel), cloned into the requested
            // tab's own rows container (found from that tab's bottom row: the Quality template lives in Video)
            Transform row = RowOf(control.transform, panels);
            Selectable[] bottomsNow = AccessTools.Field(typeof(SettingsWin), "_tabPanelBottomSelectable").GetValue(win) as Selectable[];
            Transform tabRow = bottomsNow != null && tab < bottomsNow.Length && bottomsNow[tab] != null ? RowOf(bottomsNow[tab].transform, panels) : null;
            if (row == null || row.parent == null) return null;
            Transform container = tabRow != null && tabRow.parent != null ? tabRow.parent : row.parent;
            if (!container.IsChildOf(panels[tab].transform)) container = panels[tab].transform;
            GameObject go = UnityEngine.Object.Instantiate(row.gameObject, container, false);
            go.name = "Row_Ext_" + s.Id.Replace('/', '_');
            if (container.GetComponent<LayoutGroup>() == null)
            {   // no layout: just below the lowest thing in the tab (bounds in the container's space, whatever the anchors)
                RectTransform rt = go.GetComponent<RectTransform>();
                float lowest = float.MaxValue;
                foreach (Transform c in container)
                {
                    if (c == go.transform || !c.gameObject.activeSelf) continue;
                    foreach (RectTransform r in c.GetComponentsInChildren<RectTransform>(false))
                    {
                        Vector3[] corners = new Vector3[4];
                        r.GetWorldCorners(corners);
                        for (int k = 0; k < 4; k++) lowest = Math.Min(lowest, container.InverseTransformPoint(corners[k]).y);
                    }
                }
                if (rt != null && lowest < float.MaxValue)
                {
                    Vector3[] own = new Vector3[4];
                    rt.GetWorldCorners(own);
                    float top = float.MinValue;
                    for (int k = 0; k < 4; k++) top = Math.Max(top, container.InverseTransformPoint(own[k]).y);
                    Vector3 lp = rt.localPosition;
                    rt.localPosition = new Vector3(lp.x, lp.y + (lowest - 12f - top), lp.z);
                }
            }
            else
            {   // a layout group stacks rows by their boxes; the row above may draw past its box (Music's mute and background
                // toggles hang below it): a spacer of that overhang keeps the new row clear of them
                go.transform.SetAsLastSibling();
                Transform above = go.transform.GetSiblingIndex() > 0 ? container.GetChild(go.transform.GetSiblingIndex() - 1) : null;
                float overhang = above is RectTransform ? Overhang((RectTransform)above) : 0f;
                if (overhang > 1f)
                {
                    GameObject spacer = new GameObject("Spacer_Ext_" + s.Id.Replace('/', '_'), typeof(RectTransform), typeof(LayoutElement));
                    spacer.transform.SetParent(container, false);
                    spacer.transform.SetSiblingIndex(go.transform.GetSiblingIndex());
                    LayoutElement le = spacer.GetComponent<LayoutElement>();
                    le.minHeight = le.preferredHeight = overhang + 6f;
                }
                LayoutRebuilder.MarkLayoutForRebuild((RectTransform)container);
            }
            // label: the row's texts outside the control itself (the dropdown's own caption stays)
            Transform clonedControl = Find(go.transform, control.name);
            foreach (TextMeshProUGUI t in go.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (clonedControl != null && t.transform.IsChildOf(clonedControl) && s.Kind == "choice") continue;
                LocalizeTextMeshProUGUI loc = t.GetComponent<LocalizeTextMeshProUGUI>();
                if (loc != null) loc.SetLocalizedText(Loc(s.Label)); else t.text = Loc(s.Label);
                break;
            }
            Setting setting = s;
            if (s.Kind == "slider")   // a volume row's own mute toggle is not part of the copy
                foreach (Toggle extra in go.GetComponentsInChildren<Toggle>(true)) extra.gameObject.SetActive(false);
            Toggle toggle = go.GetComponentInChildren<Toggle>(true);
            Slider slider = go.GetComponentInChildren<Slider>(true);
            TMP_Dropdown drop = go.GetComponentInChildren<TMP_Dropdown>(true);
            if (s.Kind == "toggle" && toggle != null)
            {
                toggle.onValueChanged = new Toggle.ToggleEvent();
                toggle.onValueChanged.AddListener(delegate(bool v) { Changed(setting, v ? 1f : 0f); });
            }
            else if (s.Kind == "slider" && slider != null)
            {
                slider.onValueChanged = new Slider.SliderEvent();
                slider.minValue = 0f; slider.maxValue = 1f; slider.wholeNumbers = false;
                slider.onValueChanged.AddListener(delegate(float v) { Changed(setting, v); });
            }
            else if (s.Kind == "choice" && drop != null)
            {
                drop.onValueChanged = new TMP_Dropdown.DropdownEvent();
                drop.ClearOptions();
                List<string> texts = new List<string>();
                foreach (string o in s.Options) texts.Add(Loc(o));
                drop.AddOptions(texts);
                drop.onValueChanged.AddListener(delegate(int v) { Changed(setting, v); });
            }
            else { UnityEngine.Object.Destroy(go); Debug.LogWarning("OFFLINE KIT: settings row " + s.Id + " found no " + s.Kind + " in its template row"); return null; }
            // gamepad: below the tab's bottom row, and the new bottom of the tab
            Selectable[] bottoms = AccessTools.Field(typeof(SettingsWin), "_tabPanelBottomSelectable").GetValue(win) as Selectable[];
            Selectable mine = s.Kind == "toggle" ? (Selectable)toggle : s.Kind == "slider" ? (Selectable)slider : drop;
            if (bottoms != null && tab < bottoms.Length && bottoms[tab] != null && mine != null)
            {
                Navigation up = bottoms[tab].navigation;
                if (up.mode != Navigation.Mode.Explicit)
                {   // keep the row's automatic neighbours (up, left, right) when it becomes explicit
                    up.selectOnUp = bottoms[tab].FindSelectableOnUp(); up.selectOnLeft = bottoms[tab].FindSelectableOnLeft(); up.selectOnRight = bottoms[tab].FindSelectableOnRight();
                    up.mode = Navigation.Mode.Explicit;
                }
                up.selectOnDown = mine; bottoms[tab].navigation = up;
                Navigation me = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = bottoms[tab] };
                mine.navigation = me;
                bottoms[tab] = mine;
            }
            RowsShown++;
            Debug.Log("OFFLINE KIT: N4 settings row " + s.Id + " (" + s.Kind + ") in " + s.Tab);
            return go;
        }

        // how far a row's visible children reach below its own box (its local space), in UI units
        private static float Overhang(RectTransform row)
        {
            float bottom = row.rect.yMin, lowest = bottom;
            foreach (RectTransform r in row.GetComponentsInChildren<RectTransform>(true))   // the tab may be hidden now
            {
                if (r == row || r.GetComponent<Graphic>() == null || !ShownWithin(r, row)) continue;
                Vector3[] corners = new Vector3[4];
                r.GetWorldCorners(corners);
                for (int k = 0; k < 4; k++) lowest = Math.Min(lowest, row.InverseTransformPoint(corners[k]).y);
            }
            return bottom - lowest;
        }

        private static bool ShownWithin(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent) if (!t.gameObject.activeSelf) return false;
            return true;
        }

        private static Transform RowOf(Transform t, GameObject[] panels)
        {
            while (t.parent != null && t.parent.GetComponent<LayoutGroup>() == null && Array.IndexOf(panels, t.parent.gameObject) < 0) t = t.parent;
            return t.parent == null ? null : t;
        }

        private static void Show(Setting s, GameObject go)
        {
            float v;
            try { v = s.Get(); } catch (Exception e) { Debug.LogWarning("OFFLINE KIT: setting " + s.Id + " Get: " + e.Message); return; }
            if (s.Kind == "toggle") { Toggle t = go.GetComponentInChildren<Toggle>(true); if (t != null) t.isOn = v >= 0.5f; }
            else if (s.Kind == "slider") { Slider t = go.GetComponentInChildren<Slider>(true); if (t != null) t.value = Mathf.Clamp01(v); }
            else { TMP_Dropdown t = go.GetComponentInChildren<TMP_Dropdown>(true); if (t != null) t.value = Mathf.Clamp((int)Math.Round(v), 0, s.Options.Length - 1); }
        }

        private static void Changed(Setting s, float v)
        {
            if (refreshing) return;
            try { s.Set(v); } catch (Exception e) { Debug.LogWarning("OFFLINE KIT: setting " + s.Id + " Set: " + e); }
        }

        private static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root) { Transform f = Find(c, name); if (f != null) return f; }
            return null;
        }

        private static string Loc(string keyOrText)
        {
            if (string.IsNullOrEmpty(keyOrText) || LocalizationManager.Instance == null) return keyOrText;
            string t = OfflineMods.Text(keyOrText);
            if (t != null) return t;
            string g = LocalizationManager.Instance.GetText(keyOrText);
            return string.IsNullOrEmpty(g) || g == keyOrText ? keyOrText : g;
        }

        // ---- diagnostics (-Menu kitsettings): the Settings window's Preferences and Audio tabs with kit rows --------------
        public static System.Collections.IEnumerator SettingsDiagnostic()
        {
            string dir = OfflinePaths.Exports();
            float hard = 0f, voice = 0.6f, style = 1f;
            Add(new Setting { Id = "everlasting-diagnostic/hardcore", Owner = "everlasting-diagnostic", Tab = "preferences", Kind = "toggle", Label = "Hardcore Runs", Get = delegate { return hard; }, Set = delegate(float v) { hard = v; } });
            Add(new Setting { Id = "everlasting-diagnostic/style", Owner = "everlasting-diagnostic", Tab = "preferences", Kind = "choice", Label = "Opponent Style", Options = new[] { "Balanced", "Aggressive", "Control" }, Get = delegate { return style; }, Set = delegate(float v) { style = v; } });
            Add(new Setting { Id = "everlasting-diagnostic/voice", Owner = "everlasting-diagnostic", Tab = "audio", Kind = "slider", Label = "Narrator Volume", Get = delegate { return voice; }, Set = delegate(float v) { voice = v; } });
            yield return new WaitForSeconds(8f);
            MainMenu menu = UnityEngine.Object.FindObjectOfType<MainMenu>();
            object options = menu == null ? null : AccessTools.Field(typeof(MainMenu), "_optionsController").GetValue(menu);
            if (options != null) AccessTools.Method(typeof(OptionsController), "HandleOnOption").Invoke(options, new object[] { OptionsData.Option.Settings });
            else Debug.LogWarning("OFFLINE KIT: N4 no options controller");
            yield return new WaitForSeconds(3f);
            SettingsWin win = UnityEngine.Object.FindObjectOfType<SettingsWin>();
            Debug.Log("OFFLINE KIT: N4 settings window " + (win != null && win.isActiveAndEnabled ? "shown" : "missing") + ", rows placed " + RowsShown);
            if (win == null) yield break;
            System.Reflection.MethodInfo select = AccessTools.Method(typeof(SettingsWin), "HandleOnTabSelected");
            select.Invoke(win, new object[] { 2 });
            yield return new WaitForSeconds(1.5f);
            OfflineNativeUi.DumpHierarchy(win.gameObject, Path.Combine(dir, "native-kit-settings-hierarchy.tsv"));
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-settings-preferences.png"));
            GameObject row = GameObject.Find("Row_Ext_everlasting-diagnostic_hardcore");
            Toggle tg = row == null ? null : row.GetComponentInChildren<Toggle>(true);
            // gamepad: from the tab's own last row (Subtitles) down to the kit row, then submit toggles it (the extension's Set runs)
            Toggle subtitles = AccessTools.Field(typeof(SettingsWin), "_subtitlesToggle").GetValue(win) as Toggle;
            if (subtitles != null && UnityEngine.EventSystems.EventSystem.current != null) UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(subtitles.gameObject);
            string from = OfflineNativeKitChoice.Selected();
            OfflineNativeKitChoice.Gamepad(UnityEngine.EventSystems.MoveDirection.Down);
            string to = OfflineNativeKitChoice.Selected();
            bool reached = tg != null && UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject == tg.gameObject;
            OfflineNativeKitChoice.Gamepad(UnityEngine.EventSystems.MoveDirection.Up);
            string back = OfflineNativeKitChoice.Selected();
            if (reached) { UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(tg.gameObject); OfflineNativeKitChoice.GamepadSubmit(); }
            else if (tg != null) tg.isOn = !tg.isOn;
            Debug.Log("OFFLINE KIT: N4 gamepad " + from + " -> down " + to + " (kit row=" + reached + ") -> up " + back);
            GameObject srow = GameObject.Find("Row_Ext_everlasting-diagnostic_style");
            TMP_Dropdown dd = srow == null ? null : srow.GetComponentInChildren<TMP_Dropdown>(true);
            if (dd != null) dd.value = 2;
            yield return new WaitForSeconds(1f);
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-settings-preferences-changed.png"));
            select.Invoke(win, new object[] { 1 });
            yield return new WaitForSeconds(1.5f);
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-settings-audio.png"));
            GameObject vrow = GameObject.Find("Row_Ext_everlasting-diagnostic_voice");
            Slider sl = vrow == null ? null : vrow.GetComponentInChildren<Slider>(true);
            Debug.Log("OFFLINE KIT: N4 values hardcore=" + hard + " style=" + style + " narrator slider=" + (sl == null ? "missing" : sl.value.ToString("0.00"))
                + " rows=" + (row != null) + "/" + (srow != null) + "/" + (vrow != null));
        }
    }
}
