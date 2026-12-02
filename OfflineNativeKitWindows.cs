using System;
using System.Collections.Generic;
using HarmonyLib;
using SPTESL;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OfflineEngine
{
    // ENG-20 native UI kit, window pieces (NATIVE-UI-EXTENSIONS.md §5b):
    //   N1 a button inside an existing client window, cloned from one of that window's own buttons (label, art, sounds and
    //      navigation of the original; its click replaced). Re-checked each time the window is enabled.
    //   N5 the game's own confirmation popup (WinManager.Popup, UIPopupWindow).
    public static class OfflineNativeKitWindows
    {
        public sealed class WindowButton
        {
            public string Id, Owner, Window, Template, Label;   // Window: client class name; Template: its Button field (e.g. _rankedPlayBtn)
            public Func<bool> Visible;
            public Action Pressed;
            public bool HasOffset; public Vector2 Offset;   // from the template's position; default: just below it (windows without a layout group)
        }
        private static readonly List<WindowButton> buttons = new List<WindowButton>();
        private static readonly HashSet<Type> patched = new HashSet<Type>();
        private static Harmony harmony;
        public static int ButtonsShown;

        public static void Install(Harmony h)
        {
            harmony = h;
            foreach (WindowButton b in Buttons()) PatchWindow(b.Window);
        }

        public static void AddButton(WindowButton b)
        {
            if (b == null || string.IsNullOrEmpty(b.Id) || string.IsNullOrEmpty(b.Window) || string.IsNullOrEmpty(b.Template)) throw new ArgumentException("a window button needs an id, a window and a template button");
            Type w = WindowType(b.Window);
            if (w == null) throw new ArgumentException("no client window " + b.Window);
            if (AccessTools.Field(w, b.Template) == null) throw new ArgumentException(b.Window + " has no button field " + b.Template);
            lock (buttons) { buttons.RemoveAll(delegate(WindowButton x) { return x.Id == b.Id; }); buttons.Add(b); }
            if (harmony != null) PatchWindow(b.Window);
        }
        public static void RemoveOwner(string owner) { lock (buttons) buttons.RemoveAll(delegate(WindowButton x) { return x.Owner == owner; }); }
        private static List<WindowButton> Buttons() { lock (buttons) return new List<WindowButton>(buttons); }

        private static Type WindowType(string name) { return typeof(PlayerProfileLandingWin).Assembly.GetType(name) ?? typeof(PlayerProfileLandingWin).Assembly.GetType("SPTESL." + name); }

        private static void PatchWindow(string window)
        {
            Type w = WindowType(window);
            if (w == null || !patched.Add(w)) return;
            System.Reflection.MethodInfo target = AccessTools.Method(w, "OnEnable") ?? AccessTools.Method(w, "Start") ?? AccessTools.Method(w, "Awake");
            if (target == null) { Debug.LogWarning("OFFLINE KIT: " + window + " has no OnEnable/Start/Awake to hook"); return; }
            harmony.Patch(target, null, new HarmonyMethod(typeof(OfflineNativeKitWindows).GetMethod("WindowEnabledPostfix")), null, null, null);
        }

        public static void WindowEnabledPostfix(MonoBehaviour __instance)
        {
            string window = __instance.GetType().Name;
            foreach (WindowButton b in Buttons())
                if (b.Window == window || b.Window == __instance.GetType().FullName)
                    try { Place(__instance, b); } catch (Exception e) { Debug.LogWarning("OFFLINE KIT: button " + b.Id + " on " + window + ": " + e.Message); }
        }

        private static void Place(MonoBehaviour win, WindowButton b)
        {
            Button template = AccessTools.Field(win.GetType(), b.Template).GetValue(win) as Button;
            if (template == null) return;
            string name = "Btn_Ext_" + b.Id.Replace('/', '_');
            Transform parent = template.transform.parent;
            Transform existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : null;
            if (go == null)
            {
                go = UnityEngine.Object.Instantiate(template.gameObject, parent, false);
                go.name = name;
                go.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
                RectTransform rt = go.transform as RectTransform, tt = template.transform as RectTransform;
                if (rt != null && tt != null && parent.GetComponent<LayoutGroup>() == null)
                    rt.anchoredPosition = tt.anchoredPosition + (b.HasOffset ? b.Offset : new Vector2(0f, -(tt.rect.height + 12f)));
                Button button = go.GetComponent<Button>();
                button.onClick = new Button.ButtonClickedEvent();   // drop the template's own (persistent) click
                WindowButton bb = b;
                button.onClick.AddListener(delegate { try { if (bb.Pressed != null) bb.Pressed(); } catch (Exception e) { Debug.LogWarning("OFFLINE KIT: button " + bb.Id + ": " + e); } });
                OfflineMods.SetText("everlasting.kit.button." + b.Id, b.Label ?? "");
                LocalizeTextMeshProUGUI loc = go.GetComponentInChildren<LocalizeTextMeshProUGUI>(true);
                if (loc != null) loc.SetKey("everlasting.kit.button." + b.Id);
                else { TextMeshProUGUI t = go.GetComponentInChildren<TextMeshProUGUI>(true); if (t != null) t.text = b.Label ?? ""; }
                ButtonsShown++;
            }
            bool visible = true;
            try { visible = b.Visible == null || b.Visible(); } catch (Exception) { visible = false; }
            go.SetActive(visible);
        }

        // ---- N5 the game's confirmation popup ------------------------------------------------------------------
        // Texts are loc keys or plain text (a key the game knows is translated). onResult(true) = confirmed; once.
        public static void Confirm(string title, string body, string ok, string cancel, Action<bool> onResult)
        {
            OfflineGoldStore.OnMainThread(delegate
            {
                bool done = false;
                Action<bool> result = delegate(bool yes) { if (done) return; done = true; if (onResult != null) try { onResult(yes); } catch (Exception e) { Debug.LogWarning("OFFLINE KIT: confirm callback: " + e); } };
                Pixelplacement.Singleton<WinManager>.Instance.Popup.Show(Loc(title), string.Empty, Loc(body), (string)null, Loc(ok ?? "common.dialog.ok"), cancel == null ? null : Loc(cancel),
                    false, false, delegate { result(true); }, delegate { result(false); }, delegate { result(false); });
            });
        }

        private static string Loc(string keyOrText)
        {
            if (string.IsNullOrEmpty(keyOrText) || LocalizationManager.Instance == null) return keyOrText;
            string t = OfflineMods.Text(keyOrText);
            if (t != null) return t;
            string g = LocalizationManager.Instance.GetText(keyOrText);
            return string.IsNullOrEmpty(g) || g == keyOrText ? keyOrText : g;
        }
    }
}
