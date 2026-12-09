using System;
using System.Collections.Generic;
using SparkleServices;
using SPTESL;

namespace OfflineEngine
{
    // ENG-54 / ENG-133: the client's reward screen (Rewards3dFactory.GetRewardPrefabPath) shows a pack only when the
    // claim result carries bundleTypeHash. A finished Solo Arena run's pack passes must carry it, and claiming the
    // passes again must grant nothing more.
    public static class PackRewardTests
    {
        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("pack-reward-arena-run-carries-the-pack-id", delegate {
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                d.nextRewardId = 7000;   // away from other tests' claimed ids in this run
                d.arena = new Arena.ArenaClientInstance();
                d.arena.arenaType = OfflineArenaService.Solo; d.arena.phase = Arena.ArenaPhase.MatchSelection;
                d.arena.cardTypeHashes = new List<int> { 1, 2, 3 };
                d.arena.matches = new List<Arena.ArenaClientMatch>();
                for (int i = 0; i < 9; i++) d.arena.matches.Add(new Arena.ArenaClientMatch { orderIndex = i });
                OfflineArenaService.OpenLadder(d.arena.matches);
                for (int i = 0; i < 9; i++) OfflineArenaService.RecordResult(d, i, true);
                Require(d.arena.isCompleted, "Nine wins did not finish the run.");
                Rewards.RewardDescription reward = d.rewards.Find(delegate(Rewards.RewardDescription r) { return r.source == Rewards.RewardSource.SoloArena; });
                Require(reward != null && reward.rewardPasses.Count == 4, "A nine-win run did not give 4 reward passes.");
                int gold = d.gold, gems = d.gems, packs = Packs(d);
                List<Rewards.RewardId> ids = new List<Rewards.RewardId>();
                foreach (Rewards.RewardPassDescription p in reward.rewardPasses) ids.Add(new Rewards.RewardId { rewardId = reward.rewardId, passIndex = p.rewardPassIndex });
                List<Rewards.AcceptRewardResponse.AcceptRewardResult> results = OfflineRewardsService.Accept(d, ids.ToArray());
                Require(results.Count == 4, "Claiming 4 passes answered " + results.Count + ".");
                int packResults = 0;
                for (int i = 0; i < 4; i++)
                {
                    Rewards.AcceptRewardResponse.AcceptRewardResult r = results[i];
                    bool pack = r.items != null && r.items.Count == 1 && r.items[0].type == "bundle";
                    if (pack) { packResults++; Require(r.bundleTypeHash != 0 && r.bundleTypeHash == r.items[0].typeId, "Pack pass " + i + " has no pack id (bundleTypeHash " + r.bundleTypeHash + ")."); }
                    else Require(r.bundleTypeHash == 0, "Pass " + i + " that is not a pack has a pack id.");
                }
                Require(packResults == 2, "A nine-win run showed " + packResults + " packs, not 2.");
                Require(d.gold == gold + 180 && d.gems == gems + 90 && Packs(d) == packs + 2,
                    "First claim gave gold " + (d.gold - gold) + ", gems " + (d.gems - gems) + ", packs " + (Packs(d) - packs) + ".");
                int gold2 = d.gold, gems2 = d.gems, packs2 = Packs(d);
                List<Rewards.AcceptRewardResponse.AcceptRewardResult> again = OfflineRewardsService.Accept(d, ids.ToArray());
                Require(d.gold == gold2 && d.gems == gems2 && Packs(d) == packs2, "Claiming the passes again granted more.");
                for (int i = 0; i < 4; i++) Require(again[i].bundleTypeHash == results[i].bundleTypeHash, "A repeated claim answered pass " + i + " differently.");
            });
            test("pack-reward-id-uses-the-client-spelling", delegate {
                // A puzzle-style entry names its set in lower case; the client's pack table spells Heroes of Skyrim "cardpack_Skyrim".
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                Rewards.AcceptRewardResponse.AcceptRewardResult r = OfflineRewardsService.ApplyEntries(d, new string[] { "pack:skyrim*1" });
                OfflineRewardsService.PackShown(r);
                Require(r.bundleTypeHash == MurmurHash3.Hash("cardpack_Skyrim"), "pack:skyrim got pack id " + r.bundleTypeHash + ".");
                Rewards.AcceptRewardResponse.AcceptRewardResult m = OfflineRewardsService.ApplyEntries(d, new string[] { "pack:morrowind*1" });
                OfflineRewardsService.PackShown(m);
                Require(m.bundleTypeHash == MurmurHash3.Hash("cardpack_morrowind"), "pack:morrowind got pack id " + m.bundleTypeHash + ".");
                // Gold, or a pack beside gold, keeps no pack id.
                Rewards.AcceptRewardResponse.AcceptRewardResult g = OfflineRewardsService.ApplyEntries(d, new string[] { "gold:25" });
                OfflineRewardsService.PackShown(g);
                Require(g.bundleTypeHash == 0, "A gold reward got a pack id.");
                Rewards.AcceptRewardResponse.AcceptRewardResult two = OfflineRewardsService.ApplyEntries(d, new string[] { "pack:morrowind*1", "gold:25" });
                OfflineRewardsService.PackShown(two);
                Require(two.bundleTypeHash == 0, "A pack beside gold got a pack id.");
            });
        }

        private static int Packs(OfflinePlayerStateData d)
        {
            int n = 0;
            foreach (Packages.PackageDescription p in d.packages) n += p.numRemaining;
            return n;
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
