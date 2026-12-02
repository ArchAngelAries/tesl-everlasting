using System;
using System.Collections.Generic;
using System.IO;
using SPTESL;

namespace OfflineEngine
{
    // ENG-20 (OfflineNativeUi): menu entries and screens from mods and extensions, the built-in GAME MODES entry and the
    // session-scoped mode pick. The rendered menus are checked by the hidden native diagnostic (-Menu modmenu).
    public static class NativeUiTests
    {
        public static void Run(GameConfiguration config, Action<string, Action> test, string output)
        {
            test("native-ui-host-feature-builtin-modes-entry-and-screen", delegate {
                OfflineNativeUi.EnsureBuiltIns();
                Require(Array.IndexOf(EverlastingHost.HostFeatures, "everlasting.ui") >= 0, "everlasting.ui is not a host feature.");
                Require(EverlastingHost.Extensions.Exists(delegate(EverlastingHost.Registered r) { return r.Active && r.Manifest.Id == "everlasting.ui"; }), "everlasting.ui is not listed as active.");
                Require(OfflineModes.Find("sample-skyrim/skyrim-brawl") != null, "The fixture mode is not loaded.");
                Require(OfflineNativeUi.EntriesFor(OfflineNativeUi.PlaceSolo).Exists(delegate(OfflineNativeUi.Entry e) { return e.Id == OfflineNativeUi.ModesEntry; }),
                    "GAME MODES entry missing while a mode is installed.");
                List<OfflineNativeUi.Tile> tiles = OfflineNativeUi.FindScreen(OfflineNativeUi.ModesScreen).Tiles();
                Require(tiles.Count == OfflineModes.Modes.Count && tiles.Exists(delegate(OfflineNativeUi.Tile t) { return t.Title == "Skyrim Brawl" && t.Pressed != null; }),
                    "Modes screen tiles do not match the installed modes.");
                List<OfflineModes.Mode> saved = new List<OfflineModes.Mode>(OfflineModes.Modes);
                try
                {
                    OfflineModes.Modes.Clear();
                    Require(!OfflineNativeUi.EntriesFor(OfflineNativeUi.PlaceSolo).Exists(delegate(OfflineNativeUi.Entry e) { return e.Id == OfflineNativeUi.ModesEntry; }),
                        "GAME MODES entry shown with no modes installed (the menu must stay original).");
                }
                finally { OfflineModes.Modes.Clear(); OfflineModes.Modes.AddRange(saved); }
            });
            test("native-ui-mod-menus-json-entries-screens-and-problems", delegate {
                string dir = Path.Combine(output, "native-ui-test-mod");
                Directory.CreateDirectory(Path.Combine(dir, "ui"));
                File.WriteAllText(Path.Combine(Path.Combine(dir, "ui"), "menus.json"),
                    "{\"format\": 1, \"entries\": [{\"id\": \"challenges\", \"title\": \"CHALLENGES\", \"subtitle\": \"Hand-made fights\", \"screen\": \"list\", \"order\": 5},"
                    + " {\"id\": \"nowhere\", \"place\": \"profile.nowhere\", \"action\": \"modes\"}, {\"id\": \"odd\", \"action\": \"launch:x\"}],"
                    + " \"screens\": [{\"id\": \"list\", \"title\": \"CHALLENGES\", \"tiles\": [{\"title\": \"Brawl\", \"action\": \"mode:sample-skyrim/skyrim-brawl\"},"
                    + " {\"title\": \"All modes\", \"action\": \"modes\"}, {\"title\": \"Soon\", \"locked\": \"Next week\", \"action\": \"modes\"}]}]}");
                List<string> problems = new List<string>();
                try
                {
                    OfflineNativeUi.Load("ui-test", dir, problems);
                    Require(problems.Count == 2 && problems.Exists(delegate(string p) { return p.Contains("profile.nowhere"); }) && problems.Exists(delegate(string p) { return p.Contains("launch:x"); }),
                        "Expected 2 problems (unknown place, unknown action), got: " + string.Join(" | ", problems.ToArray()));
                    OfflineNativeUi.Entry entry = OfflineNativeUi.EntriesFor(OfflineNativeUi.PlaceSolo).Find(delegate(OfflineNativeUi.Entry e) { return e.Id == "ui-test/challenges"; });
                    Require(entry != null && entry.Title == "CHALLENGES" && entry.Action == "screen:list" && entry.Pressed != null, "Mod entry not registered as written.");
                    OfflineNativeUi.Screen screen = OfflineNativeUi.FindScreen("ui-test/list");
                    Require(screen != null && screen.Tiles().Count == 3 && screen.Tiles()[2].Locked == "Next week", "Mod screen not registered as written.");
                    // order: the built-in GAME MODES (0) before the mod entry (5)
                    List<OfflineNativeUi.Entry> order = OfflineNativeUi.EntriesFor(OfflineNativeUi.PlaceSolo);
                    Require(order.FindIndex(delegate(OfflineNativeUi.Entry e) { return e.Id == OfflineNativeUi.ModesEntry; }) < order.FindIndex(delegate(OfflineNativeUi.Entry e) { return e.Id == "ui-test/challenges"; }),
                        "Entries not ordered by their order field.");
                    bool threw = false;
                    try { OfflineNativeUi.AddEntry(new OfflineNativeUi.Entry { Id = "x/y", Place = "collection.nowhere" }); } catch (ArgumentException) { threw = true; }
                    Require(threw, "An entry for an unknown place was accepted.");
                    OfflineNativeUi.AddEntry(new OfflineNativeUi.Entry { Id = "ui-test/broken", Owner = "ui-test", Visible = delegate { throw new InvalidOperationException("boom"); } });
                    Require(!OfflineNativeUi.EntriesFor(OfflineNativeUi.PlaceSolo).Exists(delegate(OfflineNativeUi.Entry e) { return e.Id == "ui-test/broken"; }), "A failing Visible check showed its entry.");
                }
                finally { OfflineNativeUi.RemoveOwner("ui-test"); Directory.Delete(dir, true); }
                Require(OfflineNativeUi.FindScreen("ui-test/list") == null, "RemoveOwner left a screen.");
            });
            test("native-ui-extension-api-and-session-mode-pick", delegate {
                EverlastingHost.AddMenuEntry("ui-ext-test", "progress", OfflineNativeUi.PlaceSolo, "PROGRESS", "Your tracks", null, 9, null, delegate { });
                EverlastingHost.AddMenuScreen("ui-ext-test", "tracks", "PROGRESS", delegate { return new List<EverlastingHost.MenuTile> { new EverlastingHost.MenuTile { Id = "t1", Title = "Levels" } }; });
                try
                {
                    Require(OfflineNativeUi.EntriesFor(OfflineNativeUi.PlaceSolo).Exists(delegate(OfflineNativeUi.Entry e) { return e.Id == "ui-ext-test/progress" && e.Owner == "ui-ext-test"; }), "Extension entry missing.");
                    Require(OfflineNativeUi.FindScreen("ui-ext-test/tracks").Tiles()[0].Title == "Levels", "Extension screen tiles not converted.");
                    Require(Array.IndexOf(EverlastingHost.MenuPlaces(), "play.solo") >= 0, "MenuPlaces lacks play.solo.");
                }
                finally { OfflineNativeUi.RemoveOwner("ui-ext-test"); }
                string before = OfflineNativeUi.PendingMode;
                try
                {
                    OfflineNativeUi.PendingMode = "sample-skyrim/skyrim-brawl";
                    Require(OfflineModes.Selected != null && OfflineModes.Selected.Key == "sample-skyrim/skyrim-brawl", "The picked mode is not the selected one.");
                    OfflineNativeUi.PracticeSelectedPrefix();   // ordinary practice (not armed, not MainMenu's restore): the pick is dropped
                    Require(OfflineNativeUi.PendingMode == null, "Ordinary practice kept the picked mode.");
                    Require(OfflineModes.Selected == OfflineModes.Find(OfflineGraphics.Settings.mode), "Without a pick the F10 choice is not the fallback.");
                }
                finally { OfflineNativeUi.PendingMode = before; }
            });
        }

