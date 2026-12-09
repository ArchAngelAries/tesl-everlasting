using System;
using System.Collections.Generic;
using SparkleServices;

namespace OfflineEngine
{
    // ENG-23 part 1: skip the tutorial on a brand-new profile. It writes the profile a player has who played the tutorial
    // (The Forgotten Hero up to and including Act 1 Chapter 3, the chapter that unlocks the main menu) with the engine's own
    // story and reward code, each tutorial match counted as a plain win (forge/handoff/eng23/DESIGN.md):
    // - per match, the pieces OfflineNativeMatch.RecordResultOnce runs after a won story match, in its order: title
    //   progress (judged with neutral inputs: nothing that depends on how a match was played), the chapter event completed,
    //   the battle choice recorded, the event's rewards granted, the story-win experience queued;
    // - then the rewards the client's story reward screens claim after such a match (experience and the chapter's rewards);
    //   level-up and title rewards stay waiting, as they do for a player who played;
    // - the onboarding marks a played tutorial leaves, and one extra mark, tutorialSkipped (the UTC date).
    // Mods are not told about these matches: EverlastingHost.RaiseMatchEnded does not run for them, because they had no
    // board (head, 2026-12-06). The store and first-pack guided steps that follow Chapter 3 are left for the player.
    // The live match-end code (RecordResultOnce) is not changed.
    public static class OfflineTutorialSkip
    {
        public const int Tfh = 838862610, MenuUnlockChapter = -983951786;
        public const string BackupLabel = "before-tutorial-skip";

        // The marks a played tutorial leaves at the end of Chapter 3 (played baseline 2026-12-06, flags 4194878), named by
        // the client's own OnboardingProgressType. Intro video and avatar are set by the client before the skip is written.
        public static readonly Profile.OnboardingProgressType[] Marks = {
            Profile.OnboardingProgressType.HasSeenIntroVideo, Profile.OnboardingProgressType.HasSelectedAvatar,
            Profile.OnboardingProgressType.HasWonFirstMatch, Profile.OnboardingProgressType.HasSeenWelcomePopup,
            Profile.OnboardingProgressType.HasUnlockedMenu, Profile.OnboardingProgressType.HasUnlockedSoloArena,
            Profile.OnboardingProgressType.HasSeenRewardTicket };

        // What the client may have set before the skip is written (the intro video, the avatar pick).
        private static readonly long BeforeSkip = Bit(Profile.OnboardingProgressType.HasSeenIntroVideo) | Bit(Profile.OnboardingProgressType.HasSelectedAvatar);

        public static long Bit(Profile.OnboardingProgressType t) { return 1L << (int)t; }

        public static long MarkFlags()
        {
            long flags = 0;
            foreach (Profile.OnboardingProgressType t in Marks) flags |= Bit(t);
            return flags;
        }

        // A profile with no progress at all: no onboarding mark beyond the intro video and avatar, no finished chapter event,
        // no granted story reward or other reward, no deck, no card, no name chosen, no skip before. Anything else is never
        // skipped.
        public static string WhyNot(OfflinePlayerStateData d)
        {
            if (d == null) return "no profile";
            if (!string.IsNullOrEmpty(d.tutorialSkipped)) return "the tutorial was already skipped (" + d.tutorialSkipped + ")";
            if ((d.onboardingProgressFlags & ~BeforeSkip) != 0) return "onboarding progress " + d.onboardingProgressFlags;
            if (d.nameChosen) return "a name was chosen";
            if (d.decks.Count > 0 || d.cardIds.Count > 0) return "the profile has cards or decks";
            if (d.grantedEvents.Count > 0 || d.grantedMasterEvents.Count > 0 || d.xp > 0) return "story rewards were granted";
            if (d.rewards.Count > 0 || d.nextRewardId > 0) return "rewards were granted";
            foreach (Campaign.IUserCampaignData c in d.campaigns)
                foreach (Campaign.IUserActData a in c.actData)
                    foreach (Campaign.IUserChapterData ch in a.chapterData)
                        foreach (Campaign.IUserChapterEventData e in ch.chapterEventData)
                            if (e.isComplete) return "a chapter event is complete";
            return null;
        }

        // The whole skip, in one save of the given profile, after a copy of the saved file (OfflinePlayerState.BackUpAndMutate).
        // The avatar must have been chosen (level rewards drawing a "race" card use the avatar's race). Returns a report.
        public static string Skip(OfflinePlayerState state, string utcDate)
        {
            OfflinePlayerStateData now = state.Snapshot();
            string why = WhyNot(now);
            if (why != null) throw new InvalidOperationException("Tutorial skip refused: " + why);
            string report = null;
            Action<OfflinePlayerStateData> change = delegate(OfflinePlayerStateData d) { report = Apply(d, utcDate); };
            if (System.IO.File.Exists(state.StoragePath))
            {
                string backup = state.BackUpAndMutate(BackupLabel, change);   // sets report
                report += "; backup " + backup;
            }
            else state.Mutate(change);   // nothing saved yet: nothing to copy
            UnityEngine.Debug.Log("OFFLINE TUTORIAL SKIP: " + report);
            return report;
        }

