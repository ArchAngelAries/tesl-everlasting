using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // Native first-run flow (explicit flag --tesl-offline-native): the original boot,
    // InitializationState, menus and story run unmodified against OfflineLocalServices.
    // Only these are changed: config points at the loopback services; auth uses the
    // original developer path (AuthType.Dev) with the local player's name/identity;
    // Steam, analytics uploads, PubSub sockets and remote bundle downloads stay off; any
    // non-loopback HTTP fails closed.
    public static class OfflineNativeFlow
    {
        public const string Flag = "--tesl-offline-native";
        public const string DiagnosticFlag = "--tesl-offline-native-diagnostic";
        public static bool Active { get; private set; }
        public static OfflineLocalProfile Profile { get; private set; }
        private static string exportDirectory;

        public const string SeedFlag = "--tesl-offline-native-seed=";
        // Diagnostic driver: are this story event's required outcomes (or its alternative ones) fulfilled, by the client's own
        // CampaignService logic?
        private static bool DialogueEventOpen(int campaignId, SPTESL.ChapterEvent e)
        {
            Type logic = typeof(CampaignService).GetNestedType("CampaignLogic", System.Reflection.BindingFlags.NonPublic);
            System.Reflection.MethodInfo check = logic == null ? null : logic.GetMethod("AreAllOutcomeRequirementsFulfilled", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            object user = CampaignService.GetUserCampaignData(campaignId);
            if (check == null || user == null) return false;
            if ((bool)check.Invoke(null, new object[] { e.RequiredOutcomes, false, user, null })) return true;
            return e.AltRequiredOutcomes != null && e.AltRequiredOutcomes.Count > 0 && (bool)check.Invoke(null, new object[] { e.AltRequiredOutcomes, false, user, null });
        }
        private static string seed;

        private static string Seed()
        {
            foreach (string arg in Environment.GetCommandLineArgs())
                if (arg.StartsWith(SeedFlag, StringComparison.Ordinal))
                {
                    string name = arg.Substring(SeedFlag.Length);
                    foreach (char c in name) if (!char.IsLetterOrDigit(c) && c != '-') throw new ArgumentException("Seed must be a fixture name.");
                    return name;
                }
            return null;
        }

        // Offline by flag, by the saved choice (launch.json) or because TESL-Reborn is absent (OfflineLaunchMode).
        public static bool Requested { get { return OfflineLaunchMode.WantsOffline(); } }

        private static Harmony nativeHarmony;
        private static MonoBehaviour nativeHost;

        public static void Install(Harmony harmony, MonoBehaviour host)
        {
            nativeHarmony = harmony; nativeHost = host;
            Active = true;
            // Guard first: any failure below must never fall back to the online boot.
            harmony.Patch(AccessTools.Method(typeof(BestHTTP.HTTPManager), "SendRequest", new Type[] { typeof(BestHTTP.HTTPRequest) }),
                new HarmonyMethod(typeof(OfflineNativeFlow), "LoopbackOnly"), null, null, null, null);
            string root = Path.GetDirectoryName(Application.dataPath);
            exportDirectory = OfflinePaths.Exports();
            OfflinePackService.StoreArtDirectory = Path.GetFullPath(OfflinePaths.Data("store-art"));
            Directory.CreateDirectory(exportDirectory);
            Profile = OfflineLocalProfile.Open(root);
            bool diagnostic = Array.IndexOf(Environment.GetCommandLineArgs(), DiagnosticFlag) >= 0;
            // Diagnostics always start from a fresh, throwaway first-run player; card previews (TESL Forge) use their own folder.
            string renderFolder = OfflineCardRender.Folder();
            string statePath = renderFolder != null ? Path.Combine(renderFolder, "render-player-state.json")
                : diagnostic ? Path.Combine(exportDirectory, "native-diagnostic-player-state.json")
                : Path.Combine(Path.GetDirectoryName(Profile.StoragePath), "player-state.json");
            if (renderFolder != null) { Directory.CreateDirectory(renderFolder); if (File.Exists(statePath)) File.Delete(statePath); host.StartCoroutine(OfflineCardRender.Run(renderFolder)); }
            if (diagnostic && File.Exists(statePath)) File.Delete(statePath);
            // Optional diagnostic seed: a saved player state from offline-engine/fixtures (name only).
            seed = Seed();
            SelectMenuScript();
            string seedFile = seed == null ? null : Path.Combine(Path.Combine(OfflinePaths.EngineRoot(), "fixtures"), seed + ".json");   // development only
            if (diagnostic && seedFile != null && File.Exists(seedFile)) File.Copy(seedFile, statePath);
            OfflinePlayerState state = new OfflinePlayerState(statePath);
            modState = state;
            OfflineLocalServices.Start(exportDirectory, Profile, state);
            // Diagnostics and card previews are throwaway players: their extension data (daily calendars ...) too.
            if (diagnostic || renderFolder != null)
            {
                string extRoot = Path.Combine(Path.GetDirectoryName(statePath), diagnostic ? "native-diagnostic-user-data" : "render-user-data");
                if (Directory.Exists(extRoot)) Directory.Delete(extRoot, true);
                EverlastingHost.SetDataRoot(extRoot);
            }
            EverlastingHost.SetState(state);
            EverlastingHost.ApplyRoutes(OfflineLocalServices.Instance);
            OfflineCampaignService.Register(OfflineLocalServices.Instance, state);
            OfflineRewardsService.Register(OfflineLocalServices.Instance, state);
            OfflineInventoryService.Register(OfflineLocalServices.Instance, state);
            OfflinePackService.Register(OfflineLocalServices.Instance, state);
            OfflineArenaService.Register(OfflineLocalServices.Instance, state);
            OfflineQuestService.Register(OfflineLocalServices.Instance, state);
            OfflineNativeKit.Install(OfflineLocalServices.Instance);   // ENG-20 N3: stats/fetch rows
            OfflineRankedService.Register(OfflineLocalServices.Instance, state);
            OfflineNativeMatch.Register(OfflineLocalServices.Instance, state, exportDirectory, harmony, host);
            Prefix(harmony, typeof(FetchConfig), "StartProcess", "UseLocalConfig", Priority.Last);
            Postfix(harmony, typeof(ServicesManager), "Start", "UseDevAuth");
            Prefix(harmony, typeof(PubSub), "Update", "Skip", Priority.Normal);
            Prefix(harmony, typeof(SparkleServices.Analytics), "CheckForSends", "Skip", Priority.Normal);
            Prefix(harmony, typeof(Steam), "ConnectToSteam", "FalseResult", Priority.Normal);
            Prefix(harmony, typeof(AssetCatalog), "PlatformDownloadsBundles", "FalseResult", Priority.Normal);
            Prefix(harmony, typeof(PlatformUtils), "PlatformDownloadsBundles", "FalseResult", Priority.Normal);
            Prefix(harmony, typeof(SparkleServices.Analytics), "SendEvent", "Skip", Priority.Normal);
            OfflineDeckSave.Install(harmony);   // a failed deck save keeps the deck open with its changes (ENG-49)
            host.StartCoroutine(PublishAvatarsWhenConfigReady());
            host.StartCoroutine(PublishQuestsWhenLocalized());
            host.StartCoroutine(OfflineMods.PredecodeCards(14f));   // mod cards decoded while the client boots (ApplyMods reuses them)
            OfflineNameEntry.Install(harmony, host, state);
            OfflineTutorialSkipPopup.Install(harmony, state);   // ENG-23: skip the tutorial at a new profile's first start
            OfflineWindowList.Install(harmony); OfflineNoIdleKick.Install(harmony);
            OfflineCheatMenu.Install(host, state);
            OfflineMods.Install(harmony);
            OfflineDeckGuards.Install(harmony);   // decks with cards the game does not have now (ENG-45)
            OfflineStories.Install(harmony);
            OfflineNativeUi.Install(harmony);
            OfflineNativeKitWindows.Install(harmony);   // ENG-20 N1 window buttons
            OfflineNativeKitChoice.Install(harmony);    // ENG-20 N6 choice window
            OfflineNativeKitSettings.Install(harmony);  // ENG-20 N4 settings rows
            OfflineFairPlay.Install(harmony);
            if (!diagnostic && renderFolder == null) OfflineLan.Install(harmony, (BepInEx.BaseUnityPlugin)host, OfflineLocalServices.Instance);
            OfflineEmotes.Install(harmony, host);
            OfflineBoards.Install(harmony);
            OfflineMusic.Install(harmony, host);
            OfflineAudio.Install(harmony, host);
            OfflineGoldStore.Install(host);
            harmony.Patch(AccessTools.Method(typeof(SPTESL.BoardInputController), "ReceiveCardCommandState"), null, new HarmonyMethod(typeof(OfflineNativeFlow).GetMethod("ReceiveCommandsPostfix")), null, null, null);
            OfflineGraphics.Install(host, Path.Combine(root, ".offline-user-data/graphics.json"));
            OfflineStoreArt.Install(harmony);
            OfflineDeckRepeats.Install(harmony);   // a deck that lists a card twice (separate patch)
            OfflineRewardScroll.Install(harmony);
            Debug.Log("OFFLINE NATIVE: local services " + OfflineLocalServices.Instance.RootUrl + "; player '" + Profile.Username + "'.");
            if (diagnostic) host.StartCoroutine(Diagnose());
        }

        private static void Prefix(Harmony harmony, Type type, string method, string patch, int priority)
        {
            System.Reflection.MethodInfo original = AccessTools.Method(type, method);
            if (original == null) throw new MissingMethodException(type.FullName, method);
            HarmonyMethod prefix = new HarmonyMethod(typeof(OfflineNativeFlow), patch);
            prefix.priority = priority;
            harmony.Patch(original, prefix, null, null, null, null);
        }

        private static void Postfix(Harmony harmony, Type type, string method, string patch)
        {
            System.Reflection.MethodInfo original = AccessTools.Method(type, method);
            if (original == null) throw new MissingMethodException(type.FullName, method);
            harmony.Patch(original, null, new HarmonyMethod(typeof(OfflineNativeFlow), patch), null, null, null);
        }

        // Runs after any other plugin's prefix (e.g. a server-redirect plugin) and wins.
        private static void UseLocalConfig(ref string localConfigUrl, ref string configUrl, ref bool attemptLocalConnect)
        {
            localConfigUrl = OfflineLocalServices.Instance.ConfigUrl;
            configUrl = OfflineLocalServices.Instance.ConfigUrl;
            attemptLocalConnect = false;
        }

        private static void UseDevAuth(ServicesManager __instance)
        {
            AuthDevSettings dev = ScriptableObject.CreateInstance<AuthDevSettings>();
            dev.AuthType = AuthBase.AuthType.Dev;
            dev.Nickname = Profile.Username;
            dev.AccountId = Profile.Identity;
            dev.DevAuthSecret = "offline-local";
            __instance.AuthDevSettings = dev;
        }

        private static bool Skip() { return false; }
        private static bool FalseResult(ref bool __result) { __result = false; return false; }

        // Allow only our loopback services. Anything else is failed natively (Error state,
        // finished coroutine) so callers take their normal error path instead of hanging.
        private static bool LoopbackOnly(BestHTTP.HTTPRequest __0, ref BestHTTP.HTTPRequest __result)
        {
            OfflineLocalServices services = OfflineLocalServices.Instance;
            if (__0 != null && __0.Uri != null && services != null && __0.Uri.Host == "127.0.0.1" && __0.Uri.Port == services.Port) return true;
            string host = __0 == null || __0.Uri == null ? "unknown host" : __0.Uri.Host;
            Debug.LogWarning("OFFLINE NATIVE: blocked non-local HTTP request to " + host);
            if (__0 != null)
            {
                // Internal setters in BestHTTP (not publicized): set via reflection.
                AccessTools.PropertySetter(typeof(BestHTTP.HTTPRequest), "Exception").Invoke(__0, new object[] { new InvalidOperationException("Offline native mode blocked a non-local HTTP request to " + host) });
                AccessTools.PropertySetter(typeof(BestHTTP.HTTPRequest), "State").Invoke(__0, new object[] { BestHTTP.HTTPRequestStates.Error });
            }
            __result = __0;
            return false;
        }

        // Quest goals are reconstructed from localized texts: wait for config and localization.
        // The installed TESL Reborn plugin postfixes PlayerProfileTitleItem.UpdateUi and dereferences _titleData, which is
        // still null when an item is first enabled (before SetData). The exception escapes UIPopupWindow.Show and aborts the
        // profile's Titles window. Offline-native only: skip that postfix while the item has no data (plugin file untouched).
        private static void GuardRebornTitleItemPatch()
        {
            Type patch = null;
            foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                if (assembly.GetName().Name == "TeslRebornPlugin") { patch = assembly.GetType("TeslRebornPlugin.Patch.Player.PlayerProfileTitleItemPatch", false); break; }
            System.Reflection.MethodInfo postfix = patch == null ? null : AccessTools.Method(patch, "Postfix_UpdateUi");
            if (postfix == null || nativeHarmony == null) return;
            nativeHarmony.Patch(postfix, new HarmonyMethod(typeof(OfflineNativeFlow).GetMethod("RebornTitleItemGuard")), null, null, null, null);
            Debug.Log("OFFLINE NATIVE: guarded the Reborn title-item postfix against items without data.");
        }

        public static bool RebornTitleItemGuard(PlayerProfileTitleItem __0)
        { return __0 != null && AccessTools.Field(typeof(PlayerProfileTitleItem), "_titleData").GetValue(__0) != null; }

        // Modding Suite mods (OfflineMods): applied once, before any catalog, title or rule publication.
        private static OfflinePlayerState modState;
        private static void ApplyMods()
        {
            try
            {
                if (OfflineMods.EnsureApplied(SPTESL.GameManager.Instance.Config, null) > 0 && modState != null)
                    modState.Mutate(delegate(OfflinePlayerStateData d) { OfflineMods.GrantOwnership(d); });
            }
            catch (Exception e) { Debug.LogError("OFFLINE MODS: not applied: " + e); }
        }

        private static IEnumerator PublishQuestsWhenLocalized()
        {
            while (SPTESL.GameManager.Instance == null || SPTESL.GameManager.Instance.Config == null || !SPTESL.GameManager.Instance.Config.initialized
                || LocalizationManager.Instance == null || LocalizationManager.Instance.IsLoading())
                yield return new WaitForSeconds(0.5f);
            OfflineGraphics.Timed("ApplyMods", delegate { ApplyMods(); });
            yield return null;   // one startup step per frame (no single long freeze)
            OfflineGraphics.Timed("GuardRebornTitleItemPatch", delegate { GuardRebornTitleItemPatch(); });
            yield return null;   // one startup step per frame (no single long freeze)
            OfflineGraphics.Timed("OfflineQuestService.Publish", delegate { OfflineQuestService.Publish(SPTESL.GameManager.Instance.Config, Path.Combine(exportDirectory, "native-quest-goals.tsv")); });
            yield return null;   // one startup step per frame (no single long freeze)
            OfflineGraphics.Timed("OfflineNativeKit.InjectTitles", delegate { OfflineNativeKit.InjectTitles(SPTESL.GameManager.Instance.Config); });
            OfflineGraphics.Timed("OfflineCosmetics.Publish", delegate { OfflineCosmetics.Publish(SPTESL.GameManager.Instance.Config, Path.Combine(exportDirectory, "native-titles.tsv")); });
            yield return null;   // one startup step per frame (no single long freeze)
            OfflineGraphics.Timed("OfflineRankedService.PublishMonthlies", delegate { OfflineRankedService.PublishMonthlies(SPTESL.GameManager.Instance.Config); });
            yield return null;   // one startup step per frame (no single long freeze)
            OfflineGraphics.Timed("OfflineTitles.Publish", delegate { OfflineTitles.Publish(SPTESL.GameManager.Instance.Config, Path.Combine(exportDirectory, "native-title-goals.tsv")); });
            yield return null;   // one startup step per frame (no single long freeze)
            OfflineGraphics.Timed("OfflineGoldStore.PublishTexts", delegate { OfflineGoldStore.PublishTexts(SPTESL.GameManager.Instance.Config); });
            // The client fetched the store catalog before these names and images existed: fetch it again.
            if (Pixelplacement.Singleton<ServicesManager>.Instance != null && Pixelplacement.Singleton<ServicesManager>.Instance.Shop != null)
                Pixelplacement.Singleton<ServicesManager>.Instance.Shop.Refresh();
            ServicesManager services = Pixelplacement.Singleton<ServicesManager>.Instance;
            if (services != null && services.Quests != null) services.Quests.Refresh();
            if (services != null && services.GenericInventory != null) services.GenericInventory.Refresh();
        }

        private static IEnumerator BuyFromGoldStore()
        {
            yield return new WaitForSeconds(3f);
            ServicesManager services = Pixelplacement.Singleton<ServicesManager>.Instance;
            StringBuilder log = new StringBuilder();
            // Seeded test profile only: enough gold for both purchases.
            if (modState != null) { modState.Mutate(delegate(OfflinePlayerStateData d) { d.gold += 1000; }); services.Profile.Refresh(); yield return new WaitForSeconds(2f); }
            foreach (string prefix in new string[] { "deck_", "offline_cardback" })
            {
                SparkleServices.Shop.CatalogItem item = services.Shop.ChannelCatalog.items.Find(delegate(SparkleServices.Shop.CatalogItem i) {
                    return i.itemKey.StartsWith(prefix, StringComparison.Ordinal) && i.itemState == SparkleServices.Shop.CatalogItem.IChannelCatalogItemState.Normal; });
                if (item == null) { log.Append(prefix).Append(": no offer\n"); continue; }
                int goldBefore = services.Profile.ProfileDescription.gold, decksBefore = services.Inventory.InventoryDescription == null ? -1 : services.Inventory.InventoryDescription.decks.Count;
                bool done = false;
                services.Shop.PurchaseItem(item.itemKey, 1, true, delegate { done = true; });
                for (int i = 0; i < 40 && !done; i++) yield return new WaitForSeconds(0.25f);
                yield return new WaitForSeconds(4f);   // profile, inventory, cosmetics and shop refreshes
                SparkleServices.Shop.CatalogItem after = services.Shop.ChannelCatalog.items.Find(delegate(SparkleServices.Shop.CatalogItem i) { return i.itemKey == item.itemKey; });
                log.Append(item.itemKey).Append(" price ").Append(item.priceGold).Append(": done=").Append(done)
                   .Append(" gold ").Append(goldBefore).Append("->").Append(services.Profile.ProfileDescription.gold)
                   .Append(" decks ").Append(decksBefore).Append("->").Append(services.Inventory.InventoryDescription == null ? -1 : services.Inventory.InventoryDescription.decks.Count)
                   .Append(" stillListed=").Append(after != null).Append("\n");
            }
            File.WriteAllText(Path.Combine(exportDirectory, "store-buy.tsv"), log.ToString());
            Debug.Log("OFFLINE DIAGNOSTIC: store purchases\n" + log);
        }

        // Diagnostic: every command list the client receives while CommandLogOn (time, list uid, commands, display cards, choices).
        private static bool CommandLogOn; private static readonly StringBuilder CommandLog = new StringBuilder("t\tlist\tcommands\tdisplay\tchoices\tmust\n");
        public static void ReceiveCommandsPostfix(CcgRpc.CardCommandList commandList)
        {
            if (!CommandLogOn || commandList == null) return;
            int display = 0, choices = 0;
            foreach (CcgRpc.CardCommandState c in commandList.ValidCommands) { display += c.DisplayCards.Count; choices = Math.Max(choices, c.NumActionChoices); }
            CommandLog.Append(Time.realtimeSinceStartup.ToString("0.000")).Append('\t').Append(commandList.ListUid).Append('\t').Append(commandList.ValidCommands.Count)
                .Append('\t').Append(display).Append('\t').Append(choices).Append('\t').Append(commandList.MustSelectCommand).Append('\n');
        }

        private static IEnumerator ShowModAvatarPage()
        {
            foreach (Pixelplacement.StateMachine machine in UnityEngine.Object.FindObjectsOfType<Pixelplacement.StateMachine>())
                if (machine.transform.Find("AvatarPickerState") != null) { machine.ChangeState("AvatarPickerState"); break; }
            AvatarPickerWin win = null;
            for (int i = 0; i < 40 && (win == null || !win.gameObject.activeInHierarchy); i++)
            {
                yield return new WaitForSeconds(0.25f);
                win = UnityEngine.Object.FindObjectOfType<AvatarPickerWin>();
            }
            if (win == null) { Debug.LogError("OFFLINE DIAGNOSTIC: avatar picker did not open"); yield break; }
            yield return new WaitForSeconds(1f);
            int page = OfflineMods.AvatarPages.Count == 0 ? -1 : SPTESL.GameManager.Instance.Config.AvatarCollection.Races.IndexOf(OfflineMods.AvatarPages[0]);
            if (AvatarPageOfReplaced)
            {
                SPTESL.AvatarCollection col = SPTESL.GameManager.Instance.Config.AvatarCollection;
                SPTESL.AvatarData remastered = col.Avatars.Find(delegate(SPTESL.AvatarData a) { return a != null && a.Image != null && OfflineMods.Replaced.Exists(delegate(string r) { return r.EndsWith(a.Image, StringComparison.OrdinalIgnoreCase) || a.Image.EndsWith(r, StringComparison.OrdinalIgnoreCase); }); });
                page = remastered == null ? -1 : col.Races.FindIndex(delegate(SPTESL.AvatarRaceData r) { return r.ResourceId.Id == remastered.RaceId.resourceId; });
                Debug.Log("OFFLINE DIAGNOSTIC: remastered original avatar " + (remastered == null ? "none" : remastered.ResourceId.UniqueName) + " on page " + page);
            }
            UnityEngine.UI.Toggle[] toggles = (UnityEngine.UI.Toggle[])AccessTools.Field(typeof(AvatarPickerWin), "_avatarToggles").GetValue(win);
            Debug.Log("OFFLINE DIAGNOSTIC: avatar picker open; slots per page " + (toggles == null ? -1 : toggles.Length) + "; mod page index " + page);
            if (page < 0) yield break;
            AccessTools.Method(typeof(AvatarPickerWin), "UpdateVisibleRaceIndex").Invoke(win, new object[] { page });
            AccessTools.Method(typeof(AvatarPickerWin), "UpdateUi").Invoke(win, new object[0]);
            yield return new WaitForSeconds(2f);
            OfflineStoryDiagnostic.Capture(Path.Combine(exportDirectory, "avatar-picker-page.png"));
        }
        private static bool AvatarPageOfReplaced;

        // The match engine (rule import) needs the original graphs decoded: spread over frames first, then prepare.
        private static IEnumerator PrepareEngineGradually()
        {
            yield return OriginalGraphRules.Predecode(exportDirectory, 8f);
            System.Collections.IEnumerator stages = OfflineNativeMatch.PrepareEngineGradually();
            while (true)
            {
                bool more;
                try { more = stages.MoveNext(); }
                catch (Exception ex)
                {
                    Debug.LogError("OFFLINE NATIVE: engine preparation failed: " + ex);
                    nativeHost.StartCoroutine(OfflineRulesFile.ShowProblem());
                    yield break;
                }
                if (!more) break;
                yield return stages.Current;
            }
        }

        private static IEnumerator PublishAvatarsWhenConfigReady()
        {
            while (SPTESL.GameManager.Instance == null || SPTESL.GameManager.Instance.Config == null || !SPTESL.GameManager.Instance.Config.initialized
                || SPTESL.GameManager.Instance.Config.AvatarCollection == null || SPTESL.GameManager.Instance.Config.AvatarCollection.Avatars == null)
                yield return new WaitForSeconds(0.25f);
            OfflineGraphics.Timed("ApplyMods", delegate { ApplyMods(); });
            List<string> names = new List<string>();
            foreach (SPTESL.AvatarData avatar in SPTESL.GameManager.Instance.Config.AvatarCollection.Avatars)
                if (avatar != null && !string.IsNullOrEmpty(avatar.ResourceId.UniqueName)) names.Add(avatar.ResourceId.UniqueName);
            // The original account always had a selected avatar; new players start on the
            // configured FallbackAvatar until they pick one.
            int fallbackId = SPTESL.GameManager.Instance.Config.AvatarCollection.FallbackAvatar.resourceId;
            SPTESL.AvatarData fallback = SPTESL.GameManager.Instance.Config.AvatarCollection.Avatars.Find(delegate(SPTESL.AvatarData a) { return a != null && a.ResourceId.Id == fallbackId; });
            OfflineGraphics.Timed("OfflineLocalServices.PublishDefaultAvatar", delegate { OfflineLocalServices.PublishDefaultAvatar(fallback == null ? (names.Count > 0 ? names[0] : "") : fallback.ResourceId.UniqueName); });
            OfflineGraphics.Timed("OfflineLocalServices.PublishAvatars", delegate { OfflineLocalServices.PublishAvatars(names.ToArray()); });
            OfflineGraphics.Timed("OfflineCollectionStats.Publish", delegate { OfflineCollectionStats.Publish(SPTESL.GameManager.Instance.Config); });
            // The client may have fetched before config loaded; refresh through its own path.
            ServicesManager services = Pixelplacement.Singleton<ServicesManager>.Instance;
            if (services != null && services.GenericInventory != null) services.GenericInventory.Refresh();
            if (services != null && services.Profile != null) services.Profile.Refresh(delegate {
                // What Profile > Collection shows (issue #3): the client's own copy of the refreshed profile.
                SparkleServices.Profile.ProfileStruct shown = services.Profile.ProfileDescription;
                List<SparkleServices.Profile.CollectionStat> stats = shown == null ? null : shown.collectionStats;
                SparkleServices.Profile.CollectionStat core = stats == null ? null : stats.Find(delegate(SparkleServices.Profile.CollectionStat x) { return x.collectionTypeName == "0_Core" && x.rarity == "Common"; });
                Debug.Log("OFFLINE PROFILE: client collection stats " + (stats == null ? 0 : stats.Count) + (core == null ? "" : ", Core common " + core.numTypesOwned + "/" + core.numTypes));
            });
            OfflineGraphics.Timed("OfflineCampaignService.PublishContent", delegate { OfflineCampaignService.PublishContent(SPTESL.GameManager.Instance.Config.Campaigns); });
            OfflineGraphics.Timed("OfflineCampaignService.DumpContent", delegate { OfflineCampaignService.DumpContent(Path.Combine(exportDirectory, "native-campaign-content.tsv")); });
            SPTESL.Scenario puzzle = SPTESL.GameManager.Instance.Config.Scenarios.Find(delegate(SPTESL.Scenario x) { return x.ResourceId.UniqueName == "PUZ_Caius_RedoranInitiation"; });
            if (puzzle != null) File.WriteAllText(Path.Combine(exportDirectory, "native-puzzle-redoran.txt"), OfflineObjectDump.Dump(puzzle.GameProperties, 7) + OfflineObjectDump.Dump(puzzle.TriggeredEffects, 9));
            OfflineGraphics.Timed("OfflineCampaignService.DumpQuests", delegate { OfflineCampaignService.DumpQuests(SPTESL.GameManager.Instance.Config, Path.Combine(exportDirectory, "native-quests.tsv")); });
            OfflineGraphics.Timed("OfflineCampaignService.DumpScenarios", delegate { OfflineCampaignService.DumpScenarios(SPTESL.GameManager.Instance.Config, Path.Combine(exportDirectory, "native-campaign-scenarios.tsv")); });
            OfflineGraphics.Timed("OfflineInventoryService.PublishCatalog", delegate { OfflineInventoryService.PublishCatalog(SPTESL.GameManager.Instance.Config, Path.Combine(exportDirectory, "native-inventory-catalog.tsv")); });
            if (services != null && services.Inventory != null) services.Inventory.Refresh();
            OfflineGraphics.Timed("OfflineArenaService.Publish", delegate { OfflineArenaService.Publish(SPTESL.GameManager.Instance.Config); });
            OfflineGraphics.Timed("OfflinePackService.PublishPools", delegate { OfflinePackService.PublishPools(SPTESL.GameManager.Instance.Config, Path.Combine(exportDirectory, "native-pack-pools.tsv")); });
            nativeHost.StartCoroutine(PrepareEngineGradually());
            OfflineGraphics.Timed("OfflineRewardsService.PublishCards", delegate { OfflineRewardsService.PublishCards(SPTESL.GameManager.Instance.Config, Path.Combine(exportDirectory, "native-reward-bundles.tsv")); });
            if (services != null && services.Campaign != null) services.Campaign.Refresh();
            Debug.Log("OFFLINE NATIVE: published " + names.Count + " installed avatars to local services.");
        }

        // Hidden verification: periodic frames (overlay UI included) and visible text
        // whenever the screen text changes, plus the active state machine state.
        private static int MaxStoryMatches = 3;
        private const float SeededSeconds = 300f;
        // Menu labels a seeded diagnostic presses, in order of preference (player-equivalent clicks).
        // Seeded menu scripts (--tesl-offline-native-menu=<name>): labels (later first) and object names.
        private static string[] MenuLabels = { "STORE", "CORE SET PACK", "OPEN", "OPEN PACKS", "DONE" };
        private static bool TutorialSkipDiagnostic;   // ENG-23: -Menu tutorialskip
        private static bool TutorialSkipCloseDiagnostic, TutorialChoiceLogged;   // ENG-23 part 3: -Menu tutorialskipclose
        private static string[] MenuButtonNames = { "Btn_Buy", "Item_Currency_Packs" };
        // Story reward diagnostics (ENG-1): --tesl-offline-story-jump=<chapterEventId>[:master] completes every story event
        // before that one (first choices taken) once the main menu shows, so the coin map plays it next; with
        // --tesl-offline-diagnostic-autowin the human wins each match at its first decision (the offline Win cheat).
        private static int StoryJumpEvent; private static bool StoryJumpMaster, AutoWinDiagnostic, NoStepFrames;
        private static bool PremiumPairFrames;   // FRG-17: -Menu premium-match (each step frame gets a second one 1 s later)
        // a story's last battle: the diagnostic ends once it was won and its ending played (the next match would be a replay)
        private static string StopAfterWin;
        // reward-screen frames only (Reddit report: a story reward card drawn behind the map); capped to stay clear of the capture crash
        // ENG-24: the attack diagnostic attacks an enemy creature that a WhenCardAttacks trigger destroys before the strike
        private static bool CancelAttackDiagnostic;
        // ENG-25 (GitHub tesl-everlasting#4): at the human's first decision, Drain Blood (in hand, as in the Telvanni puzzle) is played,
        // a creature sacrificed to its Betray, and the free replay sent, each as the client sends it; frames and commands logged.
        private static bool BetrayDiagnostic, betrayDone; private static int BetrayCardId = 6794648; // Drain Blood; =<id> picks another Betray card in hand
        private static bool RewardFrames; private static int rewardCaptures; private static bool afterReward; private static string lastRewardSignature;
        private static bool choiceHidden = true;
        // --tesl-offline-diagnostic-minutes=N: a long hidden run (a whole story): N minutes and 30 screens a minute.
        private static float DiagnosticSeconds = 1500f; private static int DiagnosticSteps = 400;
        private static bool jumpEpisodeOpened;

        // The main menu's events widget, pressed through its own button handler once the live event has loaded (up to 30 s).
        private static IEnumerator OpenEventsFromMainMenu()
        {
            for (int i = 0; i < 60; i++)
            {
                MenuEventsWidget widget = UnityEngine.Object.FindObjectOfType<MenuEventsWidget>();
                if (widget != null && widget.isActiveAndEnabled)
                {
                    yield return new WaitForSeconds(1f);
                    Debug.Log("OFFLINE NATIVE: pressing the main menu's events widget");
                    AccessTools.Method(typeof(MenuEventsWidget), "HandleOnMainBtnPressed").Invoke(widget, null);
                    yield break;
                }
                yield return new WaitForSeconds(0.5f);
            }
            Debug.LogWarning("OFFLINE NATIVE: no events widget on the main menu");
        }
        private static float episodeDoneAt = -1f, lastEpisode = -100f;
        private static int JumpChapterId()
        {
            foreach (SPTESL.Campaign c in SPTESL.GameManager.Instance.Config.Campaigns) foreach (SPTESL.Act a in c.Acts) foreach (SPTESL.Chapter ch in a.Chapters)
                foreach (SPTESL.ChapterEvent e in ch.ChapterEvents) if (e.ResourceId.Id == StoryJumpEvent) return ch.ResourceId.Id;
            return 0;
        }
        private static void SelectMenuScript()
        {
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (arg.StartsWith("--tesl-offline-story-jump=", StringComparison.Ordinal))
                {
                    string[] p = arg.Substring("--tesl-offline-story-jump=".Length).Split(':');
                    int.TryParse(p[0], out StoryJumpEvent); StoryJumpMaster = p.Length > 1 && p[1] == "master";
                }
                if (arg == "--tesl-offline-diagnostic-autowin") AutoWinDiagnostic = true;
                // long story runs: no per-step frames (texts.tsv still records every screen); targeted captures still run
                if (arg == "--tesl-offline-diagnostic-no-step-frames") NoStepFrames = true;
                if (arg == "--tesl-offline-diagnostic-reward-frames") RewardFrames = true;
                if (arg == "--tesl-offline-diagnostic-cancel-attack") CancelAttackDiagnostic = true;
                if (arg == "--tesl-offline-diagnostic-betray") BetrayDiagnostic = true;
                if (arg.StartsWith("--tesl-offline-diagnostic-script=", StringComparison.Ordinal)) OfflineScriptDiagnostic.ScriptPath = arg.Substring("--tesl-offline-diagnostic-script=".Length);
                if (arg.StartsWith("--tesl-offline-diagnostic-betray=", StringComparison.Ordinal)) { BetrayDiagnostic = true; BetrayCardId = int.Parse(arg.Substring(33)); }
                if (arg.StartsWith("--tesl-offline-diagnostic-stop-after-win=", StringComparison.Ordinal)) StopAfterWin = arg.Substring("--tesl-offline-diagnostic-stop-after-win=".Length);
                // dev copies only (TESL_INSTANCE): crash the process on purpose, to check that no crash dialog appears
                if (arg == "--tesl-offline-diagnostic-force-crash" && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TESL_INSTANCE")))
                {
                    System.Reflection.MethodInfo crash = typeof(Application).GetMethod("ForceCrash", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    Debug.Log("OFFLINE NATIVE: forced crash requested (" + (crash == null ? "no Application.ForceCrash" : crash.ToString()) + ")");
                    if (crash != null) crash.Invoke(null, new object[] { 0 });
                }
                int minutes;
                if (arg.StartsWith("--tesl-offline-diagnostic-minutes=", StringComparison.Ordinal) && int.TryParse(arg.Substring("--tesl-offline-diagnostic-minutes=".Length), out minutes) && minutes > 0)
                { DiagnosticSeconds = minutes * 60f; DiagnosticSteps = minutes * 30; MaxStoryMatches = 1000; }
                if (arg == "--tesl-offline-native-menu=collection")
                {
                    MenuLabels = new string[] { "COLLECTION" };
                    MenuButtonNames = new string[0];
                }
                if (arg == "--tesl-offline-native-menu=choices")
                {   // practice match; at the human seat's first decision, Explore (DrawOne custom choice) is played
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    ChoiceDiagnostic = true;
                }
                if (arg == "--tesl-offline-native-menu=prophecy")
                {   // practice match; on the AI's turn the human's rune breaks with Lurking Crocodile on top of the deck: the
                    // client's own Prophecy window is captured, then the Crocodile is played through the human's decision channel
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    ProphecyDiagnostic = true;
                }
                if (arg == "--tesl-offline-native-menu=modcard")
                {   // Modding Suite sample mod: Jarl's Housecarl (sample-skyrim) drawn and played by the human seat
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    ChoiceDiagnostic = true; ChoiceCardId = -1417084127;
                }
                if (arg == "--tesl-offline-native-menu=emotes")
                {   // practice match; at the human seat's first decision the human says Hello and the AI (voiced by the sample
                    // mod's Housecarl, text + WAV) answers; bubbles captured.
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    EmoteDiagnostic = true; OfflineEmotes.AiVoiceOverride = "mod.sample-skyrim.avatar.housecarl"; OfflineEmotes.AiPersonalityOverride = "Friendly";
                }
                if (arg == "--tesl-offline-native-menu=mode")
                {   // practice match playing the mode set in graphics.json "mode"; at the human's first decision the setup is recorded (mode-check.tsv)
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    ModeDiagnostic = true;
                }
                if (arg == "--tesl-offline-native-menu=modscreen")
                {   // FRG-8: a mod's own entry on the Solo Play landing (ui/menus.json written by TESL Forge), its screen, a tile that
                    // opens a second screen, and a mode tile there; then the deck picker and the match as "modmenu"
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "CHALLENGES", "HARDER", "BRAWL AGAIN" };
                    MenuButtonNames = new string[0];
                    ModeDiagnostic = true; OfflineNativeUi.BackCheck = true;
                }
                if (arg == "--tesl-offline-native-menu=modmenu")
                {   // ENG-20: the native GAME MODES tile on the Solo Play landing, then the mode's tile (first page) and the game's
                    // own deck picker; the mode's setup is recorded like "mode" (mode-check.tsv), the menu tree in native-ui-hierarchy.tsv
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "GAME MODES", "SKYRIM BRAWL" };
                    MenuButtonNames = new string[0];
                    ModeDiagnostic = true; OfflineNativeUi.BackCheck = true;
                }
                if (arg == "--tesl-offline-native-menu=modmenu-pages")
                {   // ENG-20: more modes than the panel has slots: MORE pages on, a mode with difficulty "chosen" opens the real
                    // difficulty panel (ADEPT), then the deck picker and the match
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "GAME MODES", "MORE", "ADEPT", "CHOSEN TRIAL" };
                    MenuButtonNames = new string[0];
                    ModeDiagnostic = true; OfflineNativeUi.DifficultyBackCheck = true; OfflineNativeUi.PlayWinBackCheck = true;
                }
                if (arg == "--tesl-offline-native-menu=opponent")
                {   // practice match against the sample mod opponent Greybeard Elder; frames and setup recorded like "mode"
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    ModeDiagnostic = true; OfflineOpponents.ForcedKey = "sample-skyrim/greybeard-elder";
                }
                if (arg == "--tesl-offline-native-menu=boardmap")
                {   // practice match; at the human seat's first decision every board is loaded in turn and mapped (OfflineBoardMap)
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    BoardMapDiagnostic = true;
                }
                if (arg == "--tesl-offline-native-menu=summon-target")
                {   // owner report 2026-11-05: Morkul Gatekeeper (Summon: Give a creature +2/+0) stayed hovering when played
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    ChoiceDiagnostic = true; ChoiceCardId = 1106955994;
                }
                if (arg == "--tesl-offline-native-menu=summon-target-housecarl")
                {   // Nexus report on 1.0.6 (2026-11-28): Loyal Housecarl's buff applied but she never reached the board
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    ChoiceDiagnostic = true; ChoiceCardId = 207833797;
                }
                if (arg == "--tesl-offline-native-menu=choices-camel")
                {
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    ChoiceDiagnostic = true; ChoiceCardId = -1693406656;
                }
                if (arg == "--tesl-offline-native-menu=cheats")
                {   // practice match; the human seat's first decision prompt fires the offline cheats (OfflineCheats)
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    CheatDiagnostic = true;
                }
                if (arg == "--tesl-offline-native-menu=premium")
                {   // ENG-113: at the main menu, F10's "Make all owned cards premium" twice (frames native-premium-*), then a practice match
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineCheatMenu.DiagnosticPremium(Path.Combine(exportDirectory, "native-premium-"),
                        delegate { MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" }; })); };
                }
                if (arg == "--tesl-offline-native-menu=premium-collection")
                {   // FRG-17: collection search, a premium mod card's detail popup, then the same views showing other cards
                    MenuLabels = new string[] { "COLLECTION" };
                    MenuButtonNames = new string[0];
                    OneShotState = "DeckEditorState";
                    OneShot = delegate {
                        nativeHost.StartCoroutine(OfflinePremiumDiagnostic.Perf(Path.Combine(exportDirectory, "native-premium-")));
                        nativeHost.StartCoroutine(OfflinePremiumDiagnostic.Collection(Path.Combine(exportDirectory, "native-premium-"))); };
                }
                if (arg == "--tesl-offline-native-menu=premium-count-collection")
                {   // FRG-17 count test: a collection page of count-test cards held for 40 s, frame time and memory sampled
                    MenuLabels = new string[] { "COLLECTION" };
                    MenuButtonNames = new string[0];
                    OneShotState = "DeckEditorState";
                    OneShot = delegate {
                        nativeHost.StartCoroutine(OfflinePremiumDiagnostic.Perf(Path.Combine(exportDirectory, "native-premium-")));
                        nativeHost.StartCoroutine(OfflinePremiumDiagnostic.CountCollection(Path.Combine(exportDirectory, "native-premium-"))); };
                }
                if (arg == "--tesl-offline-native-menu=premium-clip")
                {   // FRG-17: 90 frames at a fixed 30 fps of the collection searched for the test card (a short clip to look at)
                    MenuLabels = new string[] { "COLLECTION" };
                    MenuButtonNames = new string[0];
                    OneShotState = "DeckEditorState";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflinePremiumDiagnostic.Clip(Path.Combine(exportDirectory, "native-premium-"))); };
                }
                if (arg == "--tesl-offline-native-menu=premium-match")
                {   // FRG-17: a practice match (the first saved deck); every step frame is followed by a second one 1 s later;
                    // frame time and memory sampled from the main menu on
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                    PremiumPairFrames = true;
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflinePremiumDiagnostic.Perf(Path.Combine(exportDirectory, "native-premium-"))); };
                }
                if (arg == "--tesl-offline-native-menu=practice")
                {
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PRACTICE", "NOVICE" };
                    MenuButtonNames = new string[0];
                }
                if (arg == "--tesl-offline-native-menu=ranked")
                {
                    MenuLabels = new string[] { "PLAY", "VERSUS PLAY", "RANKED PLAY", "PLAY" };
                    MenuButtonNames = new string[0];
                }
                if (arg == "--tesl-offline-native-menu=quickplay")
                {
                    MenuLabels = new string[] { "PLAY", "QUICKPLAY", "PLAY" };
                    MenuButtonNames = new string[0];
                }
                if (arg == "--tesl-offline-native-menu=varena")
                {
                    MenuLabels = new string[] { "PLAY", "VERSUS PLAY", "VERSUS ARENA" };
                    MenuButtonNames = new string[] { "Btn_Buy_Tickets", "Item_ClassEntry" };
                }
                if (arg == "--tesl-offline-native-menu=name" || arg == "--tesl-offline-native-menu=name-restore")
                {
                    // First-run name entry: type a name, confirm with the popup's OK, then open Profile > Overview.
                    string wanted = arg.EndsWith("restore") ? "Offline Player" : "Dovahkiin";
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate {
                        OfflineNameEntry.DiagnosticSubmit(wanted);
                        Pixelplacement.Singleton<MainMenuNavManager>.Instance.SetMajorNavigable(MainMenuNavData.Id.Profile, MainMenuNavData.Id.Profile_Overview, MainMenuNavData.SlideStyle.Normal);
                    };
                    NameEntryDiagnostic = true;
                }
                if (arg == "--tesl-offline-native-menu=avatars-original")
                {   // the picker page of an original avatar a mod remasters (OfflineMods image replacement), captured
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    AvatarPageOfReplaced = true;
                    OneShot = delegate { nativeHost.StartCoroutine(ShowModAvatarPage()); };
                }
                if (arg == "--tesl-offline-native-menu=avatars")
                {
                    // Main menu -> the avatar picker (AvatarPickerState), turned to the first mod avatar page if any.
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(ShowModAvatarPage()); };
                }
                if (arg == "--tesl-offline-native-menu=sweep")
                {
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineNativeMatch.SweepScenarios(Path.Combine(exportDirectory, "native-scenario-sweep.tsv"))); };
                }
                if (arg == "--tesl-offline-native-menu=modcards")
                {   // plays every loaded mod card in a fresh native match (OfflineModCardSweep)
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineModCardSweep.Run(Path.Combine(exportDirectory, "mod-card-sweep.tsv"))); };
                }
                if (arg.StartsWith("--tesl-offline-native-menu=deckgauntlet:", StringComparison.Ordinal))
                {   // scheduled AI-vs-AI matches between constructed decks, server-side only (OfflineDeckGauntlet)
                    string gauntletDir = arg.Substring("--tesl-offline-native-menu=deckgauntlet:".Length);
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineDeckGauntlet.Run(gauntletDir)); };
                }
                if (arg == "--tesl-offline-native-menu=storedump")
                {
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineStoreArt.Dump(Path.Combine(exportDirectory, "store-art-dump"))); };
                }
                if (arg == "--tesl-offline-native-menu=cardbackart")
                {   // every official card back's store image, loaded as the store does (exports/cardback-store-art/)
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineStoreArt.DumpCardBackStoreArt(SPTESL.GameManager.Instance.Config, Path.Combine(exportDirectory, "cardback-store-art"))); };
                }
                if (arg.StartsWith("--tesl-offline-native-menu=labels:", StringComparison.Ordinal))
                {   // any path of on-screen labels, e.g. labels:STORE|SPECIAL OFFERS (each step is captured)
                    MenuLabels = arg.Substring("--tesl-offline-native-menu=labels:".Length).Replace('_', ' ').Split('|');   // '_' = space (unquoted launcher arguments)
                    MenuButtonNames = new string[0];
                }
                if (arg == "--tesl-offline-native-menu=storebuy")
                {
                    MenuLabels = new string[] { "STORE", "PACKS", "HEROES OF SKYRIM PACK", "OPEN", "OPEN PACKS", "DONE" };
                    MenuButtonNames = new string[] { "Btn_Buy" };
                }
                if (arg == "--tesl-offline-native-menu=modpack")
                {   // buy and open the sample mod's "Skyrim Heroes Pack" (OfflineModPacks) through the store screens
                    MenuLabels = new string[] { "STORE", "PACKS", "SKYRIM HEROES PACK", "OPEN", "OPEN PACKS", "DONE" };
                    MenuButtonNames = new string[] { "Btn_Buy" };
                    OfflineModPacks.ListFirst = true;
                }
                if (arg == "--tesl-offline-native-menu=openpacks")
                {
                    MenuLabels = new string[] { "OPEN", "DONE" };
                    MenuButtonNames = new string[] { "Item_Currency_Packs" };
                    OneShotState = "PackOpenState";
                    OneShot = delegate {
                        PackOpenState open = UnityEngine.Object.FindObjectOfType<PackOpenState>();
                        if (open == null) return;
                        List<string> keys = AccessTools.Field(typeof(PackOpenState), "_validKeyList").GetValue(open) as List<string>;
                        System.Collections.IList groups = AccessTools.Field(typeof(PackOpenState), "_packGroups").GetValue(open) as System.Collections.IList;
                        StringBuilder g = new StringBuilder();
                        if (groups != null) foreach (object o in groups) g.Append(AccessTools.Property(o.GetType(), "Key") != null ? AccessTools.Property(o.GetType(), "Key").GetValue(o, null) : AccessTools.Field(o.GetType(), "Key").GetValue(o)).Append(' ');
                        Debug.Log("OFFLINE PACKS: valid keys " + (keys == null ? "?" : string.Join(",", keys.ToArray())) + " | groups " + g);
                    };
                }
                if (arg == "--tesl-offline-native-menu=store")
                {
                    MenuLabels = new string[] { "STORE", "PACKS" };
                    MenuButtonNames = new string[0];
                }
                if (arg == "--tesl-offline-native-menu=voicecheck")
                {   // every attached mod voice clip, originals untouched, shout levels (OfflineVoiceCheck)
                    MenuLabels = new string[] { "COLLECTION" };
                    MenuButtonNames = new string[0];
                    OneShotState = "DeckEditorState";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineVoiceCheck.Run(exportDirectory)); };
                }
                if (arg == "--tesl-offline-native-menu=audio")
                {   // mod card voice lines and a replaced original sound through the client's own audio path (OfflineAudio)
                    MenuLabels = new string[] { "COLLECTION" };
                    MenuButtonNames = new string[0];
                    OneShotState = "DeckEditorState";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineAudio.Diagnose(exportDirectory)); };
                }
                if (arg == "--tesl-offline-native-menu=store-buy")
                {   // gold store purchase through the client's own Shop.PurchaseItem (the Buy button's path): a deck, then a card back
                    MenuLabels = new string[] { "STORE", "SPECIAL OFFERS" };
                    MenuButtonNames = new string[0];
                    OneShotState = "StoreState";
                    OneShot = delegate { nativeHost.StartCoroutine(BuyFromGoldStore()); };
                }
                if (arg == "--tesl-offline-native-menu=store-special" || arg == "--tesl-offline-native-menu=store-stories")
                {   // gold store (OfflineGoldStore): decks and card backs, or story acts
                    MenuLabels = new string[] { "STORE", arg.EndsWith("special") ? "SPECIAL OFFERS" : "STORIES" };
                    MenuButtonNames = new string[0];
                }
                if (arg == "--tesl-offline-native-menu=profile-collection")
                {   // Main menu -> Profile -> Collection (per-set and per-rarity owned percentages, GitHub issue #3)
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate {
                        Pixelplacement.Singleton<MainMenuNavManager>.Instance.SetMajorNavigable(MainMenuNavData.Id.Profile, MainMenuNavData.Id.Profile_Collection, MainMenuNavData.SlideStyle.Normal);
                    };
                }
                if (arg == "--tesl-offline-native-menu=profile")
                {
                    // Main menu -> Profile -> Overview (arena rank items, ranked widgets) through client navigation.
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate {
                        Pixelplacement.Singleton<MainMenuNavManager>.Instance.SetMajorNavigable(MainMenuNavData.Id.Profile, MainMenuNavData.Id.Profile_Overview, MainMenuNavData.SlideStyle.Normal);
                    };
                }
                if (arg == "--tesl-offline-native-menu=cardbacks")
                {
                    // Collection -> the card-backs view (the client's own toggle handler).
                    MenuLabels = new string[] { "COLLECTION" };
                    MenuButtonNames = new string[0];
                    OneShotState = "DeckEditorState";
                    OneShot = delegate {
                        SPTESL.MainMenuCardCollection collection = UnityEngine.Object.FindObjectOfType<SPTESL.MainMenuCardCollection>();
                        if (collection != null) AccessTools.Method(typeof(SPTESL.MainMenuCardCollection), "HandleOnCardBacksToggleChanged").Invoke(collection, new object[] { true });
                    };
                }
                if (arg == "--tesl-offline-native-menu=titles")
                {
                    // Main menu -> Profile -> Titles through the client's own navigation (PlayerProfileState/PlayerProfileNavWin).
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate {
                        Pixelplacement.Singleton<MainMenuNavManager>.Instance.SetMajorNavigable(MainMenuNavData.Id.Profile, MainMenuNavData.Id.Profile_Titles, MainMenuNavData.SlideStyle.Normal);
                    };
                }
                if (arg == "--tesl-offline-native-menu=kitprofile")
                {   // ENG-20 N1/N2/N3/N5: Profile overview with a kit button and its confirmation, Titles with mod titles, General Stats rows
                    MenuLabels = new string[] { "OK", "CONTINUE" };   // the profile's first-visit tips
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineNativeKit.ProfileDiagnostic()); };
                }
                if (arg == "--tesl-offline-native-menu=kitchoice")
                {   // ENG-20 N6: a two-item choice, then a single-item one, in the game's quest choice window
                    MenuLabels = new string[] { "OK", "CONTINUE" };
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate {
                        OfflineModes.Mode art = OfflineModes.Modes.Find(delegate(OfflineModes.Mode m) { return !string.IsNullOrEmpty(m.Image); });
                        nativeHost.StartCoroutine(OfflineNativeKitChoice.ChoiceDiagnostic(art == null ? null : art.Image));
                    };
                }
                if (arg == "--tesl-offline-native-menu=kitsettings")
                {   // ENG-20 N4: kit rows in the Settings window (Preferences toggle and choice, Audio slider)
                    MenuLabels = new string[] { "OK", "CONTINUE" };
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineNativeKitSettings.SettingsDiagnostic()); };
                }
                if (arg == "--tesl-offline-native-menu=setfilter")
                {   // FRG-9: the collection's set filter with a mod set's own icon and the default badge
                    MenuLabels = new string[] { "COLLECTION", "OK", "CONTINUE" };
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OfflineNativeKit.SetFilterDiagnostic()); };
                }
                if (arg == "--tesl-offline-native-menu=events")
                {
                    // Main menu -> Events (an expansion's live event); buttons to press come from --tesl-offline-story-choice.
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    OneShotState = "MainMenu";
                    OneShot = delegate { nativeHost.StartCoroutine(OpenEventsFromMainMenu()); };
                }
                if (arg == "--tesl-offline-native-menu=versus")
                {
                    MenuLabels = new string[] { "PLAY", "VERSUS PLAY", "CASUAL PLAY", "PLAY" };
                    MenuButtonNames = new string[0];
                }
                if (arg == "--tesl-offline-native-menu=arena")
                {
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "SOLO ARENA" };
                    MenuButtonNames = new string[] { "Btn_Buy_Tickets", "Item_ClassEntry" };
                }
                if (arg == "--tesl-offline-native-menu=dbh")
                {
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "STORIES", "THE FALL OF THE DARK BROTHERHOOD", "CHOOSE" };
                    MenuButtonNames = new string[] { "Item_Chapter_Episode" };
                    coinMaps = true;
                }
                if (arg == "--tesl-offline-native-menu=cwc" || arg == "--tesl-offline-native-menu=iom")
                {
                    // Story titles as shown; spelling variants are harmless (unmatched labels never appear).
                    string[] titles = arg.EndsWith("cwc")
                        ? new string[] { "RETURN TO CLOCKWORK CITY", "CLOCKWORK CITY" }
                        : new string[] { "ISLE OF MADNESS", "THE ISLE OF MADNESS" };
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "STORIES", titles[0], titles[1], "CHOOSE" };
                    MenuButtonNames = new string[] { "Item_Chapter_Episode" };
                    coinMaps = true;
                }
                if (arg == "--tesl-offline-native-menu=modstory")
                {   // the sample mod story (OfflineStories): tile, episode, dialogue coins and choices, battles
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "STORIES", "THE GREENWOOD SAGA", "The Greenwood Saga", "CHOOSE",
                        "Continue", "CONTINUE", "Take the gold", "TAKE THE GOLD", "Charge", "CHARGE" };
                    MenuButtonNames = new string[] { "Item_Chapter_Episode" };
                    coinMaps = true;
                    StoryWinDiagnostic = true;
                }
                if (arg == "--tesl-offline-native-menu=modstory2")
                {   // seed native-mod-story-ch2-player-state: Episode 2 of the sample story (second episode slot), "Charge" picks battle 2
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "STORIES", "THE GREENWOOD SAGA", "The Greenwood Saga", "CHOOSE", "Continue", "CONTINUE", "Charge", "CHARGE" };
                    MenuButtonNames = new string[] { "Item_Chapter_Episode (1)" };
                    coinMaps = true;
                    StoryWinDiagnostic = true;
                }
                if (arg == "--tesl-offline-native-menu=modstory-long")
                {   // the many-acts sample story: its episode screen only
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "STORIES", "THE LONG ROAD", "The Long Road" };
                    MenuButtonNames = new string[0];
                }
                if (arg == "--tesl-offline-native-menu=puzzles")
                {
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "PUZZLES", "CAIUS' TRAINING" };
                    MenuButtonNames = new string[0];
                    coinMaps = true;
                }
                if (arg == "--tesl-offline-native-menu=tutorialplay" || arg == "--tesl-offline-native-menu=tutorialskipclose")
                {   // ENG-23 part 3: tutorialplay presses PLAY THE TUTORIAL, plays Ch1-Ch3 paced (no auto-win) and stays at the
                    // main menu; tutorialskipclose presses Skip and closes the game on the avatar screen (nothing may be written)
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    TutorialSkipDiagnostic = TutorialSkipCloseDiagnostic = arg.EndsWith("skipclose");
                }
                if (arg == "--tesl-offline-native-menu=tutorialskip")
                {   // ENG-23: a brand-new profile presses SKIP TO THE MAIN MENU in the first-start choice, then the client's own
                    // intro, avatar screen and name entry; the run stays at the main menu (the store step is left alone)
                    MenuLabels = new string[0];
                    MenuButtonNames = new string[0];
                    TutorialSkipDiagnostic = true;
                }
                if (arg == "--tesl-offline-native-menu=tutorial")
                {   // a new player's whole guided flow: the onboarding store and pack steps, then back into The Forgotten Hero
                    // (the onboarding enables only the button it points at, so the labels never compete)
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "STORIES", "THE FORGOTTEN HERO", "CHOOSE",
                        "STORE", "PACKS", "CORE SET", "CORE SET PACK", "OPEN", "OPEN PACKS", "DONE", "BACK" };
                    MenuButtonNames = new string[] { "Btn_Buy", "Item_Currency_Packs" };
                    if (StopAfterWin == null) StopAfterWin = "TFH_Act3_Chapter20";
                }
                if (arg == "--tesl-offline-native-menu=story")
                {
                    MenuLabels = new string[] { "PLAY", "SOLO PLAY", "STORIES", "THE FORGOTTEN HERO", "CHOOSE" };
                    MenuButtonNames = new string[0];
                    if (StopAfterWin == null) StopAfterWin = "TFH_Act3_Chapter20";
                }
            }
            // --tesl-offline-story-choice=<LABEL>[;<LABEL>]: story choice buttons to press (e.g. KILL), after the menu's own labels
            foreach (string arg in Environment.GetCommandLineArgs())
                if (arg.StartsWith("--tesl-offline-story-choice=", StringComparison.Ordinal))
                {
                    List<string> labels = new List<string>(MenuLabels);
                    // '_' stands for a space, so a label survives the launcher's unquoted arguments (USE_THE_HEART)
                    labels.AddRange(arg.Substring("--tesl-offline-story-choice=".Length).Replace('_', ' ').Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                    MenuLabels = labels.ToArray();
                }
            if (StoryJumpEvent != 0 && OneShot == null)
            {
                OneShotState = "MainMenu";
                OneShot = delegate {
                    string report = null;
                    EverlastingHost.Mutate(delegate(OfflinePlayerStateData d) { report = OfflineCampaignService.JumpBefore(d, StoryJumpEvent, StoryJumpMaster); });
                    Debug.Log("OFFLINE NATIVE: story jump to " + StoryJumpEvent + (StoryJumpMaster ? " (Master)" : "") + ": " + report);
                    ServicesManager sm = Pixelplacement.Singleton<ServicesManager>.Instance;
                    if (sm != null && sm.Campaign != null) sm.Campaign.Refresh();
                };
            }
        }

        private static bool AnyActive<T>() where T : MonoBehaviour
        {
            foreach (T x in UnityEngine.Object.FindObjectsOfType<T>()) if (x != null && x.isActiveAndEnabled) return true;
            return false;
        }

        private static IEnumerator Diagnose()
        {
            string prefix = Path.Combine(exportDirectory, "native-boot-");
            CheatCapturePrefix = prefix;
            StringBuilder texts = new StringBuilder("step\tseconds\tstate\ttext\n");
            float start = Time.realtimeSinceStartup;
            string last = null; int step = 0;
            StringBuilder parity = new StringBuilder("seconds\tserver_phase\tturns\tstatus\tserver_board\tclient_board\n");
            float resultAt = -1f; int results = 0;
            while (Time.realtimeSinceStartup - start < DiagnosticSeconds && step < DiagnosticSteps)
            {
                SPTESL.Simulation sim = OfflineNativeMatch.CurrentSimulation;
                bool inMatch = sim != null && sim.Players.Count == 2 && sim._gameState != null && sim._gameState.GamePhase == SPTESL.GamePhase.MainLoop;
                yield return new WaitForSeconds(inMatch ? 2f : 3f);
                OfflineGraphics.Mark("diag-step");
                if (inMatch && StopAfterWin != null && OfflineNativeMatch.ResultHistory.Contains(StopAfterWin + "=Win;"))
                {   // the finale was won and its ending shown; the driver pressed PLAY on the finished story again
                    Debug.Log("OFFLINE NATIVE: " + StopAfterWin + " was won; stopping before a replay.");
                    break;
                }
                if (inMatch) { yield return PaceHumanSeat(sim, parity, start); File.WriteAllText(prefix + "parity.tsv", parity.ToString()); }
                // Plays the first-run story chain; stops 150 s after the last result with no new match.
                if (OfflineNativeMatch.ResultsRecorded != results) { results = OfflineNativeMatch.ResultsRecorded; resultAt = Time.realtimeSinceStartup; }
                if (resultAt > 0f && !inMatch && Time.realtimeSinceStartup - resultAt > 150f) break;
                if (seed != null && results == 0 && OfflineNativeMatch.CurrentSimulation == null && Time.realtimeSinceStartup - start > SeededSeconds) break;
                List<string> visible = OfflineStoryDiagnostic.VisibleTexts();
                if (visible.Contains("Tap to open the Elder Scroll!")) AdvanceOnboarding();
                string state = CurrentState();
                if (OfflineTutorialSkipPopup.IsShowing && !TutorialChoiceLogged)
                {   // ENG-23 part 3: the profile file as the first-start choice finds it
                    TutorialChoiceLogged = true;
                    Debug.Log("OFFLINE TUTORIAL SKIP DIAGNOSTIC: choice shown; profile file " + ProfileFileHash());
                }
                if (TutorialSkipCloseDiagnostic && OfflineTutorialSkipPopup.SkipPending && state.StartsWith("AvatarPickerState"))
                {   // the player pressed Skip and closes the game on the avatar screen
                    yield return new WaitForSeconds(2f); yield return new WaitForEndOfFrame();
                    OfflineStoryDiagnostic.Capture(prefix + "avatar-close.png");
                    Debug.Log("OFFLINE TUTORIAL SKIP DIAGNOSTIC: closing on the avatar screen after Skip; profile file " + ProfileFileHash()
                        + "; skip backup " + (modState != null && File.Exists(modState.StoragePath + "." + OfflineTutorialSkip.BackupLabel + "-1") ? "present" : "absent"));
                    File.WriteAllText(prefix + "texts.tsv", texts.ToString());
                    System.Diagnostics.Process.GetCurrentProcess().Kill();
                }
                // countdown clocks (an event's "31:29:54") tick every second; a screen counts as settled without them
                string signature = state + "|" + System.Text.RegularExpressions.Regex.Replace(string.Join("|", visible.ToArray()), @"\b\d+:\d\d(:\d\d)?\b", "#");
                if (RewardFrames && rewardCaptures < 24)
                {
                    bool reward = AnyActive<ChapterEventRewardsWin>() || AnyActive<Rewards3d>();
                    if (reward && signature != lastRewardSignature)
                    {
                        lastRewardSignature = signature; afterReward = true; rewardCaptures++;
                        yield return new WaitForSeconds(1.5f); yield return new WaitForEndOfFrame();
                        OfflineStoryDiagnostic.Capture(prefix + "reward-" + rewardCaptures.ToString("00") + "-" + (AnyActive<ChapterEventRewardsWin>() ? "map" : "scroll") + ".png");
                        Debug.Log("OFFLINE NATIVE: reward frame " + rewardCaptures + " at step " + step + " (" + state + ")");
                    }
                    else if (!reward && afterReward)
                    {
                        afterReward = false; rewardCaptures++;
                        yield return new WaitForEndOfFrame();
                        OfflineStoryDiagnostic.Capture(prefix + "reward-" + rewardCaptures.ToString("00") + "-after.png");
                    }
                }
                if (signature == last)
                {
                    // Seeded menu runs: also keep a settled frame of a screen that stopped changing.
                    if (seed != null && !settledCaptured && !NoStepFrames) { settledCaptured = true; yield return new WaitForEndOfFrame(); OfflineStoryDiagnostic.Capture(prefix + "step" + step.ToString("00") + "-settled.png"); }
                    PressDialogButton(texts, step); continue;
                }
                settledCaptured = false;
                last = signature; step++;
                // the idle stop counts from the last screen change (a chapter's rewards, cinematics and deck pick outlast 150 s)
                if (resultAt > 0f) resultAt = Time.realtimeSinceStartup;
                float seconds = Time.realtimeSinceStartup - start;
                texts.Append(step).Append('\t').Append(seconds.ToString("0")).Append('\t').Append(state).Append("\t(state)\n");
                foreach (string line in visible) texts.Append(step).Append('\t').Append(seconds.ToString("0")).Append('\t').Append(state).Append('\t').AppendLine(line);
                // Interactable buttons (parent/name = label), to drive menu flows by their own controls.
                if (seed != null)
                    foreach (UnityEngine.UI.Button button in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>())
                        if (button.isActiveAndEnabled && button.interactable)
                            texts.Append(step).Append("\t-\t(button)\t").Append(button.transform.parent == null ? "" : button.transform.parent.name + "/")
                                .Append(button.name).Append(" = ").AppendLine(OfflineStoryDiagnostic.Label(button));
                File.WriteAllText(prefix + "texts.tsv", texts.ToString());
                yield return new WaitForEndOfFrame();
                if (!NoStepFrames) OfflineStoryDiagnostic.Capture(prefix + "step" + step.ToString("00") + ".png");
                if (PremiumPairFrames && !NoStepFrames)
                {
                    OfflinePremiumDiagnostic.Views(prefix, "step" + step.ToString("00"));
                    yield return new WaitForSeconds(1f);
                    yield return new WaitForEndOfFrame();
                    OfflineStoryDiagnostic.Capture(prefix + "step" + step.ToString("00") + "-1s.png");
                }
            }
            while (OfflineDeckGauntlet.Running) yield return new WaitForSeconds(5f); // it ends its own process; these limits cut it off at 300 s
            File.WriteAllText(prefix + "texts.tsv", texts.ToString());
            File.WriteAllText(prefix + "parity.tsv", parity.ToString());
            File.WriteAllText(prefix + "match.tsv", "field\tvalue\nscenario\t" + OfflineNativeMatch.CurrentScenarioName + "\nchapter_event\t"
                + OfflineNativeMatch.CurrentChapterEventId + "\nresult\t" + OfflineNativeMatch.LastResult + "\nhistory\t" + OfflineNativeMatch.ResultHistory
                + "\nwindy_moves\t" + StoryLaneRules.WindyMoves + "\nplunder_equips\t" + StoryLaneRules.PlunderEquips + "\n");
            Debug.Log("OFFLINE NATIVE DIAGNOSTIC COMPLETE: steps=" + step + " result=" + OfflineNativeMatch.LastResult);
            yield return new WaitForSeconds(1f);
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }

        // Diagnostic autoplay: the reconstructed strategy plays the human seat for a moment,
        // only while the client board matches the server (as Run-StoryDiagnostic -Autoplay).
        private static int mismatchStreak;
        private static bool ProphecyDiagnostic, prophecyDone;
        private static bool CheatDiagnostic, cheatsDone, ChoiceDiagnostic, choiceDone, EmoteDiagnostic, emoteDone, BoardMapDiagnostic, boardMapDone, ModeDiagnostic;
        private static int modeSnapshots, modeLastTurn = -1;
        private static int ChoiceCardId = -415371858; // Explore (action, DrawOne); choices-camel: Merchant's Camel (Summon, SelectOneToKeep)

        // Diagnostic: the human seat plays Explore through its own decision channel; frames show the hand, the client's
        // custom-choice popup and the result after choice 0.
        // Draws a card for the human (announced like a native draw) and plays it into lane 0 through the decision channel.
        private static IEnumerator DrawAndPlay(SPTESL.Simulation sim, SPTESL.PlayerState human, int cardId, StringBuilder parity)
        {
            SPTESL.TurnState t = sim._turnStateStack.Peek();
            int seat = t.ActivePlayerIndex;
            SPTESL.ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(sim, t);
            SPTESL.ServerCard card = null;
            sim.HistoryLog.StartEvent(CcgRpc.HistoryType.EventTrigger, human.NetId, SPTESL.CardNetUid.GetInvalid(), SPTESL.CardNetUid.GetInvalid(), -1);
            try
            {
                card = SPTESL.ServerCardCatalog.CreateCard(gs, cardId, false, SPTESL.GameZoneName.Deck, 0, SPTESL.CardInsertionType.Top, human.NetId, null, null);
                SPTESL.PlayerActions.DrawCards.StaticExecute(gs, human, 1, SPTESL.PlayerActions.DrawCards.DrawDeck.Self, SPTESL.ServerCardCatalog.MoveOperationType.DefaultDraw, false, true, -1);
                SPTESL.PlayerActions.SetMana.StaticExecute(gs, human, 10);
            }
            finally { sim.HistoryLog.EndEvent(); }
            OfflineDoubleCards.SplitHands(sim, t);
            t.CurrentCommandItem = sim.CardCatalog.GenerateCardCommandItem(human, sim.Players[1 - seat], sim.Players);
            sim.SendSequenceHistoryToClients();
            yield return new WaitForSeconds(3f);
            CcgRpc.CardCommandList list = t.CurrentCommandItem.CommandList;
            sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid,
                ActorCardNetUid = card.NetUid.Id, TargetCardNetUid = SPTESL.CardNetUid.GetInvalid().Id, EquipCardNetUid = SPTESL.CardNetUid.GetInvalid().Id, LaneIndex = 0 });
            yield return new WaitForSeconds(5f);
            parity.Append("-\tfirst\t-\t").Append(cardId).Append(" zone=").Append(card.CurrentGameZoneName).Append("\t\n");
        }

        private static IEnumerator PlayChoiceCard(SPTESL.Simulation sim, SPTESL.PlayerState human, StringBuilder parity)
        {
            // a friendly creature to target first; for Housecarl a Charge creature, which then attacks once (single-lunge frames)
            int friendlyId = ChoiceCardId == 207833797 ? ChargeCreatureId() : 620729069;
            if (ChoiceCardId == 1106955994 || ChoiceCardId == 207833797) yield return DrawAndPlay(sim, human, friendlyId, parity);
            SPTESL.TurnState t = sim._turnStateStack.Peek();
            int seat = t.ActivePlayerIndex;
            SPTESL.ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(sim, t);
            SPTESL.ServerCard card = null;
            sim.HistoryLog.StartEvent(CcgRpc.HistoryType.EventTrigger, human.NetId, SPTESL.CardNetUid.GetInvalid(), SPTESL.CardNetUid.GetInvalid(), -1);
            try
            {
                card = SPTESL.ServerCardCatalog.CreateCard(gs, ChoiceCardId, false, SPTESL.GameZoneName.Deck, 0, SPTESL.CardInsertionType.Top, human.NetId, null, null);
                // a native draw announces the card to the client (a bare CreateCard into the hand does not)
                SPTESL.PlayerActions.DrawCards.StaticExecute(gs, human, 1, SPTESL.PlayerActions.DrawCards.DrawDeck.Self, SPTESL.ServerCardCatalog.MoveOperationType.DefaultDraw, false, true, -1);
                SPTESL.PlayerActions.SetMana.StaticExecute(gs, human, 10);
            }
            finally { sim.HistoryLog.EndEvent(); }
            OfflineDoubleCards.SplitHands(sim, t);
            t.CurrentCommandItem = sim.CardCatalog.GenerateCardCommandItem(human, sim.Players[1 - seat], sim.Players);
            sim.SendSequenceHistoryToClients();
            yield return new WaitForSeconds(3f);
            OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "choice-hand.png");
            CcgRpc.CardCommandList list = t.CurrentCommandItem.CommandList;
            CcgRpc.CardCommandState command = null;
            foreach (CcgRpc.CardCommandState c in list.ValidCommands) if (c.CardNetUid == card.NetUid.Id) command = c;
            string log = "explore inHand=" + (card != null && card.CurrentGameZoneName == SPTESL.GameZoneName.Hand) + " playable=" + (command != null && (command.ValidCardCommandMask & 15) != 0);
            if (command != null)
            {
                // As the client sends it: a Summon that targets carries its target with the play (the first one offered).
                int target = command.PlayTargets.Count > 0 ? command.PlayTargets[0] : SPTESL.CardNetUid.GetInvalid().Id;
                log += " targets=" + command.PlayTargets.Count + " prompt=" + command.TargetingPromptLocKey + " lookup=" + CommandRestoration.PromptOf(card) + " effects=" + DescribeEffects(card.CardId) + " text=\"" + (string.IsNullOrEmpty(command.TargetingPromptLocKey) || LocalizationManager.Instance == null ? "" : LocalizationManager.Instance.GetText(command.TargetingPromptLocKey)) + "\"";
                CcgRpc.Decision play = new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id,
                    TargetCardNetUid = target, LaneIndex = 0, PositionIndex = target > 0 ? 1 : 0 };   // as GameNetworkManager.PlayCardWithTarget: no equip field, the drop slot (after the creature already there)
                sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(play);
                CommandLogOn = true;
                for (int f = 0; f < 12; f++) { yield return new WaitForSeconds(0.15f); OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "choice-burst-" + f + ".png"); }
                for (int shot = 1; shot <= 4; shot++)
                {
                    yield return new WaitForSeconds(4f);
                    OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "choice-popup-" + shot + ".png");
                    File.WriteAllText(CheatCapturePrefix + "choice-texts-" + shot + ".tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
                }
                CommandLogOn = false; File.WriteAllText(CheatCapturePrefix + "choice-commands.tsv", CommandLog.ToString());
                File.WriteAllText(CheatCapturePrefix + "choice-texts.tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
                SPTESL.TurnState top = sim._turnStateStack.Peek();
                CcgRpc.Decision choose = top.CurrentCommandItem == null ? null : OfflineConsumeChoices.Choose(top.CurrentCommandItem.CommandList);
                if (choose == null && top.CurrentCommandItem != null)   // a Summon's target prompt: its first target
                    foreach (CcgRpc.CardCommandState c in top.CurrentCommandItem.CommandList.ValidCommands)
                        if ((c.ValidCardCommandMask & (int)SPTESL.CardCommand.ChooseTarget) != 0 && c.PlayTargets.Count > 0)
                        {
                            log += " prompt=" + c.TargetingPromptLocKey + " cancel=" + ((c.ValidCardCommandMask & (int)SPTESL.CardCommand.DeclineToPlay) != 0) + " zoneAtPrompt=" + card.CurrentGameZoneName;
                            choose = new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = top.CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = c.CardNetUid, TargetCardNetUid = c.PlayTargets[0] };
                            break;
                        }
                log += " choiceOffered=" + (choose != null) + (choose == null ? "" : " choices=" + top.CurrentCommandItem.CommandList.ValidCommands[0].NumActionChoices);
                int hand = sim.CardCatalog.FindCardCount(SPTESL.GameZoneName.Hand, human.NetId);
                if (choose != null) sim.PlayerServiceClients[top.ActivePlayerIndex]._decisionMessages.Enqueue(choose);
                yield return new WaitForSeconds(5f);
                OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "choice-after.png");
                log += " hand " + hand + "->" + sim.CardCatalog.FindCardCount(SPTESL.GameZoneName.Hand, human.NetId) + " exploreZone=" + card.CurrentGameZoneName;
                if (ChoiceCardId == 207833797) { StringBuilder attack = new StringBuilder(); yield return AttackOnce(sim, human, friendlyId, attack); log += attack.ToString(); }
            }
            parity.Append("-\tchoices\t-\t").Append(log).Append("\t\n");
        }

        private static string DescribeCommands(SPTESL.Simulation sim)
        {
            SPTESL.TurnState t = sim._turnStateStack.Peek();
            if (t.CurrentCommandItem == null) return "no-commands seq=" + (t.CurrentSequence != null) + " stack=" + sim._turnStateStack.Count;
            CcgRpc.CardCommandList list = t.CurrentCommandItem.CommandList;
            StringBuilder b = new StringBuilder("list=" + list.ListUid + " must=" + list.MustSelectCommand + " seq=" + (t.CurrentSequence != null) + " stack=" + sim._turnStateStack.Count + " n=" + list.ValidCommands.Count);
            foreach (CcgRpc.CardCommandState c in list.ValidCommands)
            {
                SPTESL.ServerCard sc = sim.CardCatalog.FindDynamicCard(new SPTESL.CardNetUid(c.CardNetUid));
                b.Append(" [").Append(sc == null ? c.CardNetUid.ToString() : sc.GetCardName() + "@" + sc.CurrentGameZoneName).Append(" mask=").Append(c.ValidCardCommandMask)
                    .Append(" play=").Append(c.PlayTargets.Count).Append(" abil=").Append(c.ActiveAbilityTargets.Count).Append(" prompt=").Append(c.TargetingPromptLocKey).Append("]");
            }
            return b.ToString();
        }

        // History items sent to the human (from index `from`) that carry the card, with the zones they put it in.
        private static string DescribeHistory(SPTESL.Simulation sim, int seat, int netUid, ref int from)
        {
            List<CcgRpc.HistoryItem> queue = new List<CcgRpc.HistoryItem>(sim.HistoryLog.GenerateFullReplayForPlayer(sim.PlayerServiceClients[seat], SPTESL.HistoryLog.FullGameStateSendRule.Exclude).Queue);
            StringBuilder b = new StringBuilder();
            for (int i = Math.Max(0, from); i < queue.Count; i++)
            {
                CcgRpc.HistoryItem h = queue[i];
                string zones = "";
                foreach (CcgRpc.HistoryCard c in h.AffectedCardsArray) if (c.CardNetUid == netUid) zones += (SPTESL.GameZoneName)c.CurrentPosition.GameZoneName + ",";
                bool header = h.Type.ToString().StartsWith("Event", StringComparison.Ordinal) || h.Type == CcgRpc.HistoryType.EventFooter || h.Type == CcgRpc.HistoryType.CardCommandList;
                if (header || zones.Length > 0 || h.ActorCardNetUid == netUid) b.Append(h.Type).Append(zones.Length > 0 ? "(" + zones.TrimEnd(',') + ")" : "").Append(' ');
            }
            from = queue.Count;
            return b.ToString();
        }

        private static CcgRpc.CardCommandState FirstCommand(SPTESL.TurnState t, Predicate<CcgRpc.CardCommandState> match)
        {
            if (t.CurrentCommandItem != null) foreach (CcgRpc.CardCommandState c in t.CurrentCommandItem.CommandList.ValidCommands) if (match(c)) return c;
            return null;
        }

        private static IEnumerator BetrayOnce(SPTESL.Simulation sim, SPTESL.PlayerState human, StringBuilder parity)
        {
            int DrainBlood = BetrayCardId;
            int seat = sim.Players.IndexOf(human);
            StringBuilder log = new StringBuilder("scenario=" + OfflineNativeMatch.CurrentScenarioName);
            // the puzzle's intro ("Win this turn." / OK) is up first: press its OK as a player does, then let the board settle
            for (int wait = 0; wait < 40; wait++)
            {
                yield return new WaitForSeconds(1f);
                UnityEngine.UI.Button ok = null;
                foreach (UnityEngine.UI.Button button in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>())
                    if (button.isActiveAndEnabled && button.interactable && OfflineStoryDiagnostic.Label(button) == "OK") ok = button;
                if (ok != null) { log.Append(" introOk@").Append(wait); ok.onClick.Invoke(); yield return new WaitForSeconds(2f); }
                else if (wait >= 8) break;
            }
            yield return new WaitForSeconds(3f);
            SPTESL.ServerCard spell = sim.CardCatalog.FindCardInDynamicZone(delegate(SPTESL.ServerCard c) { return c.CardId == DrainBlood; }, human.NetId, SPTESL.GameZoneName.Hand);
            if (spell == null) { parity.Append("-\tbetray\t-\tno Drain Blood in hand\t\n"); yield break; }
            int seen = 0;
            DescribeHistory(sim, seat, spell.NetUid.Id, ref seen);
            OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "betray-0-start.png");
            log.Append(" | start ").Append(DescribeCommands(sim));
            CcgRpc.CardCommandList list = sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
            CcgRpc.CardCommandState play = null;
            foreach (CcgRpc.CardCommandState c in list.ValidCommands) if (c.CardNetUid == spell.NetUid.Id && (c.ValidCardCommandMask & 15) != 0) play = c;
            if (play == null) { parity.Append("-\tbetray\t-\t").Append(log).Append(" Drain Blood not playable\t\n"); yield break; }
            // the first enemy creature it may target (the puzzle's), as the client sends a targeted action: target, its lane, position 0
            int target = play.PlayTargets.Count > 0 ? play.PlayTargets[0] : SPTESL.CardNetUid.GetInvalid().Id;
            foreach (int uid in play.PlayTargets)
            {
                SPTESL.ServerCard sc = sim.CardCatalog.FindDynamicCard(new SPTESL.CardNetUid(uid));
                if (sc != null && sc.OwnerNetId != human.NetId && sc.CurrentGameZoneName == SPTESL.GameZoneName.CreatureBoard) { target = uid; break; }
            }
            SPTESL.ServerCard first = sim.CardCatalog.FindDynamicCard(new SPTESL.CardNetUid(target));
            log.Append(" | play at ").Append(first == null ? "?" : first.GetCardName() + " hp" + first.CurrentHealth);
            sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = spell.NetUid.Id,
                TargetCardNetUid = target, LaneIndex = first == null ? 0 : first.CurrentLaneIndex, PositionIndex = 0 });
            yield return new WaitForSeconds(6f);
            OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "betray-1-offer.png");
            File.WriteAllText(CheatCapturePrefix + "betray-1-texts.tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
            log.Append(" | offer ").Append(DescribeCommands(sim)).Append(" spell@").Append(spell.CurrentGameZoneName).Append(" history: ").Append(DescribeHistory(sim, seat, spell.NetUid.Id, ref seen));
            SPTESL.TurnState t = sim._turnStateStack.Peek();
            CcgRpc.CardCommandState offer = t.CurrentCommandItem == null ? null : FirstCommand(t, delegate(CcgRpc.CardCommandState c) { return (c.ValidCardCommandMask & (int)SPTESL.CardCommand.BetrayChoice) != 0; });
            if (offer == null || offer.ActiveAbilityTargets.Count == 0) { parity.Append("-\tbetray\t-\t").Append(log).Append(" no Betray offer\t\n"); yield break; }
            // GameNetworkManager.BetrayChoice: the action as actor, the sacrifice in DiscardCardNetUids
            CcgRpc.Decision betray = new CcgRpc.Decision { Type = CcgRpc.DecisionType.Betray, CommandUid = t.CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = offer.CardNetUid };
            betray.DiscardCardNetUids.Add(offer.ActiveAbilityTargets[0]);
            SPTESL.ServerCard fodder = sim.CardCatalog.FindDynamicCard(new SPTESL.CardNetUid(offer.ActiveAbilityTargets[0]));
            log.Append(" | sacrifice ").Append(fodder == null ? "?" : fodder.GetCardName());
            sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(betray);
            for (int f = 0; f < 8; f++) { yield return new WaitForSeconds(0.5f); OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "betray-2-burst-" + f + ".png"); }
            yield return new WaitForSeconds(3f);
            OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "betray-2-replay.png");
            File.WriteAllText(CheatCapturePrefix + "betray-2-texts.tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
            log.Append(" | replay ").Append(DescribeCommands(sim)).Append(" spell@").Append(spell.CurrentGameZoneName).Append(" history: ").Append(DescribeHistory(sim, seat, spell.NetUid.Id, ref seen));
            t = sim._turnStateStack.Peek();
            CcgRpc.CardCommandState replay = t.CurrentCommandItem == null ? null : FirstCommand(t, delegate(CcgRpc.CardCommandState c) { return c.CardNetUid == spell.NetUid.Id; });
            if (replay != null)
            {
                int again = replay.PlayTargets.Count > 0 ? replay.PlayTargets[0] : SPTESL.CardNetUid.GetInvalid().Id;
                foreach (int uid in replay.PlayTargets)
                {
                    SPTESL.ServerCard sc = sim.CardCatalog.FindDynamicCard(new SPTESL.CardNetUid(uid));
                    if (sc != null && sc.OwnerNetId != human.NetId && sc.CurrentGameZoneName == SPTESL.GameZoneName.CreatureBoard) { again = uid; break; }
                }
                SPTESL.ServerCard second = sim.CardCatalog.FindDynamicCard(new SPTESL.CardNetUid(again));
                log.Append(" | replay at ").Append(second == null ? "?" : second.GetCardName());
                sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = t.CurrentCommandItem.CommandList.ListUid,
                    ActorCardNetUid = spell.NetUid.Id, TargetCardNetUid = again, LaneIndex = second == null ? 0 : second.CurrentLaneIndex, PositionIndex = 0 });
                yield return new WaitForSeconds(6f);
                OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "betray-3-after.png");
                log.Append(" | after ").Append(DescribeCommands(sim)).Append(" spell@").Append(spell.CurrentGameZoneName).Append(" history: ").Append(DescribeHistory(sim, seat, spell.NetUid.Id, ref seen));
            }
            else log.Append(" | no replay command");
            Debug.Log("OFFLINE NATIVE BETRAY: " + log);
            parity.Append("-\tbetray\t-\t").Append(log).Append("\t\n");
        }

        private static bool CardHasCharge(SPTESL.Card c)
        {
            SPTESL.Attribute a = c.EntityAttributes.Find(delegate(SPTESL.Attribute x) { return x.Name == SPTESL.AttributeType.Charge; });
            return a is SPTESL.BoolAttribute ? ((SPTESL.BoolAttribute)a).Value : a is SPTESL.IntAttribute && ((SPTESL.IntAttribute)a).Value > 0;
        }

        private static int ChargeCreatureId()
        {
            // the first collectible creature that has Charge itself (so it can attack the turn it is played)
            foreach (SPTESL.CardSet set in SPTESL.GameManager.Instance.Config.CardCollection)
                foreach (SPTESL.Card c in set.Cards)
                    if (c != null && c.Production && c.Definition == "Creature" && CardHasCharge(c))
                    {
                        Debug.Log("OFFLINE NATIVE: attack diagnostic uses Charge creature " + c.Name + " (" + c.ResourceId.Id + ")");
                        return c.ResourceId.Id;
                    }
            return 620729069;
        }

        // Diagnostic: the human's creature attacks the enemy avatar once through the decision channel; a burst of frames shows the
        // lunge, and the sent history is checked for exactly one attack item (DO_ATTACK or END_ATTACK) for that attacker.
        private static IEnumerator AttackOnce(SPTESL.Simulation sim, SPTESL.PlayerState human, int attackerId, StringBuilder log)
        {
            yield return new WaitForSeconds(2f);
            SPTESL.TurnState t = sim._turnStateStack.Peek();
            if (t.CurrentCommandItem == null) { log.Append(" attack=no-commands"); yield break; }
            SPTESL.ServerCard victim = null;
            if (CancelAttackDiagnostic)
            {   // an enemy creature in the attacker's lane, and a trigger on the attacker that destroys its target when it attacks
                SPTESL.ServerCard source = sim.CardCatalog.FindCardInDynamicZone(delegate(SPTESL.ServerCard c) { return c.CardId == attackerId; }, human.NetId, SPTESL.GameZoneName.CreatureBoard);
                if (source == null) { log.Append(" attack=no-attacker"); yield break; }
                int seat = sim.Players.IndexOf(human);
                SPTESL.ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(sim, t);
                sim.HistoryLog.StartEvent(CcgRpc.HistoryType.EventTrigger, human.NetId, SPTESL.CardNetUid.GetInvalid(), SPTESL.CardNetUid.GetInvalid(), -1);
                // CreateToken, not CreateCard: only this one tells the client about the creature
                SPTESL.GameZone.Position place = sim.CardCatalog.FindInsertionPosition(sim.Players[1 - seat].NetId, SPTESL.GameZoneName.CreatureBoard, source.CurrentLaneIndex, SPTESL.CardInsertionType.Bottom);
                try
                {
                    List<SPTESL.ServerCard> made = SPTESL.PlayerActions.CreateToken.StaticExecute(gs, null, SPTESL.GameManager.Instance.GetCard(620729069), false,
                        SPTESL.GameZoneType.Board, place, sim.Players[1 - seat].NetId, 1, -1, null);
                    victim = made != null && made.Count == 1 ? made[0] : null;
                }
                finally { sim.HistoryLog.EndEvent(); }
                if (victim == null) { log.Append(" attack=no-victim"); yield break; }
                sim.SendSequenceHistoryToClients();
                SPTESL.TriggeredEffect trigger = new SPTESL.TriggeredEffect { TriggerType = SPTESL.EffectTriggerType.WhenCardAttacks,
                    SortOrder = SPTESL.TriggerSortOrder.EndOfActiveQueue, ClientTargetingType = SPTESL.PlayTargetingType.NoTarget, EffectGroup = new SPTESL.EffectGroup() };
                trigger.TriggerCardRequirements.Add(new SPTESL.CardRequirements.EventRoleRequirement { LhsCard = SPTESL.CardRole.Inciter,
                    Conditional = new SPTESL.CardConditionals.CardRoleType { Check = SPTESL.CardConditionals.CardRoleType.Requirement.Is, Role = SPTESL.CardRole.Self } });
                SPTESL.CardEffectAction destroy = new SPTESL.CardEffectAction { Action = new SPTESL.CardActions.Destroy { Sacrifice = false } };
                destroy.Selectors.Add(new SPTESL.CardConditionals.CardRoleType { Check = SPTESL.CardConditionals.CardRoleType.Requirement.Is, Role = SPTESL.CardRole.EventTarget });
                SPTESL.Effect effect = new SPTESL.Effect(); effect.CardActions.Add(destroy); trigger.EffectGroup.Effects.Add(effect);
                source.TriggeredEffects.Add(trigger);
                t.CurrentCommandItem = sim.CardCatalog.GenerateCardCommandItem(human, sim.Players[1 - seat], sim.Players);
                yield return new WaitForSeconds(2f);
            }
            CcgRpc.CardCommandList list = t.CurrentCommandItem.CommandList;
            CcgRpc.CardCommandState command = null; SPTESL.ServerCard attacker = null;
            foreach (CcgRpc.CardCommandState c in list.ValidCommands)
            {
                SPTESL.ServerCard sc = sim.CardCatalog.FindDynamicCard(new SPTESL.CardNetUid(c.CardNetUid));
                if (sc != null && sc.CardId == attackerId && (c.ValidCardCommandMask & (int)SPTESL.CardCommand.Attack) != 0 && c.AttackTargets.Count > 0) { command = c; attacker = sc; }
            }
            if (command == null)
            {
                log.Append(" attack=not-offered");
                foreach (CcgRpc.CardCommandState c in list.ValidCommands)
                {
                    SPTESL.ServerCard sc = sim.CardCatalog.FindDynamicCard(new SPTESL.CardNetUid(c.CardNetUid));
                    if (sc != null && sc.CardId == attackerId) log.Append(" mask=").Append(c.ValidCardCommandMask).Append(" targets=").Append(c.AttackTargets.Count).Append(" zone=").Append(sc.CurrentGameZoneName);
                }
                yield break;
            }
            if (victim != null && !command.AttackTargets.Contains(victim.NetUid.Id))
            {
                log.Append(" attack=victim-not-a-target victim=").Append(victim.NetUid.Id).Append(" targets=");
                foreach (int uid in command.AttackTargets) log.Append(uid).Append(',');
                yield break;
            }
            int target = command.AttackTargets[0];
            foreach (int uid in command.AttackTargets)
            {
                SPTESL.ServerCard sc = sim.CardCatalog.FindDynamicCard(new SPTESL.CardNetUid(uid));
                if (sc != null && (victim != null ? sc == victim : sc.CurrentGameZoneName == SPTESL.GameZoneName.AvatarBoard)) target = uid;
            }
            sim.PlayerServiceClients[t.ActivePlayerIndex]._decisionMessages.Enqueue(new CcgRpc.Decision { Type = CcgRpc.DecisionType.Attack, CommandUid = list.ListUid,
                ActorCardNetUid = attacker.NetUid.Id, TargetCardNetUid = target });
            for (int f = 0; f < 24; f++) { yield return new WaitForSeconds(0.1f); OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "attack-burst-" + f.ToString("00") + ".png"); }
            yield return new WaitForSeconds(2f);
            OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "attack-after.png");
            int prep = 0, strike = 0, end = 0, cancelled = 0;
            foreach (CcgRpc.HistoryItem h in sim.HistoryLog.GenerateFullReplayForPlayer(sim.PlayerServiceClients[t.ActivePlayerIndex], SPTESL.HistoryLog.FullGameStateSendRule.Exclude).Queue)
            {
                if (h.ActorCardNetUid != attacker.NetUid.Id) continue;
                if (h.Type == CcgRpc.HistoryType.ActionPrepAttack) prep++;
                if (h.Type == CcgRpc.HistoryType.ActionDoAttack) strike++;
                if (h.Type == CcgRpc.HistoryType.ActionEndAttack) end++;
                if (h.Type == CcgRpc.HistoryType.ActionCancelAttack) cancelled++;
            }
            log.Append(" attack=").Append(attacker.GetCardName()).Append(" target=").Append(target).Append(" prep=").Append(prep).Append(" do=").Append(strike).Append(" end=").Append(end)
                .Append(" cancel=").Append(cancelled).Append(victim != null ? " victim=" + victim.GetCardName() + " victimZone=" + victim.CurrentGameZoneName : "");
        }
        // Diagnostic: the human's rune breaks on the AI's turn with a Prophecy on top of the deck. The client must show its
        // Prophecy window (frames + texts), and the free play must resolve and hand the turn back to the AI.
        private static IEnumerator HumanProphecy(SPTESL.Simulation sim, SPTESL.PlayerState human, StringBuilder parity)
        {
            int seat = sim.Players.IndexOf(human);
            SPTESL.TurnState t = sim._turnStateStack.Peek();
            SPTESL.ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(sim, t);
            SPTESL.ServerCard avatar = sim.CardCatalog.FindCardInDynamicZone(delegate(SPTESL.ServerCard c) { return c.HasSubtype(SPTESL.CardSubtype.Avatar); }, human.NetId, SPTESL.GameZoneName.AvatarBoard);
            int health = avatar == null ? 0 : avatar.CurrentHealth, target = 5 * ((health - 1) / 5);
            string log = "health " + health + "->" + target + " runes " + human.QueryAttribute(SPTESL.AttributeType.NumRunes).Value;
            if (avatar == null || target <= 0) { parity.Append("-\tprophecy\t-\tskipped: ").Append(log).Append("\t\n"); yield break; }
            SPTESL.ServerCard card = null;
            sim.HistoryLog.StartEvent(CcgRpc.HistoryType.EventTrigger, sim.CurrentPlayer.NetId, SPTESL.CardNetUid.GetInvalid(), SPTESL.CardNetUid.GetInvalid(), -1);
            try
            {
                card = SPTESL.ServerCardCatalog.CreateCard(gs, NativeKeywordRules.LurkingCrocodileId, false, SPTESL.GameZoneName.Deck, 0, SPTESL.CardInsertionType.Top, human.NetId, null, null);
                SPTESL.PlayerActions.DamageAvatarOfPlayer.StaticExecute(gs, null, human, health - target, -1);
            }
            finally { sim.HistoryLog.EndEvent(); }
            sim.SendSequenceHistoryToClients();
            bool window = false;
            for (int i = 0; i < 60 && !window; i++)
            {
                yield return new WaitForSeconds(0.25f);
                SPTESL.TurnState top = sim._turnStateStack.Peek();
                window = sim._turnStateStack.Count == 2 && top.ActivePlayerIndex == seat && top.CurrentCommandItem != null && top.CurrentSequence == null
                    && card.CurrentGameZoneName == SPTESL.GameZoneName.Prophecy;
            }
            log += " window=" + window + " zone=" + card.CurrentGameZoneName + " depth=" + sim._turnStateStack.Count;
            for (int f = 0; f < 6; f++) { yield return new WaitForSeconds(0.5f); OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "prophecy-window-" + f + ".png"); }
            yield return new WaitForSeconds(0.5f);
            File.WriteAllText(CheatCapturePrefix + "prophecy-window-texts.tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
            if (window)
            {
                SPTESL.TurnState top = sim._turnStateStack.Peek();
                CcgRpc.CardCommandList list = top.CurrentCommandItem.CommandList;
                CcgRpc.Decision play = DecisionRestoration.ChooseDecision(sim, list);
                log += " offered=" + list.ValidCommands.Count + " decision=" + (play == null ? "none" : play.Type.ToString());
                if (play != null) sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(play);
                for (int i = 0; i < 40 && sim._turnStateStack.Count != 1; i++) yield return new WaitForSeconds(0.25f);
                yield return new WaitForSeconds(3f);
                OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "prophecy-after.png");
                yield return new WaitForSeconds(0.5f);
                log += " after: zone=" + card.CurrentGameZoneName + " depth=" + sim._turnStateStack.Count + " active="
                    + (sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == human ? "human" : "ai")
                    + " parity=" + (OfflineStoryDiagnostic.ServerBoard(sim) == OfflineStoryDiagnostic.ClientBoard() ? "match" : "differs");
            }
            parity.Append("-\tprophecy\t-\t").Append(log).Append("\t\n");
        }
        private static string DescribeEffects(int cardId)
        {
            SPTESL.Card def = SPTESL.GameManager.Instance.Config.FindCardById(cardId);
            if (def == null) return "no card";
            List<string> parts = new List<string>();
            foreach (SPTESL.TriggeredEffect e in def.TriggeredEffects) parts.Add(e.TriggerType + "/" + e.ClientTargetingType + "/'" + e.TargetingPrompt.RawKey + "'");
            return parts.Count + "[" + string.Join(";", parts.ToArray()) + "]";
        }
        private static string CheatCapturePrefix;
        private static bool StoryWinDiagnostic;
        private static IEnumerator PaceHumanSeat(SPTESL.Simulation sim, StringBuilder parity, float start)
        {
            SPTESL.PlayerState human = sim.Players.Find(delegate(SPTESL.PlayerState p) { return p.PlayerType == (int)SPTESL.PlayerType.Normal; });
            if (human == null) yield break;
            if (ProphecyDiagnostic && !prophecyDone && OfflineCheats.Unavailable(sim) == null && sim._turnStateStack.Count == 1)
            {
                SPTESL.TurnState t = sim._turnStateStack.Peek();
                // the first settled moment of either turn (AI turns rarely sit still at a 2 s tick)
                if (t.Phase == SPTESL.TurnPhase.PlayCards && t.CurrentSequence == null)
                {
                    prophecyDone = true;
                    yield return HumanProphecy(sim, human, parity);
                    yield break;
                }
            }
            if (OfflineScriptDiagnostic.Ready(sim, human)) { yield return OfflineScriptDiagnostic.Run(sim, human, CheatCapturePrefix); yield break; }
            if (BetrayDiagnostic && !betrayDone && sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == human && sim._turnStateStack.Peek().Phase == SPTESL.TurnPhase.PlayCards
                && sim._turnStateStack.Peek().CurrentSequence == null && sim._turnStateStack.Peek().CurrentCommandItem != null)
            {
                betrayDone = true;
                yield return BetrayOnce(sim, human, parity);
                yield break;
            }
            if (ChoiceDiagnostic && !choiceDone && OfflineCheats.Unavailable(sim) == null && sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == human)
            {
                choiceDone = true;
                yield return PlayChoiceCard(sim, human, parity);
                yield break;
            }
            // modstory: the story flow is under test, not the autopilot; the human wins with the offline Win cheat on turn 3.
            if (StoryWinDiagnostic && OfflineCheats.Unavailable(sim) == null && sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == human
                && human.QueryAttribute(SPTESL.AttributeType.TurnCount).Value >= 3)
            {
                parity.Append("cheat win ").Append(OfflineCheats.Apply(sim, OfflineCheats.MatchCheat.Win) ?? "ok").AppendLine();
                yield break;
            }
            if (ModeDiagnostic && modeSnapshots < 2 && OfflineCheats.Unavailable(sim) == null && sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == human
                && human.QueryAttribute(SPTESL.AttributeType.TurnCount).Value != modeLastTurn)
            {
                modeLastTurn = human.QueryAttribute(SPTESL.AttributeType.TurnCount).Value;
                modeSnapshots++;
                yield return new WaitForSeconds(2.5f);
                OfflineStoryDiagnostic.Capture(Path.Combine(exportDirectory, "mode-" + modeSnapshots + ".png"));
                StringBuilder m = new StringBuilder("what\tvalue\n");
                m.Append("mode\t").Append(OfflineModes.Active == null ? "none" : OfflineModes.Active.Key).Append('\n');
                m.Append("scenario\t").Append(OfflineNativeMatch.CurrentScenarioName).Append('\n');
                m.Append("ai opponent\t").Append(OfflineOpponents.Current == null ? "none" : OfflineOpponents.Current.Key).Append('\n');
                m.Append("counters\tturns ").Append(OfflineModes.TurnsSeen).Append(" placed ").Append(OfflineModes.CardsPlaced).Append(" rules ").Append(OfflineModes.RulesApplied).Append('\n');
                foreach (SPTESL.PlayerState p in sim.Players)
                {
                    string who = p.PlayerType == (int)SPTESL.PlayerType.Normal ? "player" : "opponent";
                    SPTESL.ServerCard avatar = sim.CardCatalog.FindCardInDynamicZone(delegate(SPTESL.ServerCard c) { return c.HasSubtype(SPTESL.CardSubtype.Avatar); }, p.NetId, SPTESL.GameZoneName.AvatarBoard);
                    m.Append(who).Append("\thealth ").Append(avatar == null ? -1 : avatar.CurrentHealth).Append(" maxMagicka ").Append(avatar == null ? -1 : avatar.QueryAttribute(SPTESL.AttributeType.MaxMana).Value)
                     .Append(" runes ").Append(p.QueryAttribute(SPTESL.AttributeType.NumRunes).Value).Append(" hand ").Append(sim.CardCatalog.FindCardCount(SPTESL.GameZoneName.Hand, p.NetId)).Append('\n');
                    for (int lane = 0; lane < 2; lane++)
                    {
                        int laneIndex = lane;
                        List<SPTESL.ServerCard> cards = sim.CardCatalog.GatherCardsInZone(delegate(SPTESL.ServerCard c) { return c.CurrentLaneIndex == laneIndex; }, p.NetId, SPTESL.GameZoneName.CreatureBoard);
                        List<string> names = new List<string>();
                        foreach (SPTESL.ServerCard c in cards) { SPTESL.Card def = SPTESL.GameManager.Instance.Config.FindCardById(c.CardId); names.Add(def == null ? c.CardId.ToString() : def.Name); }
                        m.Append(who).Append("\tlane").Append(lane + 1).Append(' ').Append(string.Join(", ", names.ToArray())).Append('\n');
                    }
                }
                File.AppendAllText(Path.Combine(exportDirectory, "mode-check.tsv"), "snapshot " + modeSnapshots + "\n" + m.ToString());
                yield return new WaitForSeconds(2f);   // the capture is written at the end of a frame
                if (modeSnapshots == 1)
                {   // end the human's turn through the client's own end-turn input so the AI plays one turn
                    SPTESL.BoardInputController board = UnityEngine.Object.FindObjectOfType<SPTESL.BoardInputController>();
                    if (board != null) AccessTools.Method(typeof(SPTESL.BoardInputController), "OnButtonActionClicked").Invoke(board, new object[] { SPTESL.BoardInputController.InputCommandType.Action_EndTurn });
                }
                yield break;
            }
            if (BoardMapDiagnostic && !boardMapDone && OfflineCheats.Unavailable(sim) == null && sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == human)
            {
                boardMapDone = true;
                yield return OfflineBoardMap.Diagnose(exportDirectory);
                yield break;
            }
            if (EmoteDiagnostic && !emoteDone && OfflineCheats.Unavailable(sim) == null && sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == human)
            {
                emoteDone = true;
                SPTESL.BoardInputController board = UnityEngine.Object.FindObjectOfType<SPTESL.BoardInputController>();
                int before = OfflineEmotes.AiEmotesSent;
                UserEmotesWin wheel = UnityEngine.Object.FindObjectOfType<UserEmotesWin>();
                if (wheel == null) foreach (UserEmotesWin w in Resources.FindObjectsOfTypeAll<UserEmotesWin>()) if (w.gameObject.scene.IsValid()) wheel = w;
                if (wheel != null)
                {
                    wheel.EmoteUi_Show(true);
                    yield return new WaitForSeconds(1.2f);
                    OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "emote-panel.png");
                    File.WriteAllText(CheatCapturePrefix + "emote-panel.tsv", OfflineEmotes.DescribeWheel(wheel));
                    if (OfflineExtraEmotes.For(OfflineExtraEmotes.PlayerPackage()).Count > 0)
                    {   // the "More" page, then the first extra through its own button (FindButtonEmoteType -> Emote_TryToSend)
                        yield return new WaitForSeconds(0.5f);   // the capture is written at the end of the frame
                        OfflineExtraEmotes.Turn(wheel, 1);
                        yield return new WaitForSeconds(0.8f);
                        OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "emote-panel-more.png");
                        File.WriteAllText(CheatCapturePrefix + "emote-panel-more.tsv", OfflineEmotes.DescribeWheel(wheel));
                        UnityEngine.UI.Button[] emoteButtons = (UnityEngine.UI.Button[])AccessTools.Field(typeof(UserEmotesWin), "EmoteButtons").GetValue(wheel);
                        int extrasBefore = OfflineEmotes.AiEmotesSent;
                        emoteButtons[0].onClick.Invoke();
                        yield return new WaitForSeconds(1.2f);
                        OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "emote-extra.png");
                        File.WriteAllText(CheatCapturePrefix + "emote-extra-texts.tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
                        yield return new WaitForSeconds(3.5f);
                        OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "emote-extra-reply.png");
                        File.WriteAllText(CheatCapturePrefix + "emote-extra-reply-texts.tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
                        parity.Append("-\textra-emotes\t-\tpage " + OfflineExtraEmotes.Page + " extras " + OfflineExtraEmotes.For(OfflineExtraEmotes.PlayerPackage()).Count
                            + " aiEmotes " + extrasBefore + "->" + OfflineEmotes.AiEmotesSent + "\t\n");
                        OfflineExtraEmotes.Page = 0;
                        yield return new WaitForSeconds(10f);   // the panel's own rate limit (2 per 10 s)
                    }
                    else wheel.EmoteUi_Show(false);
                    yield return new WaitForSeconds(0.6f);
                }
                if (board != null) AccessTools.Method(typeof(SPTESL.BoardInputController), "HandleOnUserEmote").Invoke(board, new object[] { SPTESL.UserEmoteType.Hello });
                yield return new WaitForSeconds(1f);
                OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "emote-player.png");
                File.WriteAllText(CheatCapturePrefix + "emote-player-texts.tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
                for (int shot = 1; shot <= 5; shot++)
                {
                    yield return new WaitForSeconds(2f);
                    OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "emote-ai-" + shot + ".png");
                    File.WriteAllText(CheatCapturePrefix + "emote-ai-texts-" + shot + ".tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
                }
                parity.Append("-\temote-settings\t-\tautoMute=" + Pixelplacement.Singleton<SettingsManager>.Instance.AutoMuteEmotes + "\t\n");
                parity.Append("-\temotes\t-\tboard=" + (board != null) + " aiEmotes " + before + "->" + OfflineEmotes.AiEmotesSent + "\t\n");
            }
            if (AutoWinDiagnostic && OfflineCheats.Unavailable(sim) == null && sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == human)
            {
                yield return new WaitForSeconds(2f);
                if (OfflineCheats.Unavailable(sim) == null)
                {
                    OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "autowin-" + OfflineNativeMatch.ResultsRecorded + ".png");
                    parity.Append("-\tautowin\t-\t").Append(OfflineCheats.Apply(sim, OfflineCheats.MatchCheat.Win) ?? "won").Append("\t\n");
                }
            }
            if (CheatDiagnostic && !cheatsDone && OfflineCheats.Unavailable(sim) == null && sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == human)
            {
                cheatsDone = true;
                yield return new WaitForEndOfFrame();
                OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "cheat-before.png");
                int mana = human.QueryAttribute(SPTESL.AttributeType.Mana).Value;
                int hand = sim.CardCatalog.FindCardCount(SPTESL.GameZoneName.Hand, human.NetId);
                string a = OfflineCheats.Apply(sim, OfflineCheats.MatchCheat.Magicka), b = OfflineCheats.Apply(sim, OfflineCheats.MatchCheat.Draw);
                parity.Append("-\tcheats\t-\t").Append(a ?? "magicka ok").Append(" / ").Append(b ?? "draw ok").Append("\tmagicka ").Append(mana).Append("->")
                    .Append(human.QueryAttribute(SPTESL.AttributeType.Mana).Value).Append(" hand ").Append(hand).Append("->")
                    .Append(sim.CardCatalog.FindCardCount(SPTESL.GameZoneName.Hand, human.NetId)).Append("\t\n");
                yield return new WaitForSeconds(4f);
                OfflineStoryDiagnostic.Capture(CheatCapturePrefix + "cheat-after.png");
                File.WriteAllText(CheatCapturePrefix + "cheat-texts.tsv", string.Join("\n", OfflineStoryDiagnostic.VisibleTexts().ToArray()));
            }
            human.IsHuman = true;
            string server = OfflineStoryDiagnostic.ServerBoard(sim), client = OfflineStoryDiagnostic.ClientBoard();
            bool same = server == client;
            int turns = sim.Players[0].QueryAttribute(SPTESL.AttributeType.TurnCount).Value + sim.Players[1].QueryAttribute(SPTESL.AttributeType.TurnCount).Value;
            parity.Append((Time.realtimeSinceStartup - start).ToString("0")).Append('\t').Append(sim._gameState.GamePhase).Append('\t').Append(turns)
                .Append('\t').Append(same ? "match" : "differs").Append('\t').Append(server).Append('\t').Append(client ?? "no-board")
                .Append('\t').AppendLine("human_magicka=" + human.QueryAttribute(SPTESL.AttributeType.Mana).Value);
            // A board that never converges is a bug to report (parity "differs"), but must not stall
            // the run: after 20 differing ticks (~40 s) the seat is released anyway.
            mismatchStreak = same ? 0 : mismatchStreak + 1;
            if (!same && mismatchStreak < 20) yield break;
            if (!same) parity.Append("-\t-\t-\tFORCED\t\t\n");
            human.IsHuman = false;
            yield return new WaitForSeconds(0.25f);
            human.IsHuman = true;
        }

        // Diagnostic input only: press the screen's own OK/Continue button (never gameplay).
        private static readonly HashSet<int> openedRewards = new HashSet<int>();
        private static bool packDropped;
        private static bool settledCaptured;
        private static float lastArenaPlay = -100f, lastCoin = -100f;
        private static bool coinMaps;
        // Seeded menus that need a screen with no plain button: one scripted call once the client reaches a state.
        private static string OneShotState;
        private static bool NameEntryDiagnostic;
        private static Action OneShot;

        // ENG-23 part 3 diagnostics: SHA-256 of the throwaway diagnostic profile file (or "absent").
        private static string ProfileFileHash()
        {
            if (modState == null || !File.Exists(modState.StoragePath)) return "absent";
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(modState.StoragePath))).Replace("-", "").ToLowerInvariant();
        }

        private static void PressDialogButton(StringBuilder texts, int step)
        {
            if (OneShot != null && NameEntryDiagnostic && !OfflineNameEntry.IsShowing) return; // wait for the first-run popup
            if (OneShot != null && CurrentState().StartsWith(OneShotState))
            {
                texts.Append(step).Append("\t-\t(script)\t").Append(OneShotState).Append('\n');
                Action action = OneShot; OneShot = null;
                action();
                return;
            }
            // Rewards screen: open each dropped container once (its own click handler), then continue.
            foreach (RewardContainer container in UnityEngine.Object.FindObjectsOfType<RewardContainer>())
            {
                if (!container.isActiveAndEnabled || container.onClick == null || !openedRewards.Add(container.GetInstanceID())) continue;
                texts.Append(step).Append("\t-\t(press)\tREWARD ").AppendLine(container.GetBundleKey());
                container.onClick(container);
                return;
            }
            // Pack opening (seeded menus): the player's drag of a pack onto the mat, through the
            // pack's own drag callback and the drop target's own drop callback.
            if (seed != null && !packDropped)
            {
                Pack3D pack = UnityEngine.Object.FindObjectOfType<Pack3D>();
                PackOpenDropTarget target = UnityEngine.Object.FindObjectOfType<PackOpenDropTarget>();
                if (pack != null && pack.isActiveAndEnabled && pack.OnPackDrag != null && target != null && target.OnPackDrop != null)
                {
                    packDropped = true;
                    texts.Append(step).Append("\t-\t(press)\tPACK DRAG+DROP\n");
                    pack.OnPackDrag(pack);
                    target.OnPackDrop(true);
                    return;
                }
            }
            // Story card choice (e.g. Spare/Execute): the first option, through the window's own
            // choice handler (what a card click calls).
            // The client reuses one choice window for every choice: press again each time it reappears.
            StoryCardChoiceWin choiceWin = UnityEngine.Object.FindObjectOfType<StoryCardChoiceWin>();
            if (choiceWin == null || !choiceWin.isActiveAndEnabled) choiceHidden = true;
            if (choiceWin != null && choiceWin.isActiveAndEnabled && choiceHidden)
            {
                choiceHidden = false;
                texts.Append(step).Append("\t-\t(press)\tSTORY CHOICE 1\n");
                AccessTools.Method(typeof(StoryCardChoiceWin), "OnChoiceMade").Invoke(choiceWin, new object[] { 0 });
                return;
            }
            // Arena draft: pick the first offered card through the draft window's own handler.
            ArenaDraftWin draft = seed == null ? null : UnityEngine.Object.FindObjectOfType<ArenaDraftWin>();
            if (draft != null && draft.isActiveAndEnabled)
            {
                object container = AccessTools.Field(typeof(ArenaDraftWin), "_cardChoiceContainer").GetValue(draft);
                GameObject choices = container is Component ? ((Component)container).gameObject : container as GameObject;
                List<SPTESL.DeckCard> offered = AccessTools.Field(typeof(ArenaDraftWin), "_deckCardDraftChoices").GetValue(draft) as List<SPTESL.DeckCard>;
                if (choices != null && choices.activeInHierarchy && offered != null && offered.Count > 0 && offered[0] != null)
                {
                    texts.Append(step).Append("\t-\t(press)\tDRAFT PICK\n");
                    AccessTools.Method(typeof(ArenaDraftWin), "HandleCardSelected").Invoke(draft, new object[] { offered[0] });
                    return;
                }
            }
            // Arena ladder: start the next open match through SoloArena's own play handler (what
            // selecting the token and pressing Play do), at most every 30 s and never mid-match.
            SoloArena ladder = seed == null ? null : UnityEngine.Object.FindObjectOfType<SoloArena>();
            if (ladder != null && ladder.isActiveAndEnabled && OfflineNativeMatch.CurrentSimulation == null && Time.realtimeSinceStartup - lastArenaPlay > 30f)
            {
                ServicesManager services = Pixelplacement.Singleton<ServicesManager>.Instance;
                Arena.ArenaClientDataStruct data = services == null || services.Arena == null ? null : services.Arena.ArenaClientData;
                Arena.ArenaClientInstance run = data == null || data.instances == null ? null : data.instances.Find(delegate(Arena.ArenaClientInstance x) { return x.arenaType == "solo"; });
                Arena.ArenaClientMatch next = run == null || run.phase != Arena.ArenaPhase.MatchSelection || run.matches == null ? null : run.matches.Find(delegate(Arena.ArenaClientMatch m) { return !m.completed; });
                if (next != null)
                {
                    lastArenaPlay = Time.realtimeSinceStartup;
                    texts.Append(step).Append("\t-\t(press)\tARENA PLAY ").AppendLine(next.orderIndex.ToString());
                    AccessTools.Field(typeof(SoloArena), "_selectedMatchOrderIndex").SetValue(ladder, next.orderIndex);
                    AccessTools.Method(typeof(SoloArena), "HandlePlayButtonPressed").Invoke(ladder, new object[] { Arena.ArenaType.Solo });
                    return;
                }
            }
            // Deck picker with no deck selected: choose the first saved deck (PlayWin's own handler).
            SPTESL.PlayWin playWin = seed == null ? null : UnityEngine.Object.FindObjectOfType<SPTESL.PlayWin>();
            if (playWin != null && playWin.isActiveAndEnabled && (long)AccessTools.Field(typeof(SPTESL.PlayWin), "_selectedDeckId").GetValue(playWin) == 0)
            {
                // An event with explicit (premade) decks: the first deck it offers, through the picker's own handler.
                SparkleServices.Events events = Pixelplacement.Singleton<ServicesManager>.Instance.Events;
                if (events != null && events.EventDescription != null && events.EventDescription.IsExplicitDeckSelectionType() && events.EventDescription.explicitDecks != null
                    && events.EventDescription.explicitDecks.Count > 0 && GameObject.Find("Section_ChoiceButtons") == null)
                {
                    long hash = events.EventDescription.explicitDecks[0];
                    texts.Append(step).Append("\t-\t(press)\tSELECT EXPLICIT DECK ").AppendLine(hash.ToString());
                    AccessTools.Method(typeof(SPTESL.PlayWin), "HandleOnDeckSelected").Invoke(playWin, new object[] { hash });
                    return;
                }
                OfflinePlayerStateData snapshot = OfflineNativeMatch.State.Snapshot();
                if (snapshot.decks.Count > 0)
                {
                    texts.Append(step).Append("\t-\t(press)\tSELECT DECK ").AppendLine(snapshot.decks[0].id.ToString());
                    AccessTools.Method(typeof(SPTESL.PlayWin), "HandleOnDeckSelected").Invoke(playWin, new object[] { snapshot.decks[0].id });
                    return;
                }
            }
            // Story jump: open the episode that holds the target event (once), not the first episode button found.
            // A Master jump first selects the episode screen's Master tab (its own tab handler).
            if (StoryJumpEvent != 0 && !jumpEpisodeOpened && StoryJumpMaster)
                foreach (EpisodeSelectPanel panel in UnityEngine.Object.FindObjectsOfType<EpisodeSelectPanel>())
                    if (panel.isActiveAndEnabled && !(bool)AccessTools.Field(typeof(EpisodeSelectPanel), "_isMasterySelected").GetValue(panel))
                    {
                        texts.Append(step).Append("\t-\t(press)\tMASTER TAB\n");
                        AccessTools.Method(typeof(EpisodeSelectPanel), "HandleOnDifficultyTabSelected").Invoke(panel, new object[] { 1 });
                        return;
                    }
            if (StoryJumpEvent != 0 && !jumpEpisodeOpened)
                foreach (EpisodeSelectButton episode in UnityEngine.Object.FindObjectsOfType<EpisodeSelectButton>())
                {
                    if (!episode.isActiveAndEnabled || (int)AccessTools.Field(typeof(EpisodeSelectButton), "_chapterId").GetValue(episode) != JumpChapterId()) continue;
                    UnityEngine.UI.Button open = AccessTools.Field(typeof(EpisodeSelectButton), "_button").GetValue(episode) as UnityEngine.UI.Button;
                    if (open == null || !open.interactable) continue;
                    jumpEpisodeOpened = true;
                    texts.Append(step).Append("\t-\t(press)\tJUMP EPISODE ").AppendLine(JumpChapterId().ToString());
                    open.onClick.Invoke();
                    return;
                }
            // Coin-map stories (DBH/CWC/IOM): press the chapter's next uncompleted battle event
            // through StoryState's own coin handler, at most every 30 s and never mid-match.
            global::StoryState story = coinMaps ? UnityEngine.Object.FindObjectOfType<global::StoryState>() : null;
            bool mapIdle = (playWin == null || !playWin.isActiveAndEnabled) && GameObject.Find("Section_ChoiceButtons") == null;
            if (story != null && story.isActiveAndEnabled && mapIdle && OfflineNativeMatch.CurrentSimulation == null && Time.realtimeSinceStartup - lastCoin > 30f)
            {
                object info = AccessTools.Field(typeof(global::StoryState), "_currentChapterInfo").GetValue(story);
                Type infoType = info.GetType();
                int campaignId = (int)infoType.GetField("CampaignId").GetValue(info), actId = (int)infoType.GetField("ActId").GetValue(info), chapterId = (int)infoType.GetField("ChapterId").GetValue(info);
                SPTESL.Chapter chapter = null;
                foreach (SPTESL.Campaign c in SPTESL.GameManager.Instance.Config.Campaigns) foreach (SPTESL.Act a in c.Acts) foreach (SPTESL.Chapter ch in a.Chapters) if (ch.ResourceId.Id == chapterId) chapter = ch;
                SparkleServices.Campaign.IUserChapterData user = chapter == null ? null : OfflineCampaignService.FindChapter(OfflineNativeMatch.State.Snapshot(), campaignId, actId, chapterId, (bool)AccessTools.Field(typeof(global::StoryState), "_isMastery").GetValue(story));
                if (chapter != null)
                {
                    foreach (SPTESL.ChapterEvent e in chapter.ChapterEvents)
                    {
                        SparkleServices.Campaign.IUserChapterEventData done = user == null ? null : Array.Find(user.chapterEventData, delegate(SparkleServices.Campaign.IUserChapterEventData x) { return x.chapterEventId == e.ResourceId.Id; });
                        // Mod stories: every revealed, unfinished event (dialogue too); originals: battle events, and dialogue
                        // events whose requirements are met (Isle of Madness ends each episode with one; hidden ones the
                        // client presses itself).
                        bool mod = OfflineStories.IsModChapter(chapter.ResourceId.Id);
                        if (mod ? done == null || done.isComplete : (done != null && done.isComplete)) continue;
                        if (!mod && e.GatedScenarios.Count == 0 && (e.IsHiddenFromMap || done == null || !DialogueEventOpen(campaignId, e))) continue;
                        lastCoin = Time.realtimeSinceStartup;
                        texts.Append(step).Append("\t-\t(press)\tEVENT COIN ").AppendLine(e.ResourceId.UniqueName);
                        AccessTools.Method(typeof(global::StoryState), "OnEventCoinPressed").Invoke(story, new object[] { e, null });
                        return;
                    }
                    // Whole-story runs: an episode with every battle won goes back to the episode screen, as a player does.
                    if (StoryJumpEvent == 0 && !OfflineStories.IsModChapter(chapter.ResourceId.Id))
                    {
                        if (episodeDoneAt < 0f) episodeDoneAt = Time.realtimeSinceStartup;
                        else if (Time.realtimeSinceStartup - episodeDoneAt > 15f)
                            foreach (UnityEngine.UI.Button back in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>())
                                if (back.isActiveAndEnabled && back.interactable && back.name == "Core_Btn_Back" && back.transform.parent != null && back.transform.parent.name == "MainMenuNavWin")
                                {
                                    episodeDoneAt = -1f;
                                    texts.Append(step).Append("\t-\t(press)\tEPISODE DONE, BACK\n");
                                    back.onClick.Invoke();
                                    return;
                                }
                    }
                }
            }
            else episodeDoneAt = -1f;
            // Whole-story runs: on the episode screen open the first unlocked episode (story order) with a battle not yet won.
            if (coinMaps && StoryJumpEvent == 0 && OfflineNativeMatch.CurrentSimulation == null)
            {
                EpisodeSelectButton[] episodes = UnityEngine.Object.FindObjectsOfType<EpisodeSelectButton>();
                bool shown = false;
                foreach (EpisodeSelectButton b in episodes) if (b.isActiveAndEnabled) shown = true;
                if (shown && Time.realtimeSinceStartup - lastEpisode > 10f)
                {
                    OfflinePlayerStateData snap = OfflineNativeMatch.State.Snapshot();
                    foreach (SPTESL.Campaign c in SPTESL.GameManager.Instance.Config.Campaigns) foreach (SPTESL.Act a in c.Acts) foreach (SPTESL.Chapter ch in a.Chapters)
                    {
                        if (OfflineStories.IsModChapter(ch.ResourceId.Id)) continue;
                        SparkleServices.Campaign.IUserChapterData u = OfflineCampaignService.FindChapter(snap, c.ResourceId.Id, a.ResourceId.Id, ch.ResourceId.Id, false);
                        bool open = false;
                        foreach (SPTESL.ChapterEvent e in ch.ChapterEvents)
                        {
                            if (e.GatedScenarios.Count == 0) continue;
                            SparkleServices.Campaign.IUserChapterEventData d = u == null ? null : Array.Find(u.chapterEventData, delegate(SparkleServices.Campaign.IUserChapterEventData x) { return x.chapterEventId == e.ResourceId.Id; });
                            if (d == null || !d.isComplete) { open = true; break; }
                        }
                        if (!open) continue;
                        foreach (EpisodeSelectButton b in episodes)
                        {
                            if (!b.isActiveAndEnabled || b.IsLocked() || (int)AccessTools.Field(typeof(EpisodeSelectButton), "_chapterId").GetValue(b) != ch.ResourceId.Id) continue;
                            UnityEngine.UI.Button button = b.GetButton();
                            if (button == null || !button.interactable) continue;
                            lastEpisode = Time.realtimeSinceStartup;
                            texts.Append(step).Append("\t-\t(press)\tNEXT EPISODE ").AppendLine(ch.ResourceId.UniqueName);
                            button.onClick.Invoke();
                            return;
                        }
                    }
                }
            }
            // Then flip each dealt card through its own click callback, one per tick.
            if (seed != null && packDropped)
                foreach (PackOpenCardButton card in UnityEngine.Object.FindObjectsOfType<PackOpenCardButton>())
                {
                    if (!card.isActiveAndEnabled || card.onClick == null || !openedRewards.Add(card.GetInstanceID())) continue;
                    texts.Append(step).Append("\t-\t(press)\tFLIP CARD\n");
                    card.onClick();
                    return;
                }
            // Every card flipped: leave the pack screen with its back arrow, as a player does (the tutorial then returns to the menu).
            if (seed != null && packDropped && (CurrentState().StartsWith("PackOpenState") || CurrentState().StartsWith("StoreState")))
                foreach (UnityEngine.UI.Button back in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>())
                    if (back.isActiveAndEnabled && back.interactable && back.name == "Core_Btn_Back")
                    {
                        texts.Append(step).Append("\t-\t(press)\tBACK FROM PACKS\n");
                        back.onClick.Invoke();
                        return;
                    }
            SPTESL.RewardsWin rewardsWin = UnityEngine.Object.FindObjectOfType<SPTESL.RewardsWin>();
            UnityEngine.UI.Button rewardsContinue = rewardsWin == null ? null : rewardsWin.GetContinueButton();
            if (rewardsContinue != null && rewardsContinue.isActiveAndEnabled && rewardsContinue.interactable)
            {
                texts.Append(step).Append("\t-\t(press)\tREWARDS CONTINUE\n");
                rewardsContinue.onClick.Invoke();
                return;
            }
            SPTESL.EndGameWin end = UnityEngine.Object.FindObjectOfType<SPTESL.EndGameWin>();
            UnityEngine.UI.Button anywhere = end == null ? null : AccessTools.Field(typeof(SPTESL.EndGameWin), "_clickAnywhereBtn").GetValue(end) as UnityEngine.UI.Button;
            if (anywhere != null && anywhere.isActiveAndEnabled && anywhere.interactable)
            {
                texts.Append(step).Append("\t-\t(press)\tCLICK ANYWHERE\n");
                anywhere.onClick.Invoke();
                return;
            }
            // Priority: dialog OK/CONTINUE and story Play, then (seeded) named buttons, then menu
            // labels with later entries first, so a flow advances instead of re-pressing its entry.
            UnityEngine.UI.Button best = null; string bestLabel = null; int bestRank = int.MaxValue;
            foreach (UnityEngine.UI.Button button in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>())
            {
                if (!button.isActiveAndEnabled || !button.interactable) continue;
                string label = OfflineStoryDiagnostic.Label(button);
                // The story map's Play starts the next chapter (diagnostic chain, bounded).
                bool play = label == "PLAY" && OfflineNativeMatch.ResultsRecorded < MaxStoryMatches && CurrentState().StartsWith("StoryState");
                int rank = int.MaxValue;
                if (play && button.name == "Btn_Play" && button.transform.parent != null && button.transform.parent.name == "Layout_Bottom_Buttons") rank = -1;
                // ENG-23: the first-start choice: Skip only in the tutorialskip run, else Play (every other run plays the tutorial).
                else if (label == OfflineTutorialSkipPopup.PlayLabel || label == OfflineTutorialSkipPopup.SkipLabel)
                { if (label != (TutorialSkipDiagnostic ? OfflineTutorialSkipPopup.SkipLabel : OfflineTutorialSkipPopup.PlayLabel)) continue; rank = 0; }
                else if (label == "OK" || label == "CONTINUE" || label == "KEEP HAND" || label == "SELECT" || play) rank = 0;
                // A reward deck's window (RewardsWin ShowNewDeckWin) closes with its own button.
                else if (label != null && (label.ToUpperInvariant() == "ADD TO COLLECTION" || label.ToUpperInvariant() == "CLAIM")) rank = 0;
                // "<Ally> has joined you" (NewAllyWin) closes with a click on its background; a chapter cinematic skips with a click.
                else if (button.transform.parent != null && button.name == "Bkd" && button.transform.parent.name == "NewAllyWin") rank = -2;
                else if (button.transform.parent != null && button.name == "VideoContainer" && button.transform.parent.name == "CinematicPlayer") rank = 0;
                // A story's own choice ("Play as Laaneth." / "Play as Swims-At-Night."): its first option, so a run never stalls on it.
                else if (button.transform.parent != null && button.name == "Btn_Choice" && button.transform.parent.name == "Section_ChoiceButtons") rank = 0;
                // The post-match quest progress popup (labelled with the quest text) is dismissed by a click.
                else if (button.name == "QuestWin(Clone)" && !string.IsNullOrEmpty(label) && label != "DAILY QUESTS") rank = 0;
                // The onboarding's Daily Quests introduction (a QuestWin under DynamicUiContent) is dismissed by a click too.
                else if (button.name == "QuestWin(Clone)" && label == "DAILY QUESTS" && button.transform.parent != null && button.transform.parent.name == "DynamicUiContent") rank = 0;
                // Once the tutorial's pack is open, the store labels are only leftovers of a closing store screen.
                else if (packDropped && (Array.IndexOf(new string[] { "STORE", "PACKS", "CORE SET", "CORE SET PACK" }, label) >= 0 || Array.IndexOf(MenuButtonNames, button.name) >= 0)) continue;
                // Whole coin-map story runs choose their episode above (next unfinished one), never the first button found.
                else if (coinMaps && StoryJumpEvent == 0 && !StoryWinDiagnostic && button.name.StartsWith("Item_Chapter_Episode", StringComparison.Ordinal)) continue; // mod-story runs press their named episode
                else if (seed != null && Array.IndexOf(MenuButtonNames, button.name) >= 0) rank = 1;
                else if (seed != null && Array.IndexOf(MenuLabels, label) >= 0) rank = 2 + MenuLabels.Length - Array.IndexOf(MenuLabels, label);
                if (rank < bestRank) { best = button; bestLabel = label; bestRank = rank; }
            }
            if (best == null) return;
            texts.Append(step).Append("\t-\t(press)\t").AppendLine(bestLabel.Length == 0 ? best.name : bestLabel);
            best.onClick.Invoke();
        }

        // Diagnostic input only: invoke the scroll's own click event once it is idle.
        private static bool scrollClicked;
        private static void AdvanceOnboarding()
        {
            if (scrollClicked) return;
            SPTESL.IntroOnboarding3d scroll = UnityEngine.Object.FindObjectOfType<SPTESL.IntroOnboarding3d>();
            if (scroll == null || scroll.OnScrollClick == null) return;
            scrollClicked = true;
            scroll.OnScrollClick();
        }

        private static string CurrentState()
        {
            ServicesManager services = Pixelplacement.Singleton<ServicesManager>.Instance;
            string auth = services == null ? "no-services" : services.AuthData == null ? "unauthenticated" : "auth:" + services.AuthData.nickname;
            Pixelplacement.State current = null;
            foreach (Pixelplacement.StateMachine machine in UnityEngine.Object.FindObjectsOfType<Pixelplacement.StateMachine>())
                if (machine.currentState != null) { current = machine.currentState.GetComponent<Pixelplacement.State>(); break; }
            return (current == null ? "no-state" : current.GetType().Name) + "/" + auth;
        }
    }
}
