using System;
using System.Collections.Generic;
using System.IO;
using SparkleServices;
using SPTESL;
using UnityEngine;
namespace OfflineEngine
{
    // Host feature everlasting.quests@1 (ENG-19, for an extension's lore dailies): extension quest resources on demand,
    // a quest board provider behind quests/fetch|select|skip, native counting of their goals, and their rewards.
    public static class QuestBoardTests
    {
        private const int Mudcrab = 620729069;
        private const int HashA = 1900000001, HashB = 1900000002, HashC = 1900000003;
        // The test's own quest ids (HashA ... HashB + 10 + n); an installed extension's quests are left alone.
        private static bool Mine(int hash) { return hash >= 1900000000 && hash < 1900001000; }

        private static EverlastingHost.QuestDef Def(int hash, string id, string goalJson)
        {
            return new EverlastingHost.QuestDef { TypeHash = hash, TypeName = "test.task." + id, Giver = "Thieves", Title = "TEST " + id,
                GameText = "Test task " + id + ".", Description = "A test task.", GoalJson = goalJson };
        }

        // A board kept in the test: offers, held list, skips, completions.
        private sealed class FakeBoard
        {
            public List<EverlastingHost.QuestDef> Defs = new List<EverlastingHost.QuestDef>();
            public List<int> Held = new List<int>(), Offered = new List<int>();
            public int NativeOffer; public int Completions;
            public EverlastingHost.QuestBoardProvider Provider()
            {
                return new EverlastingHost.QuestBoardProvider {
                    ExtensionId = "test.board",
                    Fetch = delegate {
                        List<EverlastingHost.QuestOffer> list = new List<EverlastingHost.QuestOffer>();
                        foreach (int h in Held) list.Add(Offer(h, true));
                        foreach (int h in Offered) list.Add(Offer(h, false));
                        return list; },
                    Select = delegate(int hash) { if (!Offered.Contains(hash)) return false; Held.Add(hash); Offered.Clear(); return true; },
                    Skip = delegate(int hash) { int i = Held.IndexOf(hash); if (i < 0) return null; Held[i] = HashC; return Offer(HashC, true); },
                    Completed = delegate(int hash) { Completions++; return new string[] { "gold:25", "xp:10" }; } };
            }
            private EverlastingHost.QuestOffer Offer(int hash, bool held)
            {
                EverlastingHost.QuestDef def = Defs.Find(delegate(EverlastingHost.QuestDef d) { return d.TypeHash == hash; });
                return new EverlastingHost.QuestOffer { TypeHash = hash, Held = held, Gold = def == null ? 0 : 40, Quest = def };
            }
        }

