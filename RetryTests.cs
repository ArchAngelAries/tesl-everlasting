using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using Pixelplacement;
using SparkleServices;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-90: Retry in a story battle or puzzle. Each test starts a battle through the real matching/reserve and matching/add
    // handlers and the real server start, ends it as a loss (Retry concedes), then builds the Retry request from the retry data
    // the server sent, exactly as the client does (GameNetworkManager, then EndGameState), and sends it through the same
    // handlers. These are recorded results, not played ones. Pressing the real Retry button is checked in hidden client runs.
    public static class RetryTests
    {
        private static readonly BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static GameConfiguration config;
        private static string folder;
        private static CcgRpc.RetryInfo sent;   // what the human's client is sent when it connects

        private sealed class Battle { public int Event; public bool Master; public string Scenario; public int Choice; public string Name; }

        public static void Run(GameConfiguration configuration, Action<string, Action> test, string output)
        {
            config = configuration;
            folder = Path.Combine(Path.Combine(output, "retry-tests"), Guid.NewGuid().ToString("N"));
            test("retry-story-battle-normal-twice", delegate { Twice(Find("DBH", false)); });
            test("retry-story-battle-master-twice", delegate { Twice(Find("DBH", true)); });
            bool mods = HasKind("MOD:");   // mod stories exist only when a story mod is installed (audits run with mods off)
            if (mods) test("retry-mod-story-battle-twice", delegate { Twice(Find("MOD:", false)); });
            test("retry-puzzle-twice", delegate { Twice(Find("PUZ_", false)); });
            test("retry-sends-back-the-second-choice-and-the-win-saves-it", delegate {
                Battle b = Choice("CWC_Act3_Ep5_FactotumTitan", 2);
                using (Session s = new Session(b))
                {
                    s.Start(First(b)); string before = s.Story();
                    s.End(false);
                    Require(s.Story() == before && s.SavedChoice() == 0, "The abandoned battle changed the story or saved a choice.");
                    s.Start(ClientRetry("Retry")); Same(b, "Retry");
                    s.End(true);
                    Require(s.SavedChoice() == 2, "Second was chosen and sent again on Retry, and the win saved " + s.SavedChoice() + ".");
                }
            });
            // Receiving the battle's data makes the client look its event up. If it isn't found, the client forgets which story it was in.
            test("retry-guard-the-client-finds-every-story-event", delegate {
                int events = 0; List<string> missing = new List<string>();
                foreach (SPTESL.Campaign c in config.Campaigns) foreach (Act a in c.Acts) foreach (Chapter ch in a.Chapters) foreach (ChapterEvent e in ch.ChapterEvents)
                    foreach (bool master in new bool[] { false, true })
                    {
                        SettingsManager.MatchCampaignDesc d = CampaignService.GetMatchCampaignDesc(e.ResourceId.Id, master);
                        if (d.CampaignId != c.ResourceId.Id || d.ActId != a.ResourceId.Id || d.ChapterId != ch.ResourceId.Id || d.ChapterEventId != e.ResourceId.Id || d.IsMastery != master)
                            missing.Add(e.ResourceId.UniqueName);
                        events++;
                    }
                Require(events > 200 && missing.Count == 0, "Not found, or found in another place (" + missing.Count + " of " + events + "): " + string.Join(", ", missing.ToArray()));
            });
            // Each kind of battle by itself: the game's own story (Normal and Master), a mod story, a puzzle and onboarding's campaign.
            test("retry-the-battle-data-is-sent-for-every-kind-of-battle", delegate {
                List<Battle> kinds = new List<Battle> { Find("DBH", false), Find("DBH", true), Find("PUZ_", false) };
                if (mods) kinds.Add(Find("MOD:", false));
                foreach (Battle b in kinds)
                    using (Session session = new Session(b))
                    {
                        session.Start(First(b));
                        Require(sent.CampaignMatchInfo != null && sent.CampaignMatchInfo.ChapterEventId == b.Event && sent.CampaignMatchInfo.IsMastery == b.Master
                            && sent.CampaignMatchInfo.ScenarioName == b.Scenario && sent.CampaignMatchInfo.IntroChoice == b.Choice
                            && sent.MatchMode == (int)Matching.IMatchMode.Campaign, b.Name + (b.Master ? " (Master)" : "") + ": " + sent);
                    }
            });
            // ENG-93: onboarding's three battles send no battle data, so their Retry stays as before.
            test("retry-onboarding-battles-send-no-battle-data", delegate {
                Battle b = Find("TFH", false);
                Require(b.Scenario.StartsWith("TFH_Act1_Chapter", StringComparison.Ordinal), "SETUP: onboarding starts from " + b.Scenario + ".");
                using (Session session = new Session(b))
                {
                    session.Start(First(b));
                    Require(sent.CampaignMatchInfo == null && sent.MatchMode == (int)Matching.IMatchMode.Campaign, b.Scenario + ": " + sent);
                }
            });
            // A Retry pressed as the battle is won is dropped when the results open, so the win's rewards and ending follow; after a
            // loss (Retry concedes) it still starts the battle again.
            test("retry-a-won-battle-keeps-its-ending", delegate {
                SettingsManager settings = Singleton<SettingsManager>.Instance;
                SettingsData.EndGameType savedType = settings.GameCompletionType; bool savedFlag = settings.LastRetryMatchRequestData.IsRetryRequested;
                try
                {
                    settings.GameCompletionType = SettingsData.EndGameType.Win; settings.LastRetryMatchRequestData.IsRetryRequested = true;
                    bool dropped = OfflineNativeMatch.KeepWinOverRetry();
                    Require(dropped && !settings.LastRetryMatchRequestData.IsRetryRequested, "A Retry pressed as the battle was won was kept; the win's ending would be skipped.");
                    settings.GameCompletionType = SettingsData.EndGameType.Lose; settings.LastRetryMatchRequestData.IsRetryRequested = true;
                    Require(!OfflineNativeMatch.KeepWinOverRetry() && settings.LastRetryMatchRequestData.IsRetryRequested, "A Retry after a loss was dropped.");
                }
                finally { settings.GameCompletionType = savedType; settings.LastRetryMatchRequestData.IsRetryRequested = savedFlag; }
            });
            // An event that isn't in the list: the battle starts as before, and nothing is sent that would clear the client's story.
            test("retry-guard-an-unknown-event-starts-and-sends-no-battle-data", delegate {
                Battle b = Find("DBH", false); b.Event = 690090;
                Require(CampaignService.GetMatchCampaignDesc(b.Event, false).ChapterEventId != b.Event, "SETUP: the test id is in use.");
                using (Session session = new Session(b))
                {
                    session.Start(First(b));
                    Require(sent.CampaignMatchInfo == null && sent.MatchMode == (int)Matching.IMatchMode.Campaign, "Sent: " + sent);
                }
            });
            // A broken campaign list must never stop a battle from starting. The broken entry comes first, so the lookup reaches it
            // before the battle's own campaign. Each of these is a real match start, and nothing is sent.
            foreach (string broken in new string[] { "campaign", "act", "chapter" })
            {
                string kind = broken;
                test("retry-guard-a-null-" + kind + "-still-starts-the-match-and-sends-no-battle-data", delegate {
                    Battle b = Find("DBH", false);
                    List<SPTESL.Campaign> all = config.Campaigns;
                    SPTESL.Campaign bad = kind == "campaign" ? null : new SPTESL.Campaign { ResourceId = new UniqueResourceId { Id = 690091, UniqueName = "Eng90Test" } };
                    if (kind == "act") bad.Acts = new List<Act> { null };
                    if (kind == "chapter") bad.Acts = new List<Act> { new Act { ResourceId = new UniqueResourceId { Id = 690092, UniqueName = "Eng90TestAct" }, Chapters = new List<Chapter> { null } } };
                    using (Session session = new Session(b))
                    {
                        List<SPTESL.Campaign> list = new List<SPTESL.Campaign> { bad };
                        list.AddRange(all);
                        try
                        {
                            config.Campaigns = list;
                            bool threw = false;
                            try { CampaignService.GetMatchCampaignDesc(b.Event, false); } catch (NullReferenceException) { threw = true; }
                            Require(threw, "SETUP: the client's lookup did not reach the null " + kind + ".");
                            session.Start(First(b));
                            Require(sent.CampaignMatchInfo == null && sent.MatchMode == (int)Matching.IMatchMode.Campaign && OfflineNativeMatch.CurrentChapterEventId == b.Event, "Sent: " + sent);
                        }
                        finally { config.Campaigns = all; }
                    }
                });
            }
            // A lookup that fails must not stop the match start: nothing is sent instead. (The helper only exists with the fix.)
            test("retry-a-failed-lookup-sends-nothing", delegate {
                Battle b = Find("DBH", false);
                Require(Call(typeof(OfflineNativeMatch), "RetryBattle", null, First(b)) != null, "The battle's data is not sent.");
                List<SPTESL.Campaign> all = config.Campaigns;
                foreach (List<SPTESL.Campaign> list in new List<SPTESL.Campaign>[] { null, new List<SPTESL.Campaign>(), new List<SPTESL.Campaign> { null } })
                    try
                    {
                        config.Campaigns = list;
                        Require(Call(typeof(OfflineNativeMatch), "RetryBattle", null, First(b)) == null, "Data was sent without a usable campaign list.");
                    }
                    finally { config.Campaigns = all; }
                Matching.ClientMatchRequest empty = First(b); empty.campaignData.scenarioName = null;
                Matching.ClientMatchRequest none = First(b); none.campaignData = null;
                Require(Call(typeof(OfflineNativeMatch), "RetryBattle", null, empty) == null && Call(typeof(OfflineNativeMatch), "RetryBattle", null, none) == null,
                    "Data was sent without a battle name.");
            });
            foreach (Matching.IMatchMode mode in new Matching.IMatchMode[] { Matching.IMatchMode.PracticeBattle, Matching.IMatchMode.VersusBattle })
                foreach (Matching.IMatchType type in new Matching.IMatchType[] { Matching.IMatchType.Solo, Matching.IMatchType.Multi })
                {
                    if (mode == Matching.IMatchMode.VersusBattle && type == Matching.IMatchType.Solo) continue;
                    Matching.IMatchMode m = mode; Matching.IMatchType t = type;
                    test("retry-guard-other-modes-send-no-battle-data-" + m + "-" + t, delegate {
                        using (Session s = new Session(null))
                        {
                            Matching.ClientMatchRequest r = new Matching.ClientMatchRequest();
                            r.matchMode = m; r.matchType = t; r.aiDifficulty = Matching.IAiDifficulty.Novice; r.arenaMatchOrderIndex = 0;
                            // The client always sends the object, and here even a leftover battle in it must not be sent back.
                            r.campaignData = new Matching.ICampaignMatchDesc { chapterEventId = 1, scenarioName = "Leftover", introChoice = (SparkleServices.Campaign.IUserCampaignChoice)2 };
                            s.Start(r);
                            Require(sent != null && sent.CampaignMatchInfo == null && sent.MatchMode == (int)m && sent.MatchType == (int)t,
                                "The retry data changed: " + sent);
                        }
                    });
                }
        }

        // Two Retries in a row. Each abandoned battle must change nothing in the story.
        private static void Twice(Battle b)
        {
            using (Session s = new Session(b))
            {
                s.Start(First(b));
                string before = s.Story();
                for (int i = 1; i <= 2; i++)
                {
                    s.End(false);
                    Require(s.Story() == before, "The abandoned battle changed the story (before Retry " + i + ").");
                    s.Start(ClientRetry("Retry " + i));
                    Same(b, "Retry " + i);
                }
                s.End(false);
            }
        }

        private static void Same(Battle b, string when)
        {
            Scenario scenario = config.Scenarios.Find(delegate(Scenario x) { return x.ResourceId.UniqueName == b.Scenario; });
            Require(OfflineNativeMatch.CurrentChapterEventId == b.Event && OfflineNativeMatch.CurrentMastery == b.Master && scenario != null
                && startedScenario == scenario.ResourceId.Id, when + " started another battle (event " + OfflineNativeMatch.CurrentChapterEventId + ", scenario " + startedScenario + ").");
        }

        private static Matching.ClientMatchRequest First(Battle b)
        {
            Matching.ClientMatchRequest r = new Matching.ClientMatchRequest();
            r.matchMode = Matching.IMatchMode.Campaign;
            r.campaignData = new Matching.ICampaignMatchDesc { chapterEventId = b.Event, isMastery = b.Master, scenarioName = b.Scenario,
                introChoice = (SparkleServices.Campaign.IUserCampaignChoice)b.Choice };
            return r;
        }

        // The client starts with empty data at each connection, copies only what the server sent, then Retry sends that.
        private static Matching.ClientMatchRequest ClientRetry(string when)
        {
            Require(sent != null, "SETUP: no retry data was sent.");
            SettingsManager.RetryMatchRequestData data = new SettingsManager.RetryMatchRequestData();
            data.AiDifficulty = (Matching.IAiDifficulty)sent.AiDifficulty;
            data.ArenaMatchOrderIndex = sent.ArenaMatchOrderIndex;
            if (sent.CampaignMatchInfo != null)
            {
                data.CampaignData.chapterEventId = sent.CampaignMatchInfo.ChapterEventId;
                data.CampaignData.introChoice = (SparkleServices.Campaign.IUserCampaignChoice)sent.CampaignMatchInfo.IntroChoice;
                data.CampaignData.isMastery = sent.CampaignMatchInfo.IsMastery;
                data.CampaignData.scenarioName = sent.CampaignMatchInfo.ScenarioName;
            }
            data.DeckId = sent.PlayerDeckId; data.MatchType = (Matching.IMatchType)sent.MatchType; data.MatchMode = (Matching.IMatchMode)sent.MatchMode;
            Require(data.MatchMode == Matching.IMatchMode.Campaign, "SETUP: the client only offers Retry in campaign matches.");
            Matching.ClientMatchRequest r = new Matching.ClientMatchRequest();
            r.deckId = data.DeckId; r.matchType = data.MatchType; r.matchMode = data.MatchMode; r.aiDifficulty = data.AiDifficulty;
            r.campaignData = data.CampaignData; r.arenaMatchOrderIndex = data.ArenaMatchOrderIndex;
            what = when + " (battle name " + (string.IsNullOrEmpty(data.CampaignData.scenarioName) ? "EMPTY" : data.CampaignData.scenarioName) + ")";
            return r;
        }
        private static string what = "the first start";
        private static int startedScenario;

        private static bool HasKind(string kind)
        {
            try { Find(kind, false); return true; } catch (InvalidOperationException) { return false; }
        }

        private static Battle Find(string kind, bool master)
        {
            foreach (SPTESL.Campaign c in config.Campaigns)
            {
                if (kind == "DBH" && c.ResourceId.UniqueName != "DBH") continue;
                if (kind == "TFH" && c.ResourceId.Id != 838862610) continue;   // the campaign onboarding starts from
                foreach (Act a in c.Acts) foreach (Chapter ch in a.Chapters) foreach (ChapterEvent e in ch.ChapterEvents)
                {
                    if (kind == "MOD:" && !e.ResourceId.UniqueName.StartsWith("MOD:", StringComparison.Ordinal)) continue;
                    foreach (GatedScenario g in e.GatedScenarios)
                    {
                        if (g.RequiredOutcomes.Count > 0) continue;
                        UniqueResourceReference reference = master ? g.MasterScenario : g.Scenario;
                        Scenario s = reference == null ? null : GameManager.Instance.FindScenario(reference.resourceId);
                        if (s == null || (kind == "PUZ_") != s.ResourceId.UniqueName.StartsWith("PUZ_", StringComparison.Ordinal)) continue;
                        return new Battle { Event = e.ResourceId.Id, Master = master, Scenario = s.ResourceId.UniqueName, Name = e.ResourceId.UniqueName };
                    }
                }
            }
            throw new InvalidOperationException("SETUP: no " + kind + " battle" + (master ? " on Master." : "."));
        }

        private static Battle Choice(string eventName, int choice)
        {
            foreach (SPTESL.Campaign c in config.Campaigns) foreach (Act a in c.Acts) foreach (Chapter ch in a.Chapters) foreach (ChapterEvent e in ch.ChapterEvents)
                if (e.ResourceId.UniqueName == eventName)
                    foreach (GatedScenario g in e.GatedScenarios)
                        if (g.RequiredOutcomes.Exists(delegate(ChapterEventOutcome o) { return o.ChapterEvent.resourceId == e.ResourceId.Id
                            && o.ModalType == DialogueModalType.Intro && o.ModalChoiceIndex == choice - 1; }))
                            return new Battle { Event = e.ResourceId.Id, Scenario = GameManager.Instance.FindScenario(g.Scenario.resourceId).ResourceId.UniqueName, Choice = choice, Name = eventName };
            throw new InvalidOperationException("SETUP: no choice " + choice + " in " + eventName);
        }

        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

        private static object Call(Type type, string name, object target, params object[] args)
        {
            MethodInfo m = type.GetMethod(name, Any);
            if (m == null) throw new InvalidOperationException("SETUP: " + type.Name + "." + name + " not found.");
            try { return m.Invoke(target, args); }
            catch (TargetInvocationException e) { throw new InvalidOperationException(type.Name + "." + name + ": " + e.InnerException, e.InnerException); }
        }

        private static void Started(MatchConfiguration.StartInfo __1) { sent = __1.Users[0].RetryInfo; startedScenario = __1.ScenarioId; }

        // One throwaway player (as StoryChoiceTests): the match code's profile and folder are swapped, and everything is put back.
        private sealed class Session : IDisposable
        {
            private static bool prepared;
            private readonly Battle battle;
            private readonly OfflinePlayerState profile;
            private readonly object oldState, oldFolder, oldPlayer;
            private readonly List<SPTESL.Campaign> oldContent;

            public Session(Battle b)
            {
                battle = b; sent = null; startedScenario = 0; what = "the first start";
                Type match = typeof(OfflineNativeMatch);
                Require(GameNetworkManager.Instance != null && OfflineNativeMatch.CurrentSimulation == null, "SETUP: no GameNetworkManager, or a match is open.");
                if (!prepared)
                {
                    // The suite has loaded the rules and the restorations: only the deck catalog stage (6) is left.
                    if (!(bool)match.GetField("engineInstalled", Any).GetValue(null)) match.GetField("engineStage", Any).SetValue(null, 6);
                    Harmony harmony = new Harmony("local.tesl.offline.tests.retry");
                    harmony.Patch(AccessTools.Constructor(typeof(TcpNetworkServer), new Type[] { typeof(int) }), null, null, new HarmonyMethod(match, "LoopbackListener"), null, null);
                    harmony.Patch(AccessTools.Method(typeof(Simulation), "Start"), new HarmonyMethod(typeof(RetryTests), "Started"), null, null, null, null);
                    prepared = true;
                }
                string path = Path.Combine(Path.Combine(folder, Guid.NewGuid().ToString("N")), "state.json");
                profile = new OfflinePlayerState(path);
                oldState = match.GetField("state", Any).GetValue(null);
                oldFolder = match.GetField("exportDirectory", Any).GetValue(null);
                oldContent = OfflineCampaignService.Content;
                oldPlayer = OfflineNativeFlow.Profile;
                match.GetField("state", Any).SetValue(null, profile);
                match.GetField("exportDirectory", Any).SetValue(null, Path.GetDirectoryName(Path.GetDirectoryName(folder)));
                OfflineCampaignService.PublishContent(config.Campaigns);
                try
                {
                    SetPlayer(OfflineLocalProfile.Open(Path.Combine(Path.GetDirectoryName(path), "player")));
                    profile.Mutate(delegate(OfflinePlayerStateData d) {
                        OfflineCampaignService.EnsureStarted(d);
                        if (battle != null && battle.Choice > 0) OfflineCampaignService.JumpBefore(d, battle.Event, battle.Master); });
                }
                catch { Restore(); throw; }
            }

            // Every story event's finished flag and saved choices.
            public string Story()
            {
                StringBuilder b = new StringBuilder();
                foreach (SparkleServices.Campaign.IUserCampaignData c in profile.Snapshot().campaigns) foreach (SparkleServices.Campaign.IUserActData a in c.actData)
                    foreach (SparkleServices.Campaign.IUserChapterData ch in a.chapterData) foreach (SparkleServices.Campaign.IUserChapterEventData e in ch.chapterEventData)
                        b.Append(e.chapterEventId).Append(a.isMastery ? "m" : "n").Append(e.isComplete ? 1 : 0).Append((int)e.introChoice).Append(';');
                return b.ToString();
            }

            public int SavedChoice()
            {
                foreach (SparkleServices.Campaign.IUserCampaignData c in profile.Snapshot().campaigns) foreach (SparkleServices.Campaign.IUserActData a in c.actData)
                    if (a.isMastery == battle.Master)
                        foreach (SparkleServices.Campaign.IUserChapterData ch in a.chapterData) foreach (SparkleServices.Campaign.IUserChapterEventData e in ch.chapterEventData)
                            if (e.chapterEventId == battle.Event) return (int)e.introChoice;
                throw new InvalidOperationException("SETUP: the event is not in the profile.");
            }

            // As the client: reserve, then add (which waits for the main thread's Pump to start the server).
            public void Start(Matching.ClientMatchRequest request)
            {
                Type match = typeof(OfflineNativeMatch);
                sent = null; startedScenario = 0;
                request.requestId = JsonUtility.FromJson<Matching.ClientMatchReserveRequestResult>((string)Call(match, "Reserve", null, "POST", "matching/reserve", "{}")).requestId;
                string body = JsonUtility.ToJson(request), answer = null; Exception error = null;
                Thread client = new Thread(delegate() {
                    try { answer = (string)Call(match, "Add", null, "POST", "matching/add", body); } catch (Exception e) { error = e; } });
                client.IsBackground = true; client.Start();
                for (int i = 0; i < 1750 && client.IsAlive; i++) { OfflineNativeMatch.Pump(); Thread.Sleep(20); }
                Require(!client.IsAlive && error == null && answer != null, "SETUP: matching/add did not answer (" + (error == null ? "timeout" : error.Message) + ").");
                ResultCode code = JsonUtility.FromJson<Matching.ClientMatchRequestResult>(answer).resultCode;
                Require(code == ResultCode.Ok, "Our server refused " + what + ": " + code + " (" + match.GetField("failure", Any).GetValue(null) + ").");
                Require(OfflineNativeMatch.CurrentSimulation != null && sent != null, "SETUP: " + what + " did not start a match.");
            }

            // The game's own end of match, then the result code, then the unjoined server is stopped.
            public void End(bool won)
            {
                Simulation sim = OfflineNativeMatch.CurrentSimulation;
                int human = sim.Players.FindIndex(delegate(PlayerState p) { return p.PlayerType == (int)PlayerType.Normal; });
                int before = OfflineNativeMatch.ResultsRecorded, loser = won ? 1 - human : human;
                Call(typeof(Simulation), "EndGame", sim, loser == 0, loser == 1);
                OfflineNativeMatch.Pump();
                Require(OfflineNativeMatch.ResultsRecorded == before + 1 && OfflineNativeMatch.LastResult == (won ? "Win" : "Lose"), "SETUP: the result was not recorded.");
                Call(typeof(OfflineNativeMatch), "Teardown", null);
                Require(OfflineNativeMatch.CurrentSimulation == null, "SETUP: the match was not closed.");
            }

            private static void SetPlayer(object player)
            { typeof(OfflineNativeFlow).GetProperty("Profile", Any).GetSetMethod(true).Invoke(null, new object[] { player }); }

            private void Restore()
            {
                Type match = typeof(OfflineNativeMatch);
                OfflineCampaignService.PublishContent(oldContent);
                SetPlayer(oldPlayer);
                match.GetField("state", Any).SetValue(null, oldState);
                match.GetField("exportDirectory", Any).SetValue(null, oldFolder);
            }

            public void Dispose()
            {
                try { if (OfflineNativeMatch.CurrentSimulation != null) Call(typeof(OfflineNativeMatch), "Teardown", null); }
                finally { Restore(); }
            }
        }
    }
}
