using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FullSerializer;
using HarmonyLib;
using SPTESL;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OfflineEngine
{
    // ENG-20: native UI extension points (design: NATIVE-UI-EXTENSIONS.md). Host feature "everlasting.ui" version 1.
    // Mods (<mod>/ui/menus.json) and extensions (EverlastingHost.AddMenuEntry / AddMenuScreen) add
    //   entries: tiles in a real game menu, cloned from that menu's own tile prefab (place "play.solo": the Solo Play
    //            landing of the client's PlayFlowWin, beside Stories, Practice, Puzzles and Solo Arena);
    //   screens: tile pickers cloned from the Solo landing's own difficulty panel (title + tiles, the game's art, text,
    //            animation and input), with native back (Back button, Esc, gamepad Cancel through SoloLandingWin.OnBack).
    // Built in: when mod game modes exist, a GAME MODES tile opens the list of modes; a mode plays as a practice match
    // through the client's own PlayWin (deck picker), with the mode's name as its title. With no entries the menus are
    // exactly the original ones.
    public static class OfflineNativeUi
    {
        public const string Feature = "everlasting.ui";
        public const int Version = 1;
        public const string PlaceSolo = "play.solo";
        public static readonly string[] Places = { PlaceSolo };

        public sealed class Tile { public string Id, Title, Subtitle, Image, Locked, Style; public Action Pressed; }   // Style: Novice|Adept|Expert (the panel tile used; default Adept)
        public sealed class Entry
        {
            public string Id, Owner, Place = PlaceSolo, Title, Subtitle, Image, Screen, Action;
            public int Order;
            public Func<bool> Visible;     // null: always
            public Action Pressed;         // extensions; or Screen / Action (data)
        }
        public sealed class Screen
        {
            public string Id, Owner, Title;
            public Func<List<Tile>> Tiles;   // built each time the screen opens
        }

        private static readonly List<Entry> entries = new List<Entry>();
        private static readonly Dictionary<string, Screen> screens = new Dictionary<string, Screen>();
        public static readonly List<string> Problems = new List<string>();

        public static void AddEntry(Entry e)
        {
            if (e == null || string.IsNullOrEmpty(e.Id)) throw new ArgumentException("a menu entry needs an id");
            if (Array.IndexOf(Places, e.Place) < 0) throw new ArgumentException("unknown menu place " + e.Place + " (this engine has: " + string.Join(", ", Places) + ")");
            lock (entries) { entries.RemoveAll(delegate(Entry x) { return x.Id == e.Id; }); entries.Add(e); }
        }
        public static void AddScreen(Screen s)
        {
            if (s == null || string.IsNullOrEmpty(s.Id)) throw new ArgumentException("a menu screen needs an id");
            lock (screens) screens[s.Id] = s;
        }
        public static void RemoveOwner(string owner)
        {
            lock (entries) entries.RemoveAll(delegate(Entry x) { return x.Owner == owner; });
            lock (screens) foreach (string k in new List<string>(screens.Keys)) if (screens[k].Owner == owner) screens.Remove(k);
        }
        public static Screen FindScreen(string id) { Screen s; lock (screens) return id != null && screens.TryGetValue(id, out s) ? s : null; }

        public static List<Entry> EntriesFor(string place)
        {
            List<Entry> list = new List<Entry>();
            lock (entries)
                foreach (Entry e in entries)
                {
                    if (e.Place != place) continue;
                    bool visible = true;
                    try { visible = e.Visible == null || e.Visible(); } catch (Exception x) { Debug.LogWarning("OFFLINE UI: entry " + e.Id + " Visible failed: " + x.Message); visible = false; }
                    if (visible) list.Add(e);
                }
            list.Sort(delegate(Entry a, Entry b) { int c = a.Order.CompareTo(b.Order); return c != 0 ? c : string.CompareOrdinal(a.Id, b.Id); });
            return list;
        }

        // ---- the game-mode pick (session only; F10 / graphics.json "mode" stays the fallback) ---------------------
        public static volatile string PendingMode;
        private static bool armed;               // the next practice difficulty selection belongs to the pending mode
        private static bool difficultyForMode;   // the real difficulty panel is open for a mode with difficulty "chosen"

        public static void PickMode(OfflineModes.Mode m)
        {
            if (m == null || solo == null) return;
            PendingMode = m.Key;
            Debug.Log("OFFLINE UI: game mode picked " + m.Key + " (" + m.Difficulty + ")");
            SettingsData.PracticeMode fixedLevel;
            if (FixedDifficulty(m.Difficulty, out fixedLevel))
            {
                armed = true;
                if (solo.OnPracticeDifficultySelected != null) solo.OnPracticeDifficultySelected(fixedLevel);
            }
            else
            {
                difficultyForMode = true; ownCall = true;
                try { solo.SetDifficultySelectActive(); } finally { ownCall = false; }
                if (screenRoot != null) screenRoot.SetActive(false);   // the game's difficulty panel replaces the list (Back reopens it)
                if (DifficultyBackCheck && !difficultyBackChecked) { difficultyBackChecked = true; solo.StartCoroutine(RunDifficultyBackCheck()); }
            }
        }

        private static bool FixedDifficulty(string d, out SettingsData.PracticeMode level)
        {
            level = SettingsData.PracticeMode.Adept;
            if (d == "Novice") { level = SettingsData.PracticeMode.Novice; return true; }
            if (d == "Adept") { level = SettingsData.PracticeMode.Adept; return true; }
            if (d == "Expert") { level = SettingsData.PracticeMode.Expert; return true; }
            return false;
        }

        // ---- data: <mod>/ui/menus.json ---------------------------------------------------------------------------
        // {"format": 1, "entries": [{"id", "place", "title", "subtitle", "image", "order", "screen" | "action"}],
        //  "screens": [{"id", "title", "tiles": [{"id", "title", "subtitle", "image", "action", "locked"}]}]}
        // Actions: "modes" (the game-mode list), "mode:<mod>/<slug>", "screen:<id>". Ids are prefixed "<mod>/".
        public static void Load(string modId, string dir, List<string> problems)
        {
            string file = Path.Combine(Path.Combine(dir, "ui"), "menus.json");
            if (!File.Exists(file)) return;
            Dictionary<string, fsData> root = fsJsonParser.Parse(File.ReadAllText(file)).AsDictionary;
            string folder = Path.GetDirectoryName(file);
            if (root.ContainsKey("screens") && root["screens"].IsList)
                foreach (fsData sd in root["screens"].AsList)
                {
                    Dictionary<string, fsData> d = sd.AsDictionary;
                    string id = Qualify(modId, S(d, "id", null));
                    if (id == null) { problems.Add(modId + ": a ui screen without an id"); continue; }
                    List<Tile> tiles = new List<Tile>();
                    if (d.ContainsKey("tiles") && d["tiles"].IsList)
                        foreach (fsData td in d["tiles"].AsList)
                        {
                            Dictionary<string, fsData> t = td.AsDictionary;
                            string action = S(t, "action", null);
                            string why = CheckAction(modId, action);
                            if (why != null) problems.Add(id + ": " + why);
                            tiles.Add(new Tile { Id = S(t, "id", null), Title = S(t, "title", ""), Subtitle = S(t, "subtitle", ""), Locked = S(t, "locked", null),
                                Image = Image(dir, folder, S(t, "image", null), modId, problems), Pressed = ActionFor(modId, action) });
                        }
                    List<Tile> fixedTiles = tiles;
                    AddScreen(new Screen { Id = id, Owner = modId, Title = S(d, "title", ""), Tiles = delegate { return new List<Tile>(fixedTiles); } });
                }
            if (root.ContainsKey("entries") && root["entries"].IsList)
                foreach (fsData ed in root["entries"].AsList)
                {
                    Dictionary<string, fsData> d = ed.AsDictionary;
                    string id = Qualify(modId, S(d, "id", null));
                    string place = S(d, "place", PlaceSolo);
                    if (id == null) { problems.Add(modId + ": a ui entry without an id"); continue; }
                    if (Array.IndexOf(Places, place) < 0) { problems.Add(id + ": place " + place + " is not available in this engine (has: " + string.Join(", ", Places) + ")"); continue; }
                    string screen = S(d, "screen", null), action = S(d, "action", null);
                    if (screen != null) action = "screen:" + screen;
                    string why = CheckAction(modId, action);
                    if (why != null) { problems.Add(id + ": " + why); continue; }
                    AddEntry(new Entry { Id = id, Owner = modId, Place = place, Title = S(d, "title", "MOD"), Subtitle = S(d, "subtitle", ""), Order = I(d, "order", 100),
                        Image = Image(dir, folder, S(d, "image", null), modId, problems), Action = action, Pressed = ActionFor(modId, action) });
                }
        }

        private static string Qualify(string modId, string id) { return string.IsNullOrEmpty(id) ? null : id.Contains("/") ? id : modId + "/" + id; }
        private static string Image(string modDir, string folder, string rel, string modId, List<string> problems) { if (string.IsNullOrEmpty(rel)) return null; string f = OfflineModPaths.Join(modDir, folder, rel, modId, "menu image", problems); if (f == null) return null; return File.Exists(f) ? f : null; }
        private static string S(Dictionary<string, fsData> d, string k, string def) { return d != null && d.ContainsKey(k) && d[k].IsString ? d[k].AsString : def; }
        private static int I(Dictionary<string, fsData> d, string k, int def) { return d != null && d.ContainsKey(k) && !d[k].IsNull ? (int)(d[k].IsInt64 ? d[k].AsInt64 : (long)d[k].AsDouble) : def; }

        private static string CheckAction(string modId, string action)
        {
            if (string.IsNullOrEmpty(action)) return "no action (screen, modes, mode:<mod>/<slug> or screen:<id>)";
            if (action == "modes" || action.StartsWith("mode:", StringComparison.Ordinal) || action.StartsWith("screen:", StringComparison.Ordinal)) return null;
            return "unknown action " + action;
        }

        // Resolved when pressed, so a screen or mode loaded by a later mod still works.
        private static Action ActionFor(string modId, string action)
        {
            if (action == null) return null;
            return delegate
            {
                if (action == "modes") { ShowScreen(ModesScreen); return; }
                if (action.StartsWith("mode:", StringComparison.Ordinal))
                {
                    OfflineModes.Mode m = OfflineModes.Find(action.Substring(5));
                    if (m == null) Debug.LogWarning("OFFLINE UI: no game mode " + action.Substring(5)); else PickMode(m);
                    return;
                }
                if (action.StartsWith("screen:", StringComparison.Ordinal)) ShowScreen(Qualify(modId, action.Substring(7)));
            };
        }

        // ---- built-in entry and screen -----------------------------------------------------------------------------
        public const string ModesEntry = "everlasting/modes", ModesScreen = "everlasting/modes";
        private static bool builtIns;
        public static void EnsureBuiltIns()
        {
            if (builtIns) return;
            builtIns = true;
            OfflineMods.SetText("everlasting.ui.modes.title", "Game Modes");
            OfflineMods.SetText("everlasting.ui.modes.subtitle", "Custom rules and challenges");
            OfflineMods.SetText("everlasting.ui.modes.screen", "SELECT A GAME MODE");
            OfflineMods.SetText("everlasting.ui.more.title", "More");
            AddEntry(new Entry { Id = ModesEntry, Owner = "everlasting", Place = PlaceSolo, Order = 0, Title = null, Screen = ModesScreen,
                Visible = delegate { return OfflineModes.Modes.Count > 0; }, Pressed = delegate { ShowScreen(ModesScreen); } });
            AddScreen(new Screen { Id = ModesScreen, Owner = "everlasting", Title = null, Tiles = delegate
            {
                List<Tile> tiles = new List<Tile>();
                foreach (OfflineModes.Mode m in OfflineModes.Modes)
                {
                    OfflineModes.Mode mode = m;
                    tiles.Add(new Tile { Id = m.Key, Title = m.Name, Subtitle = m.Description, Image = m.Image, Style = m.Difficulty, Pressed = delegate { PickMode(mode); } });
                }
                return tiles;
            } });
        }

        // ---- client hooks ------------------------------------------------------------------------------------------
        private static SoloLandingWin solo;
        private static GameObject screenRoot, tileTemplate, entryTemplate;
        private static readonly Dictionary<string, GameObject> tileTemplates = new Dictionary<string, GameObject>();
        private static Transform tileParent;
        private static LocalizeTextMeshProUGUI screenTitle;
        private static int perPage = 3, page;
        private static string openScreen;
        // screens opened from screens: Back returns to the previous one (as the game's own nested panels), then to the landing
        private static readonly Stack<string> screenBack = new Stack<string>();
        private static bool restoring;
        private static bool ownCall;
        public static int EntriesShown, TilesShown, ScreensOpened;   // diagnostics

        public static void Install(Harmony harmony)
        {
            EnsureBuiltIns();
            Type w = typeof(SoloLandingWin);
            harmony.Patch(AccessTools.Method(w, "Awake"), null, new HarmonyMethod(typeof(OfflineNativeUi).GetMethod("SoloAwakePostfix")), null, null, null);
            harmony.Patch(AccessTools.Method(w, "OnBack"), new HarmonyMethod(typeof(OfflineNativeUi).GetMethod("OnBackPrefix")), null, null, null, null);
            foreach (string m in new string[] { "SetModeSelectActive", "SetDifficultySelectActive", "SetStoryPickerActive", "SetPuzzlePickerActive", "SetArenaActive" })
                harmony.Patch(AccessTools.Method(w, m), null, new HarmonyMethod(typeof(OfflineNativeUi).GetMethod("OtherPanelPostfix")), null, null, null);
            harmony.Patch(AccessTools.Method(w, "HandleOnPracticeDifficultyPressed"), new HarmonyMethod(typeof(OfflineNativeUi).GetMethod("DifficultyPressedPrefix")), null, null, null, null);
            harmony.Patch(AccessTools.Method(typeof(MainMenu), "HandleOnPracticeDifficultySelected"), new HarmonyMethod(typeof(OfflineNativeUi).GetMethod("PracticeSelectedPrefix")), null, null, null, null);
            harmony.Patch(AccessTools.Method(typeof(PlayWin), "UpdateUi"), null, new HarmonyMethod(typeof(OfflineNativeUi).GetMethod("PlayWinUpdatePostfix")), null, null, null);
        }

        private static T Field<T>(object o, string name) where T : class { return AccessTools.Field(o.GetType(), name).GetValue(o) as T; }

        public static void SoloAwakePostfix(SoloLandingWin __instance)
        {
            solo = __instance; screenRoot = null; tileTemplate = null; entryTemplate = null; openScreen = null; difficultyForMode = false; screenBack.Clear();
            try
            {
                PlayWinModeSelect.PlayModeItem[] items = AccessTools.Field(typeof(SoloLandingWin), "_playModeItems").GetValue(__instance) as PlayWinModeSelect.PlayModeItem[];
                PlayWinModeSelect.PlayModeItem practice = items == null ? null : Array.Find(items, delegate(PlayWinModeSelect.PlayModeItem x) { return x.ModeType == PlayWinModeSelect.PlayModeType.Practice; });
                if (practice != null) entryTemplate = practice.ItemElement.gameObject;
                List<Entry> list = EntriesFor(PlaceSolo);
                if (entryTemplate != null)
                    foreach (Entry e in list) AddEntryTile(e);
                if (EverlastingHost.DiagnosticRun) DumpHierarchy(__instance.transform.root.gameObject, Path.Combine(OfflinePaths.Exports(), "native-ui-hierarchy.tsv"));
                Debug.Log("OFFLINE UI: Solo landing has " + list.Count + " extra entr" + (list.Count == 1 ? "y" : "ies"));
            }
            catch (Exception e) { Debug.LogWarning("OFFLINE UI: Solo landing entries failed: " + e); }
        }

        private static void AddEntryTile(Entry e)
        {
            GameObject go = UnityEngine.Object.Instantiate(entryTemplate, entryTemplate.transform.parent, false);
            go.name = "Item_PlayWin_Mode_Ext_" + e.Id.Replace('/', '_');
            go.transform.SetAsLastSibling();
            PlayWinModeSelectItem item = go.GetComponent<PlayWinModeSelectItem>();
            string key = e.Id == ModesEntry ? "everlasting.ui.modes" : "everlasting.ui.entry." + e.Id;
            if (e.Id != ModesEntry) { OfflineMods.SetText(key + ".title", e.Title); OfflineMods.SetText(key + ".subtitle", e.Subtitle); }
            Dress(go, item, key + ".title", key + ".subtitle", null, null, e.Image, "entry/" + e.Id);
            Entry entry = e;
            item.OnPressed = delegate
            {
                try { if (entry.Pressed != null) entry.Pressed(); else if (entry.Screen != null) ShowScreen(entry.Screen); }
                catch (Exception x) { Debug.LogWarning("OFFLINE UI: entry " + entry.Id + " failed: " + x); }
            };
            CancelEventTrigger cancel = go.GetComponent<CancelEventTrigger>() ?? go.AddComponent<CancelEventTrigger>();
            cancel.Handler = delegate(BaseEventData d) { d.Use(); };
            EntriesShown++;
        }

        // Title and subtitle: by localization key (entries) or as given text (tiles); the art: the item's background image.
        private static void Dress(GameObject go, PlayWinModeSelectItem item, string titleKey, string subtitleKey, string title, string subtitle, string image, string artKey)
        {
            LocalizeTextMeshProUGUI titleText = Field<LocalizeTextMeshProUGUI>(item, "_titleText");
            foreach (LocalizeTextMeshProUGUI t in go.GetComponentsInChildren<LocalizeTextMeshProUGUI>(true))
            {
                if (t == titleText) { if (titleKey != null) t.SetKey(titleKey); else t.SetLocalizedText(title ?? ""); }
                else if (t == Field<LocalizeTextMeshProUGUI>(item, "_lockedText") || t == Field<LocalizeTextMeshProUGUI>(item, "_unlockDescText") || t == Field<LocalizeTextMeshProUGUI>(item, "_rankText")) continue;
                else
                {   // an empty line is hidden (the template's own text would stay otherwise)
                    bool has = subtitleKey != null || !string.IsNullOrEmpty(subtitle);
                    t.gameObject.SetActive(has);
                    if (subtitleKey != null) t.SetKey(subtitleKey); else if (has) t.SetLocalizedText(subtitle);
                    subtitleKey = null; subtitle = "";
                }
            }
            if (!string.IsNullOrEmpty(image))
            {
                Image bg = Field<Image>(item, "_bgImage");
                try { if (bg != null) { bg.sprite = OfflineMods.SpriteFor("ui/" + artKey, image); bg.preserveAspect = false; } }
                catch (Exception x) { Debug.LogWarning("OFFLINE UI: art " + image + ": " + x.Message); }
            }
        }

        private static void EnsureScreen()
        {
            if (screenRoot != null || solo == null) return;
            GameObject difficulty = Field<GameObject>(solo, "_difficultySelectContainer");
            screenRoot = UnityEngine.Object.Instantiate(difficulty, difficulty.transform.parent, false);
            screenRoot.name = "Layout_ExtScreen";
            screenRoot.SetActive(false);
            List<PlayWinModeSelectItem> items = new List<PlayWinModeSelectItem>(screenRoot.GetComponentsInChildren<PlayWinModeSelectItem>(true));
            perPage = Math.Max(1, items.Count);
            // The panel's own three tiles stay (hidden) as templates: each keeps its art and icon (Novice/Adept/Expert).
            tileTemplates.Clear();
            foreach (PlayWinModeSelectItem it in items)
            {
                string n = it.gameObject.name;
                tileTemplates[n.EndsWith("Easy") ? "Novice" : n.EndsWith("Hard") ? "Expert" : "Adept"] = it.gameObject;
                it.gameObject.SetActive(false);
            }
            tileTemplate = tileTemplates.ContainsKey("Adept") ? tileTemplates["Adept"] : items[0].gameObject; tileParent = tileTemplate.transform.parent;
            screenTitle = null;
            foreach (LocalizeTextMeshProUGUI t in screenRoot.GetComponentsInChildren<LocalizeTextMeshProUGUI>(true))
                if (!t.transform.IsChildOf(tileParent)) { screenTitle = t; break; }
        }

        public static void ShowScreen(string id)
        {
            Screen s = FindScreen(id);
            if (s == null || solo == null) { Debug.LogWarning("OFFLINE UI: no screen " + id); return; }
            EnsureScreen();
            bool showing = screenRoot != null && screenRoot.activeInHierarchy;
            if (!showing && !difficultyForMode) screenBack.Clear();                     // opened from the landing: a fresh path
            else if (showing && !restoring && openScreen != null && openScreen != id) screenBack.Push(openScreen);
            if (openScreen != id) page = 0;
            openScreen = id; difficultyForMode = false;
            List<Tile> tiles = s.Tiles == null ? new List<Tile>() : s.Tiles();
            if (screenTitle != null) { if (id == ModesScreen) screenTitle.SetKey("everlasting.ui.modes.screen"); else screenTitle.SetLocalizedText(s.Title ?? ""); }
            for (int i = tileParent.childCount - 1; i >= 0; i--)
            {
                GameObject child = tileParent.GetChild(i).gameObject;
                if (child.name.StartsWith("Item_ExtTile", StringComparison.Ordinal)) { child.SetActive(false); UnityEngine.Object.Destroy(child); }
            }
            // Pages: when the list is longer than the panel's own slots, the last slot is MORE (next page, wrapping).
            int pages = 1, shown = tiles.Count, first = 0;
            if (tiles.Count > perPage) { int per = Math.Max(1, perPage - 1); pages = (tiles.Count + per - 1) / per; page %= pages; first = page * per; shown = Math.Min(per, tiles.Count - first); }
            GameObject firstTile = null;
            for (int i = first; i < first + shown; i++) { GameObject go = MakeTile(tiles[i], i); if (firstTile == null) firstTile = go; }
            if (pages > 1)
            {
                Tile more = new Tile { Id = "more", Title = null, Subtitle = (page + 1) + " / " + pages, Pressed = delegate { page = (page + 1) % pages; ShowScreen(openScreen); } };
                MakeTile(more, -1);
            }
            GameObject mode = Field<GameObject>(solo, "_modeSelectContainer"), difficulty = Field<GameObject>(solo, "_difficultySelectContainer");
            if (mode.activeInHierarchy) AnimationUtils.PlayStandardOutAnimation(mode);
            if (difficulty.activeInHierarchy) AnimationUtils.PlayStandardOutAnimation(difficulty);
            screenRoot.transform.SetAsLastSibling();
            if (!screenRoot.activeSelf) AnimationUtils.PlayStandardInAnimation(screenRoot);
            if (firstTile != null && EventSystem.current != null && firstTile.GetComponent<PlayWinModeSelectItem>() != null)
                EventSystem.current.SetSelectedGameObject(firstTile.GetComponent<PlayWinModeSelectItem>().GetSelectable().gameObject);
            ScreensOpened++;
            if (BackCheck && !backChecked && solo != null) { backChecked = true; solo.StartCoroutine(RunBackCheck()); }
            else if (BackCheck && !nestedBackChecked && screenBack.Count > 0 && solo != null) { nestedBackChecked = true; solo.StartCoroutine(RunNestedBackCheck(id)); }
            Debug.Log("OFFLINE UI: screen " + id + " page " + (page + 1) + "/" + pages + ", " + shown + " of " + tiles.Count + " tiles");
        }

        private static GameObject MakeTile(Tile t, int index)
        {
            GameObject template = t.Style != null && tileTemplates.ContainsKey(t.Style) ? tileTemplates[t.Style] : tileTemplate;
            GameObject go = UnityEngine.Object.Instantiate(template, tileParent, false);
            go.name = "Item_ExtTile_" + (index < 0 ? "More" : index.ToString("00"));
            go.SetActive(true);
            PlayWinModeSelectItem item = go.GetComponent<PlayWinModeSelectItem>();
            string title = t.Title;
            Dress(go, item, t.Title == null ? "everlasting.ui.more.title" : null, null, title, string.IsNullOrEmpty(t.Locked) ? Short(t.Subtitle) : t.Locked, t.Image, "tile/" + openScreen + "/" + (t.Id ?? index.ToString()));
            if (!string.IsNullOrEmpty(t.Locked))
            {
                OfflineMods.SetText("everlasting.ui.locked." + go.GetInstanceID(), t.Locked);
                item.ToggleLockedStatus(true, "playModeSelect.locked.title", "everlasting.ui.locked." + go.GetInstanceID());
                // the difficulty tiles carry the game's lock overlay (Contents_Locked: lock icon and text) without wiring it
                Transform overlay = go.transform.Find("Contents_Locked");
                if (overlay != null && Field<GameObject>(item, "_lockedOverlay") == null)
                {
                    overlay.gameObject.SetActive(true);
                    Transform desc = overlay.Find("Lbl_Locked_Desc");
                    LocalizeTextMeshProUGUI lt = desc == null ? null : desc.GetComponent<LocalizeTextMeshProUGUI>();
                    if (lt != null) lt.SetLocalizedText(t.Locked);
                }
                Image bg = Field<Image>(item, "_bgImage");
                if (bg != null) bg.color = new Color(0.45f, 0.45f, 0.45f, 1f);
            }
            Tile tile = t;
            item.OnPressed = delegate
            {
                try { if (tile.Pressed != null) tile.Pressed(); }
                catch (Exception x) { Debug.LogWarning("OFFLINE UI: tile " + tile.Id + " failed: " + x); }
            };
            CancelEventTrigger cancel = go.GetComponent<CancelEventTrigger>() ?? go.AddComponent<CancelEventTrigger>();
            cancel.Handler = delegate(BaseEventData d) { d.Use(); if (solo != null) solo.OnBack(); };
            TilesShown++;
            return go;
        }

        private static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            int cut = s.IndexOfAny(new char[] { '.', ':', ';' });
            if (cut > 0 && cut < 60) s = s.Substring(0, cut);
            return s.Length > 60 ? s.Substring(0, 57).TrimEnd() + "..." : s;
        }

        public static bool OnBackPrefix(SoloLandingWin __instance, ref bool __result)
        {
            try
            {
                if (screenRoot != null && screenRoot.activeInHierarchy && screenBack.Count > 0)
                {
                    restoring = true;
                    try { ShowScreen(screenBack.Pop()); } finally { restoring = false; }
                    __result = true; return false;
                }
                if (screenRoot != null && screenRoot.activeInHierarchy) { openScreen = null; screenBack.Clear(); __instance.SetModeSelectActive(true, true); __result = true; return false; }
                GameObject difficulty = Field<GameObject>(__instance, "_difficultySelectContainer");
                if (difficultyForMode && openScreen != null && difficulty != null && difficulty.activeInHierarchy) { ShowScreen(openScreen); __result = true; return false; }
            }
            catch (Exception e) { Debug.LogWarning("OFFLINE UI: back failed: " + e.Message); }
            return true;
        }

        // Any of the landing's own panels replaces an open extension screen.
        public static void OtherPanelPostfix(SoloLandingWin __instance)
        {
            if (ownCall) return;
            difficultyForMode = false;
            if (screenRoot != null && screenRoot.activeSelf) screenRoot.SetActive(false);
        }

        public static void DifficultyPressedPrefix() { if (difficultyForMode) armed = true; }

        // MainMenu opens PlayWin for practice: from a mode (armed), on the return to the menu after a match (MainMenu's
        // own restore of the last PlayWin, which keeps the mode for a rematch), or for ordinary practice (clears it).
        public static void PracticeSelectedPrefix()
        {
            bool restore = !armed && CalledFrom("OnEnable_Next");
            Debug.Log("OFFLINE UI: practice deck picker opens (armed=" + armed + " restore=" + restore + " panelForMode=" + difficultyForMode + " pending=" + PendingMode
                + (PlayWinBackCheck ? " check" : "") + ")");
            if (!armed && !restore && PendingMode != null) { Debug.Log("OFFLINE UI: ordinary practice; game mode " + PendingMode + " cleared"); PendingMode = null; }
            // armed from the difficulty panel: the panel stays the mode's (PlayWin's Back shows it again, a second pick keeps
            // the mode, Back on it returns to the mode list); any other route is ordinary practice
            if (!armed) difficultyForMode = false;
            armed = false;
            if (PlayWinBackCheck && !playWinBackChecked && PendingMode != null && Pixelplacement.Singleton<WinManager>.Instance != null) { playWinBackChecked = true; Pixelplacement.Singleton<WinManager>.Instance.StartCoroutine(RunPlayWinBackCheck()); }   // the landing is hidden next; WinManager stays
        }

        private static bool CalledFrom(string method)
        {
            try
            {
                System.Diagnostics.StackFrame[] frames = new System.Diagnostics.StackTrace(false).GetFrames();
                for (int i = 0; frames != null && i < frames.Length && i < 10; i++)
                {
                    System.Reflection.MethodBase m = frames[i].GetMethod();
                    if (m != null && m.Name.Contains(method)) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        public static void PlayWinUpdatePostfix(PlayWin __instance)
        {
            try
            {
                OfflineModes.Mode m = OfflineModes.Find(PendingMode);
                if (m == null || __instance.GetPlayMode() != SettingsData.PlayMode.Practice) return;
                LocalizeTextMeshProUGUI text = Field<LocalizeTextMeshProUGUI>(__instance, "_modeText");
                if (text != null) text.SetLocalizedText(m.Name);
            }
            catch (Exception e) { Debug.LogWarning("OFFLINE UI: PlayWin title: " + e.Message); }
        }

        // ---- diagnostics: Back from an extension screen (hidden native diagnostic, -Menu modmenu) ------------------
        public static bool BackCheck, DifficultyBackCheck, PlayWinBackCheck; private static bool backChecked, difficultyBackChecked, playWinBackChecked;
        // PlayWin (deck picker) for a chosen-difficulty mode: its own back button, then the difficulty panel must be the mode's.
        private static System.Collections.IEnumerator RunPlayWinBackCheck()
        {
            yield return new WaitForSeconds(0.3f);   // before the menu script presses PLAY
            PlayWin win = UnityEngine.Object.FindObjectOfType<PlayWin>();
            Button back = win == null ? null : HarmonyLib.AccessTools.Field(typeof(PlayWin), "_backBtn").GetValue(win) as Button;
            if (back != null) back.onClick.Invoke();
            yield return new WaitForSeconds(2.5f);
            GameObject difficulty = solo == null ? null : Field<GameObject>(solo, "_difficultySelectContainer");
            Debug.Log("OFFLINE UI: DECKBACK pressed=" + (back != null) + " panel active=" + (difficulty != null && difficulty.activeInHierarchy) + " for mode=" + difficultyForMode + " pending=" + PendingMode);
            OfflineStoryDiagnostic.Capture(Path.Combine(OfflinePaths.Exports(), "native-ui-deckback.png"));
        }
        private static System.Collections.IEnumerator RunDifficultyBackCheck()
        {
            yield return new WaitForSeconds(1.5f);
            string dir = OfflinePaths.Exports();
            GameObject difficulty = Field<GameObject>(solo, "_difficultySelectContainer");
            bool shown = difficulty.activeInHierarchy, listHidden = screenRoot == null || !screenRoot.activeInHierarchy;
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-ui-difficulty.png"));
            bool handled = solo.OnBack();
            yield return new WaitForSeconds(1.2f);
            Debug.Log("OFFLINE UI: DIFFBACK panel shown=" + shown + " list hidden=" + listHidden + " back handled=" + handled + " list active=" + (screenRoot != null && screenRoot.activeInHierarchy) + " panel active=" + difficulty.activeInHierarchy);
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-ui-difficulty-back.png"));
        }
        private static bool nestedBackChecked;
        private static System.Collections.IEnumerator RunNestedBackCheck(string nested)
        {
            yield return new WaitForSeconds(1.5f);
            string dir = OfflinePaths.Exports();
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-ui-nested.png"));
            string parent = screenBack.Peek();
            bool handled = solo.OnBack();
            yield return new WaitForSeconds(1.2f);
            Debug.Log("OFFLINE UI: NESTEDBACK from " + nested + " handled=" + handled + " now " + openScreen + " (expected " + parent + ") ext-screen active=" + (screenRoot != null && screenRoot.activeInHierarchy));
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-ui-nested-back.png"));
        }

        private static System.Collections.IEnumerator RunBackCheck()
        {
            yield return new WaitForSeconds(1.5f);
            string dir = OfflinePaths.Exports();
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-ui-screen.png"));
            DumpHierarchy(solo.gameObject, Path.Combine(dir, "native-ui-screen-hierarchy.tsv"));
            bool handled = solo.OnBack();
            yield return new WaitForSeconds(1.2f);
            GameObject mode = Field<GameObject>(solo, "_modeSelectContainer");
            Debug.Log("OFFLINE UI: BACKCHECK handled=" + handled + " mode-select active=" + mode.activeInHierarchy + " ext-screen active=" + (screenRoot != null && screenRoot.activeInHierarchy));
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-ui-back.png"));
        }

        // ---- diagnostics: the window's hierarchy (names, active, rect, layout, text, sprite) ------------------------
        public static void DumpHierarchy(GameObject root, string file)
        {
            StringBuilder s = new StringBuilder("path\tactive\trect\tcomponents\ttext_or_sprite\n");
            Walk(s, root.transform, root.name);
            File.WriteAllText(file, s.ToString());
        }

        private static void Walk(StringBuilder s, Transform t, string path)
        {
            RectTransform r = t as RectTransform;
            List<string> comps = new List<string>();
            string extra = "";
            foreach (Component c in t.GetComponents<Component>())
            {
                if (c == null || c is Transform) continue;
                comps.Add(c.GetType().Name);
                TextMeshProUGUI tmp = c as TextMeshProUGUI;
                if (tmp != null) extra = tmp.text;
                Image img = c as Image;
                if (img != null && img.sprite != null && extra.Length == 0) extra = "sprite:" + img.sprite.name;
            }
            s.Append(path).Append('\t').Append(t.gameObject.activeSelf ? "1" : "0").Append('\t')
                .Append(r == null ? "" : r.rect.width.ToString("0") + "x" + r.rect.height.ToString("0") + "@" + r.anchoredPosition.x.ToString("0") + "," + r.anchoredPosition.y.ToString("0"))
                .Append('\t').Append(string.Join(",", comps.ToArray())).Append('\t').Append((extra ?? "").Replace('\n', ' ').Replace('\t', ' ')).Append('\n');
            for (int i = 0; i < t.childCount; i++) Walk(s, t.GetChild(i), path + "/" + t.GetChild(i).name);
        }
    }
}