        // The change itself, on a profile copy (engine tests call it directly).
        public static string Apply(OfflinePlayerStateData d, string utcDate)
        {
            string why = WhyNot(d);
            if (why != null) throw new InvalidOperationException("Tutorial skip refused: " + why);
            if (string.IsNullOrEmpty(d.GetSelected("avatar"))) throw new InvalidOperationException("Tutorial skip refused: no avatar chosen yet");
            SPTESL.Campaign tfh = OfflineCampaignService.Content == null ? null
                : OfflineCampaignService.Content.Find(delegate(SPTESL.Campaign c) { return c.ResourceId.Id == Tfh; });
            if (tfh == null) throw new InvalidOperationException("Tutorial skip: The Forgotten Hero is not in the installed content");
            OfflineCampaignService.EnsureStarted(d);
            OfflineCampaignService.Advance(d, Tfh, false);
            System.Text.StringBuilder report = new System.Text.StringBuilder("skipped:");
            int firstMatchChapter = FirstMatchChapter(tfh);
            foreach (SPTESL.Act a in tfh.Acts)
                foreach (SPTESL.Chapter c in a.Chapters)
                {
                    Campaign.IUserChapterData user = OfflineCampaignService.FindChapter(d, Tfh, a.ResourceId.Id, c.ResourceId.Id, false);
                    if (user == null) throw new InvalidOperationException("Tutorial skip: " + c.ResourceId.UniqueName + " is not unlocked");
                    if (c.ResourceId.Id != firstMatchChapter) SeeIntro(user, c);   // the first match's chapter: no intro (as played)
                    foreach (SPTESL.ChapterEvent e in c.ChapterEvents) report.Append(' ').Append(PlainWin(d, e));
                    OfflineCampaignService.Advance(d, Tfh, false);
                    if (!user.isComplete) throw new InvalidOperationException("Tutorial skip: " + c.ResourceId.UniqueName + " did not complete");
                    if (c.ResourceId.Id == MenuUnlockChapter)
                    {
                        d.onboardingProgressFlags |= MarkFlags();
                        d.tutorialSkipped = utcDate;
                        return report.Append("; flags ").Append(d.onboardingProgressFlags).ToString();
                    }
                }
            throw new InvalidOperationException("Tutorial skip: the menu-unlock chapter was not reached");
        }

        // The chapter the client's first-match flow starts (MenuOnboardingProgress.TryStartFirstMatchFlow): the first chapter of
        // the first act with an event that has a scenario. The client marks only the Prologue chapter's intro and starts this
        // chapter's match directly, so this chapter's own intro stays unshown after real play (played baseline
        // forge/workspace/eng23-p3, launch 1: TFH_Act1_Chapter1 hasIntroBeenShown false, no cinematic seen). The later
        // chapters are started from the story map, which shows and marks their intros.
        private static int FirstMatchChapter(SPTESL.Campaign tfh)
        {
            if (tfh.Acts.Count == 0) return 0;
            foreach (SPTESL.Chapter c in tfh.Acts[0].Chapters)
                foreach (SPTESL.ChapterEvent e in c.ChapterEvents)
                    if (e.GatedScenarios.Count > 0) return c.ResourceId.Id;
            return 0;
        }

        // As the client's intro step (campaigns/setChapterDialogStatus): a chapter with an intro cinematic has its intro
        // marked shown and the cinematic recorded as seen.
        private static void SeeIntro(Campaign.IUserChapterData user, SPTESL.Chapter c)
        {
            if (c.GatedIntroCinematics == null || c.GatedIntroCinematics.Count == 0) return;
            user.hasIntroBeenShown = true;
            List<int> seen = new List<int>(user.chapterSeenCinematicTypeHashes ?? new int[0]);
            foreach (SPTESL.GatedCinematic g in c.GatedIntroCinematics)
            {
                int id = g.Cinematic == null ? 0 : g.Cinematic.resourceId;
                if (id != 0 && !seen.Contains(id)) seen.Add(id);
            }
            user.chapterSeenCinematicTypeHashes = seen.ToArray();
        }

