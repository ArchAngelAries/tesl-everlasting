using System;
using System.Collections.Generic;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // Local Campaigns service. User progress uses the client's own IUser* classes (stored
    // in OfflinePlayerState); content (acts/chapters/events/scenarios) comes from the
    // installed configuration, published once from the main thread. Rules mirror the
    // client's CampaignService: unlocked = present in user data; a chapter is complete
    // when every ChapterEventsToComplete event isComplete; completion unlocks the next
    // chapter, or the next act's first chapter.
    public static class OfflineCampaignService
    {
        public const int ForgottenHeroCampaignId = 838862610;
        private static volatile List<SPTESL.Campaign> content;

        public static void PublishContent(List<SPTESL.Campaign> campaigns) { content = campaigns; }
        public static List<SPTESL.Campaign> Content { get { return content; } }

        // Shape of every campaign scenario (lanes, decks, overrides), to scope story rules.
        public static void DumpScenarios(SPTESL.GameConfiguration config, string path)
        {
            System.Text.StringBuilder rows = new System.Text.StringBuilder("campaign\tchapter\tscenario\tscenario_id\tfirst\tuser_deck\tdeck_overrides\tzones\teffects\tai\tavatar_data\n");
            if (content != null)
                foreach (SPTESL.Campaign campaign in content)
                    foreach (SPTESL.Act act in campaign.Acts)
                        foreach (SPTESL.Chapter chapter in act.Chapters)
                            foreach (SPTESL.ChapterEvent e in chapter.ChapterEvents)
                                foreach (SPTESL.GatedScenario gated in e.GatedScenarios)
                                {
                                    SPTESL.Scenario s = config.Scenarios.Find(delegate(SPTESL.Scenario x) { return x.ResourceId.Id == gated.Scenario.resourceId; });
                                    if (s == null) { rows.Append(campaign.ResourceId.UniqueName).Append('\t').Append(chapter.ResourceId.UniqueName).Append("\tMISSING\t").Append(gated.Scenario.resourceId).Append('\n'); continue; }
                                    List<string> decks = new List<string>(), zones = new List<string>();
                                    foreach (SPTESL.DeckOverride d in s.DeckOverrides) decks.Add(d.SlotMask + ":" + d.Override.resourceId);
                                    foreach (SPTESL.GameZoneOverrideList list in s.GameZoneOverrides)
                                        foreach (SPTESL.GameZoneOverride zone in list.ZoneList)
                                        {
                                            List<string> lanes = new List<string>();
                                            foreach (SPTESL.LaneOverride lane in zone.LaneOverrides)
                                            {
                                                SPTESL.SizedCardLane sized = lane.Lane as SPTESL.SizedCardLane;
                                                lanes.Add(sized == null ? (lane.Lane == null ? "null" : lane.Lane.GetType().Name) : sized.LaneType + "/" + sized.ExtraLaneType + "/" + sized.Capacity);
                                                if (lane.StartingCards.Count > 0) lanes[lanes.Count - 1] += "+" + lane.StartingCards.Count + "cards";
                                            }
                                            zones.Add(list.SlotMask + ":" + zone.ZoneToOverride + (lanes.Count > 0 ? "[" + string.Join(" ", lanes.ToArray()) + "]" : ""));
                                        }
                                    rows.Append(campaign.ResourceId.UniqueName).Append('\t').Append(chapter.ResourceId.UniqueName).Append('\t').Append(s.ResourceId.UniqueName)
                                        .Append('\t').Append(s.ResourceId.Id).Append('\t').Append(s.StartingPlayer).Append('\t').Append(s.ScenarioAllowsUserDeckSelection())
                                        .Append('\t').Append(string.Join(",", decks.ToArray())).Append('\t').Append(string.Join(" ; ", zones.ToArray()))
                                        .Append('\t').Append(s.TriggeredEffects == null ? -1 : s.TriggeredEffects.Count).Append('\t').Append(s.AiOpponent.resourceId)
                                        .Append('\t').Append(s.PlayerAvatarDataOverride.resourceId).Append('\n');
                                }
            System.IO.File.WriteAllText(path, rows.ToString());
        }

        // Installed quests with their localized texts (Quest.Goal is NonSerialized), for goal reconstruction.
        public static void DumpQuests(SPTESL.GameConfiguration config, string path)
        {
            System.Text.StringBuilder rows = new System.Text.StringBuilder("id\tname\ttype\tgiver\trank\tproduction\treward\ttitle\tgame_text\tdescription\n");
            foreach (SPTESL.Quest q in config.Quests)
            {
                if (q == null) continue;
                rows.Append(q.ResourceId.Id).Append('\t').Append(q.ResourceId.UniqueName).Append('\t').Append(q.QuestType).Append('\t').Append(q.QuestGiverType)
                    .Append('\t').Append(q.QuestRank).Append('\t').Append(q.Production).Append('\t').Append(q.RewardBundle)
                    .Append('\t').Append(Text(q.Ui.TitleText)).Append('\t').Append(Text(q.Ui.GameText)).Append('\t').Append(Text(q.Ui.Description)).Append('\n');
            }
            System.IO.File.WriteAllText(path, rows.ToString());
        }

        private static string Text(SPTESL.LocalizedStringKey key)
        {
            string raw = key.RawKey;
            string text = string.IsNullOrEmpty(raw) || LocalizationManager.Instance == null ? null : LocalizationManager.Instance.GetText(raw);
            return (text ?? raw ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
        }

        // Installed campaign graph, for reference (main thread, once).
        public static void DumpContent(string path)
        {
            System.Text.StringBuilder rows = new System.Text.StringBuilder("campaign\tact\tact_index\tchapter\tchapter_name\tchapter_index\tevents_to_complete\tevent\tscenarios\thidden\trequired_outcomes\trewards\tintro_cinematics\n");
            if (content != null)
                foreach (SPTESL.Campaign campaign in content)
                    for (int a = 0; a < campaign.Acts.Count; a++)
                        for (int c = 0; c < campaign.Acts[a].Chapters.Count; c++)
                        {
                            SPTESL.Chapter chapter = campaign.Acts[a].Chapters[c];
                            List<string> required = new List<string>();
                            foreach (SPTESL.UniqueResourceReference r in chapter.ChapterEventsToComplete) required.Add(r.resourceId.ToString());
                            string head = campaign.ResourceId.UniqueName + "\t" + campaign.Acts[a].ResourceId.Id + "\t" + a + "\t" + chapter.ResourceId.Id + "\t" + chapter.ResourceId.UniqueName
                                + "\t" + c + "\t" + string.Join(",", required.ToArray()) + "\t";
                            if (chapter.ChapterEvents.Count == 0) rows.Append(head).Append("-\t\t\t\t\t" + chapter.GatedIntroCinematics.Count + "\n");
                            foreach (SPTESL.ChapterEvent e in chapter.ChapterEvents)
                            {
                                List<string> scenarios = new List<string>();
                                foreach (SPTESL.GatedScenario g in e.GatedScenarios) scenarios.Add(g.Scenario.resourceId.ToString());
                                rows.Append(head).Append(e.ResourceId.Id).Append('\t').Append(string.Join(",", scenarios.ToArray())).Append('\t').Append(e.IsHiddenFromMap)
                                    .Append('\t').Append(e.RequiredOutcomes.Count).Append('\t').Append(e.RewardsBundleKey).Append('\t').Append(chapter.GatedIntroCinematics.Count)
                                    .Append(" choice1=").Append(e.IntroFirstChoiceRewardsBundleKey).Append(" choice2=").Append(e.IntroSecondChoiceRewardsBundleKey)
                                    .Append(" introDialogues=").Append(e.IntroModal == null ? 0 : e.IntroModal.DialogueDataEvents.Count)
                                    .Append(" endingDialogues=").Append(e.EndingModal == null ? 0 : e.EndingModal.DialogueDataEvents.Count).Append('\n');
                            }
                        }
            System.IO.File.WriteAllText(path, rows.ToString());
        }
        public static bool HasContent { get { return content != null; } }

        public static void Register(OfflineLocalServices services, OfflinePlayerState state)
        {
            services.Register("campaigns/list", delegate { return List(state); });
            services.Register("campaigns/checkCampaignProgress", delegate(string m, string p, string body) {
                Campaign.CheckCampaignProgressRequest request = JsonUtility.FromJson<Campaign.CheckCampaignProgressRequest>(body);
                state.Mutate(delegate(OfflinePlayerStateData d) { EnsureStarted(d); if (request != null) Advance(d, request.campaignId, request.isMastery); });
                return Ok(); });
            services.Register("campaigns/setChapterDialogStatus", delegate(string m, string p, string body) {
                Campaign.SetChapterDialogStatusRequest request = JsonUtility.FromJson<Campaign.SetChapterDialogStatusRequest>(body);
                List<Rewards.RewardDescription> waiting = new List<Rewards.RewardDescription>();
                if (request != null) state.Mutate(delegate(OfflinePlayerStateData d) {
                    // The chapter ending is where a story opens the client's reward screen (StoryState waits for these
                    // rewards): a story-choice title earned in the chapter (e.g. Kingslayer) is announced there.
                    if (request.modalType == Campaign.IDialogModalType.Ending && request.seen)
                        waiting = OfflineRewardsService.ChapterEndingRewards(d);
                    Campaign.IUserChapterData chapter = FindChapter(d, request.campaignId, request.actId, request.chapterId, request.isMastery);
                    if (chapter == null) return;
                    if (request.modalType == Campaign.IDialogModalType.Intro) chapter.hasIntroBeenShown = request.seen;
                    if (request.modalType == Campaign.IDialogModalType.Ending) chapter.hasEndingBeenShown = request.seen;
                    if (request.cinematicId != 0 && Array.IndexOf(chapter.chapterSeenCinematicTypeHashes, request.cinematicId) < 0)
                    {
                        List<int> seen = new List<int>(chapter.chapterSeenCinematicTypeHashes); seen.Add(request.cinematicId);
                        chapter.chapterSeenCinematicTypeHashes = seen.ToArray();
                    }
                    Advance(d, request.campaignId, request.isMastery); });
                Campaign.SetChapterDialogResult result = new Campaign.SetChapterDialogResult();
                result.resultCode = ResultCode.Ok; result.rewards = waiting;
                return JsonUtility.ToJson(result); });
            services.Register("campaigns/setChapterEventChoice", delegate(string m, string p, string body) {
                Campaign.SetChapterEventChoiceRequest request = JsonUtility.FromJson<Campaign.SetChapterEventChoiceRequest>(body);
                List<Rewards.RewardDescription> granted = new List<Rewards.RewardDescription>();
                if (request != null) state.Mutate(delegate(OfflinePlayerStateData d) {
                    Campaign.IUserChapterData chapter = FindChapter(d, request.campaignId, request.actId, request.chapterId, request.isMastery);
                    if (chapter == null) return;
                    foreach (Campaign.IUserChapterEventData e in chapter.chapterEventData)
                        if (e.chapterEventId == request.chapterEventId)
                        {
                            if (request.modalType == Campaign.IDialogModalType.Intro) e.introChoice = request.choiceType;
                            if (request.modalType == Campaign.IDialogModalType.Ending) e.endingChoice = request.choiceType;
                            // Reconstruction: a dialogue-only event (no scenario) completes once its choice is made.
                            SPTESL.ChapterEvent source = FindContentEvent(request.campaignId, e.chapterEventId);
                            if (source != null && source.GatedScenarios.Count == 0) e.isComplete = true;
                            // The chosen option's own card or gold (GatedStoryDialogueOption), once.
                            Rewards.RewardDescription reward = OfflineRewardsService.GrantChoice(d, source, request.modalType, request.choiceType, request.isMastery);
                            if (reward != null) granted.Add(reward);
                            reward = OfflineTitleFeats.StoryChoice(d, e.chapterEventId, e.isComplete, request.modalType, request.choiceType);
                            if (reward != null) granted.Add(reward);
                        }
                    Advance(d, request.campaignId, request.isMastery); });
                Campaign.SetChapterEventResult result = new Campaign.SetChapterEventResult();
                result.resultCode = ResultCode.Ok; result.rewards = granted;
                return JsonUtility.ToJson(result); });
        }

        private static string Ok() { return JsonUtility.ToJson(new HTTPUtils.BaseResult { resultCode = ResultCode.Ok }); }

        private static string List(OfflinePlayerState state)
        {
            OfflinePlayerStateData snapshot = state.Snapshot();
            if (content != null && content.Exists(delegate(SPTESL.Campaign c) {
                    return c != null && c.Production && c.Acts.Count > 0 && !snapshot.campaigns.Exists(delegate(Campaign.IUserCampaignData u) { return u.campaignId == c.ResourceId.Id; }); }))
                state.Mutate(EnsureStarted);
            snapshot = state.Snapshot();
            if (NeedsMasterReconciliation(snapshot)) state.Mutate(ReconcileMasterUnlocks);
            FillBlockedChoices(state);
            Campaign.ListCampaignsResponse response = new Campaign.ListCampaignsResponse();
            response.resultCode = ResultCode.Ok;
            response.campaignDatas = state.Snapshot().campaigns;
            return JsonUtility.ToJson(response);
        }

        // A new player owns The Forgotten Hero with its first act's first chapter unlocked.
        public static void EnsureStarted(OfflinePlayerStateData d)
        {
            if (content == null) return;
            // Offline, every installed campaign is owned (the original sold the later stories and
            // their acts). The Forgotten Hero stays linear from its first act; other stories and
            // puzzle sets own every act, each starting at its first chapter.
            foreach (SPTESL.Campaign source in content)
            {
                if (source == null || !source.Production || source.Acts.Count == 0) continue;
                if (d.campaigns.Exists(delegate(Campaign.IUserCampaignData c) { return c.campaignId == source.ResourceId.Id; })) continue;
                bool tfh = source.ResourceId.Id == ForgottenHeroCampaignId;
                if (!tfh && d.storiesForGold && !OfflineStories.CampaignIds.Contains(source.ResourceId.Id)) continue;   // "stories cost gold": bought act by act in the store (OfflineGoldStore)
                List<int> owned = new List<int>();
                List<Campaign.IUserActData> acts = new List<Campaign.IUserActData>();
                foreach (SPTESL.Act act in source.Acts)
                {
                    if (act.Chapters.Count == 0) continue;
                    owned.Add(act.ResourceId.Id);
                    if (!tfh || acts.Count == 0) acts.Add(NewAct(act, false));
                    if (tfh) break;
                }
                if (acts.Count == 0) continue;
                Campaign.IUserCampaignData user = new Campaign.IUserCampaignData();
                user.campaignId = source.ResourceId.Id; user.isActive = tfh;
                user.ownedActs = owned.ToArray(); user.actData = acts.ToArray();
                d.campaigns.Add(user);
            }
        }

        // Owns one act (store purchase or "stories free" again): the campaign entry is created if needed and the act starts
        // at its first chapter. Returns false if it was already owned.
        public static bool GrantAct(OfflinePlayerStateData d, SPTESL.Campaign source, SPTESL.Act act)
        {
            if (source == null || act == null || act.Chapters.Count == 0) return false;
            Campaign.IUserCampaignData user = d.campaigns.Find(delegate(Campaign.IUserCampaignData c) { return c.campaignId == source.ResourceId.Id; });
            if (user == null)
            {
                user = new Campaign.IUserCampaignData();
                user.campaignId = source.ResourceId.Id; user.isActive = false;
                user.ownedActs = new int[0]; user.actData = new Campaign.IUserActData[0];
                d.campaigns.Add(user);
            }
            List<int> owned = new List<int>(user.ownedActs ?? new int[0]);
            if (owned.Contains(act.ResourceId.Id)) return false;
            owned.Add(act.ResourceId.Id);
            user.ownedActs = owned.ToArray();
            List<Campaign.IUserActData> acts = new List<Campaign.IUserActData>(user.actData ?? new Campaign.IUserActData[0]);
            if (!acts.Exists(delegate(Campaign.IUserActData a) { return !a.isMastery && a.actId == act.ResourceId.Id; })) acts.Add(NewAct(act, false));
            user.actData = acts.ToArray();
            return true;
        }

        // Un-owns acts the player never started (ActStarted); a campaign left with no owned act and no saved act is removed.
        // Returns acts re-locked. A started act keeps all its data, unchanged (ENG-104).
        public static int RelockUnplayed(OfflinePlayerStateData d, SPTESL.Campaign source)
        {
            Campaign.IUserCampaignData user = d.campaigns.Find(delegate(Campaign.IUserCampaignData c) { return c.campaignId == source.ResourceId.Id; });
            if (user == null) return 0;
            List<int> owned = new List<int>(user.ownedActs ?? new int[0]);
            List<Campaign.IUserActData> acts = new List<Campaign.IUserActData>(user.actData ?? new Campaign.IUserActData[0]);
            int relocked = 0;
            foreach (int actId in owned.ToArray())
            {
                if (ActStarted(d, source, user, actId)) continue;
                owned.Remove(actId);
                acts.RemoveAll(delegate(Campaign.IUserActData a) { return a.actId == actId; });
                relocked++;
            }
            if (owned.Count == 0 && acts.Count == 0) d.campaigns.Remove(user);
            else if (relocked > 0) { user.ownedActs = owned.ToArray(); user.actData = acts.ToArray(); }
            return relocked;
        }

        // Whether an act has any sign of progress, in Normal or Master. Anything unclear counts, so that progress is never
        // deleted: only an act exactly as NewAct makes it (one Normal record with its untouched first chapter), with none of
        // its events in the reward and choice lists, was never started. A Master record always counts: the save can't tell
        // the player's Master progress from F10's Master unlock.
        private static bool ActStarted(OfflinePlayerStateData d, SPTESL.Campaign source, Campaign.IUserCampaignData user, int actId)
        {
            if (user.actData == null || user.lastPlayedActIndex != 0 || user.lastPlayedChapterIndex != 0 || user.lastPlayedChapterEventIndex != 0) return true;
            SPTESL.Act act = source.Acts.Find(delegate(SPTESL.Act x) { return x != null && x.ResourceId.Id == actId; });
            if (act == null || act.Chapters.Count == 0) return true;
            Campaign.IUserActData saved = null;
            foreach (Campaign.IUserActData a in user.actData)
            {
                if (a == null) return true;
                if (a.actId != actId) continue;
                if (a.isMastery || saved != null) return true;
                saved = a;
            }
            if (saved == null || saved.chapterData == null || saved.chapterData.Length != 1) return true;
            Campaign.IUserChapterData chapter = saved.chapterData[0];
            SPTESL.Chapter first = act.Chapters[0];
            if (chapter == null || chapter.chapterId != first.ResourceId.Id || chapter.isComplete || chapter.hasIntroBeenShown || chapter.hasEndingBeenShown
                || chapter.introChoice != Campaign.IUserCampaignChoice.None || chapter.endingChoice != Campaign.IUserCampaignChoice.None
                || chapter.chapterSeenCinematicTypeHashes == null || chapter.chapterSeenCinematicTypeHashes.Length > 0
                || chapter.chapterEventData == null || chapter.chapterEventData.Length != first.ChapterEvents.Count) return true;
            for (int i = 0; i < chapter.chapterEventData.Length; i++)
            {
                // the rows NewChapter saves: one for each event, in order
                Campaign.IUserChapterEventData e = chapter.chapterEventData[i];
                if (e == null || e.isComplete || e.introChoice != Campaign.IUserCampaignChoice.None || e.endingChoice != Campaign.IUserCampaignChoice.None
                    || e.chapterEventId != first.ChapterEvents[i].ResourceId.Id || e.chapterId != first.ResourceId.Id) return true;
            }
            foreach (SPTESL.Chapter c in act.Chapters)
                foreach (SPTESL.ChapterEvent e in c.ChapterEvents)
                {
                    int id = e.ResourceId.Id;
                    string key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    Predicate<string> named = delegate(string marker) { return marker != null && (marker == key || marker.StartsWith(key + ":", StringComparison.Ordinal)); };
                    if (d.grantedEvents.Contains(id) || d.grantedMasterEvents.Contains(id) || d.grantedChoices.Exists(named) || d.filledStoryChoices.Exists(named)) return true;
                }
            return false;
        }

        private static Campaign.IUserActData NewAct(SPTESL.Act act, bool mastery)
        {
            Campaign.IUserActData user = new Campaign.IUserActData();
            user.actId = act.ResourceId.Id; user.isMastery = mastery;
            user.chapterData = new Campaign.IUserChapterData[] { NewChapter(act.Chapters[0]) };
            return user;
        }

        private static Campaign.IUserChapterData NewChapter(SPTESL.Chapter chapter)
        {
            Campaign.IUserChapterData user = new Campaign.IUserChapterData();
            user.chapterId = chapter.ResourceId.Id;
            user.chapterSeenCinematicTypeHashes = new int[0];
            List<Campaign.IUserChapterEventData> events = new List<Campaign.IUserChapterEventData>();
            foreach (SPTESL.ChapterEvent e in chapter.ChapterEvents)
                if (!OfflineStories.IsModChapter(chapter.ResourceId.Id) || e.RequiredOutcomes.Count == 0)   // mod events with requirements are revealed later
                    events.Add(new Campaign.IUserChapterEventData { chapterEventId = e.ResourceId.Id, chapterId = chapter.ResourceId.Id });
            user.chapterEventData = events.ToArray();
            return user;
        }

        public static Campaign.IUserChapterData FindChapter(OfflinePlayerStateData d, int campaignId, int actId, int chapterId, bool mastery)
        {
            Campaign.IUserCampaignData campaign = d.campaigns.Find(delegate(Campaign.IUserCampaignData c) { return c.campaignId == campaignId; });
            if (campaign == null) return null;
            foreach (Campaign.IUserActData act in campaign.actData)
                if (act.actId == actId && act.isMastery == mastery)
                    foreach (Campaign.IUserChapterData chapter in act.chapterData)
                        if (chapter.chapterId == chapterId) return chapter;
            return null;
        }

        // Saves the dialogue choice behind a won battle ("Play as Laaneth." / "Play as Swims-At-Night."), which later dialogue
        // and battles ask for. The client sends it only with the match request (campaignData.introChoice), and dialogue with
        // no real choice sends First too. So the battle is picked again as the client picks it (GetScenarioIdToLaunch): the
        // first one whose requirements are met, with the sent choice as this event's own. It is saved only when that is the
        // battle that was played, and it asks for this event's choice. A saved choice never changes. True when one was saved.
        public static bool RecordBattleChoice(OfflinePlayerStateData d, int chapterEventId, int scenarioId, Campaign.IUserCampaignChoice sent, bool mastery)
        {
            SPTESL.ChapterEvent source = FindContentEvent(chapterEventId);
            if (source == null || scenarioId == 0 || sent < Campaign.IUserCampaignChoice.First || sent > Campaign.IUserCampaignChoice.Third
                || !source.GatedScenarios.Exists(delegate(SPTESL.GatedScenario g) { return AsksOwnChoice(g, chapterEventId); })) return false;
            bool recorded = false;
            foreach (Campaign.IUserCampaignData campaign in d.campaigns)
            {
                Campaign.IUserCampaignData user = campaign;
                foreach (Campaign.IUserActData act in campaign.actData)
                {
                    if (act.isMastery != mastery) continue;
                    foreach (Campaign.IUserChapterData chapter in act.chapterData)
                        foreach (Campaign.IUserChapterEventData e in chapter.chapterEventData)
                        {
                            if (e.chapterEventId != chapterEventId || e.introChoice != Campaign.IUserCampaignChoice.None) continue;
                            SPTESL.GatedScenario played = source.GatedScenarios.Find(delegate(SPTESL.GatedScenario g) {
                                return g.RequiredOutcomes.TrueForAll(delegate(SPTESL.ChapterEventOutcome o) {
                                    return IsOwnIntro(o, chapterEventId) ? o.ModalChoiceIndex == (int)sent - 1
                                        : OfflineStories.Fulfilled(new List<SPTESL.ChapterEventOutcome> { o }, mastery, user); }); });
                            int expected = played == null ? 0 : mastery && played.MasterScenario.resourceId != SPTESL.UniqueResourceId.GetInvalid().Id
                                ? played.MasterScenario.resourceId : played.Scenario.resourceId;
                            if (played == null || expected != scenarioId)
                            {
                                UnityEngine.Debug.LogWarning("OFFLINE CAMPAIGN: choice " + sent + " of event " + chapterEventId + " does not lead to the battle that was played ("
                                    + scenarioId + ", not " + expected + "); no choice saved.");
                                continue;
                            }
                            if (!AsksOwnChoice(played, chapterEventId)) continue;   // the player had no choice (no disguise to use)
                            e.introChoice = sent; recorded = true;
                        }
                }
            }
            return recorded;
        }

        private static bool AsksOwnChoice(SPTESL.GatedScenario battle, int chapterEventId)
        { return battle.RequiredOutcomes.Exists(delegate(SPTESL.ChapterEventOutcome o) { return IsOwnIntro(o, chapterEventId); }); }

        private static bool IsOwnIntro(SPTESL.ChapterEventOutcome outcome, int chapterEventId)
        { return outcome.ChapterEvent.resourceId == chapterEventId && outcome.ModalType == SPTESL.DialogueModalType.Intro; }

        // Older versions did not save a battle's choice, and a few later battles need one: with none saved, no battle of that
        // event can start, and the story stops there. Only then is the first option filled in (which one was played is not
        // known): the later event is open and not won, none of its battles can start, and one could if earlier finished
        // battles with no saved choice had their first option. The game's own stories only: a mod story can use its choices
        // to unlock events for good. Each filled-in choice is listed in filledStoryChoices. With fix false it only counts.
        public static int MissingBattleChoices(OfflinePlayerStateData d, bool fix)
        {
            if (content == null) return 0;
            int filled = 0;
            foreach (Campaign.IUserCampaignData campaign in d.campaigns)
            {
                Campaign.IUserCampaignData user = campaign;
                if (OfflineStories.CampaignIds.Contains(user.campaignId)) continue;
                List<Campaign.IUserChapterEventData> found = new List<Campaign.IUserChapterEventData>();
                foreach (Campaign.IUserActData act in user.actData)
                {
                    bool mastery = act.isMastery;
                    foreach (Campaign.IUserChapterData chapter in act.chapterData)
                        foreach (Campaign.IUserChapterEventData e in chapter.chapterEventData)
                        {
                            SPTESL.ChapterEvent later = e.isComplete ? null : FindContentEvent(user.campaignId, e.chapterEventId);
                            if (later == null || later.GatedScenarios.Count == 0) continue;
                            if (!OfflineStories.Fulfilled(later.RequiredOutcomes, mastery, user)
                                && (later.AltRequiredOutcomes.Count == 0 || !OfflineStories.Fulfilled(later.AltRequiredOutcomes, mastery, user))) continue;
                            List<Campaign.IUserChapterEventData> needed = null;
                            foreach (SPTESL.GatedScenario battle in later.GatedScenarios)
                            {
                                List<Campaign.IUserChapterEventData> missing = new List<Campaign.IUserChapterEventData>();
                                bool possible = true;
                                foreach (SPTESL.ChapterEventOutcome o in battle.RequiredOutcomes)
                                {
                                    // the event's own choice is made in its dialogue, before the battle
                                    if (IsOwnIntro(o, e.chapterEventId) || OfflineStories.Fulfilled(new List<SPTESL.ChapterEventOutcome> { o }, mastery, user)) continue;
                                    Campaign.IUserChapterEventData earlier = MissingChoice(user, mastery, o);
                                    if (earlier == null) { possible = false; break; }
                                    if (!missing.Contains(earlier)) missing.Add(earlier);
                                }
                                if (!possible) continue;
                                if (missing.Count == 0) { needed = null; break; }   // this battle can start: nothing is blocked
                                if (needed == null) needed = missing;
                            }
                            if (needed == null) continue;
                            foreach (Campaign.IUserChapterEventData earlier in needed)
                            {
                                if (found.Contains(earlier)) continue;
                                found.Add(earlier); filled++;
                                if (!fix) continue;
                                string key = FilledKey(earlier.chapterEventId, mastery);
                                earlier.introChoice = Campaign.IUserCampaignChoice.First;
                                if (!d.filledStoryChoices.Contains(key)) d.filledStoryChoices.Add(key);
                            }
                        }
                }
            }
            return filled;
        }

        public static string FilledKey(int chapterEventId, bool mastery) { return chapterEventId + (mastery ? ":master" : ""); }

        // The finished battle event whose missing choice this requirement asks for, if its first option would meet it.
        private static Campaign.IUserChapterEventData MissingChoice(Campaign.IUserCampaignData user, bool mastery, SPTESL.ChapterEventOutcome needed)
        {
            if (needed.ModalType != SPTESL.DialogueModalType.Intro || needed.ModalChoiceIndex != 0) return null;
            int id = needed.ChapterEvent.resourceId;
            SPTESL.ChapterEvent source = FindContentEvent(user.campaignId, id);
            if (source == null || !source.GatedScenarios.Exists(delegate(SPTESL.GatedScenario g) { return AsksOwnChoice(g, id); })) return null;
            foreach (Campaign.IUserActData act in user.actData)
                if (act.isMastery == mastery && act.actId == needed.Act.resourceId)
                    foreach (Campaign.IUserChapterData chapter in act.chapterData)
                        if (chapter.chapterId == needed.Chapter.resourceId)
                            foreach (Campaign.IUserChapterEventData e in chapter.chapterEventData)
                                if (e.chapterEventId == id) return e.isComplete && e.introChoice == Campaign.IUserCampaignChoice.None ? e : null;
            return null;
        }

        // Fills in what MissingBattleChoices finds, after a checked backup of the profile. The choice and its marker are saved
        // together; if any step fails, nothing changes, it is logged, and the story list still opens.
        private static void FillBlockedChoices(OfflinePlayerState state)
        {
            try
            {
                if (MissingBattleChoices(state.Snapshot(), false) == 0) return;
                int filled = 0;
                string backup = state.BackUpAndMutate("before-story-choice", delegate(OfflinePlayerStateData d) { filled = MissingBattleChoices(d, true); });
                UnityEngine.Debug.Log("OFFLINE CAMPAIGN: filled in " + filled + " missing story choice(s) that stopped a later battle. Profile backup: " + backup);
            }
            catch (Exception e) { UnityEngine.Debug.LogError("OFFLINE CAMPAIGN: missing story choices were NOT filled in; the profile is unchanged: " + e); }
        }

        // Mark a won chapter event complete (called by the match-result path).
        public static bool CompleteEvent(OfflinePlayerStateData d, int chapterEventId, bool mastery)
        {
            foreach (Campaign.IUserCampaignData campaign in d.campaigns)
                foreach (Campaign.IUserActData act in campaign.actData)
                {
                    if (act.isMastery != mastery) continue;
                    foreach (Campaign.IUserChapterData chapter in act.chapterData)
                        foreach (Campaign.IUserChapterEventData e in chapter.chapterEventData)
                            if (e.chapterEventId == chapterEventId) { e.isComplete = true; Advance(d, campaign.campaignId, act.isMastery); return true; }
                }
            return false;
        }

        // Diagnostics (ENG-1): completes every event of the target's campaign that comes before it in content order (acts,
        // chapters, events), the first choice taken where a dialogue offers one, so the story map plays the target next.
        // Master jumps complete the Normal tree first. Returns a short report.
        public static string JumpBefore(OfflinePlayerStateData d, int chapterEventId, bool mastery)
        {
            if (content == null) return "no campaign content";
            foreach (SPTESL.Campaign source in content)
            {
                bool found = false;
                foreach (SPTESL.Act a in source.Acts) foreach (SPTESL.Chapter c in a.Chapters) foreach (SPTESL.ChapterEvent e in c.ChapterEvents)
                    if (e.ResourceId.Id == chapterEventId) found = true;
                if (!found) continue;
                foreach (SPTESL.Act a in source.Acts) GrantAct(d, source, a);
                int done = 0;
                if (mastery) done += CompleteUntil(d, source, 0, false);
                done += CompleteUntil(d, source, chapterEventId, mastery);
                Campaign.IUserCampaignData user = d.campaigns.Find(delegate(Campaign.IUserCampaignData x) { return x.campaignId == source.ResourceId.Id; });
                foreach (Campaign.IUserCampaignData other in d.campaigns) other.isActive = other == user;
                return source.ResourceId.UniqueName + ": " + done + " events completed";
            }
            return "event not found";
        }

        // Completes events in content order until stopAt (0 = the whole tree); returns how many were completed.
        private static int CompleteUntil(OfflinePlayerStateData d, SPTESL.Campaign source, int stopAt, bool mastery)
        {
            int done = 0;
            foreach (SPTESL.Act a in source.Acts)
                foreach (SPTESL.Chapter c in a.Chapters)
                {
                    foreach (SPTESL.ChapterEvent e in c.ChapterEvents)
                    {
                        if (e.ResourceId.Id == stopAt) return done;
                        Campaign.IUserChapterData chapter = FindChapter(d, source.ResourceId.Id, a.ResourceId.Id, c.ResourceId.Id, mastery);
                        Campaign.IUserChapterEventData ue = chapter == null ? null : Array.Find(chapter.chapterEventData, delegate(Campaign.IUserChapterEventData x) { return x.chapterEventId == e.ResourceId.Id; });
                        if (ue == null || ue.isComplete) continue;
                        if (ue.introChoice == Campaign.IUserCampaignChoice.None) ue.introChoice = Campaign.IUserCampaignChoice.First;
                        if (ue.endingChoice == Campaign.IUserCampaignChoice.None) ue.endingChoice = Campaign.IUserCampaignChoice.First;
                        chapter.hasIntroBeenShown = true;
                        if (CompleteEvent(d, e.ResourceId.Id, mastery)) done++;
                    }
                    Campaign.IUserChapterData whole = FindChapter(d, source.ResourceId.Id, a.ResourceId.Id, c.ResourceId.Id, mastery);
                    if (whole != null) { whole.hasIntroBeenShown = true; whole.hasEndingBeenShown = true; }
                }
            return done;
        }

        // Completion and unlocking, in content order, until stable.
        public static void Advance(OfflinePlayerStateData d, int campaignId, bool mastery)
        {
            if (content == null) return;
            SPTESL.Campaign source = content.Find(delegate(SPTESL.Campaign c) { return c.ResourceId.Id == campaignId; });
            Campaign.IUserCampaignData user = d.campaigns.Find(delegate(Campaign.IUserCampaignData c) { return c.campaignId == campaignId; });
            // Mod stories: reveal events whose requirements are met, then complete/unlock, until stable.
            for (int pass = 0; pass < 8; pass++)
            {
                OfflineStories.RevealEvents(source, user, mastery);
                AdvanceChapters(d, campaignId, mastery);
                if (OfflineStories.RevealEvents(source, user, mastery) == 0) break;
            }
            if (source != null && user != null) OfflineCosmetics.AfterCampaignProgress(d, source, user);
        }

        private static void AdvanceChapters(OfflinePlayerStateData d, int campaignId, bool mastery)
        {
            if (content == null) return;
            SPTESL.Campaign source = content.Find(delegate(SPTESL.Campaign c) { return c.ResourceId.Id == campaignId; });
            Campaign.IUserCampaignData user = d.campaigns.Find(delegate(Campaign.IUserCampaignData c) { return c.campaignId == campaignId; });
            if (source == null || user == null) return;
            for (int a = 0; a < source.Acts.Count; a++)
            {
                Campaign.IUserActData userAct = Array.Find(user.actData, delegate(Campaign.IUserActData x) { return x.actId == source.Acts[a].ResourceId.Id && x.isMastery == mastery; });
                if (userAct == null) return;
                for (int c = 0; c < source.Acts[a].Chapters.Count; c++)
                {
                    SPTESL.Chapter chapter = source.Acts[a].Chapters[c];
                    Campaign.IUserChapterData userChapter = Array.Find(userAct.chapterData, delegate(Campaign.IUserChapterData x) { return x.chapterId == chapter.ResourceId.Id; });
                    if (userChapter == null) return;
                    if (!IsComplete(chapter, userChapter)) return;
                    userChapter.isComplete = true;
                    if (c + 1 < source.Acts[a].Chapters.Count)
                    {
                        SPTESL.Chapter next = source.Acts[a].Chapters[c + 1];
                        if (!Array.Exists(userAct.chapterData, delegate(Campaign.IUserChapterData x) { return x.chapterId == next.ResourceId.Id; }))
                        {
                            List<Campaign.IUserChapterData> chapters = new List<Campaign.IUserChapterData>(userAct.chapterData);
                            chapters.Add(NewChapter(next));
                            userAct.chapterData = chapters.ToArray();
                        }
                    }
                    else if (a + 1 < source.Acts.Count && source.Acts[a + 1].Chapters.Count > 0
                        && !Array.Exists(user.actData, delegate(Campaign.IUserActData x) { return x.actId == source.Acts[a + 1].ResourceId.Id && x.isMastery == mastery; }))
                    {
                        List<Campaign.IUserActData> acts = new List<Campaign.IUserActData>(user.actData);
                        acts.Add(NewAct(source.Acts[a + 1], mastery));
                        user.actData = acts.ToArray();
                        List<int> owned = new List<int>(user.ownedActs);
                        if (!owned.Contains(source.Acts[a + 1].ResourceId.Id)) owned.Add(source.Acts[a + 1].ResourceId.Id);
                        user.ownedActs = owned.ToArray();
                    }
                }
            }
            // Master stories have their own progress tree and installed MasterScenario references.
            // Start that tree only after every Normal chapter in this campaign is complete.
            if (!mastery && source.Acts.Count > 0 && source.Acts[0].Chapters.Count > 0 && HasMasterScenarios(source)
                && !Array.Exists(user.actData, delegate(Campaign.IUserActData x) { return x.actId == source.Acts[0].ResourceId.Id && x.isMastery; }))
            {
                List<Campaign.IUserActData> acts = new List<Campaign.IUserActData>(user.actData);
                acts.Add(NewAct(source.Acts[0], true)); user.actData = acts.ToArray();
            }
        }

        private static bool HasMasterScenarios(SPTESL.Campaign campaign)
        {
            foreach (SPTESL.Act act in campaign.Acts) foreach (SPTESL.Chapter chapter in act.Chapters)
                foreach (SPTESL.ChapterEvent e in chapter.ChapterEvents) foreach (SPTESL.GatedScenario g in e.GatedScenarios)
                    if (g.MasterScenario != null && g.MasterScenario.resourceId != 0 && g.MasterScenario.resourceId != SPTESL.UniqueResourceId.GetInvalid().Id)
                        return true;
            return false;
        }

        // Existing profiles may have completed Normal before Master progress was implemented.
        private static bool NeedsMasterReconciliation(OfflinePlayerStateData d)
        {
            if (content == null) return false;
            foreach (SPTESL.Campaign source in content)
            {
                if (source == null) continue;
                Campaign.IUserCampaignData user = d.campaigns.Find(delegate(Campaign.IUserCampaignData x) { return x.campaignId == source.ResourceId.Id; });
                if (ShouldStartMaster(source, user)) return true;
            }
            return false;
        }
        private static bool ShouldStartMaster(SPTESL.Campaign source, Campaign.IUserCampaignData user)
        {
            if (user == null || source.Acts.Count == 0 || source.Acts[0].Chapters.Count == 0 || !HasMasterScenarios(source)
                || Array.Exists(user.actData, delegate(Campaign.IUserActData x) { return x.isMastery && x.actId == source.Acts[0].ResourceId.Id; })) return false;
            foreach (SPTESL.Act act in source.Acts)
            {
                Campaign.IUserActData owned = Array.Find(user.actData, delegate(Campaign.IUserActData x) { return !x.isMastery && x.actId == act.ResourceId.Id; });
                if (owned == null) return false;
                foreach (SPTESL.Chapter chapter in act.Chapters)
                {
                    Campaign.IUserChapterData saved = Array.Find(owned.chapterData, delegate(Campaign.IUserChapterData x) { return x.chapterId == chapter.ResourceId.Id; });
                    if (saved == null || !IsComplete(chapter, saved)) return false;
                }
            }
            return true;
        }
        // F10 cheat: start Master progress in every installed story that has Master battles, without finishing Normal first
        // (the client shows the Master tab once its first act has a chapter). Returns how many stories.
        public static int UnlockMaster(OfflinePlayerStateData d)
        {
            if (content == null) return 0;
            int unlocked = 0;
            foreach (SPTESL.Campaign source in content)
            {
                if (source == null || source.Acts.Count == 0 || source.Acts[0].Chapters.Count == 0 || !HasMasterScenarios(source)) continue;
                Campaign.IUserCampaignData user = d.campaigns.Find(delegate(Campaign.IUserCampaignData x) { return x.campaignId == source.ResourceId.Id; });
                if (user == null || Array.Exists(user.actData, delegate(Campaign.IUserActData x) { return x.isMastery && x.actId == source.Acts[0].ResourceId.Id; })) continue;
                List<Campaign.IUserActData> acts = new List<Campaign.IUserActData>(user.actData);
                acts.Add(NewAct(source.Acts[0], true)); user.actData = acts.ToArray();
                unlocked++;
            }
            return unlocked;
        }

        public static void ReconcileMasterUnlocks(OfflinePlayerStateData d)
        {
            if (content == null) return;
            foreach (SPTESL.Campaign campaign in content) if (campaign != null)
            {
                Campaign.IUserCampaignData user = d.campaigns.Find(delegate(Campaign.IUserCampaignData x) { return x.campaignId == campaign.ResourceId.Id; });
                if (ShouldStartMaster(campaign, user)) Advance(d, campaign.ResourceId.Id, false);
            }
        }

        // The installed campaign (UniqueName: TFH, DBH, CWC, IOM, Puzzles, or a mod story's) holding a chapter event, or null.
        public static string CampaignNameOf(int eventId)
        {
            List<SPTESL.Campaign> campaigns = content;
            if (campaigns == null) return null;
            foreach (SPTESL.Campaign campaign in campaigns)
                if (FindContentEvent(campaign.ResourceId.Id, eventId) != null) return campaign.ResourceId.UniqueName;
            return null;
        }

        public static SPTESL.ChapterEvent FindContentEvent(int eventId)
        {
            List<SPTESL.Campaign> campaigns = content;
            if (campaigns == null) return null;
            foreach (SPTESL.Campaign campaign in campaigns)
            {
                SPTESL.ChapterEvent found = FindContentEvent(campaign.ResourceId.Id, eventId);
                if (found != null) return found;
            }
            return null;
        }

        public static SPTESL.ChapterEvent FindContentEvent(int campaignId, int eventId)
        {
            List<SPTESL.Campaign> campaigns = content;
            if (campaigns == null) return null;
            foreach (SPTESL.Campaign campaign in campaigns)
                if (campaign.ResourceId.Id == campaignId)
                    foreach (SPTESL.Act act in campaign.Acts)
                        foreach (SPTESL.Chapter chapter in act.Chapters)
                            foreach (SPTESL.ChapterEvent e in chapter.ChapterEvents)
                                if (e.ResourceId.Id == eventId) return e;
            return null;
        }

        private static bool IsComplete(SPTESL.Chapter chapter, Campaign.IUserChapterData user)
        {
            // Reconstruction: event-less chapters (prologue, epilogue) are story cinematics,
            // complete once their intro has been shown.
            if (chapter.ChapterEvents.Count == 0) return user.hasIntroBeenShown;
            if (chapter.ChapterEventsToComplete.Count == 0) return false;
            foreach (SPTESL.UniqueResourceReference required in chapter.ChapterEventsToComplete)
            {
                Campaign.IUserChapterEventData e = Array.Find(user.chapterEventData, delegate(Campaign.IUserChapterEventData x) { return x.chapterEventId == required.resourceId; });
                if (e == null || !e.isComplete) return false;
            }
            return true;
        }
    }
}