        public static void Run(GameConfiguration config, Action<string, Action> test, string output)
        {
            test("host-quests-ensure-builds-the-quest-resource-and-native-goal", delegate {
                OfflineQuestService.Publish(config, Path.Combine(output, "host-quests-native.tsv"));
                try
                {
                    Require(Array.IndexOf(EverlastingHost.HostFeatures, "everlasting.quests") >= 0 && EverlastingHost.IsActive("everlasting.quests"), "host feature everlasting.quests not listed");
                    EverlastingHost.QuestDef def = Def(HashA, "a", "{\"type\":\"SummonCount\",\"value\":4,\"cardRequirements\":[{\"race\":\"Dark Elf\",\"cardType\":\"Creature\"}],\"deckAttributes\":[\"Agility\"]}");
                    string why = EverlastingHost.EnsureQuest(def);
                    Require(why == null, "EnsureQuest refused a supported task: " + why);
                    Require(EverlastingHost.EnsureQuest(def) == null, "EnsureQuest is not idempotent");
                    Quest quest = config.Quests.Find(delegate(Quest q) { return q != null && q.ResourceId.Id == HashA; });
                    Require(quest != null && quest.ResourceId.UniqueName == "test.task.a" && quest.QuestType == QuestType.Daily && quest.Production
                        && quest.QuestGiverType == QuestGiverType.Thieves, "quest resource missing or wrong");
                    Require(quest.Goal.Type == QuestGoalType.SummonCount && quest.Goal.Value == 4 && quest.Goal.CardRequirements.Count == 2
                        && quest.Goal.DeckAttributes.Count == 1 && quest.Goal.DeckAttributes[0] == CardSubtype.Agility, "goal not built: " + quest.Goal.Type + " " + quest.Goal.Value + " reqs " + quest.Goal.CardRequirements.Count);
                    Require(OfflineMods.Text(quest.Ui.TitleText.RawKey) == "TEST a" && OfflineMods.Text(quest.Ui.GameText.RawKey) == "Test task a.", "quest texts not registered");
                    // a finished quest shows PostCompletion: the description when none is given, else its own text
                    Require(OfflineMods.Text(quest.Ui.PostCompletion.RawKey) == "A test task.", "PostCompletion does not fall back to the description");
                    EverlastingHost.QuestDef own = Def(HashB + 5, "done", null); own.GoalType = "WinGame"; own.GoalValue = 1; own.PostCompletion = "Done: the ledger is ours.";
                    Require(EverlastingHost.EnsureQuest(own) == null, "quest with PostCompletion refused");
                    Quest withDone = config.Quests.Find(delegate(Quest q) { return q != null && q.ResourceId.Id == HashB + 5; });
                    Require(withDone != null && OfflineMods.Text(withDone.Ui.PostCompletion.RawKey) == "Done: the ledger is ours.", "PostCompletion text not registered");
                    Require(EverlastingHost.EnsureQuest(Def(HashA, "other", null)) != null, "a second name for the same hash was accepted");
                    Require(EverlastingHost.EnsureQuest(Def(HashB, "b", "{\"type\":\"NoSuchGoal\",\"value\":1}")) != null, "an unknown goal type was accepted");
                    Require(EverlastingHost.EnsureQuest(Def(HashB, "b", "{\"type\":\"PlayCount\",\"value\":2,\"cardRequirements\":[{\"nameAny\":[\"Cliff Racer\"]}]}")) != null, "an unsupported requirement was accepted");
                    List<EverlastingHost.NativeQuestInfo> natives = EverlastingHost.NativeDailyQuests();
                    Require(natives.Count > 0 && EverlastingHost.EnsureQuest(new EverlastingHost.QuestDef { TypeHash = natives[0].TypeHash, TypeName = "x", GoalType = "WinGame", GoalValue = 1 }) != null,
                        "an installed quest's hash was accepted");
                    Require(natives.TrueForAll(delegate(EverlastingHost.NativeQuestInfo n) { return n.Reward != null && Array.IndexOf(EverlastingHost.CountedQuestGoals(), n.GoalType) >= 0; }),
                        "a native daily's goal is not in CountedQuestGoals or has no reward");
                    // every requirement value the live-content tasks use (research/live-content tasks.jsonl, 2026-11-28)
                    int made = 0;
                    foreach (string req in new string[] { "\"race\":\"Nord\"", "\"race\":\"Imperial\"", "\"race\":\"Dark Elf\"", "\"race\":\"Breton\"", "\"race\":\"Redguard\"",
                        "\"race\":\"Wood Elf\"", "\"race\":\"High Elf\"", "\"race\":\"Khajiit\"", "\"race\":\"Argonian\"", "\"race\":\"Orc\"", "\"subtype\":\"Dragon\"",
                        "\"subtype\":\"Shout\"", "\"keyword\":\"Guard\"", "\"attribute\":\"Neutral\"", "\"attribute\":\"Willpower\"", "\"cardType\":\"Support\"", "\"minCost\":5" })
                    {
                        string w = EverlastingHost.EnsureQuest(Def(HashB + 10 + made, "req" + made++, "{\"type\":\"PlayCount\",\"value\":1,\"cardRequirements\":[{" + req + "}]}"));
                        Require(w == null, "requirement " + req + " refused: " + w);
                    }
                    Require(Array.IndexOf(EverlastingHost.CountedQuestRequirementKeys(), "race") >= 0 && Array.IndexOf(EverlastingHost.CountedQuestRequirementKeys(), "nameAny") < 0, "requirement keys");
                }
                finally { OfflineQuestService.ForgetExtensionQuests(Mine); }
            });

            test("host-quests-board-fetch-select-skip-and-paid-reward", delegate {
                OfflineQuestService.Publish(config, Path.Combine(output, "host-quests-native.tsv"));
                FakeBoard board = new FakeBoard();
                board.Defs.Add(Def(HashA, "a", "{\"type\":\"WinGame\",\"value\":2}"));
                board.Defs.Add(Def(HashB, "b", "{\"type\":\"PlayCount\",\"value\":5,\"cardRequirements\":[{\"cardType\":\"Action\"}]}"));
                board.Defs.Add(Def(HashC, "c", "{\"type\":\"AttackCount\",\"value\":3}"));
                int native = EverlastingHost.NativeDailyQuests()[0].TypeHash;
                board.Held.Add(HashA); board.Offered.Add(HashB); board.Offered.Add(native);
                EverlastingHost.QuestBoardProvider previous = EverlastingHost.QuestBoard;   // an installed extension's board
                using (EverlastingHost.UseTestProfile())
                try
                {
                    EverlastingHost.QuestBoard = board.Provider();
                    OfflinePlayerState state = EverlastingHost.State;
                    Quests.QuestFetchResponse r = JsonUtility.FromJson<Quests.QuestFetchResponse>(OfflineQuestService.FetchJson(state));
                    Require(r.quests.Count == 1 && r.quests[0].typeNameHash == HashA && r.quests[0].numRequired == 2 && r.quests[0].numGold == 40 && r.quests[0].mechanicType == "WinGame",
                        "held quest not listed: " + r.quests.Count);
                    Require(r.choice.Count == 2 && r.choice.Exists(delegate(Quests.QuestChoiceStruct c) { return c.questTypeHash == HashB && c.numGold == 40; })
                        && r.choice.Exists(delegate(Quests.QuestChoiceStruct c) { return c.questTypeHash == native; }), "today's choice not offered: " + r.choice.Count);
                    string ok = JsonUtility.ToJson(new HTTPUtils.BaseResult { resultCode = ResultCode.Ok });
                    Require(OfflineQuestService.SelectJson(state, JsonUtility.ToJson(new Quests.SelectRequest { questTypeHash = 12345 })) != ok
                        && !board.Held.Contains(12345), "selecting an unoffered quest was accepted");
                    Require(OfflineQuestService.SelectJson(state, JsonUtility.ToJson(new Quests.SelectRequest { questTypeHash = HashB })) == ok, "select refused");
                    OfflinePlayerStateData d = state.Snapshot();
                    Require(d.quests.Count == 2 && d.quests.Exists(delegate(Quests.QuestDescription q) { return q.typeNameHash == HashB && q.numRequired == 5; }), "selected quest not held");
                    Require(OfflineQuestService.SkipJson(state, JsonUtility.ToJson(new Quests.SkipRequest { questTypeHash = HashA })) == ok, "skip refused");
                    d = state.Snapshot();
                    Require(!d.quests.Exists(delegate(Quests.QuestDescription q) { return q.typeNameHash == HashA; })
                        && d.quests.Exists(delegate(Quests.QuestDescription q) { return q.typeNameHash == HashC && q.numRequired == 3; }), "skip did not swap the quest");
                    // finishing an extension quest pays its board's entries through a Quest reward, kept in the profile until claimed
                    state.Mutate(delegate(OfflinePlayerStateData x) { OfflineQuestService.CompleteAll(x); });
                    d = state.Snapshot();
                    Rewards.RewardDescription reward = d.rewards.Find(delegate(Rewards.RewardDescription x) { return x.rewardPasses[0].bundleKey.StartsWith(OfflineQuestService.ExtensionBundlePrefix, StringComparison.Ordinal); });
                    Require(board.Completions == 2 && reward != null && reward.source == Rewards.RewardSource.Quest && d.questBundles.Count == 2
                        && OfflineRewardsService.Shows(reward.rewardPasses[0].bundleKey), "extension quest reward not queued: completions " + board.Completions + ", bundles " + d.questBundles.Count);
                    string[] entries = null;
                    state.Mutate(delegate(OfflinePlayerStateData x) { entries = OfflineQuestService.TakeBundle(x, reward.rewardPasses[0].bundleKey); });
                    Require(entries != null && entries.Length == 2 && entries[0] == "gold:25" && state.Snapshot().questBundles.Count == 1, "stored reward entries wrong");
                    state.Mutate(delegate(OfflinePlayerStateData x) { entries = OfflineQuestService.TakeBundle(x, reward.rewardPasses[0].bundleKey); });
                    Require(entries == null, "a reward could be claimed twice");
                    // without a board the engine's own rotation answers again
                    EverlastingHost.QuestBoard = null;
                    r = JsonUtility.FromJson<Quests.QuestFetchResponse>(OfflineQuestService.FetchJson(state));
                    Require(r.choice.Count == 0, "no board, but a choice was offered");
                }
                finally { EverlastingHost.QuestBoard = previous; OfflineQuestService.ForgetExtensionQuests(Mine); }
            });

            test("host-quests-extension-goal-counted-in-a-match", delegate {
                OfflineQuestService.Publish(config, Path.Combine(output, "host-quests-native.tsv"));
                try
                {
                    Require(EverlastingHost.EnsureQuest(Def(HashA, "summon", "{\"type\":\"SummonCount\",\"value\":2,\"cardRequirements\":[{\"cardType\":\"Creature\"}]}")) == null, "ensure failed");
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                        Quest quest = config.Quests.Find(delegate(Quest q) { return q != null && q.ResourceId.Id == HashA; });
                        ActiveQuest active = new ActiveQuest { Owner = s.Players[me].NetId, Quest = quest };
                        s.ActiveQuests.Add(active);
                        for (int i = 0; i < 2; i++)
                        {
                            ServerCard crab = f.Create(Mudcrab, me, GameZoneName.Hand);
                            f.Mana(me, 20); f.Refresh(me);
                            f.Play(crab, null, me);
                        }
                        OfflinePlayerStateData d = new OfflinePlayerStateData();
                        d.quests.Add(new Quests.QuestDescription { typeName = "test.task.summon", typeNameHash = HashA, numRequired = 2, numGold = 40 });
                        OfflineQuestService.RecordProgress(s, d);
                        Require(active.GetValueAddedDuringMatch() == 2 && d.quests[0].numAchieved == 2, "extension goal not counted: " + active.GetValueAddedDuringMatch());
                        Require(d.completedQuests.Count == 1, "finished extension quest not recorded");
                    }
                }
                finally { OfflineQuestService.ForgetExtensionQuests(Mine); }
            });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