        // One tutorial match as a plain win, in RecordResultOnce's order, then the claims of its story reward screens.
        private static string PlainWin(OfflinePlayerStateData d, SPTESL.ChapterEvent e)
        {
            int eventId = e.ResourceId.Id;
            int scenarioId = e.GatedScenarios.Count > 0 ? e.GatedScenarios[0].Scenario.resourceId : 0;
            SPTESL.Scenario scenario = scenarioId == 0 ? null : SPTESL.GameManager.Instance.FindScenario(scenarioId);
            string scenarioName = scenario == null ? null : scenario.ResourceId.UniqueName;
            long before = d.nextRewardId;
            // Title progress: the "win N games" counters for a won match, and the engine's own title judgement with neutral
            // inputs (won; turns, health and everything else a board would give left unsampled).
            WinCounters(d, scenario);
            OfflineTitleFeats.Seen seen = new OfflineTitleFeats.Seen();
            seen.Won = true; seen.ChapterEventId = eventId; seen.ScenarioName = scenarioName; seen.Mastery = false;
            OfflineTitleFeats.Judge(seen, d);
            OfflineTitleHooks.Judge(d, true, scenarioName, false);
            OfflineTitles.CheckCollections(d);
            bool completed = OfflineCampaignService.CompleteEvent(d, eventId, false);
            if (completed) OfflineCampaignService.RecordBattleChoice(d, eventId, scenarioId, Campaign.IUserCampaignChoice.None, false);
            if (completed) OfflineRewardsService.GrantEvent(d, eventId, false);
            OfflineLevelService.AwardMatch(d, "story", true);
            // No EverlastingHost.RaiseMatchEnded: mods are not told about a match that had no board.
            int claimed = ClaimMatchRewards(d, before);
            return scenarioName + "(event " + eventId + (completed ? " done" : " NOT done") + ", " + claimed + " claimed)";
        }

        // The rewards this match queued that the client's story reward screens claim: experience (Game) and the chapter's
        // rewards (Campaign). Level-up and title rewards stay waiting for the main menu, as for a player who played.
        private static int ClaimMatchRewards(OfflinePlayerStateData d, long before)
        {
            List<Rewards.RewardId> ids = new List<Rewards.RewardId>();
            foreach (Rewards.RewardDescription r in d.rewards)
            {
                if (r.rewardId <= before || (r.source != Rewards.RewardSource.Game && r.source != Rewards.RewardSource.Campaign) || r.rewardPasses == null) continue;
                foreach (Rewards.RewardPassDescription p in r.rewardPasses)
                    if (!p.claimed) { Rewards.RewardId id = new Rewards.RewardId(); id.rewardId = r.rewardId; id.passIndex = p.rewardPassIndex; ids.Add(id); }
            }
            if (ids.Count > 0) OfflineRewardsService.Accept(d, ids.ToArray());
            return ids.Count;
        }

        // The "win N games" title counters a won match raises (conqueror, victorious, unvanquished; mighty and resolute by
        // deck colour), through OfflineTitles.DeckCountersWithoutBoard (the client's own counting rule). The human's
        // starting deck is the tutorial scenario's Deck-zone override for the human slot, as LifecycleRestoration seeds it
        // (tutorial chapters replace the deck zone, premiums false); its colours come from the shipped Deck.GetDeckCardColors.
        private static void WinCounters(OfflinePlayerStateData d, SPTESL.Scenario scenario)
        {
            if (scenario == null) throw new InvalidOperationException("Tutorial skip: a tutorial scenario is not in the installed content");
            SPTESL.PlayerState human = new SPTESL.PlayerState(), opponent = new SPTESL.PlayerState();
            human.NetId = new SPTESL.PlayerUniqueId { Id = 1 }; opponent.NetId = new SPTESL.PlayerUniqueId { Id = 2 };
            global::Deck deck = new global::Deck();
            // The human's seat as LifecycleRestoration picks it: second when the scenario has the AI act first.
            int slot = scenario.StartingPlayer == SPTESL.SinglePlayerFirstToAct.AiPlayer ? 1 : 0;
            SPTESL.PlayerSlotMask mask = (slot == 0 ? SPTESL.PlayerSlotMask.FirstPlayer : SPTESL.PlayerSlotMask.SecondPlayer) | SPTESL.PlayerSlotMask.Human;
            foreach (SPTESL.GameZoneOverrideList list in scenario.GameZoneOverrides)
                if ((list.SlotMask & mask) != 0)
                    foreach (SPTESL.GameZoneOverride zone in list.ZoneList)
                        if (zone.ZoneToOverride == SPTESL.GameZoneName.Deck)
                            foreach (SPTESL.LaneOverride lane in zone.LaneOverrides)
                                foreach (global::DeckCardInfo card in lane.StartingCards)
                                    for (int n = 0; n < card.Count; n++) { deck.AddCard(card.Id); human.StartingDeck.Add(card.Id); human.StartingDeckPremiums.Add(false); }
            if (human.StartingDeck.Count == 0) {
                System.Text.StringBuilder seen = new System.Text.StringBuilder();
                foreach (SPTESL.GameZoneOverrideList list in scenario.GameZoneOverrides)
                    foreach (SPTESL.GameZoneOverride zone in list.ZoneList) seen.Append(' ').Append(list.SlotMask).Append(':').Append(zone.ZoneToOverride).Append('/').Append(zone.LaneOverrides.Count);
                throw new InvalidOperationException("Tutorial skip: no starting deck for " + scenario.ResourceId.UniqueName + " (seat " + slot + "; overrides" + seen + ")");
            }
            human.StartingDeckColors.AddRange(deck.GetDeckCardColors(false));
            human.StartingDeckColors.Sort();
            OfflineTitles.DeckCountersWithoutBoard(d, human, opponent, scenario.ResourceId.Id, true);
        }
    }
}
