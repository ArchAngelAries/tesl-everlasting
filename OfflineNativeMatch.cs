using System;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using CcgRpc;
using HarmonyLib;
using Pixelplacement;
using SPTESL;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // Native matching on local services: the original client path
    //   matching/reserve -> matching/add -> matching/refresh (gameReadyPlayerClient)
    //   -> GameNetworkManager.ProcessMatchReady -> TCP login -> original board.
    // The game server is the client's own embedded TcpNetworkServer + Simulation, started
    // on the main thread exactly as GameNetworkManager.StartSinglePlayerMatch builds it,
    // but keyed by the matching requestId (the human SecretKey) and placed in the
    // manager's own _tcpServer/_embeddedMatchServer fields, so the original FixedUpdate
    // drives it and EndConnectionToServer stops it. The listener binds loopback only (a home network duel: OfflineLanMatch).
    // Rules: the engine restorations (as OfflinePracticeSession.Initialize) and, for the
    // story tutorial chapters, TutorialScenarioRules.Prepare for campaignData.scenarioName.
    public static class OfflineNativeMatch
    {
        // The native match listener's preferred port: 4001, or TESL_MATCH_PORT (a parallel development instance, Paths.ps1).
        // When it can't be opened, the next free one is used and given to the client in MatchReady.port (ENG-112).
        public static readonly int Port = MatchPort();
        public const int PortTries = 20;
        public static int BoundPort { get; private set; }
        private static int MatchPort()
        {
            int port;
            string env = Environment.GetEnvironmentVariable("TESL_MATCH_PORT");
            return !string.IsNullOrEmpty(env) && int.TryParse(env, out port) && port > 1024 && port < 65536 ? port : 4001;
        }
        private static readonly object gate = new object();
        private static OfflinePlayerState state;
        private static string exportDirectory;
        private static string reservedId;
        private static Matching.ClientMatchRequest pending;
        private static Matching.MatchReady ready;
        private static Matching.MatchReady pushReady;   // ENG-122: the started match, until "matchready" is pushed
        private static float pushArmedAt;
        private static string failure;
        private static readonly ManualResetEvent settled = new ManualResetEvent(false);
        private static bool engineInstalled;
        private static bool teardownRequested;
        internal static IDisposable scope;
        private static OfflineDeckCatalog.Entry defaultDeck;

        public static Simulation CurrentSimulation { get; private set; }
        public static OfflinePlayerState State { get { return state; } }
        public static int CurrentChapterEventId { get; private set; }
        public static string CurrentScenarioName { get; private set; }
        public static int CurrentScenarioId { get; private set; }   // a story battle's scenario (the game's own or a mod's), else 0
        public static SparkleServices.Campaign.IUserCampaignChoice CurrentIntroChoice { get; private set; }   // the dialogue choice its match request sent
        public static bool CurrentMastery { get; private set; }
        public static string CurrentMatchId { get; private set; }
        public static int CurrentArenaIndex { get; private set; }
        public static long CurrentEventId { get; private set; }

        // An event plan's game mode (modes.json object), parsed as a mod mode would be.
        private static OfflineModes.Mode EventMode(EverlastingHost.EventMatchPlan plan)
        {
            if (plan == null || string.IsNullOrEmpty(plan.ModeJson)) return null;
            List<string> problems = new List<string>();
            FullSerializer.fsData data = FullSerializer.fsJsonParser.Parse(plan.ModeJson);
            OfflineModes.Mode m = data.IsDictionary ? OfflineModes.Parse(data.AsDictionary, "event", "event", problems) : null;
            foreach (string p in problems) Debug.LogWarning("OFFLINE NATIVE MATCH: event mode: " + p);
            return m;
        }
        public static string CurrentArenaType { get; private set; }
        public static string CurrentRatingMode { get; private set; }
        public static string CurrentXpMode { get; private set; }
        public static string LastResult { get; private set; }
        public static int ResultsRecorded { get; private set; }
        public static string ResultHistory = "";
        private static bool resultRecorded;

        public static void Register(OfflineLocalServices services, OfflinePlayerState playerState, string directory, Harmony harmony, MonoBehaviour host)
        {
            state = playerState;
            exportDirectory = directory;
            // The original listener binds IPAddress.Any; the offline game server is loopback only.
            harmony.Patch(AccessTools.Constructor(typeof(TcpNetworkServer), new Type[] { typeof(int) }), null, null,
                new HarmonyMethod(typeof(OfflineNativeMatch), "LoopbackListener"), null, null);
            services.Register("matching/reserve", Reserve);
            services.Register("matching/add", Add);
            services.Register("matching/refresh", Refresh);
            services.Register("matching/cancel", Cancel);
            host.gameObject.AddComponent<OfflineNativeMatchPump>();
        }

        private static IEnumerable<CodeInstruction> LoopbackListener(IEnumerable<CodeInstruction> instructions)
        {
            FieldInfo loopback = AccessTools.Field(typeof(IPAddress), "Loopback");
            int replaced = 0; System.Text.StringBuilder seen = new System.Text.StringBuilder();
            foreach (CodeInstruction instruction in instructions)
            {
                seen.Append(instruction.opcode).Append(' ').Append(instruction.operand).Append("; ");
                FieldInfo field = instruction.operand as FieldInfo;
                if (instruction.opcode == OpCodes.Ldsfld && field != null && field.Name == "Any" && field.DeclaringType != null && field.DeclaringType.FullName == "System.Net.IPAddress")
                {
                    // Never mutate: HarmonyX may run a transpiler more than once.
                    CodeInstruction replacement = new CodeInstruction(OpCodes.Ldsfld, loopback);
                    replacement.labels.AddRange(instruction.labels); replacement.blocks.AddRange(instruction.blocks);
                    replaced++; yield return replacement; continue;
                }
                if (instruction.opcode == OpCodes.Ldsfld && field != null && field.Name == "Loopback" && field.DeclaringType == typeof(IPAddress)) replaced++;
                yield return instruction;
            }
            if (replaced != 1) throw new InvalidOperationException("TcpNetworkServer listener shape differs; expected one IPAddress.Any. IL: " + seen);
        }

        private static string Reserve(string method, string path, string body)
        {
            Matching.ClientMatchReserveRequestResult result = new Matching.ClientMatchReserveRequestResult();
            lock (gate)
            {
                reservedId = Guid.NewGuid().ToString();
                pending = null; ready = null; pushReady = null; failure = null; settled.Reset();
                result.requestId = reservedId;
            }
            result.resultCode = ResultCode.Ok;
            return JsonUtility.ToJson(result);
        }

        private static string Add(string method, string path, string body)
        {
            Matching.ClientMatchRequest request = JsonUtility.FromJson<Matching.ClientMatchRequest>(body);
            if (OfflineLan.Instance != null)
            {
                if (request != null && request.matchType == Matching.IMatchType.Challenge) return OfflineLan.Instance.Challenge(request);
                OfflineLan.Instance.Forget();
            }
            Matching.ClientMatchRequestResult result = new Matching.ClientMatchRequestResult();
            lock (gate)
            {
                if (request == null || string.IsNullOrEmpty(request.requestId) || request.requestId != reservedId)
                    return Error(ResultCode.ClientHttpErrorBadRequest);
                bool campaign = request.matchMode == Matching.IMatchMode.Campaign && request.campaignData != null && !string.IsNullOrEmpty(request.campaignData.scenarioName);
                bool eventBattle = request.matchMode == Matching.IMatchMode.EventBattle && EverlastingHost.EventMatchProvider != null;
                if (!campaign && !eventBattle && request.matchMode != Matching.IMatchMode.PracticeBattle && request.matchMode != Matching.IMatchMode.SoloArena && request.matchMode != Matching.IMatchMode.VersusBattle && request.matchMode != Matching.IMatchMode.VersusArena)
                {
                    Debug.LogWarning("OFFLINE NATIVE MATCH: unsupported match request mode " + (request == null ? "?" : request.matchMode.ToString()));
                    return Error(ResultCode.InternalError);
                }
                pending = request; ready = null; failure = null; settled.Reset();
            }
            // The main thread starts the server; the client polls refresh meanwhile.
            if (!settled.WaitOne(30000)) { lock (gate) teardownRequested = true; return Error(ResultCode.InternalError); }
            lock (gate) if (failure != null || ready == null) return Error(ResultCode.InternalError);
            result.resultCode = ResultCode.Ok;
            result.requestId = request.requestId;
            result.poolName = "offline-local";
            result.estimatedWaitSeconds = 1;
            result.refreshPeriodSeconds = 3;
            return JsonUtility.ToJson(result);
        }

        [Serializable]
        private class RefreshRequest { public string requestId; public string poolName; }

        [Serializable]
        private class RefreshResult : HTTPUtils.BaseResult
        {
            public int estimatedWaitSeconds;
            public Matching.MatchReady gameReadyPlayerClient;
        }

        private static string Refresh(string method, string path, string body)
        {
            RefreshRequest request = JsonUtility.FromJson<RefreshRequest>(body);
            settled.WaitOne(30000);
            lock (gate)
            {
                if (request == null || ready == null || request.requestId != ready.requestId) return Error(ResultCode.InternalError);
                RefreshResult result = new RefreshResult();
                result.resultCode = ResultCode.Ok; result.estimatedWaitSeconds = 0; result.gameReadyPlayerClient = ready;
                return JsonUtility.ToJson(result);
            }
        }

        private static string Cancel(string method, string path, string body)
        {
            if (OfflineLan.Instance != null) OfflineLan.Instance.Forget();
            // A server started for this request but never joined is torn down on the main thread.
            lock (gate) { pending = null; reservedId = null; ready = null; pushReady = null; teardownRequested = true; }
            return JsonUtility.ToJson(new HTTPUtils.BaseResult { resultCode = ResultCode.Ok });
        }

        private static string Error(ResultCode code) { return JsonUtility.ToJson(new HTTPUtils.BaseResult { resultCode = code }); }

        // ENG-122: the online server pushed "matchready" (PubSub) as soon as a match was made; the client's own refresh poll,
        // at least 3 s after add (Matching.cs), pushes the same message. Pushed here, on the main thread, once the client has
        // handled the add answer (Matching._addRequest is null again) and only for our "offline-local" pool, so a match starts
        // about 3 s sooner. A failed start arms nothing; a second press or a cancel disarms it (Reserve, Cancel); a client that
        // misses the push still starts on its refresh, which is answered as before.
        private static readonly FieldInfo addRequestField = AccessTools.Field(typeof(Matching), "_addRequest");
        private static void PushReady()
        {
            Matching.MatchReady push;
            lock (gate) push = pushReady;
            if (push == null) return;
            ServicesManager services = Pixelplacement.Singleton<ServicesManager>.Instance;
            Matching matching = services == null ? null : services.Matching;
            if (matching == null || addRequestField == null) return;
            if (Time.realtimeSinceStartup - pushArmedAt > 30f)
            {
                lock (gate) if (pushReady == push) pushReady = null;
                Debug.Log("OFFLINE NATIVE MATCH: matchready not pushed (the add answer was not handled within 30 s); the refresh poll starts the match.");
                return;
            }
            if (addRequestField.GetValue(matching) != null) return;   // the add answer is not handled yet
            lock (gate) { if (pushReady != push) return; pushReady = null; }
            if (matching.CurrentMatchRequestId != push.requestId || matching.CurrentMatchPool != "offline-local" || matching.CurrentMatchReady != null) return;
            Debug.Log("OFFLINE NATIVE MATCH: matchready pushed for " + push.requestId + ".");
            PubSub.CreatePushNotification("matchready", JsonUtility.ToJson(push));
        }

        // Main thread, once per frame.
        internal static void Pump()
        {
            Matching.ClientMatchRequest request;
            lock (gate) { request = pending; pending = null; }
            if (request != null)
            {
                Matching.MatchReady started = null; string error = null;
                try { started = StartServer(request); }
                catch (Exception ex) { error = ex.Message; Debug.LogError("OFFLINE NATIVE MATCH: start failed: " + ex); }
                lock (gate) { ready = started; pushReady = started; failure = error; }
                pushArmedAt = Time.realtimeSinceStartup;
                settled.Set();
            }
            PushReady();
            if (CurrentSimulation != null && !resultRecorded) OfflineTitleFeats.Sample(CurrentSimulation); // per-game title feats
            RecordResultOnce();
            bool teardown;
            lock (gate) { teardown = teardownRequested; teardownRequested = false; }
            if (teardown) Teardown();
            // After a match the client has already stopped the server (EndConnectionToServer):
            // release the scenario's rule scope once the client is back outside a match.
            if (CurrentSimulation != null && resultRecorded && GameNetworkManager.Instance != null && GameNetworkManager.Instance.IsOutsideOfMatch()
                && AccessTools.Field(typeof(GameNetworkManager), "_embeddedMatchServer").GetValue(GameNetworkManager.Instance) == null)
            {
                CurrentSimulation = null;
                if (scope != null) { scope.Dispose(); scope = null; }
            }
        }

        // Diagnostic: start (and immediately stop) the native server for every installed campaign scenario, exactly as
        // matching/add would, so every chapter's setup (decks, lanes, avatars, starting boards) is exercised.
        public static System.Collections.IEnumerator SweepScenarios(string reportPath)
        {
            System.Text.StringBuilder rows = new System.Text.StringBuilder("campaign\tchapter\tevent\tscenario\tresult\n");
            int ok = 0, failed = 0;
            List<SPTESL.Campaign> campaigns = OfflineCampaignService.Content;
            if (campaigns != null)
                foreach (SPTESL.Campaign campaign in campaigns)
                    foreach (SPTESL.Act act in campaign.Acts)
                        foreach (SPTESL.Chapter chapter in act.Chapters)
                            foreach (SPTESL.ChapterEvent e in chapter.ChapterEvents)
                                foreach (SPTESL.GatedScenario gated in e.GatedScenarios)
                                {
                                    Scenario s = GameManager.Instance.FindScenario(gated.Scenario.resourceId);
                                    string result;
                                    if (s == null) result = "MISSING scenario " + gated.Scenario.resourceId;
                                    else
                                    {
                                        Matching.ClientMatchRequest request = new Matching.ClientMatchRequest();
                                        request.requestId = Guid.NewGuid().ToString("N");
                                        request.matchMode = Matching.IMatchMode.Campaign;
                                        request.campaignData = new Matching.ICampaignMatchDesc { chapterEventId = e.ResourceId.Id, scenarioName = s.ResourceId.UniqueName };
                                        try { StartServer(request); result = "OK"; ok++; }
                                        catch (Exception ex) { result = "FAIL " + ex.GetType().Name + ": " + ex.Message.Replace('\t', ' ').Replace('\n', ' '); failed++; }
                                        Teardown();
                                    }
                                    rows.Append(campaign.ResourceId.UniqueName).Append('\t').Append(chapter.ResourceId.UniqueName).Append('\t').Append(e.ResourceId.UniqueName)
                                        .Append('\t').Append(s == null ? "-" : s.ResourceId.UniqueName).Append('\t').Append(result).Append('\n');
                                    yield return null;
                                }
            System.IO.File.WriteAllText(reportPath, rows.ToString());
            Debug.Log("OFFLINE SCENARIO SWEEP: " + ok + " started, " + failed + " failed; report " + reportPath);
        }

        // Stops a server/simulation the client never joined (cancelled or timed-out request).
        private static void Teardown()
        {
            GameNetworkManager network = GameNetworkManager.Instance;
            if (network == null || !network.IsOutsideOfMatch()) return;
            FieldInfo serverField = AccessTools.Field(typeof(GameNetworkManager), "_tcpServer");
            FieldInfo simField = AccessTools.Field(typeof(GameNetworkManager), "_embeddedMatchServer");
            TcpNetworkServer server = (TcpNetworkServer)serverField.GetValue(network);
            Simulation sim = (Simulation)simField.GetValue(network);
            if (sim != null) sim.Stop();
            if (server != null) server.Stop();
            serverField.SetValue(network, null); simField.SetValue(network, null);
            if (sim != null || server != null) Debug.Log("OFFLINE NATIVE MATCH: unjoined embedded server stopped.");
            CurrentSimulation = null; resultRecorded = true; OfflineModes.End();
            if (scope != null) { scope.Dispose(); scope = null; }
        }

        private static Matching.MatchReady StartServer(Matching.ClientMatchRequest request)
        {
            GameNetworkManager network = GameNetworkManager.Instance;
            if (network == null || !network.IsOutsideOfMatch()) throw new InvalidOperationException("A native match is already active.");
            GameConfiguration config = GameManager.Instance.Config;
            // The bundled binary configuration is already complete; EnsureFullConfigurationLoad
            // would read the developer source tree (absent in shipped installs).
            if (config == null || !config.initialized) throw new InvalidOperationException("Installed configuration is not loaded.");
            EnsureEngine(config);
            // Versus has no human opponents offline: it is served as an ordinary match against an Expert practice AI deck.
            // Client: Ranked = VersusBattle (Multi); Casual = PracticeBattle with match type Multi; Practice = PracticeBattle (Solo).
            bool versus = request.matchMode == Matching.IMatchMode.VersusBattle;
            bool casual = request.matchMode == Matching.IMatchMode.PracticeBattle && request.matchType == Matching.IMatchType.Multi;
            // An extension's event battle (EverlastingHost.EventMatchProvider): played as a practice match with its plan.
            bool eventBattle = request.matchMode == Matching.IMatchMode.EventBattle;
            EverlastingHost.EventMatchPlan plan = null;
            if (eventBattle)
            {
                plan = EverlastingHost.EventMatchProvider == null ? null : EverlastingHost.EventMatchProvider(request.eventId, request.deckId);
                if (plan == null) throw new InvalidOperationException("No installed expansion runs event " + request.eventId + ".");
                request.aiDifficulty = plan.Difficulty == "Novice" ? Matching.IAiDifficulty.Novice : plan.Difficulty == "Adept" ? Matching.IAiDifficulty.Adept : Matching.IAiDifficulty.Expert;
            }
            bool practice = request.matchMode == Matching.IMatchMode.PracticeBattle || versus || eventBattle;
            if (versus || casual) request.aiDifficulty = Matching.IAiDifficulty.Expert;
            CurrentXpMode = versus || eventBattle ? "ranked" : casual ? "casual" : practice ? "practice" : request.matchMode == Matching.IMatchMode.VersusArena ? "versusArena"
                : request.matchMode == Matching.IMatchMode.SoloArena ? "soloArena"
                : request.campaignData != null && request.campaignData.scenarioName != null && request.campaignData.scenarioName.StartsWith("PUZ_") ? "puzzle" : "story";
            CurrentRatingMode = versus ? OfflineRankedService.RankedPvP : casual ? OfflineRankedService.UnrankedPvP
                : request.matchMode == Matching.IMatchMode.VersusArena ? OfflineRankedService.VersusArena : null;
            bool versusArena = request.matchMode == Matching.IMatchMode.VersusArena;
            bool arena = request.matchMode == Matching.IMatchMode.SoloArena || versusArena;
            string arenaType = versusArena ? OfflineArenaService.Versus : OfflineArenaService.Solo;
            List<int> arenaCards = null; Arena.ArenaClientMatch arenaMatch = null;
            if (arena && !OfflineArenaService.MatchSetup(state.Snapshot(), arenaType, request.arenaMatchOrderIndex, out arenaCards, out arenaMatch))
                throw new InvalidOperationException("No playable " + arenaType + " arena match " + request.arenaMatchOrderIndex);
            bool boss = arena && arenaMatch.scenarioTypeHash != UniqueResourceId.GetInvalid().Id;
            string scenarioName = practice || (arena && !boss) ? "Default" : arena ? null : request.campaignData.scenarioName;
            Scenario scenario = boss ? GameManager.Instance.FindScenario(arenaMatch.scenarioTypeHash)
                : config.Scenarios.Find(delegate(Scenario s) { return s.ResourceId.UniqueName == scenarioName; });
            if (scenario == null) throw new InvalidOperationException("Scenario is absent from the installed configuration: " + scenarioName);
            if (scope != null) { scope.Dispose(); scope = null; }
            TutorialScenarioRules.Chapter chapter = practice ? null : TutorialScenarioRules.Find(scenario.ResourceId.Id);
            // Tutorial chapters keep their Reborn-observed values; later story scenarios use the
            // ordinary-rules story scope and, where the scenario allows it, the player's deck.
            // Practice: the Default scenario under ordinary rules, chosen deck vs a practice AI deck.
            // A mod story battle (OfflineStories): its own scenario, played with its game-mode setup.
            OfflineStories.Battle storyBattle = !practice && !arena ? OfflineStories.FindBattle(scenario.ResourceId.UniqueName) : null;
            OfflineModes.Mode mode = storyBattle != null ? storyBattle.Mode : eventBattle ? EventMode(plan) : practice && !versus && !casual ? OfflineModes.Selected : null;
            OfflineModes.Begin(mode);
            if (mode != null) Debug.Log("OFFLINE MODES: " + (storyBattle != null ? "story battle" : "practice match") + " plays mode " + mode.Key);
            if (mode != null && mode.NoMulligan && storyBattle == null) OfflineModes.DisableMulligan(scenario.GameProperties);
            scope = mode != null ? StoryScenarioRules.Prepare(config, scenario.ResourceId.Id) : practice ? OrdinaryMatchRules.Prepare(config) : arena ? StoryScenarioRules.Prepare(config, scenario.ResourceId.Id) : chapter != null ? TutorialScenarioRules.Prepare(config, scenario.ResourceId.Id) : StoryScenarioRules.Prepare(config, scenario.ResourceId.Id);
            Deck playerDeck = arena ? CardsDeck(versusArena ? "Versus Arena" : "Solo Arena", arenaCards)
                : eventBattle ? EventDeck(config, plan, request.deckId)
                : practice || (chapter == null && scenario.ScenarioAllowsUserDeckSelection()) ? PlayerDeck(request.deckId) : null;
            CustomDeck practiceOpponent = practice ? PracticeOpponent(config, request.aiDifficulty)
                : arena ? config.CustomDecks.Find(delegate(CustomDeck x) { return x.ResourceId.Id == arenaMatch.deckTypeHash; }) : null;
            if (arena && practiceOpponent == null) throw new InvalidOperationException("Arena opponent deck is absent: " + arenaMatch.deckTypeHash);
            Deck aiDeck = practiceOpponent == null ? null : AiDeck(config, practiceOpponent, mode != null ? ModeDifficulty(mode, request.aiDifficulty) : request.aiDifficulty, arena);
            if (storyBattle != null)
            {   // the opponent plays a practice AI deck at the battle's difficulty unless the battle names a deck
                Matching.IAiDifficulty level = ModeDifficulty(mode, Matching.IAiDifficulty.Adept);
                CustomDeck source = PracticeOpponent(config, level);
                if (source != null) aiDeck = AiDeck(config, source, level);
            }
            // A mod AI opponent (OfflineOpponents): named by the mode/story battle, or picked for Practice.
            bool aiDeckNamed = storyBattle != null;   // something other than a practice AI deck decides the AI's deck
            OfflineOpponents.Opponent opp = eventBattle ? null : mode != null ? OfflineOpponents.Find(mode.AiRef) : practice && !versus && !casual && !arena ? OfflineOpponents.PickForPractice() : null;
            OfflineOpponents.Current = opp;
            if (opp != null)
            {
                aiDeckNamed = true;
                bool battleNamesDeck = mode != null && mode.Opponent.Deck != null && mode.Opponent.Deck != "own" && mode.Opponent.Deck != "practice";
                List<int> oppCards = battleNamesDeck ? null : OfflineOpponents.DeckCards(config, opp);
                if (oppCards != null && oppCards.Count > 0) aiDeck = CardsDeck(opp.Name, oppCards);
                else if (practiceOpponent != null && opp.Difficulty != "chosen")
                {
                    Matching.IAiDifficulty level = ModeDifficulty(new OfflineModes.Mode { Difficulty = opp.Difficulty }, request.aiDifficulty);
                    aiDeck = AiDeck(config, practiceOpponent, level);
                }
                Debug.Log("OFFLINE OPPONENTS: " + opp.Key + " (" + opp.Name + ") plays " + (oppCards != null && oppCards.Count > 0 ? opp.Deck : "a practice deck"));
            }
            else if (practice && !versus && !casual && !eventBattle && mode == null)
            {
                DeckInfo modDeck = OfflineOpponents.RandomModDeckForAi();
                if (modDeck != null && modDeck.Cards != null)
                {
                    List<int> cards = new List<int>();
                    foreach (DeckInfo.CardInfo c in modDeck.Cards) for (int n = 0; n < Math.Max(1, c.Count); n++) cards.Add(c.Id);
                    aiDeck = CardsDeck(OfflineMods.Text(modDeck.DisplayName) ?? modDeck.TypeName, cards); aiDeckNamed = true;
                    Debug.Log("OFFLINE OPPONENTS: the practice AI plays the mod deck " + modDeck.TypeName);
                }
            }
            if (eventBattle && plan.OpponentCards != null && plan.OpponentCards.Count > 0) { aiDeck = CardsDeck(plan.OpponentName ?? "Challenger", plan.OpponentCards); aiDeckNamed = true; }
            if (mode != null && !eventBattle)
            {
                List<int> mine = OfflineModes.DeckCards(config, mode.Player), theirs = OfflineModes.DeckCards(config, mode.Opponent);
                if (mine != null && mine.Count > 0) playerDeck = CardsDeck(mode.Name, mine);
                if (theirs != null && theirs.Count > 0) { aiDeck = CardsDeck(mode.OpponentName ?? mode.Name, theirs); aiDeckNamed = true; }
            }

            byte[] key = TESLEncryption.GenerateKey();
            MatchConfiguration.StartInfo info = new MatchConfiguration.StartInfo();
            info.RandomNumberGenerator = new RandomIntegerGenerator(DateTime.UtcNow.GetHashCode());
            info.ScenarioId = scenario.ResourceId.Id;
            info.SkipIntro = 0;
            info.MatchMode = practice ? MatchMode.PracticeBattle : versusArena ? MatchMode.VersusArena : arena ? MatchMode.SoloArena : MatchMode.Campaign;
            // Arena lanes: Field plus the match's lane (both players), unless a boss scenario sets its own.
            if (arena && !boss)
                for (int side = 0; side < 2; side++)
                {
                    GameZoneOverride board = new GameZoneOverride { ZoneToOverride = GameZoneName.CreatureBoard };
                    board.LaneOverrides.Add(new LaneOverride { Lane = new SizedCardLane { Capacity = 4, LaneType = (CardLaneType)arenaMatch.laneTypeHash1, ExtraLaneType = CardLaneType.None } });
                    board.LaneOverrides.Add(new LaneOverride { Lane = new SizedCardLane { Capacity = 4, LaneType = (CardLaneType)arenaMatch.laneTypeHash2, ExtraLaneType = CardLaneType.None } });
                    info.OptionalCreatureBoardOverride[side] = board;
                }
            if (mode != null) OfflineModes.AddLanes(info, mode);
            info.MatchType = MatchType.Solo;
            for (int i = 0; i < 2; i++)
            {
                MatchConfiguration.User user = default(MatchConfiguration.User);
                user.CustomDeck = Describe(config, scenario, i == 0 ? PlayerType.Normal : PlayerType.AiOpponent, i == 0 ? playerDeck : aiDeck, arena);
                if (i == 1 && practiceOpponent != null)
                {
                    // As the client's own local match: the AI shows one of the deck's valid avatars.
                    CustomDeckUtilities.SetAIAvatarData(user.CustomDeck, info.RandomNumberGenerator, practiceOpponent);
                    user.CustomDeck.PlayerName = AiNameKey(config, practiceOpponent, user.CustomDeck.AiOpponentId);
                    // ENG-121: the arena AI shows the avatar its table coin shows.
                    if (arena && OfflineArenaService.ApplyCoinAvatar(config, user.CustomDeck, practiceOpponent, arenaMatch, boss ? scenario : null) != 0 && !boss)
                        user.CustomDeck.PlayerName = AiNameKey(config, practiceOpponent, user.CustomDeck.AiOpponentId);
                    if (!aiDeckNamed && !arena) LibraryDeck(config, user.CustomDeck, practiceOpponent, request, versus ? "versus" : casual ? "casual" : eventBattle ? "event" : "practice", plan);
                    if (mode != null && !string.IsNullOrEmpty(mode.OpponentName)) user.CustomDeck.PlayerName = mode.OpponentName;
                    if (eventBattle && !string.IsNullOrEmpty(plan.OpponentName)) user.CustomDeck.PlayerName = plan.OpponentName;
                }
                if (i == 1 && opp != null)
                {   // the mod opponent's name and portrait (its AiOpponent entry), as the game's own opponents are shown
                    if (mode == null || string.IsNullOrEmpty(mode.OpponentName)) user.CustomDeck.PlayerName = opp.Name;
                    user.CustomDeck.AiOpponentId = opp.AiOpponentId;
                    int slot = user.CustomDeck.InventoryTypes.IndexOf("avatar");
                    if (slot >= 0) user.CustomDeck.InventoryValues[slot] = opp.UniqueName;
                    else { user.CustomDeck.InventoryTypes.Add("avatar"); user.CustomDeck.InventoryValues.Add(opp.UniqueName); }
                }
                foreach (bool premium in PremiumFlags(user.CustomDeck.Deck, i == 0 ? playerDeck : null)) user.CustomDeck.Premium.Add(premium);
                user.ObserverEncryptionKey = null; user.SpectatorKey = string.Empty;
                user.Rank = i == 0 ? 12 : 11; user.LegendRank = 0; user.AllowTP = true; user.ArenaBonusMatch = false;
                if (i == 0)
                {
                    user.Type = PlayerType.Normal; user.EncryptionKey = key; user.SecretKey = request.requestId;
                    // The client copies RetryInfo into LastRetryMatchRequestData; its end-of-match flow (ranked result,
                    // quickplay retry) reads the mode/type it asked for, not the server's internal practice mapping.
                    user.RetryInfo = new RetryInfo { MatchMode = (int)request.matchMode, MatchType = (int)request.matchType,
                        AiDifficulty = (int)request.aiDifficulty, PlayerDeckId = request.deckId, ArenaMatchOrderIndex = request.arenaMatchOrderIndex, CampaignMatchInfo = RetryBattle(request) };
                }
                else
                {
                    user.Type = PlayerType.AiOpponent; user.EncryptionKey = null; user.SecretKey = Guid.NewGuid().ToString(); user.RetryInfo = null;
                }
                info.MatchStats.Add(new List<int>());
                for (int n = 0; n < 28; n++) info.MatchStats[i].Add(0);
                info.Users[i] = user;
            }

            FieldInfo serverField = AccessTools.Field(typeof(GameNetworkManager), "_tcpServer");
            FieldInfo simField = AccessTools.Field(typeof(GameNetworkManager), "_embeddedMatchServer");
            TcpNetworkServer old = (TcpNetworkServer)serverField.GetValue(network);
            Simulation oldSim = (Simulation)simField.GetValue(network);
            if (oldSim != null) oldSim.Stop();
            if (old != null) old.Stop();
            int bound;
            TcpNetworkServer server = OpenListener(Port, PortTries, true, out bound);
            StoryLaneRules.ResetMatch();
            Simulation sim = new Simulation();
            try
            {
                sim.SetUseHeartbeats(false);
                sim.SetDisableAi(false);
                sim.SetDualSpectateTest(false);
                OfflinePuzzleSetups.Setup puzzle = OfflinePuzzleSetups.Find(scenario.ResourceId.UniqueName);
                LifecycleRestoration.HumanFirst = puzzle != null || (mode != null && mode.First == "player");
                LifecycleRestoration.AiFirst = mode != null && mode.First == "opponent";
                try { sim.Start(server, info); } finally { LifecycleRestoration.HumanFirst = false; LifecycleRestoration.AiFirst = false; }
                if (puzzle != null) OfflinePuzzleSetups.Apply(sim, puzzle);
                if (mode != null) OfflineModes.ApplyAtRegistration(sim);
                OfflineQuestService.AddActiveQuests(sim, state.Snapshot());
            }
            catch { server.Stop(); throw; }
            serverField.SetValue(network, server);
            simField.SetValue(network, sim);
            CurrentSimulation = sim; CurrentChapterEventId = practice || arena ? 0 : request.campaignData.chapterEventId; CurrentMastery = !practice && !arena && request.campaignData.isMastery;
            CurrentArenaIndex = arena ? request.arenaMatchOrderIndex : -1;
            CurrentEventId = eventBattle ? request.eventId : 0;
            CurrentArenaType = arenaType;
            CurrentScenarioId = practice || arena ? 0 : scenario.ResourceId.Id;
            CurrentIntroChoice = practice || arena ? SparkleServices.Campaign.IUserCampaignChoice.None : request.campaignData.introChoice;
            CurrentScenarioName = eventBattle ? "Event:" + request.eventId : storyBattle != null ? scenario.ResourceId.UniqueName : mode != null ? "Mode:" + mode.Key : practice ? "Practice:" + practiceOpponent.ResourceId.UniqueName : arena ? "Arena" + request.arenaMatchOrderIndex + ":" + practiceOpponent.ResourceId.UniqueName : scenario.ResourceId.UniqueName; LastResult = null; resultRecorded = false;

            Matching.MatchReady match = new Matching.MatchReady();
            match.requestId = request.requestId;
            match.encryptionKeyBase64 = Convert.ToBase64String(key);
            match.ip = "127.0.0.1";
            match.port = bound; BoundPort = bound;
            match.matchId = Guid.NewGuid().ToString("N");
            CurrentMatchId = match.matchId;
            match.spectatorId = string.Empty;
            match.opponentAvatarName = string.Empty;
            Debug.Log("OFFLINE NATIVE MATCH: embedded server started for " + CurrentScenarioName + " (event " + CurrentChapterEventId + ", match " + match.matchId + ", port " + bound + ").");
            return match;
        }

        // The match listener on the preferred port, else on the next free one (as the local services server does). A port that
        // is in use or in a range Windows reserves fails with a SocketException; anything else is not a port problem and is thrown.
        // ENG-112: the preferred port, then the next ones; Windows often reserves ports in blocks (netsh "excludedportrange"), so
        // when the whole range fails the last resort (anyPort) is a free port the system assigns.
        internal static TcpNetworkServer OpenListener(int preferred, int tries, bool anyPort, out int bound)
        {
            string first = null, last = null;
            for (int port = preferred; port < preferred + tries && port < 65536; port++)
            {
                try
                {
                    TcpNetworkServer server = new TcpNetworkServer(port);
                    bound = port;
                    if (port != preferred) Debug.Log("OFFLINE NATIVE MATCH: port " + preferred + " could not be opened (" + first + "); the match listens on 127.0.0.1:" + port + ".");
                    return server;
                }
                catch (System.Net.Sockets.SocketException ex) { last = ex.Message.Trim(); if (first == null) first = last; }
            }
            if (anyPort)
            {
                try
                {
                    System.Net.Sockets.TcpListener probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
                    probe.Start();
                    int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
                    probe.Stop();
                    TcpNetworkServer server = new TcpNetworkServer(port);
                    bound = port;
                    Debug.Log("OFFLINE NATIVE MATCH: ports " + preferred + "-" + (preferred + tries - 1) + " could not be opened (" + first + "); the match listens on 127.0.0.1:" + port + ", a port the system assigned.");
                    return server;
                }
                catch (System.Net.Sockets.SocketException ex) { last = ex.Message.Trim(); }
            }
            string text = "No match port could be opened on 127.0.0.1 (" + preferred + "-" + (preferred + tries - 1) + (anyPort ? ", nor one the system assigns" : "") + "): " + (last ?? "no port in range");
            Debug.LogError("OFFLINE NATIVE MATCH: " + text);
            throw new InvalidOperationException(text);
        }

        // The client clears its retry data at each connection and keeps only what the server sends back, so a story battle's or
        // puzzle's Retry needs its battle data (ENG-90). On receiving it, the client also looks the event up, and an event it can't
        // find would clear the story it returns to. So the data is sent only when the same lookup finds the event.
        // ENG-90: Retry's OK sets the client's retry flag even when the match is already won (OptionsController), and the results
        // state checks that flag before the rewards (EndGameState), so a Retry pressed as the battle was won started it again and
        // the story could skip that win's ending (StoryState shows it only when the last match was a win). A won match keeps its
        // result: the flag is cleared when the results state opens after a win, so the normal results and ending follow. True
        // when a Retry was dropped.
        public static bool KeepWinOverRetry()
        {
            SettingsManager settings = Singleton<SettingsManager>.Instance;
            if (settings == null || settings.LastRetryMatchRequestData == null || !settings.LastRetryMatchRequestData.IsRetryRequested) return false;
            if (settings.GameCompletionType != SettingsData.EndGameType.Win) return false;
            settings.LastRetryMatchRequestData.IsRetryRequested = false;
            Debug.Log("OFFLINE NATIVE MATCH: Retry ignored, the match was already won.");
            return true;
        }

        internal static CampaignMatchInfo RetryBattle(Matching.ClientMatchRequest request)
        {
            Matching.ICampaignMatchDesc battle = request.campaignData;
            if (request.matchMode != Matching.IMatchMode.Campaign || battle == null || string.IsNullOrEmpty(battle.scenarioName)) return null;
            // ENG-93: the three onboarding battles keep today's Retry (no battle data): one client crash after a retried onboarding win
            // was seen and its cause is unknown.
            foreach (TutorialScenarioRules.Chapter ch in TutorialScenarioRules.Chapters) if (ch.Name == battle.scenarioName) return null;
            int found = UniqueResourceId.GetInvalid().Id;
            string problem = "the client can't find the event";
            try { found = CampaignService.GetMatchCampaignDesc(battle.chapterEventId, battle.isMastery).ChapterEventId; }
            catch (Exception e) { problem = "looking the event up failed: " + e.GetType().Name + ": " + e.Message; }
            if (found == battle.chapterEventId && found != UniqueResourceId.GetInvalid().Id)
                return new CampaignMatchInfo { ChapterEventId = battle.chapterEventId, IsMastery = battle.isMastery, ScenarioName = battle.scenarioName, IntroChoice = (int)battle.introChoice };
            Debug.LogWarning("OFFLINE NATIVE MATCH: Retry won't work in " + battle.scenarioName + " (event " + battle.chapterEventId + "): " + problem + ".");
            return null;
        }

        // A practice-eligible installed AI deck (CustomDeck.AvailableInPractice), chosen at random.
        private static Matching.IAiDifficulty ModeDifficulty(OfflineModes.Mode mode, Matching.IAiDifficulty chosen)
        {
            switch ((mode.Difficulty ?? "").ToLowerInvariant())
            {
                case "novice": return Matching.IAiDifficulty.Novice;
                case "adept": return Matching.IAiDifficulty.Adept;
                case "expert": return Matching.IAiDifficulty.Expert;
                default: return chosen;                       // "chosen": the Practice screen's difficulty
            }
        }

        private static CustomDeck PracticeOpponent(GameConfiguration config, Matching.IAiDifficulty difficulty)
        {
            List<CustomDeck> decks = config.CustomDecks.FindAll(delegate(CustomDeck d) { return d != null && d.AvailableInPractice && d.Production && d.Decks.Count > 0; });
            if (decks.Count == 0) throw new InvalidOperationException("No installed practice AI decks.");
            return decks[new System.Random().Next(decks.Count)];
        }

        // The name key the AI shows: its deck's own, else (two original decks have none, ENG-69) its avatar's own.
        internal static string AiNameKey(GameConfiguration config, CustomDeck deck, int avatarId)
        {
            if (!string.IsNullOrEmpty(deck.OpponentName.RawKey)) return deck.OpponentName.RawKey;
            AiOpponent ai = config.AiOpponents.Find(delegate(AiOpponent x) { return x != null && x.ResourceId.Id == avatarId; });
            if (ai != null && !string.IsNullOrEmpty(ai.DisplayNameKey.RawKey)) return ai.DisplayNameKey.RawKey;
            throw new InvalidOperationException("AI deck " + deck.ResourceId.UniqueName + " has no opponent name, and neither has its avatar (" + avatarId + ").");
        }

        // The AI deck's installed recipe, or its reconstruction (OfflineAiDecks), with the base Avatar.
        private static Deck AiDeck(GameConfiguration config, CustomDeck custom, Matching.IAiDifficulty difficulty)
        { return AiDeck(config, custom, difficulty, false); }

        // AGT-12: an arena opponent's list comes from the arena rebuild (OfflineAiDecks.ReconstructArena).
        private static Deck AiDeck(GameConfiguration config, CustomDeck custom, Matching.IAiDifficulty difficulty, bool arena)
        {
            DeckDifficulty wanted = difficulty == Matching.IAiDifficulty.Expert ? DeckDifficulty.Hardest : difficulty == Matching.IAiDifficulty.Adept ? DeckDifficulty.Hard : DeckDifficulty.Normal;
            PresetDeck preset = custom.Decks.Find(delegate(PresetDeck p) { return p.Difficulty == wanted; }) ?? custom.Decks[0];
            List<DeckCardInfo> recipe = preset.Cards != null && preset.Cards.Count > 0 ? preset.Cards
                : arena ? OfflineAiDecks.ReconstructArena(config, custom, preset) : OfflineAiDecks.Reconstruct(config, custom, preset);
            Deck deck = new Deck();
            deck.Name = custom.ResourceId.UniqueName;
            deck.AvatarCardId = OrdinaryMatchRules.BaseAvatarId;
            foreach (DeckCardInfo card in recipe) for (int n = 0; n < card.Count; n++) deck.AddCard(card.Id);
            return deck;
        }

        // Once per process: the same restorations the offline practice session installs.
        // Called once the configuration is ready, so the first matching/add never waits on it.
        public static void PrepareEngine() { EnsureEngine(GameManager.Instance.Config); }

        // Engine preparation in stages (rule import, data, patches, deck catalog). PrepareEngineGradually runs one stage per
        // frame after the original graphs are predecoded (no long freeze at the main menu); EnsureEngine finishes whatever
        // is left at once when a match needs it. Each stage runs exactly once.
        private static int engineStage;
        private static Harmony engineHarmony;
        private const int EngineStages = 7;

        private static void RunEngineStage(GameConfiguration config)
        {
            switch (engineStage)
            {
                case 0: OfflineGraphics.Timed("RuleImporter.Load (all)", delegate { RuleImporter.Load(config, exportDirectory); }); break;
                case 1:
                    OfflinePuzzleSetups.Load(OfflinePaths.DataNear(exportDirectory, "puzzle-setups.tsv"));
                    OfflinePuzzleSetups.LoadStory(OfflinePaths.DataNear(exportDirectory, "story-setups.tsv"));
                    OfflineAiDecks.ReportPath = System.IO.Path.Combine(exportDirectory, "offline-ai-deck-reconstructions.tsv");
                    engineHarmony = new Harmony("local.tesl.offline.native.match");
                    break;
                case 2: OfflineGraphics.Timed("CatalogMovementRestoration.Install", delegate { CatalogMovementRestoration.Install(engineHarmony); }); break;
                case 3: OfflineGraphics.Timed("CommandRestoration.Install", delegate { CommandRestoration.Install(engineHarmony); }); break;
                case 4: OfflineGraphics.Timed("DecisionRestoration.Install", delegate { DecisionRestoration.Install(engineHarmony); }); break;
                case 5: OfflineGraphics.Timed("LifecycleRestoration.Install", delegate { LifecycleRestoration.Install(engineHarmony); }); break;
                case 6:
                    OfflineGraphics.Timed("OfflineDeckCatalog.Load", delegate { OfflineDeckCatalog.Load(config, exportDirectory); });
                    defaultDeck = OfflineDeckCatalog.Entries.Find(delegate(OfflineDeckCatalog.Entry entry) {
                        return entry.Key.StartsWith("resource/DefaultDeck/", StringComparison.Ordinal) && entry.CanPlay; });
                    // Never stop startup: without a verifiable original default deck, use the practice deck (as Practice does).
                    if (defaultDeck == null)
                    {
                        Debug.LogWarning("OFFLINE DECKS: the original default deck could not be verified in this install; using the practice deck.");
                        defaultDeck = new OfflineDeckCatalog.Entry { Key = "practice/default", Name = "Practice deck", CanPlay = true, Deck = OfflineDeckCatalog.CreatePracticeDeck(config) };
                    }
                    engineInstalled = true;
                    break;
            }
            engineStage++;
        }

        private static void EnsureEngine(GameConfiguration config)
        {
            while (!engineInstalled && engineStage < EngineStages) RunEngineStage(config);
        }

        public static System.Collections.IEnumerator PrepareEngineGradually()
        {
            while (!engineInstalled && engineStage < EngineStages)
            {
                RunEngineStage(GameManager.Instance.Config);
                yield return null;
            }
        }

        // Scenario Deck zone overrides supply the story decks; the base description carries
        // the player identity. Names/portrait follow the practice session's tutorial setup.
        private static Deck CardsDeck(string name, List<int> cards)
        {
            Deck deck = new Deck();
            deck.Name = name; deck.AvatarCardId = OrdinaryMatchRules.BaseAvatarId;
            foreach (int id in cards) deck.AddCard(id);
            return deck;
        }

        // The chosen saved deck (matching/add deckId), with the base Avatar; else the first
        // saved deck; else the installed default deck.
        // The deck an event battle names (EverlastingHost.EventMatchPlan): a catalog deck by type hash (premade events), else
        // the event's inventory deck; the client itself always sends deck id 0 for events.
        internal static Deck EventDeck(GameConfiguration config, EverlastingHost.EventMatchPlan plan, long requestDeckId)
        {
            if (plan != null && plan.PlayerDeckTypeHash != 0)
            {
                DeckInfo info = config.DeckInfo == null ? null : config.DeckInfo.Find(delegate(DeckInfo x) { return x != null && x.TypeNameHash == plan.PlayerDeckTypeHash; });
                if (info == null || info.Cards == null || info.Cards.Count == 0) throw new InvalidOperationException("Event deck is absent from the catalog: " + plan.PlayerDeckTypeHash);
                Deck deck = new Deck();
                deck.Name = info.TypeName;
                deck.AvatarCardId = OrdinaryMatchRules.BaseAvatarId;
                foreach (DeckInfo.CardInfo c in info.Cards) for (int n = 0; n < c.Count; n++) deck.AddCard(c.Id);
                Debug.Log("OFFLINE NATIVE MATCH: event battle plays the event's deck " + info.TypeName + " (" + deck.Size + " cards)");
                return deck;
            }
            long id = plan != null && plan.PlayerDeckId != 0 ? plan.PlayerDeckId : requestDeckId;
            if (id == 0) return PlayerDeck(0);
            OfflinePlayerStateData d = EverlastingHost.Snapshot();   // the host's profile (a test profile in engine tests)
            SparkleServices.Inventory.Deck saved = d == null ? null : d.decks.Find(delegate(SparkleServices.Inventory.Deck x) { return x.id == id; });
            if (saved == null || saved.cards == null || saved.cards.Count == 0) throw new InvalidOperationException("Event deck " + id + " is missing or empty.");
            Deck built = new Deck();
            built.Name = saved.DisplayName;
            built.AvatarCardId = OrdinaryMatchRules.BaseAvatarId;
            AddSavedCards(built, saved, true);
            return built;
        }

        // ENG-50: a saved deck can hold a card the game doesn't have now (its mod is off or removed). The match plays without
        // it, never with another card in its place, and only if the cards that are left are enough for the mode. Decks with
        // nothing missing are left to the client's own checks, as before. The saved deck is not changed.
        internal sealed class InvalidDeckException : Exception { public InvalidDeckException(string message) : base(message) { } }

        // ENG-135: a saved deck's premium copies play as premium (ServerCard.Premium, LifecycleRestoration), as in the original
        // game; before, every card of a match was regular. Recorded per built deck: id -> premium copies.
        private static readonly Dictionary<Deck, Dictionary<int, int>> premiumCopies = new Dictionary<Deck, Dictionary<int, int>>();

        // One flag per card of the match deck, in its order: the first numPremium copies of each card are premium.
        internal static List<bool> PremiumFlags(IEnumerable<int> cards, Deck built)
        {
            List<bool> flags = new List<bool>();
            Dictionary<int, int> premium, left = new Dictionary<int, int>();
            lock (premiumCopies) { if (built == null || !premiumCopies.TryGetValue(built, out premium)) premium = null; }
            if (premium != null) foreach (KeyValuePair<int, int> e in premium) left[e.Key] = e.Value;
            foreach (int card in cards)
            {
                int n;
                bool isPremium = left.TryGetValue(card, out n) && n > 0;
                if (isPremium) left[card] = n - 1;
                flags.Add(isPremium);
            }
            return flags;
        }

        private static void AddSavedCards(Deck built, SparkleServices.Inventory.Deck saved, bool eventBattle)
        {
            int cards = 0, missing = 0;
            Dictionary<int, int> premium = new Dictionary<int, int>();
            foreach (SparkleServices.Inventory.Deck.DeckCard entry in saved.cards)
                if (entry.numPremium > 0 && GameManager.Instance.GetCard(entry.typeHash) != null)
                    premium[entry.typeHash] = (premium.ContainsKey(entry.typeHash) ? premium[entry.typeHash] : 0) + entry.numPremium;
            lock (premiumCopies) { premiumCopies.Clear(); if (premium.Count > 0) premiumCopies[built] = premium; }
            HashSet<CardSubtype> attributes = new HashSet<CardSubtype>();
            foreach (SparkleServices.Inventory.Deck.DeckCard entry in saved.cards)
            {
                int copies = entry.numRegular + entry.numPremium;
                Card card = GameManager.Instance.GetCard(entry.typeHash);
                if (card == null) { missing += copies; continue; }
                for (int n = 0; n < copies; n++) built.AddCard(entry.typeHash);
                cards += copies;
                if (copies > 0)
                    for (CardSubtype a = CardSubtype.Strength; a < CardSubtype.Neutral; a++) if (card.HasSubtype(a)) attributes.Add(a);
            }
            if (missing == 0) return;
            int min = 0, tri = 0;
            ServicesManager services = eventBattle ? Pixelplacement.Singleton<ServicesManager>.Instance : null;
            if (services != null && services.Events != null && services.Events.EventDescription != null)
            { min = services.Events.EventDescription.minDeckSizeOverride; tri = services.Events.EventDescription.minDeckSizeTriOverride; }
            if (!EnoughCards(cards, attributes.Count, min, tri))
                throw new InvalidDeckException("Deck " + saved.id + " has " + cards + " playable cards and " + missing + " the game doesn't have now: too few for this match.");
            Debug.Log("OFFLINE NATIVE MATCH: deck " + saved.id + " plays " + cards + " cards; " + missing + " are not in the game now and are left out");
        }

        // The client's own minimum (Inventory.Deck.UpdateValidity): 50 cards, 75 with three attributes, or the event's.
        internal static bool EnoughCards(int cards, int attributes, int min, int tri)
        { return cards >= (attributes > 2 ? (tri > 0 ? tri : 75) : (min > 0 ? min : 50)); }

        internal static Deck PlayerDeck(long deckId)
        {
            OfflinePlayerStateData d = state.Snapshot();
            SparkleServices.Inventory.Deck saved = d.decks.Find(delegate(SparkleServices.Inventory.Deck x) { return x.id == deckId; });
            if (saved == null && d.decks.Count > 0) saved = d.decks[0];
            if (saved == null || saved.cards == null || saved.cards.Count == 0) return null;
            Deck deck = new Deck();
            deck.Name = saved.DisplayName;
            deck.AvatarCardId = OrdinaryMatchRules.BaseAvatarId;
            AddSavedCards(deck, saved, false);
            return deck;
        }

        // X11: an extension's AI deck for the opponent the game has just picked (EverlastingHost.ChooseAiDeck); it may show
        // another original opponent (with that opponent's own name and portrait) so deck and opponent fit together.
        private static void LibraryDeck(GameConfiguration config, PlayerDescription ai, CustomDeck identity, Matching.ClientMatchRequest request, string kind, EverlastingHost.EventMatchPlan plan)
        {
            int slot = ai.InventoryTypes.IndexOf("avatar");
            string shown = slot >= 0 ? ai.InventoryValues[slot] : null;
            AiOpponent shownAi = shown == null ? null : config.AiOpponents.Find(delegate(AiOpponent x) { return x != null && x.ResourceId.UniqueName == shown; });
            EverlastingHost.AiDeckRequest q = new EverlastingHost.AiDeckRequest {
                Kind = kind, Difficulty = request.aiDifficulty.ToString(), Opponent = shown, OpponentRace = OfflineEmotes.OpponentRace(shownAi, ai.PlayerName),
                AiDeck = identity.ResourceId.UniqueName, EventId = request.eventId, Seed = OfflineMods.StableId((request.requestId ?? "") + "|" + shown),
                Tags = plan != null && plan.OpponentTags != null ? plan.OpponentTags : new string[0] };
            if (identity.Colors != null) foreach (CardSubtype c in identity.Colors) if (c != CardSubtype.Neutral) q.Colors.Add(c.ToString());
            EverlastingHost.AiDeckChoice choice = EverlastingHost.ChooseAiDeck(q);
            if (choice == null) return;
            ai.Deck.Clear(); ai.Premium.Clear();
            foreach (int id in choice.Cards) if (config.FindCardById(id) != null) ai.Deck.Add(id);
            if (!string.IsNullOrEmpty(choice.Opponent) && choice.Opponent != shown)
            {
                AiOpponent other = config.AiOpponents.Find(delegate(AiOpponent x) { return x != null && x.ResourceId.UniqueName == choice.Opponent; });
                if (other != null)
                {
                    ai.AiOpponentId = other.ResourceId.Id;
                    if (slot >= 0) ai.InventoryValues[slot] = other.ResourceId.UniqueName; else { ai.InventoryTypes.Add("avatar"); ai.InventoryValues.Add(other.ResourceId.UniqueName); }
                    string name = OfflineEmotes.OpponentDisplayName(other);
                    if (!string.IsNullOrEmpty(name)) ai.PlayerName = name;
                }
            }
            Debug.Log("EVERLASTING HOST: " + choice.Provider + " AI deck " + choice.DeckName + " (" + ai.Deck.Count + " cards) for " + (choice.Opponent ?? shown) + " [" + kind + ", " + q.Difficulty + "]");
        }

        // The scenario has no AI opponent of its own, so the caller's AI deck names it: the Default scenario, and in Arena a
        // boss scenario with none set (all six, ENG-86). Any other missing opponent is an error (Describe).
        internal static bool NamedByDeck(Scenario scenario, bool arena)
        {
            return scenario.ResourceId.UniqueName == "Default" || (arena && (scenario.AiOpponent == null || scenario.AiOpponent.resourceId == UniqueResourceId.GetInvalid().Id));
        }

        internal static PlayerDescription Describe(GameConfiguration config, Scenario scenario, PlayerType type, Deck chosen, bool arena)
        {
            GameManager manager = GameManager.Instance;
            Deck selected = manager.SelectedDeck, opponent = manager.AiOpponentSelectedDeck;
            PlayerDescription description;
            try
            {
                manager.SelectedDeck = OfflineDeckCatalog.Clone(chosen ?? defaultDeck.Deck);
                manager.AiOpponentSelectedDeck = OfflineDeckCatalog.Clone(type == PlayerType.AiOpponent && chosen != null ? chosen : defaultDeck.Deck);
                description = LockablePlayerDescriptions.LoadPlayerDescription(type);
            }
            finally { manager.SelectedDeck = selected; manager.AiOpponentSelectedDeck = opponent; }
            description.AiOpponentId = UniqueResourceId.GetInvalid().Id;
            if (type == PlayerType.Normal)
            {
                ServicesManager services = Pixelplacement.Singleton<ServicesManager>.Instance;
                description.PlayerName = services != null && services.AuthData != null ? services.AuthData.nickname : OfflineNativeFlow.Profile.Username;
                // Selected cosmetics travel in the description; the match intro reads "cardback" and "title" from them.
                if (State != null)
                {
                    OfflinePlayerStateData d = State.Snapshot();
                    foreach (string category in new string[] { "avatar", OfflineCosmetics.TitleCategory, OfflineCosmetics.CardBackCategory })
                    {
                        string value = d.GetSelected(category);
                        if (string.IsNullOrEmpty(value) || description.InventoryTypes.Contains(category)) continue;
                        description.InventoryTypes.Add(category); description.InventoryValues.Add(value);
                    }
                }
                return description;
            }
            if (NamedByDeck(scenario, arena)) return description; // practice and arena: named by the caller
            AiOpponent ai = config.AiOpponents.Find(delegate(AiOpponent x) { return x.ResourceId.Id == scenario.AiOpponent.resourceId; });
            if (ai == null) throw new InvalidOperationException("Scenario AI opponent is absent from the installed configuration.");
            description.PlayerName = ai.DisplayNameKey.RawKey;
            description.AiOpponentId = ai.ResourceId.Id;
            return description;
        }

        // A won story match completes its chapter event (unlocking follows campaign rules).
        internal static bool RecordRewardChanges(OfflinePlayerStateData d, Action action)
        {
            long before = d.nextRewardId;
            action();
            return d.nextRewardId > before;
        }

        private static void RecordResultOnce()
        {
            Simulation sim = CurrentSimulation;
            if (sim == null || resultRecorded || sim._gameState == null || sim._gameState.GamePhase != GamePhase.Results) return;
            resultRecorded = true;
            PlayerState human = sim.Players.Find(delegate(PlayerState p) { return p.PlayerType == (int)PlayerType.Normal; });
            bool won = human != null && sim.WinnerId.Id == human.NetId.Id;
            LastResult = won ? "Win" : "Lose";
            foreach (PlayerState p in sim.Players)
            {
                PlayerUniqueId owner = p.NetId;
                List<ServerCard> avatars = sim.CardCatalog.GatherCardList(delegate(ServerCard c) { return c.OwnerNetId == owner && c.HasSubtype(CardSubtype.Avatar); });
                ServerCard avatar = avatars.Count > 0 ? avatars[0] : null;
                if (avatar != null) Debug.Log("OFFLINE NATIVE MATCH: avatar of " + p.NetId.Id + " in " + avatar.CurrentGameZoneName + " health=" + avatar.CurrentHealth + " starting=" + avatar.QueryAttribute(AttributeType.StartingHealth).Value + " card=" + avatar.CardId);
                Debug.Log("OFFLINE NATIVE MATCH: end state player " + p.NetId.Id + " human=" + (p.PlayerType == (int)PlayerType.Normal) + " turns=" + p.QueryAttribute(AttributeType.TurnCount).Value
                    + " magicka=" + p.QueryAttribute(AttributeType.Mana).Value + " maxMagicka=" + (avatar == null ? -1 : avatar.QueryAttribute(AttributeType.MaxMana).Value)
                    + " health=" + (avatar == null ? -1 : avatar.CurrentHealth));
            }
            ResultsRecorded++; ResultHistory += CurrentScenarioName + "=" + LastResult + ";";
            OfflineModes.Mode playedMode = OfflineModes.Active;
            if (playedMode != null && won && playedMode.RewardGold > 0 && state != null)
            {
                int gold = playedMode.RewardGold;
                state.Mutate(delegate(OfflinePlayerStateData d) { d.gold += gold; });
                Debug.Log("OFFLINE MODES: won " + playedMode.Key + ": +" + gold + " gold");
            }
            int eventId = CurrentChapterEventId;
            bool completed = false;
            bool rewarded = false;
            string ratingMode = CurrentRatingMode;
            if (ratingMode != null)
                try { state.Mutate(delegate(OfflinePlayerStateData d) { rewarded |= RecordRewardChanges(d, delegate { OfflineRankedService.RecordMatch(d, ratingMode, won); }); }); }
                catch (Exception e) { Debug.LogError("OFFLINE NATIVE MATCH: ranked result NOT saved: " + e); }
            try { state.Mutate(delegate(OfflinePlayerStateData d) { rewarded |= RecordRewardChanges(d, delegate { OfflineQuestService.RecordProgress(sim, d); }); }); }
            catch (Exception e) { Debug.LogError("OFFLINE NATIVE MATCH: quest/title progress NOT saved: " + e); }
            try
            {
                if (won || CurrentArenaIndex >= 0) state.Mutate(delegate(OfflinePlayerStateData d) { rewarded |= RecordRewardChanges(d, delegate {
                    if (CurrentArenaIndex >= 0) { OfflineArenaService.RecordResult(d, CurrentArenaType, CurrentArenaIndex, won); return; }
                    completed = OfflineCampaignService.CompleteEvent(d, eventId, CurrentMastery);
                    if (completed) OfflineCampaignService.RecordBattleChoice(d, eventId, CurrentScenarioId, CurrentIntroChoice, CurrentMastery);
                    if (completed) OfflineRewardsService.GrantEvent(d, eventId, CurrentMastery); }); });
            }
            catch (Exception e) { Debug.LogError("OFFLINE NATIVE MATCH: match result NOT saved: " + e); }
            // The original server pushed "matchrewards" for this match id; the client then
            // refreshes rewards/list before its results/rewards screens (else a 5 s timeout).
            Rewards.MatchRewardsNotice notice = new Rewards.MatchRewardsNotice();
            string xpMode = CurrentXpMode;
            try { state.Mutate(delegate(OfflinePlayerStateData d) { rewarded |= RecordRewardChanges(d, delegate { OfflineLevelService.AwardMatch(d, xpMode, won); }); }); }
            catch (Exception e) { Debug.LogError("OFFLINE NATIVE MATCH: match XP NOT saved: " + e); }
            // Extensions (EverlastingHost) see every finished match and may queue their own rewards.
            rewarded |= EverlastingHost.RaiseMatchEnded(new EverlastingHost.MatchResult { Mode = xpMode, RatingMode = ratingMode, Won = won,
                Scenario = CurrentScenarioName, ChapterEventId = eventId, ArenaIndex = CurrentArenaIndex, MatchId = CurrentMatchId, EventId = CurrentEventId });
            notice.receivedRewards = rewarded; notice.matchId = CurrentMatchId;
            PubSub.CreatePushNotification("matchrewards", JsonUtility.ToJson(notice));
            Debug.Log("OFFLINE NATIVE MATCH: " + CurrentScenarioName + " result " + LastResult + "; chapter event " + eventId + " completed=" + completed + " rewarded=" + rewarded + ".");
        }
    }

    public sealed class OfflineNativeMatchPump : MonoBehaviour
    {
        private void Update() { OfflineNativeMatch.Pump(); }
    }
}
