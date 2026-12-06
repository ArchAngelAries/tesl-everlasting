using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using SparkleServices;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-85: a story battle's dialogue choice, through the real request handlers (matching/reserve and matching/add), the
    // real server start and the real result code (OfflineNativeMatch.Pump). The match is ended with the game's own
    // Simulation.EndGame: a recorded result, not a played win. RecordBattleChoice is never called directly.
    // Every test uses its own new profile under the test output folder. Expected choices come from the configuration.
    public static class StoryChoiceTests
    {
        private static readonly BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static GameConfiguration config;
        private static string folder;

        private sealed class Pick
        {
            public ChapterEvent Event; public GatedScenario Battle; public int Choice; public bool Master;
            public string Scenario;
            public string Name { get { return Event.ResourceId.UniqueName + "-" + (SparkleServices.Campaign.IUserCampaignChoice)Choice + (Master ? "-master" : "-normal"); } }
        }

        public static void Run(GameConfiguration configuration, Action<string, Action> test, string output)
        {
            config = configuration;
            folder = Path.Combine(Path.Combine(output, "story-choice-tests"), Guid.NewGuid().ToString("N"));
            List<Pick> picks = Picks();
            test("story-choice-list-of-choice-battles", delegate {
                int second = picks.FindAll(delegate(Pick p) { return p.Choice == 2; }).Count, third = picks.FindAll(delegate(Pick p) { return p.Choice == 3; }).Count;
                Require(picks.Exists(delegate(Pick p) { return p.Master; }) && picks.Exists(delegate(Pick p) { return IsMod(p.Event); }) && second > 0 && third > 0,
                    "The list is missing Master, mod, second or third choices (" + picks.Count + " battles).");
            });
            foreach (Pick x in picks)
            {
                Pick pick = x;
                test("story-choice-" + (IsMod(pick.Event) ? "mod-control-" : "win-") + pick.Name, delegate {
                    using (Session s = new Session(pick.Event.ResourceId.Id, pick.Master))
                    {
                        // what else the option needs, or the client can't offer it (the disguise comes from an event later in the list)
                        foreach (ChapterEventOutcome other in pick.Battle.RequiredOutcomes)
                            if (other.ChapterEvent.resourceId != pick.Event.ResourceId.Id)
                            {
                                Require(other.ModalType == DialogueModalType.None, "SETUP: the option also needs another event's choice.");
                                s.SetDone(other.ChapterEvent.resourceId, pick.Master, true);
                            }
                        s.Start(pick.Scenario, pick.Choice);
                        s.End(true);
                        Require(s.Entry(pick.Master).isComplete, "SETUP: the won event was not completed, so this does not test the choice.");
                        int afterWin = (int)s.Entry(pick.Master).introChoice;
                        int afterList = s.ReloadAndList(pick.Master);
                        Require(afterWin == pick.Choice && afterList == pick.Choice,
                            "Choice " + pick.Choice + " was sent; saved after the win: " + afterWin + "; after a reload and the story list: " + afterList + ".");
                        Require(s.OtherDifficultyUnchanged(), "The other difficulty's choice changed.");
                    }
                });
            }
            // A later replay with another option keeps the first saved choice.
            foreach (string eventName in new string[] { "CWC_Act3_Ep5_FactotumTitan", "DBH_Ep6_Event_PickSides", null })
            {
                string wanted = eventName;
                List<Pick> options = picks.FindAll(delegate(Pick p) { return !p.Master && (wanted == null ? IsMod(p.Event) : p.Event.ResourceId.UniqueName == wanted); });
                test("story-choice-replay-keeps-" + (wanted ?? "mod"), delegate {
                    Pick first = options.Find(delegate(Pick p) { return p.Choice == 2; }), replay = options.Find(delegate(Pick p) { return first != null && p.Event == first.Event && p.Choice == 1; });
                    Require(first != null && replay != null, "SETUP: no event with a first and a second choice.");
                    using (Session s = new Session(first.Event.ResourceId.Id, false))
                    {
                        s.Start(first.Scenario, 2); s.End(true);
                        Require(s.Entry(false).isComplete, "SETUP: the won event was not completed.");
                        int afterWin = (int)s.Entry(false).introChoice;
                        s.Start(replay.Scenario, 1); s.End(true);
                        int afterReplay = (int)s.Entry(false).introChoice;
                        int afterList = s.ReloadAndList(false);
                        Require(afterWin == 2 && afterReplay == 2 && afterList == 2, "First win chose 2, the replay chose 1; saved after the win: " + afterWin
                            + "; after the replay: " + afterReplay + "; after a reload and the story list: " + afterList + ".");
                    }
                });
            }
            // After a lost battle, the win's choice counts, not the lost one's.
            test("story-choice-lost-then-won-saves-the-won-choice", delegate {
                Pick second = picks.Find(delegate(Pick p) { return !p.Master && p.Choice == 2 && p.Event.ResourceId.UniqueName == "CWC_Act3_Ep5_FactotumTitan"; });
                Pick first = picks.Find(delegate(Pick p) { return second != null && !p.Master && p.Event == second.Event && p.Choice == 1; });
                Require(second != null && first != null, "SETUP: Factotum Titan's options are missing.");
                using (Session s = new Session(second.Event.ResourceId.Id, false))
                {
                    s.Start(first.Scenario, 1); s.End(false);
                    int afterLoss = (int)s.Entry(false).introChoice;
                    Require(!s.Entry(false).isComplete && afterLoss == 0, "A lost battle completed the event or saved a choice (" + afterLoss + ").");
                    s.Start(second.Scenario, 2); s.End(true);
                    int afterWin = (int)s.Entry(false).introChoice, afterList = s.ReloadAndList(false);
                    Require(afterWin == 2 && afterList == 2, "Lost with 1, then won with 2; saved after the win: " + afterWin + "; after a reload and the story list: " + afterList + ".");
                }
            });
            // Guards: these save nothing without a fix too.
            test("story-choice-guard-a-lost-battle-saves-nothing", delegate {
                Pick pick = picks.Find(delegate(Pick p) { return !p.Master && p.Choice == 2 && p.Event.ResourceId.UniqueName == "CWC_Act3_Ep5_FactotumTitan"; });
                Require(pick != null, "SETUP: Factotum Titan's second option is missing.");
                using (Session s = new Session(pick.Event.ResourceId.Id, false))
                {
                    s.Start(pick.Scenario, 2); s.End(false);
                    Require(!s.Entry(false).isComplete && (int)s.Entry(false).introChoice == 0 && s.ReloadAndList(false) == 0, "A lost battle saved a choice.");
                }
            });
            test("story-choice-guard-dialogue-without-a-choice-saves-nothing", delegate {
                ChapterEvent plain = null;
                foreach (string campaign in new string[] { "DBH", "CWC" })
                    foreach (SPTESL.Campaign c in config.Campaigns)
                        if (c != null && c.ResourceId.UniqueName == campaign)
                            foreach (Act a in c.Acts) foreach (Chapter ch in a.Chapters) foreach (ChapterEvent e in ch.ChapterEvents)
                                if (plain == null && e.GatedScenarios.Count > 0 && e.IntroModal != null && e.IntroModal.DialogueDataEvents.Count > 0
                                    && !e.GatedScenarios.Exists(delegate(GatedScenario g) { return OwnChoice(e, g) > 0; })) plain = e;
                Require(plain != null, "SETUP: no story battle with dialogue and no choice.");
                using (Session s = new Session(plain.ResourceId.Id, false))
                {
                    s.Start(ScenarioName(plain.GatedScenarios[0].Scenario.resourceId), 1); s.End(true);
                    Require(s.Entry(false).isComplete, "SETUP: " + plain.ResourceId.UniqueName + " was not completed.");
                    Require((int)s.Entry(false).introChoice == 0 && s.ReloadAndList(false) == 0, plain.ResourceId.UniqueName + " has no choice, but one was saved.");
                }
            });
            // The same battle is the "no disguise" option and the only battle of players who can't get the disguise. For them
            // it isn't a choice, whatever the client sends. With the disguise, choosing the battle is (the win tests above).
            foreach (string eventName in new string[] { "DBH_Ep2_Event_CastleDefenders", "DBH_Ep3_Event_Rathir" })
                foreach (int sentChoice in new int[] { 1, 2 })
                    foreach (bool difficulty in new bool[] { false, true })
                    {
                        string name = eventName; int sent = sentChoice; bool master = difficulty;
                        test("story-choice-no-disguise-saves-nothing-" + name + "-sent-" + sent + (master ? "-master" : "-normal"), delegate {
                            Pick noDisguise = picks.Find(delegate(Pick p) { return p.Event.ResourceId.UniqueName == name && p.Choice == 2 && p.Master == master; });
                            Require(noDisguise != null && noDisguise.Event.GatedScenarios.Count == 3 && noDisguise.Event.GatedScenarios[2].RequiredOutcomes.Count == 0
                                && noDisguise.Event.GatedScenarios[2].Scenario.resourceId == noDisguise.Battle.Scenario.resourceId, "SETUP: the shared battle is not there.");
                            ChapterEventOutcome disguise = noDisguise.Battle.RequiredOutcomes.Find(delegate(ChapterEventOutcome o) { return o.ChapterEvent.resourceId != noDisguise.Event.ResourceId.Id; });
                            Require(disguise != null && disguise.ModalType == DialogueModalType.None, "SETUP: the disguise's event is not there.");
                            using (Session s = new Session(noDisguise.Event.ResourceId.Id, master))
                            {
                                s.SetDone(disguise.ChapterEvent.resourceId, master, false);
                                s.Start(noDisguise.Scenario, sent); s.End(true);
                                Require(s.Entry(master).isComplete, "SETUP: the won event was not completed.");
                                Require((int)s.Entry(master).introChoice == 0, "No disguise to choose, but a choice was saved: " + (int)s.Entry(master).introChoice + ".");
                                int afterList = s.ReloadAndList(master);
                                Require(afterList == 0, "No disguise to choose, but the story list filled one in: " + afterList + ".");
                            }
                        });
                    }
            test("story-choice-sent-choice-of-another-battle-saves-nothing", delegate {
                Pick second = picks.Find(delegate(Pick p) { return !p.Master && p.Choice == 2 && p.Event.ResourceId.UniqueName == "CWC_Act3_Ep5_FactotumTitan"; });
                Require(second != null, "SETUP: Factotum Titan's second option is missing.");
                foreach (int wrong in new int[] { 0, 1, 3 })
                    using (Session s = new Session(second.Event.ResourceId.Id, false))
                    {
                        s.Start(second.Scenario, wrong); s.End(true);
                        Require(s.Entry(false).isComplete, "SETUP: the won event was not completed.");
                        Require((int)s.Entry(false).introChoice == 0, "The second battle was played but " + wrong + " was sent, and " + (int)s.Entry(false).introChoice + " was saved.");
                    }
            });
            test("story-choice-replay-fills-in-a-missing-choice", delegate {
                Pick second = picks.Find(delegate(Pick p) { return !p.Master && p.Choice == 2 && p.Event.ResourceId.UniqueName == "DBH_Ep5_Event_Eclipse"; });
                Require(second != null, "SETUP: Eclipse's second option is missing.");
                using (Session s = new Session(second.Event.ResourceId.Id, false))
                {
                    s.SetDone(second.Event.ResourceId.Id, false, true);   // an older save: done, no choice
                    Require(s.Entry(false).isComplete && (int)s.Entry(false).introChoice == 0, "SETUP: not an older save.");
                    s.Start(second.Scenario, 2); s.End(true);
                    int afterWin = (int)s.Entry(false).introChoice, afterList = s.ReloadAndList(false);
                    Require(afterWin == 2 && afterList == 2, "Saved after the replay: " + afterWin + "; after a reload and the story list: " + afterList + ".");
                }
            });
            OlderSaves(picks, test);
            // ENG-112: with the match port taken (another program, a reserved range), a match still starts on the next free port,
            // and the client is told that port (MatchReady.port). Reflection only, so these compile without the fix.
            test("match-port-taken-the-match-starts-on-the-next-port", delegate {
                Pick pick = picks.Find(delegate(Pick p) { return !p.Master && p.Choice == 2 && p.Event.ResourceId.UniqueName == "CWC_Act3_Ep5_FactotumTitan"; });
                Require(pick != null, "SETUP: Factotum Titan's second option is missing.");
                System.Net.Sockets.TcpListener blocker = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, OfflineNativeMatch.Port);
                blocker.Start();
                try
                {
                    using (Session s = new Session(pick.Event.ResourceId.Id, false))
                    {
                        s.Start(pick.Scenario, 2);
                        Matching.MatchReady ready = (Matching.MatchReady)typeof(OfflineNativeMatch).GetField("ready", Any).GetValue(null);
                        Require(ready != null && ready.port != OfflineNativeMatch.Port && ready.port > OfflineNativeMatch.Port && ready.port < OfflineNativeMatch.Port + 20,
                            "The client was told port " + (ready == null ? "?" : ready.port.ToString()) + " (preferred " + OfflineNativeMatch.Port + ", taken).");
                        using (System.Net.Sockets.TcpClient client = new System.Net.Sockets.TcpClient())
                        {
                            client.Connect(System.Net.IPAddress.Loopback, ready.port);
                            Require(client.Connected, "Nothing listens on the port the client was told (" + ready.port + ").");
                        }
                        s.End(false);
                    }
                }
                finally { blocker.Stop(); }
            });
            test("match-port-none-free-gives-a-clear-reason", delegate {
                MethodInfo open = typeof(OfflineNativeMatch).GetMethod("OpenListener", Any);
                Require(open != null, "There is no port fallback (OfflineNativeMatch.OpenListener).");
                int first = OfflineNativeMatch.Port + 200;
                List<System.Net.Sockets.TcpListener> taken = new List<System.Net.Sockets.TcpListener>();
                try
                {
                    for (int p = first; p < first + 3; p++) { System.Net.Sockets.TcpListener l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, p); l.Start(); taken.Add(l); }
                    object[] args = new object[] { first, 3, false, 0 };
                    string reason = null;
                    try { open.Invoke(null, args); } catch (TargetInvocationException e) { reason = e.InnerException.Message; }
                    Require(reason != null && reason.Contains(first + "-" + (first + 2)) && reason.Contains("could be opened"), "Three taken ports gave: " + (reason ?? "a listener"));
                    args = new object[] { first, 4, false, 0 };
                    TcpNetworkServer server = (TcpNetworkServer)open.Invoke(null, args);
                    try { Require((int)args[3] == first + 3, "Four tries bound port " + args[3] + ", not " + (first + 3) + "."); }
                    finally { server.Stop(); }
                    args = new object[] { first, 3, true, 0 };
                    server = (TcpNetworkServer)open.Invoke(null, args);
                    try { Require((int)args[3] < first || (int)args[3] > first + 2, "The last resort bound a taken port " + args[3] + "."); }
                    finally { server.Stop(); }
                }
                finally { foreach (System.Net.Sockets.TcpListener l in taken) l.Stop(); }
            });
            // ENG-112: the whole range taken (as with a reserved block of ports): the match still starts on a port the system assigns.
            test("match-port-range-taken-the-match-starts-on-a-system-port", delegate {
                Pick pick = picks.Find(delegate(Pick p) { return !p.Master && p.Choice == 2 && p.Event.ResourceId.UniqueName == "CWC_Act3_Ep5_FactotumTitan"; });
                Require(pick != null, "SETUP: Factotum Titan's second option is missing.");
                List<System.Net.Sockets.TcpListener> taken = new List<System.Net.Sockets.TcpListener>();
                try
                {
                    for (int p = OfflineNativeMatch.Port; p < OfflineNativeMatch.Port + OfflineNativeMatch.PortTries; p++)
                    {
                        System.Net.Sockets.TcpListener l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, p);
                        try { l.Start(); taken.Add(l); } catch (System.Net.Sockets.SocketException) { }   // already unusable is just as good
                    }
                    using (Session s = new Session(pick.Event.ResourceId.Id, false))
                    {
                        s.Start(pick.Scenario, 2);
                        Matching.MatchReady ready = (Matching.MatchReady)typeof(OfflineNativeMatch).GetField("ready", Any).GetValue(null);
                        Require(ready != null && (ready.port < OfflineNativeMatch.Port || ready.port >= OfflineNativeMatch.Port + OfflineNativeMatch.PortTries),
                            "The client was told port " + (ready == null ? "?" : ready.port.ToString()) + " with " + OfflineNativeMatch.Port + "-" + (OfflineNativeMatch.Port + OfflineNativeMatch.PortTries - 1) + " taken.");
                        using (System.Net.Sockets.TcpClient client = new System.Net.Sockets.TcpClient())
                        {
                            client.Connect(System.Net.IPAddress.Loopback, ready.port);
                            Require(client.Connected, "Nothing listens on the port the client was told (" + ready.port + ").");
                        }
                        s.End(false);
                    }
                }
                finally { foreach (System.Net.Sockets.TcpListener l in taken) l.Stop(); }
            });
            test("story-choice-cleanup", delegate {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                Require(OfflineNativeMatch.CurrentSimulation == null, "A test left a match open.");
            });
        }

        private sealed class Block { public ChapterEvent Earlier, Later; }

        // Later events of the game's own stories where every battle asks for another event's battle choice (with none saved,
        // none of them can start), and the event it asks for.
        private static List<Block> Blocks(List<Pick> picks)
        {
            List<Block> blocks = new List<Block>();
            foreach (SPTESL.Campaign c in config.Campaigns)
            {
                if (c == null || !c.Production) continue;
                foreach (Act a in c.Acts) foreach (Chapter ch in a.Chapters) foreach (ChapterEvent e in ch.ChapterEvents)
                {
                    ChapterEvent later = e;
                    if (IsMod(later) || later.GatedScenarios.Count == 0) continue;
                    ChapterEvent earlier = null;
                    if (later.GatedScenarios.TrueForAll(delegate(GatedScenario g) {
                        return g.RequiredOutcomes.Exists(delegate(ChapterEventOutcome o) {
                            Pick p = AsksFor(picks, later, o);
                            if (p != null) earlier = p.Event;
                            return p != null; }); }))
                        blocks.Add(new Block { Earlier = earlier, Later = later });
                }
            }
            return blocks;
        }

        // The other event's battle choice that this requirement asks for, or null.
        private static Pick AsksFor(List<Pick> picks, ChapterEvent self, ChapterEventOutcome o)
        {
            if (o.ModalType != DialogueModalType.Intro || o.ChapterEvent.resourceId == self.ResourceId.Id) return null;
            return picks.Find(delegate(Pick p) { return p.Event.ResourceId.Id == o.ChapterEvent.resourceId; });
        }

        // Older saves (option H), through the real story list. Made-up profiles only.
        private static void OlderSaves(List<Pick> picks, Action<string, Action> test)
        {
            List<Block> blocks = Blocks(picks);
            test("story-choice-older-save-only-three-events-can-be-blocked", delegate {
                List<string> names = blocks.ConvertAll(delegate(Block b) { return b.Earlier.ResourceId.UniqueName + ">" + b.Later.ResourceId.UniqueName; });
                names.Sort(StringComparer.Ordinal);
                Require(string.Join(" ", names.ToArray()) == "CWC_Act3_Ep5_FactotumTitan>CWC_Act3_Ep6_ChoiceBattle DBH_Ep5_Event_Eclipse>DBH_Ep5_Event_ClawsKingpin DBH_Ep6_Event_PickSides>DBH_Ep6_Event_FinalFight",
                    "Blocked by a missing choice: " + string.Join(" ", names.ToArray()));
                // an intro with no line to show would also stop its battle: none outside these three
                List<string> silent = new List<string>();
                foreach (SPTESL.Campaign c in config.Campaigns)
                    if (c != null && c.Production)
                        foreach (Act a in c.Acts) foreach (Chapter ch in a.Chapters) foreach (ChapterEvent e in ch.ChapterEvents)
                        {
                            ChapterEvent one = e;
                            if (IsMod(one) || one.IntroModal == null || one.IntroModal.DialogueDataEvents.Count == 0) continue;
                            Predicate<GatedStoryDialogueOption> shown = delegate(GatedStoryDialogueOption o) {
                                return o != null && !o.RequiredOutcomes.Exists(delegate(ChapterEventOutcome x) { return AsksFor(picks, one, x) != null; }); };
                            if (!one.IntroModal.DialogueDataEvents.Exists(delegate(StoryDialogueData line) { return shown(line.Option1) || shown(line.Option2) || shown(line.Option3); })
                                && !blocks.Exists(delegate(Block b) { return b.Later == one; })) silent.Add(one.ResourceId.UniqueName);
                        }
                Require(silent.Count == 0, "Intros with no line to show: " + string.Join(" ", silent.ToArray()));
            });
            foreach (Block x in blocks)
                foreach (bool difficulty in new bool[] { false, true })
                {
                    Block block = x; bool master = difficulty;
                    int earlier = block.Earlier.ResourceId.Id, later = block.Later.ResourceId.Id;
                    string name = block.Earlier.ResourceId.UniqueName + (master ? "-master" : "-normal");
                    test("story-choice-older-save-blocked-" + name, delegate {
                        using (Session s = new Session(later, master))
                        {
                            s.MakeOlder(picks, later, earlier, master);
                            Require(!s.CanStart(block.Later, master), "SETUP: the later battle is not blocked.");
                            string before = s.Saved();
                            s.ReloadAndList(master);
                            Require(s.Choice(earlier, master) == 1, "The missing choice was not filled in: " + s.Choice(earlier, master) + ".");
                            Require(s.CanStart(block.Later, master), "The later battle still can't start.");
                            // the only differences: this choice and its marker
                            string wanted = earlier + (master ? ":master" : "");
                            List<string> marked = s.Filled();
                            Require(marked != null && marked.Count == 1 && marked[0] == wanted, "Markers: " + (marked == null ? "no list" : string.Join(",", marked.ToArray())));
                            Require(s.SavedWithout(earlier, master) == before, "Something else in the profile changed.");
                            string[] backups = s.Backups();
                            Require(backups.Length == 1 && File.ReadAllText(backups[0]) == before, "Not one backup of the profile as it was: " + backups.Length + ".");
                            // again, as after a restart: nothing changes
                            string after = s.Saved();
                            s.ReloadAndList(master); s.ReloadAndList(master);
                            Require(s.Saved() == after && s.Backups().Length == 1, "A second run changed the profile or added a backup.");
                        }
                    });
                    foreach (int savedChoice in new int[] { 1, 2, 3 })
                    {
                        int choice = savedChoice;
                        test("story-choice-older-save-keeps-" + choice + "-" + name, delegate {
                            using (Session s = new Session(later, master))
                            {
                                s.MakeOlder(picks, later, earlier, master);
                                s.SetChoice(earlier, master, choice);
                                string before = s.Saved();
                                s.ReloadAndList(master);
                                Require(s.Choice(earlier, master) == choice && s.Saved() == before && s.Backups().Length == 0, "A saved choice (" + choice + ") or something else changed, or a backup was made.");
                            }
                        });
                    }
                    test("story-choice-older-save-not-blocked-changes-nothing-" + name, delegate {
                        using (Session s = new Session(later, master))
                        {
                            s.MakeOlder(picks, later, earlier, master);
                            Unchanged(s, master, "the later event is won", delegate { s.SetDone(later, master, true); }, delegate { s.SetDone(later, master, false); });
                            Unchanged(s, master, "the earlier battle isn't won", delegate { s.SetDone(earlier, master, false); }, delegate { s.SetDone(earlier, master, true); });
                            foreach (ChapterEventOutcome o in block.Later.RequiredOutcomes)
                            {
                                int needed = o.ChapterEvent.resourceId;
                                Require(o.ModalType == DialogueModalType.None, "SETUP: the later event needs a choice.");
                                Unchanged(s, master, "the later event isn't open", delegate { s.SetDone(needed, master, false); }, delegate { s.SetDone(needed, master, true); });
                            }
                            s.ReloadAndList(master);
                            Require(s.Choice(earlier, master) == 1, "SETUP: with those put back, the missing choice should be filled in.");
                        }
                    });
                }
            Block first = blocks.Find(delegate(Block b) { return b.Earlier.ResourceId.UniqueName == "DBH_Ep5_Event_Eclipse"; });
            test("story-choice-older-save-filled-choice-survives-a-real-win", delegate {
                Pick second = picks.Find(delegate(Pick p) { return first != null && !p.Master && p.Choice == 2 && p.Event == first.Earlier; });
                Require(second != null, "SETUP: Eclipse's second option is missing.");
                using (Session s = new Session(first.Later.ResourceId.Id, false))
                {
                    int earlier = first.Earlier.ResourceId.Id;
                    s.MakeOlder(picks, first.Later.ResourceId.Id, earlier, false);
                    s.ReloadAndList(false); s.Reload();
                    Require(s.Choice(earlier, false) == 1 && s.Filled() != null && s.Filled().Count == 1, "The missing choice was not filled in and marked.");
                    s.Switch(earlier);
                    s.Start(second.Scenario, 2); s.End(true);
                    s.ReloadAndList(false);
                    Require(s.Choice(earlier, false) == 1 && s.Filled().Count == 1, "A later real win changed a filled-in choice or its marker: " + s.Choice(earlier, false) + ".");
                }
            });
            test("story-choice-older-save-earlier-backup-is-kept", delegate {
                using (Session s = new Session(first.Later.ResourceId.Id, false))
                {
                    s.MakeOlder(picks, first.Later.ResourceId.Id, first.Earlier.ResourceId.Id, false);
                    string old = s.ProfilePath + ".before-story-choice-1", before = s.Saved();
                    File.WriteAllText(old, "an earlier backup");
                    s.ReloadAndList(false);
                    Require(File.ReadAllText(old) == "an earlier backup", "An earlier backup was overwritten.");
                    Require(s.Choice(first.Earlier.ResourceId.Id, false) == 1 && s.Backups().Length == 2 && File.ReadAllText(s.ProfilePath + ".before-story-choice-2") == before, "No second, correct backup.");
                }
            });
            test("story-choice-older-save-failed-backup-changes-nothing", delegate {
                using (Session s = new Session(first.Later.ResourceId.Id, false))
                {
                    int earlier = first.Earlier.ResourceId.Id;
                    s.MakeOlder(picks, first.Later.ResourceId.Id, earlier, false);
                    string before = s.Saved();
                    OfflinePlayerState open = new OfflinePlayerState(s.ProfilePath);
                    using (new FileStream(s.ProfilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                    {   // the saved file can't be read, so it can't be backed up; the story list must still open
                        Require(s.Listed(open, earlier, false) == 0, "A choice was filled in without a backup.");
                        OfflinePlayerStateData now = open.Snapshot();
                        Require(Session.FilledOf(now) != null && Session.FilledOf(now).Count == 0, "A marker was set without a backup, or there is no marker list.");
                    }
                    Require(s.Saved() == before && s.Backups().Length == 0, "The profile changed, or a backup was left.");
                    Require(s.Listed(open, earlier, false) == 1 && s.Backups().Length == 1 && File.ReadAllText(s.Backups()[0]) == before, "The next story list didn't fill it in, with a backup.");
                }
            });
            test("story-choice-older-save-failed-save-changes-nothing", delegate {
                using (Session s = new Session(first.Later.ResourceId.Id, false))
                {
                    int earlier = first.Earlier.ResourceId.Id;
                    s.MakeOlder(picks, first.Later.ResourceId.Id, earlier, false);
                    string before = s.Saved();
                    OfflinePlayerState open = new OfflinePlayerState(s.ProfilePath);
                    using (new FileStream(s.ProfilePath + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
                    {   // the new file can't be written: neither the choice nor its marker may be saved or kept in memory
                        for (int i = 0; i < 3; i++)
                        {
                            Require(s.Listed(open, earlier, false) == 0, "A choice was filled in although it couldn't be saved.");
                            OfflinePlayerStateData now = open.Snapshot();
                            Require(Session.FilledOf(now) != null && Session.FilledOf(now).Count == 0, "A marker was kept without its choice, or there is no marker list.");
                        }
                    }
                    Require(s.Saved() == before, "The profile changed.");
                    Require(s.Backups().Length == 1, "Each failed try added a backup (or none was made): " + s.Backups().Length + ".");
                    Require(s.Listed(open, earlier, false) == 1 && s.Backups().Length == 1 && Session.FilledOf(open.Snapshot()).Count == 1, "The next story list didn't fill it in, with the same backup.");
                }
            });
            test("story-choice-older-save-without-the-marker-list-loads", delegate {
                string file = Path.Combine(Path.Combine(folder, Guid.NewGuid().ToString("N")), "state.json");
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                foreach (string text in new string[] { "{\"schema\":1,\"gold\":7}", "{\"schema\":1,\"gold\":7,\"filledStoryChoices\":null}" })
                {
                    File.WriteAllText(file, text);
                    OfflinePlayerStateData loaded = new OfflinePlayerState(file).Snapshot();
                    Require(loaded.gold == 7 && Session.FilledOf(loaded) != null && Session.FilledOf(loaded).Count == 0, "A profile without the list didn't load with an empty one: " + text);
                }
            });
            // Mod stories: an older save's missing choice is left alone, and replaying the battle saves the real one.
            foreach (bool difficulty in new bool[] { false, true })
            {
                bool master = difficulty;
                test("story-choice-older-save-mod-" + (master ? "master" : "normal"), delegate {
                    Pick second = picks.Find(delegate(Pick p) { return p.Master == master && p.Choice == 2 && IsMod(p.Event); });
                    Require(second != null, "SETUP: the sample story's second option is missing.");
                    using (Session s = new Session(second.Event.ResourceId.Id, master))
                    {
                        s.SetDone(second.Event.ResourceId.Id, master, true);
                        string expected = Session.WithMasterUnlock(s.Saved());
                        Require(s.ReloadAndList(master) == 0 && s.Saved() == expected && s.Backups().Length == 0, "A mod story's missing choice was filled in, or something else changed.");
                        s.Start(second.Scenario, 2); s.End(true);
                        Require(s.ReloadAndList(master) == 2, "Replaying the mod battle didn't save the real choice.");
                    }
                });
            }
            // A mod story where a later battle IS blocked by the missing choice: still left alone.
            test("story-choice-older-save-blocked-mod-battle-is-left-alone", delegate {
                using (Session s = new Session(first.Later.ResourceId.Id, false))
                {
                    int earlier = first.Earlier.ResourceId.Id, campaign = s.CampaignOf(first.Later.ResourceId.Id);
                    s.MakeOlder(picks, first.Later.ResourceId.Id, earlier, false);
                    string before = s.Saved();
                    Require(OfflineStories.CampaignIds.Add(campaign), "SETUP: already a mod story.");   // the same blocked story, marked as a mod's
                    try
                    {
                        s.ReloadAndList(false);
                        Require(s.Choice(earlier, false) == 0 && s.Saved() == before && s.Backups().Length == 0, "A blocked mod story's choice was filled in.");
                    }
                    finally { OfflineStories.CampaignIds.Remove(campaign); }
                    s.ReloadAndList(false);
                    Require(s.Choice(earlier, false) == 1, "SETUP: as the game's own story, it should be filled in.");
                }
            });
        }

        private static void Unchanged(Session s, bool master, string why, Action change, Action back)
        {
            change();
            string expected = Session.WithMasterUnlock(s.Saved());
            s.ReloadAndList(master);
            Require(s.Saved() == expected && s.Backups().Length == 0, "Something changed although " + why + ".");
            back();
        }

        // Every battle that asks for its own event's intro choice, on each difficulty that has the battle.
        private static List<Pick> Picks()
        {
            List<Pick> picks = new List<Pick>();
            foreach (SPTESL.Campaign c in config.Campaigns)
            {
                if (c == null || (!c.Production && !OfflineStories.CampaignIds.Contains(c.ResourceId.Id))) continue;
                foreach (Act a in c.Acts) foreach (Chapter ch in a.Chapters) foreach (ChapterEvent e in ch.ChapterEvents)
                {
                    if (e.GatedScenarios.Count < 2) continue;
                    foreach (GatedScenario g in e.GatedScenarios)
                    {
                        int choice = OwnChoice(e, g);
                        if (choice == 0) continue;
                        string normal = ScenarioName(g.Scenario.resourceId), master = g.MasterScenario == null ? null : ScenarioName(g.MasterScenario.resourceId);
                        if (normal != null) picks.Add(new Pick { Event = e, Battle = g, Choice = choice, Scenario = normal });
                        if (master != null) picks.Add(new Pick { Event = e, Battle = g, Choice = choice, Scenario = master, Master = true });
                    }
                }
            }
            return picks;
        }

        // 1-3, or 0 when the battle does not ask for its own event's intro choice.
        private static int OwnChoice(ChapterEvent e, GatedScenario g)
        {
            ChapterEventOutcome own = g.RequiredOutcomes.Find(delegate(ChapterEventOutcome o) {
                return o.ChapterEvent.resourceId == e.ResourceId.Id && o.ModalType == DialogueModalType.Intro; });
            return own == null || own.ModalChoiceIndex < 0 || own.ModalChoiceIndex > 2 ? 0 : own.ModalChoiceIndex + 1;
        }

        private static string ScenarioName(int id)
        {
            Scenario s = GameManager.Instance.FindScenario(id);
            return s == null ? null : s.ResourceId.UniqueName;
        }

        private static bool IsMod(ChapterEvent e) { return e.ResourceId.UniqueName.StartsWith("MOD:", StringComparison.Ordinal); }

        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

        private static object Call(Type type, string name, object target, params object[] args)
        {
            MethodInfo m = type.GetMethod(name, Any);
            if (m == null) throw new InvalidOperationException("SETUP: " + type.Name + "." + name + " not found.");
            try { return m.Invoke(target, args); }
            catch (TargetInvocationException e) { throw new InvalidOperationException(type.Name + "." + name + ": " + e.InnerException, e.InnerException); }
        }

        // One throwaway player at one event. Swaps the match code's profile and folder, and puts everything back.
        private sealed class Session : IDisposable
        {
            private static bool prepared;
            private readonly string path;
            private int eventId;
            private readonly bool master;
            private readonly int otherBefore;
            private OfflinePlayerState profile;
            private readonly object oldState, oldFolder, oldPlayer;
            private readonly List<SPTESL.Campaign> oldContent;

            public Session(int eventId, bool master)
            {
                this.eventId = eventId; this.master = master;
                Type match = typeof(OfflineNativeMatch);
                Require(GameNetworkManager.Instance != null, "SETUP: no GameNetworkManager in this run.");
                Require(OfflineNativeMatch.CurrentSimulation == null, "SETUP: a match is already open.");
                if (!prepared)
                {
                    // The suite has already loaded the rules and the restorations: only the deck catalog stage (6) is left, so
                    // nothing is patched twice. The listener is loopback only, as Register makes it.
                    if (!(bool)match.GetField("engineInstalled", Any).GetValue(null)) match.GetField("engineStage", Any).SetValue(null, 6);
                    new Harmony("local.tesl.offline.tests.story-choice").Patch(AccessTools.Constructor(typeof(TcpNetworkServer), new Type[] { typeof(int) }),
                        null, null, new HarmonyMethod(match, "LoopbackListener"), null, null);
                    prepared = true;
                }
                path = Path.Combine(Path.Combine(folder, Guid.NewGuid().ToString("N")), "state.json");
                profile = new OfflinePlayerState(path);
                oldState = match.GetField("state", Any).GetValue(null);
                oldFolder = match.GetField("exportDirectory", Any).GetValue(null);
                oldContent = OfflineCampaignService.Content;
                oldPlayer = OfflineNativeFlow.Profile;   // the match names the human after this profile when nobody is signed in (the audit has none)
                match.GetField("state", Any).SetValue(null, profile);
                match.GetField("exportDirectory", Any).SetValue(null, Path.GetDirectoryName(Path.GetDirectoryName(folder)));
                OfflineCampaignService.PublishContent(config.Campaigns);
                try
                {
                    SetPlayer(OfflineLocalProfile.Open(Path.Combine(Path.GetDirectoryName(path), "player")));
                    profile.Mutate(delegate(OfflinePlayerStateData d) { OfflineCampaignService.EnsureStarted(d); OfflineCampaignService.JumpBefore(d, eventId, master); });
                    Require(Entry(master) != null, "SETUP: the event is not in the profile.");
                    Require(!Entry(master).isComplete && (int)Entry(master).introChoice == 0, "SETUP: the event is already done or has a choice.");
                    otherBefore = Entry(!master) == null ? -1 : (int)Entry(!master).introChoice;
                }
                catch { Restore(); throw; }
            }

            public SparkleServices.Campaign.IUserChapterEventData Entry(bool mastery) { return Find(profile.Snapshot().campaigns, mastery); }

            public void SetDone(int id, bool mastery, bool done)
            { Change(id, mastery, delegate(SparkleServices.Campaign.IUserChapterEventData e) { e.isComplete = done; }); }

            public void SetChoice(int id, bool mastery, int choice)
            { Change(id, mastery, delegate(SparkleServices.Campaign.IUserChapterEventData e) { e.introChoice = (SparkleServices.Campaign.IUserCampaignChoice)choice; }); }

            private void Change(int id, bool mastery, Action<SparkleServices.Campaign.IUserChapterEventData> change)
            {
                bool found = false;
                profile.Mutate(delegate(OfflinePlayerStateData d) {
                    SparkleServices.Campaign.IUserChapterEventData e = In(d.campaigns, id, mastery);
                    if (e != null) { change(e); found = true; } });
                Require(found, "SETUP: event " + id + " is not in the profile.");
            }

            // A made-up older save at the later event: every choice battle's choice is missing, the earlier battle is won, the
            // later one is open and not won.
            public void MakeOlder(List<Pick> picks, int later, int earlier, bool mastery)
            {
                profile.Mutate(delegate(OfflinePlayerStateData d) {
                    foreach (Pick p in picks)
                        foreach (bool m in new bool[] { false, true })
                        {
                            SparkleServices.Campaign.IUserChapterEventData e = In(d.campaigns, p.Event.ResourceId.Id, m);
                            if (e != null) e.introChoice = SparkleServices.Campaign.IUserCampaignChoice.None;
                        }
                    // a Master story starts after the whole Normal one: there, the later battle is already won
                    if (mastery) { SparkleServices.Campaign.IUserChapterEventData normal = In(d.campaigns, later, false); if (normal != null) normal.isComplete = true; }
                });
                SetDone(earlier, mastery, true); SetDone(later, mastery, false);
                ChapterEvent content = OfflineCampaignService.FindContentEvent(later);
                foreach (ChapterEventOutcome o in content.RequiredOutcomes) if (o.ModalType == DialogueModalType.None) SetDone(o.ChapterEvent.resourceId, mastery, true);
                Require(Choice(earlier, mastery) == 0, "SETUP: not an older save.");
            }

            public string ProfilePath { get { return path; } }
            public string Saved() { return File.ReadAllText(path); }
            public string[] Backups() { return Directory.GetFiles(Path.GetDirectoryName(path), "*.before-story-choice-*"); }
            public int Choice(int id, bool mastery) { return (int)In(new OfflinePlayerState(path).Snapshot().campaigns, id, mastery).introChoice; }
            public List<string> Filled() { return FilledOf(new OfflinePlayerState(path).Snapshot()); }
            public void Reload() { profile = new OfflinePlayerState(path); typeof(OfflineNativeMatch).GetField("state", Any).SetValue(null, profile); }
            public void Switch(int id) { eventId = id; }

            // The marker list, or null in a build that has none.
            public static List<string> FilledOf(OfflinePlayerStateData d)
            {
                FieldInfo f = typeof(OfflinePlayerStateData).GetField("filledStoryChoices");
                return f == null ? null : (List<string>)f.GetValue(d);
            }

            // The saved profile with one choice and the markers put back to nothing, in the saved format.
            public string SavedWithout(int id, bool mastery)
            {
                OfflinePlayerStateData d = new OfflinePlayerState(path).Snapshot();
                In(d.campaigns, id, mastery).introChoice = SparkleServices.Campaign.IUserCampaignChoice.None;
                if (FilledOf(d) != null) FilledOf(d).Clear();
                return JsonUtility.ToJson(d, true);
            }

            // The saved profile plus only what the story list already does when Normal is finished (ReconcileMasterUnlocks).
            public static string WithMasterUnlock(string saved)
            {
                OfflinePlayerStateData d = JsonUtility.FromJson<OfflinePlayerStateData>(saved);
                OfflineCampaignService.ReconcileMasterUnlocks(d);
                return JsonUtility.ToJson(d, true);
            }

            public int CampaignOf(int id)
            {
                foreach (SparkleServices.Campaign.IUserCampaignData c in profile.Snapshot().campaigns)
                    if (In(new List<SparkleServices.Campaign.IUserCampaignData> { c }, id, master) != null) return c.campaignId;
                throw new InvalidOperationException("SETUP: no campaign.");
            }

            // As the client picks a battle (its own choice can be anything): can any start?
            public bool CanStart(ChapterEvent e, bool mastery)
            {
                foreach (SparkleServices.Campaign.IUserCampaignData c in new OfflinePlayerState(path).Snapshot().campaigns)
                {
                    SparkleServices.Campaign.IUserCampaignData user = c;
                    if (In(new List<SparkleServices.Campaign.IUserCampaignData> { user }, e.ResourceId.Id, mastery) == null) continue;
                    return e.GatedScenarios.Exists(delegate(GatedScenario g) {
                        return OfflineStories.Fulfilled(g.RequiredOutcomes.FindAll(delegate(ChapterEventOutcome o) {
                            return o.ChapterEvent.resourceId != e.ResourceId.Id || o.ModalType != DialogueModalType.Intro; }), mastery, user); });
                }
                throw new InvalidOperationException("SETUP: the event is not in the profile.");
            }

            // The real story list from an open profile object; the listed choice of one event.
            public int Listed(OfflinePlayerState open, int id, bool mastery)
            {
                SparkleServices.Campaign.ListCampaignsResponse listed = JsonUtility.FromJson<SparkleServices.Campaign.ListCampaignsResponse>(
                    (string)Call(typeof(OfflineCampaignService), "List", null, open));
                Require(listed.resultCode == ResultCode.Ok && listed.campaignDatas.Count > 0, "The story list didn't open.");
                return (int)In(listed.campaignDatas, id, mastery).introChoice;
            }

            private static SparkleServices.Campaign.IUserChapterEventData In(List<SparkleServices.Campaign.IUserCampaignData> campaigns, int id, bool mastery)
            {
                foreach (SparkleServices.Campaign.IUserCampaignData c in campaigns) foreach (SparkleServices.Campaign.IUserActData a in c.actData)
                    if (a.isMastery == mastery)
                        foreach (SparkleServices.Campaign.IUserChapterData ch in a.chapterData) foreach (SparkleServices.Campaign.IUserChapterEventData e in ch.chapterEventData)
                            if (e.chapterEventId == id) return e;
                return null;
            }

            public bool OtherDifficultyUnchanged()
            { return (Entry(!master) == null ? -1 : (int)Entry(!master).introChoice) == otherBefore; }

            private SparkleServices.Campaign.IUserChapterEventData Find(List<SparkleServices.Campaign.IUserCampaignData> campaigns, bool mastery)
            {
                foreach (SparkleServices.Campaign.IUserCampaignData c in campaigns)
                    foreach (SparkleServices.Campaign.IUserActData a in c.actData)
                        if (a.isMastery == mastery)
                            foreach (SparkleServices.Campaign.IUserChapterData ch in a.chapterData)
                                foreach (SparkleServices.Campaign.IUserChapterEventData e in ch.chapterEventData)
                                    if (e.chapterEventId == eventId) return e;
                return null;
            }

            // As the client: reserve, then add (which waits for the main thread's Pump to start the server).
            public void Start(string scenario, int choice)
            {
                Type match = typeof(OfflineNativeMatch);
                Matching.ClientMatchReserveRequestResult reserved = JsonUtility.FromJson<Matching.ClientMatchReserveRequestResult>(
                    (string)Call(match, "Reserve", null, "POST", "matching/reserve", "{}"));
                Matching.ClientMatchRequest request = new Matching.ClientMatchRequest();
                request.requestId = reserved.requestId; request.matchMode = Matching.IMatchMode.Campaign;
                request.campaignData = new Matching.ICampaignMatchDesc { chapterEventId = eventId, isMastery = master, scenarioName = scenario,
                    introChoice = (SparkleServices.Campaign.IUserCampaignChoice)choice };
                string body = JsonUtility.ToJson(request), answer = null; Exception error = null;
                Thread client = new Thread(delegate() {
                    try { answer = (string)Call(match, "Add", null, "POST", "matching/add", body); } catch (Exception e) { error = e; } });
                client.IsBackground = true; client.Start();
                for (int i = 0; i < 1750 && client.IsAlive; i++) { OfflineNativeMatch.Pump(); Thread.Sleep(20); }
                Require(!client.IsAlive && error == null && answer != null, "SETUP: matching/add did not answer (" + (error == null ? "timeout" : error.Message) + ").");
                Matching.ClientMatchRequestResult result = JsonUtility.FromJson<Matching.ClientMatchRequestResult>(answer);
                Require(result.resultCode == ResultCode.Ok, "SETUP: the match did not start (" + match.GetField("failure", Any).GetValue(null) + "; default deck "
                    + (match.GetField("defaultDeck", Any).GetValue(null) != null) + ").");
                Require(OfflineNativeMatch.CurrentSimulation != null && OfflineNativeMatch.CurrentChapterEventId == eventId && OfflineNativeMatch.CurrentMastery == master,
                    "SETUP: another match started.");
            }

            // The game's own end of match, then the result code, then the unjoined server is stopped.
            public void End(bool won)
            {
                Simulation sim = OfflineNativeMatch.CurrentSimulation;
                int human = sim.Players.FindIndex(delegate(PlayerState p) { return p.PlayerType == (int)PlayerType.Normal; });
                Require(human >= 0 && sim.Players.Count == 2, "SETUP: no human player.");
                int before = OfflineNativeMatch.ResultsRecorded;
                int loser = won ? 1 - human : human;
                Call(typeof(Simulation), "EndGame", sim, loser == 0, loser == 1);
                OfflineNativeMatch.Pump();
                Require(OfflineNativeMatch.ResultsRecorded == before + 1 && OfflineNativeMatch.LastResult == (won ? "Win" : "Lose"),
                    "SETUP: the result was not recorded (" + OfflineNativeMatch.LastResult + ").");
                Call(typeof(OfflineNativeMatch), "Teardown", null);
                Require(OfflineNativeMatch.CurrentSimulation == null, "SETUP: the match was not closed.");
            }

            // The saved file, read again as after a restart, then the story list the client asks for. Returns the listed choice.
            public int ReloadAndList(bool mastery)
            {
                OfflinePlayerState again = new OfflinePlayerState(path);
                SparkleServices.Campaign.ListCampaignsResponse listed = JsonUtility.FromJson<SparkleServices.Campaign.ListCampaignsResponse>(
                    (string)Call(typeof(OfflineCampaignService), "List", null, again));
                SparkleServices.Campaign.IUserChapterEventData shown = Find(listed.campaignDatas, mastery), saved = Find(new OfflinePlayerState(path).Snapshot().campaigns, mastery);
                Require(shown != null && saved != null && shown.introChoice == saved.introChoice, "The story list and the saved file differ.");
                return (int)shown.introChoice;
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
