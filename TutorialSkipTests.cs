using System;
using System.Collections.Generic;
using System.IO;
using SparkleServices;

namespace OfflineEngine
{
    // ENG-23 part 1: the tutorial skip on throwaway profiles (never a saved player profile). Expected values are the played
    // baseline of 2026-12-06 (a hidden run that played the three tutorial matches): The Forgotten Hero done up to Act 1
    // Chapter 3 with Chapter 4 open, 96 experience (level 3), the level 2 and 3 rewards waiting, the onboarding marks 4194878.
    public static class TutorialSkipTests
    {
        private const int Ch1Event = -1931313345, Ch2Event = -1630356982, Ch3Event = -1119840492, Ch4Event = 2011015062;
        private const long PlayedFlags = 4194878;

        public static void Run(Action<string, Action> test, string output)
        {
            test("tutorial-skip", delegate {
                List<SPTESL.Campaign> published = OfflineCampaignService.Content;
                OfflineCampaignService.PublishContent(SPTESL.GameManager.Instance.Config.Campaigns);   // the installed stories, as the story service lists them
                try {
                // Who may skip: only a profile with no progress at all.
                OfflinePlayerStateData d = New();
                Require(OfflineTutorialSkip.WhyNot(d) == null, "A brand-new profile was refused: " + OfflineTutorialSkip.WhyNot(d));
                OfflinePlayerStateData closed = New(); closed.onboardingProgressFlags = OfflineTutorialSkip.Bit(Profile.OnboardingProgressType.HasSeenIntroVideo);
                Require(OfflineTutorialSkip.WhyNot(closed) == null, "Skip, then closing the game on the avatar screen, should leave a profile that is offered the skip again.");
                OfflinePlayerStateData named = New(); named.nameChosen = true;
                OfflinePlayerStateData menu = New(); menu.onboardingProgressFlags = OfflineTutorialSkip.Bit(Profile.OnboardingProgressType.HasUnlockedMenu);
                OfflinePlayerStateData cards = New(); cards.cardIds.Add(1); cards.cardCounts.Add(1); cards.cardPremiumCounts.Add(0);
                OfflinePlayerStateData skipped = New(); skipped.tutorialSkipped = "2026-12-06";
                OfflinePlayerStateData rewarded = New(); rewarded.nextRewardId = 1;
                Require(OfflineTutorialSkip.WhyNot(named) != null && OfflineTutorialSkip.WhyNot(menu) != null && OfflineTutorialSkip.WhyNot(cards) != null
                    && OfflineTutorialSkip.WhyNot(skipped) != null && OfflineTutorialSkip.WhyNot(rewarded) != null, "A profile with progress was offered the skip.");
                Require(Throws(delegate { OfflineTutorialSkip.Apply(New(), "2026-12-06"); }), "The skip ran before an avatar was chosen.");

                // The skip itself.
                d.onboardingProgressFlags = OfflineTutorialSkip.Bit(Profile.OnboardingProgressType.HasSeenIntroVideo) | OfflineTutorialSkip.Bit(Profile.OnboardingProgressType.HasSelectedAvatar);
                d.SetSelected("avatar", "AvatarBreton1");
                string report = OfflineTutorialSkip.Apply(d, "2026-12-06");
                Require(Complete(d, Ch1Event) && Complete(d, Ch2Event) && Complete(d, Ch3Event), "The tutorial events are not all complete: " + report);
                Require(Has(d, Ch4Event) && !Complete(d, Ch4Event), "Chapter 4 should be open and unplayed: " + report);
                Require(d.grantedEvents.Contains(Ch1Event) && d.grantedEvents.Contains(Ch2Event) && d.grantedEvents.Contains(Ch3Event), "Tutorial rewards were not granted.");
                Require(d.onboardingProgressFlags == PlayedFlags, "Onboarding marks " + d.onboardingProgressFlags + ", played " + PlayedFlags);
                Require(d.tutorialSkipped == "2026-12-06", "The skip mark is missing.");
                Require(d.xp == 96 && d.level == 3, "Experience " + d.xp + " level " + d.level + ", played 96 and 3.");
                List<string> waiting = new List<string>();
                foreach (Rewards.RewardDescription r in d.rewards) foreach (Rewards.RewardPassDescription p in r.rewardPasses) if (!p.claimed) waiting.Add(p.bundleKey);
                Require(waiting.Count == 2 && waiting.Contains("level_reward_2") && waiting.Contains("level_reward_3"), "Waiting rewards: " + string.Join(",", waiting.ToArray()));
                foreach (string key in new string[] { "title_the_conqueror", "title_the_victorious", "title_the_unvanquished", "title_the_mighty", "title_the_resolute" })
                    Require(OfflineTitles.Progress(d, key) == 3, key + " progress " + OfflineTitles.Progress(d, key) + ", played 3.");
                Require(!d.ownedTitles.Contains("title_the_clever") && !d.pendingTitleRewards.Contains("title_the_clever"), "The Clever depends on play and must not be given.");
                Require(d.decks.Count > 0 && d.cardIds.Count > 0 && d.gold > 0, "The tutorial's decks, cards and gold are missing.");
                // Chapter intros as after real play (played baseline eng23-p3 launch 1): the Prologue, Chapter 2 and Chapter 3 shown
                // with one cinematic seen each; Chapter 1 (started by the first-match flow) not shown, no cinematic seen.
                foreach (Campaign.IUserCampaignData c in d.campaigns)
                    if (c.campaignId == 838862610)
                        foreach (Campaign.IUserChapterData ch in c.actData[0].chapterData)
                        {
                            int seen = ch.chapterSeenCinematicTypeHashes == null ? 0 : ch.chapterSeenCinematicTypeHashes.Length;
                            if (ch.chapterId == 780347380 || ch.chapterId == -2078554160 || ch.chapterId == -983951786)
                                Require(ch.hasIntroBeenShown && seen == 1, "Chapter " + ch.chapterId + " intro should be shown with one cinematic seen (as played): " + ch.hasIntroBeenShown + ", " + seen);
                            else if (ch.chapterId == 700614585)
                                Require(!ch.hasIntroBeenShown && seen == 0, "Chapter 1's intro should stay unshown (as played): " + ch.hasIntroBeenShown + ", " + seen);
                        }
                // The Chapter 3 reward deck_random_skyrim gives one of the five Heroes of Skyrim decks at random (as for players who
                // play): the profile holds exactly one of them, with exactly that deck's cards. The five decks are written to
                // tutorial-skip-heroes-of-skyrim.tsv for the played-vs-skipped comparison (name, deck type, card:count:given).
                string[] heroes = (string[])HarmonyLib.AccessTools.Field(typeof(OfflineRewardsService), "HeroesOfSkyrim").GetValue(null);
                System.Text.StringBuilder reference = new System.Text.StringBuilder("name\tdeckTypeHash\tcards\n");
                int matching = 0;
                foreach (string name in heroes)
                {
                    global::DeckInfo info = OfflineInventoryService.FindDeck(name);
                    Require(info != null && info.Cards != null, "Heroes of Skyrim deck not found: " + name);
                    List<string> cardsOf = new List<string>();
                    foreach (global::DeckInfo.CardInfo c in info.Cards) cardsOf.Add(c.Id + ":" + c.Count + ":" + (c.NumToGive >= 0 ? c.NumToGive : c.Count));
                    reference.Append(name).Append('\t').Append(info.TypeNameHash).Append('\t').Append(string.Join(",", cardsOf.ToArray())).Append('\n');
                    foreach (Inventory.Deck deck in d.decks)
                    {
                        if (deck.deckTypeHash != info.TypeNameHash) continue;
                        matching++;
                        bool same = deck.cards.Count == info.Cards.Count;
                        for (int i = 0; same && i < info.Cards.Count; i++)
                            same = deck.cards[i].typeHash == info.Cards[i].Id && deck.cards[i].numRegular == info.Cards[i].Count && deck.cards[i].numPremium == 0;
                        Require(same, "The " + name + " deck's cards differ from the deck table.");
                    }
                }
                Require(heroes.Length == 5 && matching == 1, "Expected exactly one of the five Heroes of Skyrim decks, found " + matching);
                File.WriteAllText(Path.Combine(output, "tutorial-skip-heroes-of-skyrim.tsv"), reference.ToString());
                Require(Throws(delegate { OfflineTutorialSkip.Apply(d, "2026-12-07"); }), "A second skip was allowed.");

                // One save, after a copy of the saved file; the copy keeps the profile as it was.
                string dir = Path.Combine(output, "tutorial-skip-test");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                OfflinePlayerState state = new OfflinePlayerState(Path.Combine(dir, "profile.json"));
                state.Mutate(delegate(OfflinePlayerStateData x) { x.onboardingProgressFlags = d.onboardingProgressFlags & 6; x.SetSelected("avatar", "AvatarBreton1"); });
                string before = File.ReadAllText(state.StoragePath);
                string saved = OfflineTutorialSkip.Skip(state, "2026-12-06");
                string backup = state.StoragePath + "." + OfflineTutorialSkip.BackupLabel + "-1";
                Require(File.Exists(backup) && File.ReadAllText(backup) == before, "No copy of the profile before the skip: " + saved);
                Require(saved.StartsWith("skipped:") && saved.Contains("; backup " + backup), "Skip's report lacks the skip or the backup path: " + saved);
                OfflinePlayerState reread = new OfflinePlayerState(state.StoragePath);
                Require(reread.Snapshot().tutorialSkipped == "2026-12-06" && reread.Snapshot().onboardingProgressFlags == PlayedFlags, "The saved profile is not the skipped one.");
                } finally { OfflineCampaignService.PublishContent(published); }
            });
        }

        private static OfflinePlayerStateData New() { return new OfflinePlayerStateData(); }

        private static bool Has(OfflinePlayerStateData d, int eventId) { return Find(d, eventId) != null; }
        private static bool Complete(OfflinePlayerStateData d, int eventId) { Campaign.IUserChapterEventData e = Find(d, eventId); return e != null && e.isComplete; }

        private static Campaign.IUserChapterEventData Find(OfflinePlayerStateData d, int eventId)
        {
            foreach (Campaign.IUserCampaignData c in d.campaigns)
                foreach (Campaign.IUserActData a in c.actData)
                    foreach (Campaign.IUserChapterData ch in a.chapterData)
                        foreach (Campaign.IUserChapterEventData e in ch.chapterEventData)
                            if (e.chapterEventId == eventId && !a.isMastery) return e;
            return null;
        }

        private static bool Throws(Action action) { try { action(); return false; } catch (InvalidOperationException) { return true; } }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
