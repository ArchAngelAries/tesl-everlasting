using System;
using System.Collections.Generic;
using System.IO;
using FullSerializer;
using SparkleServices;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-20 native UI kit (NATIVE-UI-EXTENSIONS.md §5b), host feature "everlasting.ui": the game's own surfaces for
    // extension and mod content. Shared by engine extensions (EverlastingHost calls) and TESL Forge mods (data files).
    //   N2 titles: real TitleData in the configuration, listed, equipped and announced by the client like any title
    //      (profile Titles tab, PlayerTitleWin, the reward window "title earned"). Mods: <mod>/titles/titles.json.
    //   N3 stats rows: rows in the profile's General Stats tab (ProfileExtraGeneralStats lists every stats/fetch entry,
    //      named by loc key com.direwolfdigital.hydra.data.achievements.stats.<Name>Stat.Name).
    public static class OfflineNativeKit
    {
        // ---- N2 titles ---------------------------------------------------------------------------------------------
        public sealed class TitleDef
        {
            public string Key, Owner, Name, Description;
            public CardRarity Rarity = CardRarity.Common;
            public bool Hidden, Starting;   // Hidden: not listed while locked (client rule); Starting: owned by everyone
        }
        private static readonly Dictionary<string, TitleDef> titles = new Dictionary<string, TitleDef>();
        private static GameConfiguration injectedInto;

        public static string TitleNameKey(string key) { return "everlasting.title." + key + ".name"; }
        public static string TitleDescKey(string key) { return "everlasting.title." + key + ".desc"; }

        public static void RegisterTitle(TitleDef t)
        {
            if (t == null || string.IsNullOrEmpty(t.Key)) throw new ArgumentException("a title needs a key");
            if (t.Key.StartsWith("title_", StringComparison.Ordinal)) throw new ArgumentException("title keys starting with title_ belong to the game: " + t.Key);
            OfflineMods.SetText(TitleNameKey(t.Key), t.Name ?? t.Key);
            OfflineMods.SetText(TitleDescKey(t.Key), t.Description ?? "");
            lock (titles) titles[t.Key] = t;
            if (injectedInto != null) { InjectTitles(injectedInto); OfflineCosmetics.Publish(injectedInto); }   // registered after start-up (main thread): listed at once
        }

        public static bool IsKitTitle(string key) { lock (titles) return key != null && titles.ContainsKey(key); }
        public static bool IsStartingTitle(string key) { TitleDef t; lock (titles) return key != null && titles.TryGetValue(key, out t) && t.Starting; }
        public static List<TitleDef> Titles() { lock (titles) return new List<TitleDef>(titles.Values); }

        // Main thread, after the mods are applied and before OfflineCosmetics/OfflineTitles publish (they list config.Titles).
        public static int InjectTitles(GameConfiguration config)
        {
            if (config == null || config.Titles == null) return 0;
            injectedInto = config;
            int added = 0;
            foreach (TitleDef t in Titles())
            {
                TitleData data = config.Titles.Find(delegate(TitleData x) { return x != null && x.ResourceId.UniqueName == t.Key; });
                if (data == null) { data = new TitleData(); config.Titles.Add(data); added++; }
                data.ResourceId = new UniqueResourceId { Id = OfflineMods.StableId("title|" + t.Key), UniqueName = t.Key };
                data.Title = new LocalizedStringKey { RawKey = TitleNameKey(t.Key) };
                data.Description = new LocalizedStringKey { RawKey = TitleDescKey(t.Key) };
                data.Rarity = t.Rarity; data.Hidden = t.Hidden;
            }
            if (added > 0) Debug.Log("OFFLINE KIT: " + added + " extension/mod title(s) added");
            return added;
        }

        // announce: through the game's reward window ("title earned", owned when claimed); else owned at once.
        public static string GrantTitle(string key, bool announce)
        {
            if (!IsKitTitle(key)) return "unknown title " + key;
            if (!EverlastingHost.HasProfile) return "no player profile";
            EverlastingHost.Mutate(delegate(OfflinePlayerStateData d)
            {
                if (d.ownedTitles.Contains(key)) return;
                if (announce) OfflineTitles.Grant(d, key);
                else { d.ownedTitles.Add(key); OfflineTitles.AfterOwned(d, key); }
            });
            EverlastingHost.RefreshClient();
            return null;
        }

        public static bool OwnsTitle(string key)
        {
            OfflinePlayerStateData d = EverlastingHost.Snapshot();
            return d != null && (d.ownedTitles.Contains(key) || IsStartingTitle(key));
        }

        // <mod>/titles/titles.json {"format": 1, "titles": [{"id", "name", "description", "rarity", "hidden", "starting"}]}.
        // Key "mod.<mod>.title.<id>". Mod content grants them with the reward entry "title:<name>" (stories, modes, packs).
        public static void LoadModTitles(string modId, string dir, List<string> problems)
        {
            string file = Path.Combine(Path.Combine(dir, "titles"), "titles.json");
            if (!File.Exists(file)) return;
            fsData root = fsJsonParser.Parse(File.ReadAllText(file));
            if (!root.IsDictionary || !root.AsDictionary.ContainsKey("titles")) { problems.Add(modId + ": titles.json has no titles list"); return; }
            foreach (fsData e in root.AsDictionary["titles"].AsList)
            {
                Dictionary<string, fsData> d = e.AsDictionary;
                string id = S(d, "id", null), name = S(d, "name", null);
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) { problems.Add(modId + ": a title needs an id and a name"); continue; }
                CardRarity rarity = CardRarity.Common;
                string r = S(d, "rarity", "Common");
                try { rarity = (CardRarity)Enum.Parse(typeof(CardRarity), r, true); } catch (ArgumentException) { problems.Add(modId + ": title " + id + ": unknown rarity " + r); }
                RegisterTitle(new TitleDef { Key = "mod." + modId + ".title." + id, Owner = modId, Name = name, Description = S(d, "description", ""), Rarity = rarity,
                    Hidden = B(d, "hidden"), Starting = B(d, "starting") });
            }
        }

        // ---- N3 stats rows -----------------------------------------------------------------------------------------
        private sealed class StatsSource { public string Owner; public Func<Dictionary<string, int>> Values; }
        private static readonly List<StatsSource> stats = new List<StatsSource>();

        // The client's own name key for a stat category ("dragon_souls" -> ...stats.DragonSoulsStat.Name).
        public static string StatNameKey(string category)
        {
            string name = "";
            foreach (string part in category.Split('_')) if (part.Length > 0) name += char.ToUpper(part[0]) + part.Substring(1);
            return "com.direwolfdigital.hydra.data.achievements.stats." + name + "Stat.Name";
        }

        // values: category -> value, asked at each stats/fetch (any thread; keep it quick). names: category -> shown name.
        public static void RegisterStats(string owner, Func<Dictionary<string, int>> values, Dictionary<string, string> names)
        {
            if (values == null) throw new ArgumentException("stats need a value source");
            if (names != null) foreach (KeyValuePair<string, string> n in names) OfflineMods.SetText(StatNameKey(n.Key), n.Value);
            lock (stats) { stats.RemoveAll(delegate(StatsSource s) { return s.Owner == owner; }); stats.Add(new StatsSource { Owner = owner, Values = values }); }
        }
        public static void RemoveOwner(string owner)
        {
            lock (stats) stats.RemoveAll(delegate(StatsSource s) { return s.Owner == owner; });
            lock (titles) foreach (string k in new List<string>(titles.Keys)) if (titles[k].Owner == owner) titles.Remove(k);
        }

        // The rows the client gets: every source, first one wins on a repeated category (the client's dictionary would throw).
        public static List<Stats.FetchStatsResponse.StatsEntry> StatRows()
        {
            List<StatsSource> sources; lock (stats) sources = new List<StatsSource>(stats);
            List<Stats.FetchStatsResponse.StatsEntry> rows = new List<Stats.FetchStatsResponse.StatsEntry>();
            HashSet<string> seen = new HashSet<string>();
            foreach (StatsSource s in sources)
            {
                Dictionary<string, int> values = null;
                try { values = s.Values(); } catch (Exception e) { Debug.LogWarning("OFFLINE KIT: stats of " + s.Owner + " failed: " + e.Message); }
                if (values == null) continue;
                foreach (KeyValuePair<string, int> v in values)
                    if (!string.IsNullOrEmpty(v.Key) && seen.Add(v.Key)) rows.Add(new Stats.FetchStatsResponse.StatsEntry { category = v.Key, value = v.Value });
            }
            return rows;
        }

        public static void Install(OfflineLocalServices services) { if (services != null) services.Register("stats/fetch", StatsFetch); }

        private static string StatsFetch(string method, string path, string body)
        {
            Stats.FetchStatsResponse r = new Stats.FetchStatsResponse();
            r.resultCode = ResultCode.Ok;
            r.stats = StatRows();
            r.matchHistory = new List<Stats.MatchEntry>();
            return JsonUtility.ToJson(r);
        }

        // ---- diagnostics (-Menu kitprofile): the profile's Titles and General Stats tabs with kit content ---------------
        public static System.Collections.IEnumerator ProfileDiagnostic()
        {
            RegisterStats("everlasting-diagnostic", delegate { return new Dictionary<string, int> { { "dragon_souls", 7 }, { "towers_lit", 3 } }; },
                new Dictionary<string, string> { { "dragon_souls", "Dragon Souls" }, { "towers_lit", "Towers Lit" } });
            string dir = OfflinePaths.Exports();
            bool confirmed = false, answered = false;
            OfflineNativeKitWindows.AddButton(new OfflineNativeKitWindows.WindowButton { Id = "everlasting-diagnostic/legendary", Owner = "everlasting-diagnostic",
                Window = "PlayerProfileLandingWin", Template = "_rankedPlayBtn", Label = "Make Legendary", Visible = delegate { return true; }, HasOffset = true, Offset = new Vector2(-290f, 0f),
                Pressed = delegate { OfflineNativeKitWindows.Confirm("Make Legendary?", "Your level returns to 1. You keep your cards, titles and Dragon Souls.", "Make Legendary", "common.dialog.cancel",
                    delegate(bool yes) { confirmed = yes; answered = true; }); } });
            Pixelplacement.Singleton<MainMenuNavManager>.Instance.SetMajorNavigable(MainMenuNavData.Id.Profile, MainMenuNavData.Id.Profile_Overview, MainMenuNavData.SlideStyle.Normal);
            yield return new WaitForSeconds(25f);   // the profile's first-visit tips are dismissed by the menu script (CONTINUE / OK)
            PlayerProfileLandingWin landing = UnityEngine.Object.FindObjectOfType<PlayerProfileLandingWin>();
            if (landing != null) OfflineNativeUi.DumpHierarchy(landing.gameObject, Path.Combine(dir, "native-kit-landing-hierarchy.tsv"));
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-button.png"));
            GameObject btn = GameObject.Find("Btn_Ext_everlasting-diagnostic_legendary");
            Debug.Log("OFFLINE KIT: N1 button " + (btn != null && btn.activeInHierarchy ? "shown" : "missing"));
            if (btn != null) btn.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            yield return new WaitForSeconds(2.5f);
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-confirm.png"));
            UIPopupWindow popup = UnityEngine.Object.FindObjectOfType<UIPopupWindow>();
            Debug.Log("OFFLINE KIT: N5 popup " + (popup != null && popup.isActiveAndEnabled ? "shown" : "missing"));
            UnityEngine.UI.Button ok = popup == null ? null : HarmonyLib.AccessTools.Field(typeof(UIPopupWindow), "_buttonConfirm").GetValue(popup) as UnityEngine.UI.Button;
            if (ok != null) ok.onClick.Invoke();
            yield return new WaitForSeconds(1.5f);
            Debug.Log("OFFLINE KIT: N5 answered=" + answered + " confirmed=" + confirmed);
            Pixelplacement.Singleton<MainMenuNavManager>.Instance.SetMinorNavigable(MainMenuNavData.Id.Profile_Titles, MainMenuNavData.SlideStyle.Normal);
            yield return new WaitForSeconds(12f);
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-titles.png"));
            PlayerProfileTitles tab = UnityEngine.Object.FindObjectOfType<PlayerProfileTitles>();
            if (tab != null)
            {   // every listed title (in order), then the list scrolled to the first kit title
                RectTransform items = HarmonyLib.AccessTools.Field(typeof(PlayerProfileTitles), "_titleItemsContainer").GetValue(tab) as RectTransform;
                UnityEngine.UI.ScrollRect scroll = HarmonyLib.AccessTools.Field(typeof(PlayerProfileTitles), "_titleItemsScrollRect").GetValue(tab) as UnityEngine.UI.ScrollRect;
                System.Text.StringBuilder list = new System.Text.StringBuilder();
                int found = -1, n = items == null ? 0 : items.childCount;
                for (int i = 0; i < n; i++)
                {
                    string line = "";
                    foreach (TMPro.TextMeshProUGUI x in items.GetChild(i).GetComponentsInChildren<TMPro.TextMeshProUGUI>(true)) line += x.text.Replace("\n", " ") + " | ";
                    list.Append(i).Append("\t").Append(line).Append("\n");
                    if (found < 0 && (line.Contains("Thane of the Test Hold") || line.Contains("Test Dragonborn"))) found = i;
                }
                File.WriteAllText(Path.Combine(dir, "native-kit-titles-list.txt"), list.ToString());
                Debug.Log("OFFLINE KIT: N2 titles tab lists " + n + " items; kit title at " + found);
                if (scroll != null && found >= 0 && n > 1) { scroll.verticalNormalizedPosition = Mathf.Clamp01(1f - (float)found / (n - 1)); yield return new WaitForSeconds(1.5f); OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-titles-kit.png")); }
            }
            Pixelplacement.Singleton<MainMenuNavManager>.Instance.SetMinorNavigable(MainMenuNavData.Id.Profile_Stats, MainMenuNavData.SlideStyle.Normal);
            yield return new WaitForSeconds(12f);
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-stats.png"));
            System.Text.StringBuilder t = new System.Text.StringBuilder();
            foreach (TMPro.TextMeshProUGUI x in UnityEngine.Object.FindObjectsOfType<TMPro.TextMeshProUGUI>()) if (x.isActiveAndEnabled && !string.IsNullOrEmpty(x.text)) t.Append(x.text.Replace('\n', ' ')).Append('\n');
            File.WriteAllText(Path.Combine(dir, "native-kit-stats-texts.txt"), t.ToString());
            Debug.Log("OFFLINE KIT: profile diagnostic captured (titles, stats)");
        }

        private static string S(Dictionary<string, fsData> d, string k, string def) { return d != null && d.ContainsKey(k) && d[k].IsString ? d[k].AsString : def; }
        private static bool B(Dictionary<string, fsData> d, string k) { return d != null && d.ContainsKey(k) && d[k].IsBool && d[k].AsBool; }
        // ---- diagnostics (-Menu setfilter, FRG-9): the collection's set filter with mod set icons ---------------------------
        public static System.Collections.IEnumerator SetFilterDiagnostic()
        {
            string dir = OfflinePaths.Exports();
            System.Text.StringBuilder sets = new System.Text.StringBuilder();
            foreach (CardSet set in GameManager.Instance.Config.CardCollection)
                sets.Append(set.Name).Append('\t').Append(set.DisplayIcon).Append('\t').Append(set.Cards.Count).Append('\n');
            File.WriteAllText(Path.Combine(dir, "native-kit-sets.tsv"), sets.ToString());
            // the menu script presses the main menu's own COLLECTION button (and dismisses first-visit tips)
            CollectionFilterCardSet filter = null;
            for (int i = 0; i < 90 && (filter == null || !filter.isActiveAndEnabled); i++) { yield return new WaitForSeconds(1f); filter = UnityEngine.Object.FindObjectOfType<CollectionFilterCardSet>(); }
            yield return new WaitForSeconds(6f);
            Debug.Log("OFFLINE KIT: FRG-9 set filter " + (filter != null && filter.isActiveAndEnabled ? "shown" : "missing"));
            if (filter == null) yield break;
            filter.CardSetDropdown.ToggleListVisibility(true);
            yield return new WaitForSeconds(2f);
            OfflineNativeUi.DumpHierarchy(filter.gameObject, Path.Combine(dir, "native-kit-setfilter-hierarchy.tsv"));
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-setfilter.png"));
            System.Text.StringBuilder icons = new System.Text.StringBuilder();
            foreach (Transform b in filter.AllSetsButton.transform.parent)
            {
                Transform t = b.Find("Icon_Set_All");
                UnityEngine.UI.Image img = t == null ? null : t.GetComponent<UnityEngine.UI.Image>();
                Sprite sp = img == null ? null : img.sprite;
                icons.Append(b.name).Append('\t').Append(sp == null ? "(none)" : sp.name + " " + sp.rect.width + "x" + sp.rect.height)
                    .Append('\t').Append(img == null ? "" : ((RectTransform)img.transform).rect.size.ToString()).Append('\n');
            }
            File.WriteAllText(Path.Combine(dir, "native-kit-setfilter-icons.tsv"), icons.ToString());
            UnityEngine.UI.Toggle mod = null;
            foreach (Transform b in filter.AllSetsButton.transform.parent) if (b.name == "Mod_ui-test-set") mod = b.GetComponent<UnityEngine.UI.Toggle>();
            if (mod != null) { mod.isOn = true; yield return new WaitForSeconds(2.5f); OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-setfilter-selected.png")); }
            Debug.Log("OFFLINE KIT: FRG-9 icons listed; mod set picked=" + (mod != null));
        }
    }
}