        public static void RunKit(GameConfiguration config, Action<string, Action> test, string output)
        {
            test("native-kit-n2-extension-and-mod-titles", delegate {
                const string key = "myextension.title.test-dragonborn", start = "myextension.title.test-starting";
                string dir = Path.Combine(output, "native-kit-test-mod");
                Directory.CreateDirectory(Path.Combine(dir, "titles"));
                File.WriteAllText(Path.Combine(Path.Combine(dir, "titles"), "titles.json"),
                    "{\"format\": 1, \"titles\": [{\"id\": \"wanderer\", \"name\": \"the Wanderer\", \"description\": \"Win 500 games.\", \"rarity\": \"Epic\"}, {\"id\": \"bad\"}]}");
                try
                {
                    OfflineNativeKit.RegisterTitle(new OfflineNativeKit.TitleDef { Key = key, Owner = "kit-test", Name = "the Test Dragonborn", Description = "Win 500 games.", Rarity = CardRarity.Legendary });
                    OfflineNativeKit.RegisterTitle(new OfflineNativeKit.TitleDef { Key = start, Owner = "kit-test", Name = "the Test Starter", Starting = true });
                    List<string> problems = new List<string>();
                    OfflineNativeKit.LoadModTitles("kit-test-mod", dir, problems);
                    Require(problems.Count == 1 && problems[0].Contains("id and a name"), "Mod title problems: " + string.Join(" | ", problems.ToArray()));
                    bool threw = false;
                    try { OfflineNativeKit.RegisterTitle(new OfflineNativeKit.TitleDef { Key = "title_the_hero", Name = "x" }); } catch (ArgumentException) { threw = true; }
                    Require(threw, "An extension could take a game title key.");
                    OfflineNativeKit.InjectTitles(config);
                    TitleData data = config.Titles.Find(delegate(TitleData x) { return x != null && x.ResourceId.UniqueName == key; });
                    Require(data != null && data.Rarity == CardRarity.Legendary && OfflineMods.Text(data.Title.RawKey) == "the Test Dragonborn" && data.ResourceId.Id != 0,
                        "Extension title not in the configuration as written.");
                    Require(config.Titles.Exists(delegate(TitleData x) { return x != null && x.ResourceId.UniqueName == "mod.kit-test-mod.title.wanderer" && x.Rarity == CardRarity.Epic; }),
                        "Mod title not in the configuration.");
                    OfflineNativeKit.InjectTitles(config);
                    Require(config.Titles.FindAll(delegate(TitleData x) { return x != null && x.ResourceId.UniqueName == key; }).Count == 1, "Injecting twice duplicated a title.");
                    OfflineCosmetics.Publish(config); OfflineTitles.Publish(config, null);
                    Require(OfflineTitles.Kind(key) == "extension", "The title text was parsed as a game condition: " + OfflineTitles.Kind(key));
                    Require(OfflineCosmetics.TitleKey("the Wanderer") == "mod.kit-test-mod.title.wanderer", "Mod reward entries title:<name> cannot find the mod title.");
                    using (EverlastingHost.UseTestProfile())
                    {
                        OfflinePlayerStateData d = EverlastingHost.Snapshot();
                        SparkleServices.GenericInventory.CategoryData cat = OfflineCosmetics.Categories(d).Find(delegate(SparkleServices.GenericInventory.CategoryData c) { return c.category == "title"; });
                        Require(cat.locked.Contains(key) && cat.available.Contains(start), "Title tab lists: locked " + cat.locked.Contains(key) + ", starting available " + cat.available.Contains(start));
                        Require(OfflineNativeKit.GrantTitle("nope", false) != null, "Granting an unknown title succeeded.");
                        Require(OfflineNativeKit.GrantTitle(key, true) == null, "GrantTitle failed.");
                        d = EverlastingHost.Snapshot();
                        Require(d.pendingTitleRewards.Contains(key) && d.rewards.Exists(delegate(SparkleServices.Rewards.RewardDescription r) { return r.rewardPasses[0].bundleKey == OfflineTitles.TitleBundlePrefix + key; }),
                            "An announced title has no reward window.");
                        Require(OfflineNativeKit.GrantTitle(start, false) == null && OfflineNativeKit.OwnsTitle(start), "Silent grant failed.");
                        OfflineNativeKit.GrantTitle("mod.kit-test-mod.title.wanderer", false);
                        d = EverlastingHost.Snapshot();
                        Require(d.ownedTitles.Contains("mod.kit-test-mod.title.wanderer") && OfflineCosmetics.CanSelect(d, "title", "mod.kit-test-mod.title.wanderer"), "Granted mod title not selectable.");
                        // the mod is removed while its title is worn: the profile reports no title (vanilla), nothing else changes
                        EverlastingHost.Mutate(delegate(OfflinePlayerStateData x) { x.SetSelected("title", "mod.kit-test-mod.title.wanderer"); });
                        config.Titles.RemoveAll(delegate(TitleData x) { return x != null && x.ResourceId.UniqueName.StartsWith("mod.kit-test-mod.", StringComparison.Ordinal); });
                        OfflineNativeKit.RemoveOwner("kit-test-mod");
                        OfflineCosmetics.Publish(config);
                        d = EverlastingHost.Snapshot();
                        SparkleServices.GenericInventory.CategoryData after = OfflineCosmetics.Categories(d).Find(delegate(SparkleServices.GenericInventory.CategoryData c) { return c.category == "title"; });
                        Require(after.selected == "" && !after.available.Contains("mod.kit-test-mod.title.wanderer") && !after.locked.Contains("mod.kit-test-mod.title.wanderer"),
                            "A removed mod's worn title still reaches the client: selected '" + after.selected + "'.");
                        // registered after start-up: listed at once
                        OfflineNativeKit.RegisterTitle(new OfflineNativeKit.TitleDef { Key = "myextension.title.test-late", Owner = "kit-test", Name = "the Test Latecomer" });
                        Require(OfflineCosmetics.TitleKey("the Test Latecomer") == "myextension.title.test-late"
                            && OfflineCosmetics.Categories(d).Find(delegate(SparkleServices.GenericInventory.CategoryData c) { return c.category == "title"; }).locked.Contains("myextension.title.test-late"),
                            "A title registered after start-up is not listed.");
                    }
                }
                finally
                {
                    config.Titles.RemoveAll(delegate(TitleData x) { return x != null && (x.ResourceId.UniqueName == key || x.ResourceId.UniqueName == start || x.ResourceId.UniqueName == "myextension.title.test-late" || x.ResourceId.UniqueName.StartsWith("mod.kit-test-mod.", StringComparison.Ordinal)); });
                    OfflineNativeKit.RemoveOwner("kit-test"); OfflineNativeKit.RemoveOwner("kit-test-mod");
                    OfflineCosmetics.Publish(config); OfflineTitles.Publish(config, null);
                    Directory.Delete(dir, true);
                }
            });
            test("native-kit-n1-window-button-checks", delegate {
                bool a = false, b = false;
                try { EverlastingHost.AddWindowButton("kit-test-w", "x", "NoSuchWin", "_rankedPlayBtn", "X", null, null); } catch (ArgumentException) { a = true; }
                try { EverlastingHost.AddWindowButton("kit-test-w", "x", "PlayerProfileLandingWin", "_noSuchBtn", "X", null, null); } catch (ArgumentException) { b = true; }
                Require(a && b, "A button for an unknown window or button field was accepted.");
                try { EverlastingHost.AddWindowButton("kit-test-w", "ok", "PlayerProfileLandingWin", "_rankedPlayBtn", "Make Legendary", delegate { return true; }, delegate { }); }
                finally { OfflineNativeKitWindows.RemoveOwner("kit-test-w"); }
            });
            test("native-kit-n6-choice-checks", delegate {
                List<OfflineNativeKitChoice.ChoiceItem> one = new List<OfflineNativeKitChoice.ChoiceItem> { new OfflineNativeKitChoice.ChoiceItem { Name = "A" } };
                List<OfflineNativeKitChoice.ChoiceItem> four = new List<OfflineNativeKitChoice.ChoiceItem>();
                for (int i = 0; i < 4; i++) four.Add(new OfflineNativeKitChoice.ChoiceItem { Name = "N" + i });
                Require(OfflineNativeKitChoice.Validate("kit-test", "c", one) == null, "A one-item choice was refused.");
                Require(OfflineNativeKitChoice.Validate("kit-test", "c", new List<OfflineNativeKitChoice.ChoiceItem>()) != null
                    && OfflineNativeKitChoice.Validate("kit-test", "c", four) != null
                    && OfflineNativeKitChoice.Validate("kit-test", "c", new List<OfflineNativeKitChoice.ChoiceItem> { new OfflineNativeKitChoice.ChoiceItem() }) != null
                    && OfflineNativeKitChoice.Validate("", "c", one) != null, "An empty, four-item, nameless or ownerless choice was accepted.");
                HashSet<int> hashes = new HashSet<int>();
                for (int i = 0; i < OfflineNativeKitChoice.MaxChoices; i++) hashes.Add(OfflineNativeKitChoice.HashFor("kit-test", "c", i));
                Require(hashes.Count == OfflineNativeKitChoice.MaxChoices && !hashes.Contains(0), "Choice items share a client id.");
                Require(!config.Quests.Exists(delegate(Quest q) { return q != null && hashes.Contains(q.ResourceId.Id); }), "A choice item id is an installed quest's.");
                Require(!config.Quests.Exists(delegate(Quest q) { return q != null && q.ResourceId.UniqueName != null && q.ResourceId.UniqueName.StartsWith("everlasting.choice.", StringComparison.Ordinal); }),
                    "A choice's temporary quest is left in the configuration.");
            });
            test("native-kit-n4-settings-checks", delegate {
                Func<float> get = delegate { return 0f; }; Action<float> set = delegate(float v) { };
                Require(EverlastingHost.AddSetting("kit-test-s", "a", "preferences", "Hardcore Runs", "toggle", null, get, set) == null
                    && EverlastingHost.AddSetting("kit-test-s", "b", "audio", "Narrator Volume", "slider", null, get, set) == null
                    && EverlastingHost.AddSetting("kit-test-s", "c", "video", "Style", "choice", new[] { "A", "B" }, get, set) == null, "A valid setting was refused.");
                Require(EverlastingHost.AddSetting("kit-test-s", "d", "cheats", "X", "toggle", null, get, set) != null
                    && EverlastingHost.AddSetting("kit-test-s", "d", "audio", "X", "knob", null, get, set) != null
                    && EverlastingHost.AddSetting("kit-test-s", "d", "audio", "X", "choice", new[] { "only" }, get, set) != null
                    && EverlastingHost.AddSetting("kit-test-s", "d", "audio", "X", "toggle", null, null, set) != null, "An unknown tab or kind, a one-option choice or a setting without Get was accepted.");
                OfflineNativeKitSettings.RemoveOwner("kit-test-s");
                foreach (string f in new[] { "_subtitlesToggle", "_musicSlider", "_qualityDropdown", "_tabPanels", "_tabPanelBottomSelectable" })
                    Require(HarmonyLib.AccessTools.Field(typeof(SettingsWin), f) != null, "SettingsWin has no " + f + " (row templates).");
                Require(HarmonyLib.AccessTools.Method(typeof(SettingsWin), "UpdateUi") != null && HarmonyLib.AccessTools.Field(typeof(QuestChooseWin), "MaxChoiceCount_") != null, "Kit hook targets missing.");
            });
            test("frg9-mod-set-icons", delegate {
                // a mod set always has a set filter icon: its own (set_icon / art/set-icon.png) or the default badge
                foreach (CardSet set in config.CardCollection)
                    if (set != null && set.Name != null && set.Name.StartsWith("Mod_", StringComparison.Ordinal))
                        Require(set.DisplayIcon == OfflineMods.DefaultSetIcon || OfflineMods.HasArt(set.DisplayIcon), "Mod set " + set.Name + " has no set icon: '" + set.DisplayIcon + "'.");
                UnityEngine.Sprite badge = OfflineMods.DefaultSetIconSprite();
                Require(badge != null && badge.rect.width == 128 && badge.texture.GetPixel(64, 64).a > 0.9f && badge.texture.GetPixel(2, 2).a < 0.05f, "The default set badge is not drawn.");
                AssetBundles.AssetBundleLoadAssetOperation op = null;
                Require(!OfflineMods.LoadAssetPrefix(OfflineMods.DefaultSetIcon, typeof(UnityEngine.Sprite), ref op) && op != null && op.GetAsset<UnityEngine.Sprite>() == badge, "The default set badge is not served as a sprite.");
            });
            test("native-kit-n3-stats-rows", delegate {
                try
                {
                    OfflineNativeKit.RegisterStats("kit-test-a", delegate { return new Dictionary<string, int> { { "dragon_souls", 7 }, { "kalpa", 2 } }; },
                        new Dictionary<string, string> { { "dragon_souls", "Dragon Souls" }, { "kalpa", "Kalpas Seen" } });
                    OfflineNativeKit.RegisterStats("kit-test-b", delegate { return new Dictionary<string, int> { { "kalpa", 99 }, { "towers_lit", 3 } }; }, null);
                    OfflineNativeKit.RegisterStats("kit-test-c", delegate { throw new InvalidOperationException("boom"); }, null);
                    Require(OfflineNativeKit.StatNameKey("dragon_souls") == "com.direwolfdigital.hydra.data.achievements.stats.DragonSoulsStat.Name", "Stat name key differs from the client's.");
                    Require(OfflineMods.Text(OfflineNativeKit.StatNameKey("kalpa")) == "Kalpas Seen", "Stat name text not served.");
                    List<SparkleServices.Stats.FetchStatsResponse.StatsEntry> rows = OfflineNativeKit.StatRows();
                    Dictionary<string, int> got = new Dictionary<string, int>();
                    foreach (SparkleServices.Stats.FetchStatsResponse.StatsEntry r in rows) { Require(!got.ContainsKey(r.category), "Repeated stat " + r.category + " (the client would throw)."); got[r.category] = r.value; }
                    Require(got.Count >= 3 && got["dragon_souls"] == 7 && got["kalpa"] == 2 && got["towers_lit"] == 3, "Stats rows wrong.");
                    string json = UnityEngine.JsonUtility.ToJson(new SparkleServices.Stats.FetchStatsResponse { stats = rows, matchHistory = new List<SparkleServices.Stats.MatchEntry>() });
                    Require(json.Contains("\"dragon_souls\"") && json.Contains("\"value\":7"), "Stats response does not serialize: " + json);
                }
                finally { OfflineNativeKit.RemoveOwner("kit-test-a"); OfflineNativeKit.RemoveOwner("kit-test-b"); OfflineNativeKit.RemoveOwner("kit-test-c"); }
            });
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
