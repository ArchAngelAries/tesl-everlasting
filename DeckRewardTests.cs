using System;
using System.Collections.Generic;
using System.IO;
using SparkleServices;
using SPTESL;

namespace OfflineEngine
{
    // ENG-64: the client opens one deck window per "deck" item of a claim result, so two decks in one result overlap.
    // deck_random_skyrim (Band of Survivors and a random Heroes of Skyrim deck) is granted as one pass per deck, and a pass
    // saved whole by an earlier version is split before the client lists it.
    public static class DeckRewardTests
    {
        public static void Run(GameConfiguration config, Action<string, Action> test, string output)
        {
            test("deck-reward-two-decks-one-per-pass", delegate {
                // the deck store, as the services publish it at startup (engine tests run before that)
                OfflineInventoryService.PublishCatalog(config, Path.Combine(output, "native-inventory-catalog.tsv"));
                List<string> keys = OfflineRewardsService.PassKeys("deck_random_skyrim");
                Require(keys.Count == 2 && keys[0] == "deck_random_skyrim#0" && keys[1] == "deck_random_skyrim#1", "deck_random_skyrim gave keys " + string.Join(",", keys.ToArray()) + ".");
                foreach (string single in new string[] { "onboarding_game_8_bundle_A", "onboarding_game_1_bundle", "arena_pack", "story_choice_gold_10" })
                    Require(OfflineRewardsService.PassKeys(single).Count == 1 && OfflineRewardsService.PassKeys(single)[0] == single, single + " was split.");
                Require(OfflineRewardsService.Shows("deck_random_skyrim#0") && OfflineRewardsService.Shows("deck_random_skyrim#1"), "A deck part would be claimed without being shown.");
                Require(!OfflineRewardsService.Shows("deck_random_skyrim#2"), "A part past the end would show.");
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                d.nextRewardId = 7100;
                Rewards.RewardDescription reward = Reward(d, keys.ToArray());
                Claim(d, reward, 2);
            });
            test("deck-reward-saved-whole-pass-is-split", delegate {
                // the deck store, as the services publish it at startup (engine tests run before that)
                OfflineInventoryService.PublishCatalog(config, Path.Combine(output, "native-inventory-catalog.tsv"));
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                d.nextRewardId = 7200;
                Rewards.RewardDescription reward = Reward(d, new string[] { "onboarding_game_3_bundle_gold", "deck_random_skyrim", "onboarding_game_8_bundle_title" });
                Require(OfflineRewardsService.HasDeckPassToSplit(d), "A whole two-deck pass was not found.");
                OfflineRewardsService.SplitDeckPasses(d);
                Require(!OfflineRewardsService.HasDeckPassToSplit(d), "Splitting left a two-deck pass.");
                Require(reward.rewardPasses.Count == 4 && reward.rewardPasses[1].bundleKey == "deck_random_skyrim#0" && reward.rewardPasses[3].bundleKey == "deck_random_skyrim#1"
                    && reward.rewardPasses[3].rewardPassIndex == 3 && reward.rewardPasses[0].bundleKey == "onboarding_game_3_bundle_gold",
                    "Split passes: " + Keys(reward) + ".");
                Claim(d, reward, 2);
            });
        }

        private static Rewards.RewardDescription Reward(OfflinePlayerStateData d, string[] keys)
        {
            Rewards.RewardDescription reward = new Rewards.RewardDescription();
            reward.rewardId = ++d.nextRewardId; reward.source = Rewards.RewardSource.Campaign;
            reward.rewardPasses = new List<Rewards.RewardPassDescription>();
            foreach (string key in keys)
                reward.rewardPasses.Add(new Rewards.RewardPassDescription { rewardPassIndex = reward.rewardPasses.Count, bundleKey = key, bundleCount = 1,
                    rarity = Rewards.RewardRarity.Common, rewardContainerType = Rewards.RewardContainer.StoryScroll });
            d.rewards.Add(reward);
            return reward;
        }

        // Claims every pass: each result holds at most one deck, and the decks reach the profile.
        private static void Claim(OfflinePlayerStateData d, Rewards.RewardDescription reward, int decks)
        {
            int before = d.decks.Count;
            List<Rewards.RewardId> ids = new List<Rewards.RewardId>();
            foreach (Rewards.RewardPassDescription p in reward.rewardPasses) ids.Add(new Rewards.RewardId { rewardId = reward.rewardId, passIndex = p.rewardPassIndex });
            List<Rewards.AcceptRewardResponse.AcceptRewardResult> results = OfflineRewardsService.Accept(d, ids.ToArray());
            int shown = 0;
            foreach (Rewards.AcceptRewardResponse.AcceptRewardResult r in results)
            {
                int n = r.items == null ? 0 : r.items.FindAll(delegate(Rewards.AcceptRewardResponse.AcceptRewardResult.ItemType x) { return x.type == "deck"; }).Count;
                Require(n <= 1, "A claim result holds " + n + " decks.");
                shown += n;
            }
            Require(shown == decks && d.decks.Count == before + decks, "Claims showed " + shown + " decks and granted " + (d.decks.Count - before) + ", not " + decks + ".");
        }

        private static string Keys(Rewards.RewardDescription r)
        {
            List<string> k = new List<string>();
            foreach (Rewards.RewardPassDescription p in r.rewardPasses) k.Add(p.rewardPassIndex + "=" + p.bundleKey);
            return string.Join(",", k.ToArray());
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
