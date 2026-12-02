using System;
using System.Collections.Generic;
using SparkleServices;
using UnityEngine;
using UserAct = SparkleServices.Campaign.IUserActData;
using UserCampaign = SparkleServices.Campaign.IUserCampaignData;
using UserChapter = SparkleServices.Campaign.IUserChapterData;
using UserChoice = SparkleServices.Campaign.IUserCampaignChoice;
using UserEvent = SparkleServices.Campaign.IUserChapterEventData;

namespace OfflineEngine
{
    // ENG-104: turning on "stories cost gold" must never delete an act the player has started. Made-up stories and saves only: nothing
    // here reads the installed stories or a real save, so a console program can run these tests without the game too.
    // Story 1000 has three acts (1100, 1200, 1300), each with two chapters of three events: chapters 1110, 1120..., events 1111, 1112...
    public static class StoryRelockTests
    {
        private const int Story = 1000;

        public static void Run(Action<string, Action> test)
        {
            Change[] progress = {
                new Change("1 an event is finished", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterEventData[1].isComplete = true; }),
                new Change("2 an event's intro choice", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterEventData[2].introChoice = UserChoice.Second; }),
                new Change("3 an event's ending choice", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterEventData[0].endingChoice = UserChoice.First; }),
                new Change("4 a chapter's intro choice", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].introChoice = UserChoice.First; }),
                new Change("4 a chapter's ending choice", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].endingChoice = UserChoice.Third; }),
                new Change("5 a chapter's intro was seen", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].hasIntroBeenShown = true; }),
                new Change("5 a chapter's ending was seen", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].hasEndingBeenShown = true; }),
                new Change("5 a cutscene was seen", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterSeenCinematicTypeHashes = new int[] { 77 }; }),
                new Change("6 a Master event is finished", delegate(OfflinePlayerStateData d, UserAct a) {
                    UserAct master = Act(1100, true, 1); master.chapterData[0].chapterEventData[0].isComplete = true; Add(d, master); }),
                new Change("7 an untouched Master record", delegate(OfflinePlayerStateData d, UserAct a) { Add(d, Act(1100, true, 1)); }),
                new Change("8 a Normal reward marker", delegate(OfflinePlayerStateData d, UserAct a) { d.grantedEvents.Add(1112); }),
                new Change("8 a Master reward marker", delegate(OfflinePlayerStateData d, UserAct a) { d.grantedMasterEvents.Add(1123); }),
                new Change("8 a Normal choice marker", delegate(OfflinePlayerStateData d, UserAct a) { d.grantedChoices.Add("1111:Intro"); }),
                new Change("8 a Master choice marker", delegate(OfflinePlayerStateData d, UserAct a) { d.grantedChoices.Add("1121:Ending:master"); }),
                new Change("8 a Normal filled-in choice", delegate(OfflinePlayerStateData d, UserAct a) { d.filledStoryChoices.Add("1113"); }),
                new Change("8 a Master filled-in choice", delegate(OfflinePlayerStateData d, UserAct a) { d.filledStoryChoices.Add("1122:master"); }),
                new Change("9 a chapter is finished", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].isComplete = true; }),
                new Change("10 a second chapter is open", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData = new UserChapter[] { a.chapterData[0], Chapter(1120) }; }),
                // 11: anything unclear is kept, and never stops with an error
                new Change("11 no act records", delegate(OfflinePlayerStateData d, UserAct a) { User(d).actData = null; }),
                new Change("11 an empty list of act records", delegate(OfflinePlayerStateData d, UserAct a) { User(d).actData = new UserAct[0]; }),
                new Change("11 a missing act record", delegate(OfflinePlayerStateData d, UserAct a) { User(d).actData = new UserAct[] { a, null }; }),
                new Change("11 no chapter list", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData = null; }),
                new Change("11 an empty chapter list", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData = new UserChapter[0]; }),
                new Change("11 a missing chapter", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData = new UserChapter[] { null }; }),
                new Change("11 no event list", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterEventData = null; }),
                new Change("11 an empty event list", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterEventData = new UserEvent[0]; }),
                new Change("11 a missing event", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterEventData[2] = null; }),
                new Change("11 no cutscene list", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterSeenCinematicTypeHashes = null; }),
                new Change("11 an unknown chapter", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterId = 9999; }),
                new Change("11 an unknown event", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterEventData[0].chapterEventId = 9999; }),
                new Change("11 two Normal records", delegate(OfflinePlayerStateData d, UserAct a) { Add(d, Act(1100, false, 1)); }),
                new Change("11 an act the game's data doesn't have", delegate(OfflinePlayerStateData d, UserAct a) { a.actId = 9999; User(d).ownedActs = new int[] { 9999 }; }),
                new Change("11 a last played act", delegate(OfflinePlayerStateData d, UserAct a) { User(d).lastPlayedActIndex = 1; }),
                new Change("11 a last played chapter", delegate(OfflinePlayerStateData d, UserAct a) { User(d).lastPlayedChapterIndex = 1; }),
                new Change("11 a last played event", delegate(OfflinePlayerStateData d, UserAct a) { User(d).lastPlayedChapterEventIndex = 1; }),
                // 21 to 24: the saved rows don't match the first chapter's events exactly, though each one is for one of its events
                new Change("21 an event row is left out", delegate(OfflinePlayerStateData d, UserAct a) { Rows(a, 0, 1); }),
                new Change("22 an event row is there twice", delegate(OfflinePlayerStateData d, UserAct a) { Rows(a, 0, 1, 2, 2); }),
                new Change("23 the event rows are out of order", delegate(OfflinePlayerStateData d, UserAct a) { Rows(a, 2, 1, 0); }),
                new Change("24 an event row has the wrong chapter", delegate(OfflinePlayerStateData d, UserAct a) { a.chapterData[0].chapterEventData[1].chapterId = 1120; })
            };
            foreach (Change each in progress)
            {
                Change change = each;
                test("story-relock-keeps-" + change.Name.Replace(' ', '-'), delegate {
                    OfflinePlayerStateData d = Save(1100);
                    change.Apply(d, User(d).actData[0]);
                    string before = Text(d);
                    int count = OfflineCampaignService.RelockUnplayed(d, Content());
                    Require(count == 0, "relocked " + count + " acts");
                    Require(Text(d) == before, "the save changed");
                });
            }
            test("story-relock-12-only-the-never-played-act-of-three", delegate {
                OfflinePlayerStateData d = Save(1100, 1200, 1300);
                User(d).actData[0].chapterData[0].chapterEventData[0].isComplete = true;
                User(d).actData[2].chapterData[0].chapterEventData[2].introChoice = UserChoice.First;
                string first = Text(User(d).actData[0]), last = Text(User(d).actData[2]), rest = Rest(d);
                Require(OfflineCampaignService.RelockUnplayed(d, Content()) == 1, "the count isn't 1");
                UserCampaign user = User(d);
                Require(user.ownedActs.Length == 2 && user.ownedActs[0] == 1100 && user.ownedActs[1] == 1300, "the wrong acts are owned");
                Require(user.actData.Length == 2 && Text(user.actData[0]) == first && Text(user.actData[1]) == last, "a played act changed");
                Require(Rest(d) == rest, "something else changed");
            });
            test("story-relock-13-a-never-played-story-goes", delegate {
                OfflinePlayerStateData d = Save(1100);
                string rest = Rest(d);
                Require(OfflineCampaignService.RelockUnplayed(d, Content()) == 1, "the count isn't 1");
                Require(User(d) == null, "the story entry is still there");
                Require(Rest(d) == rest, "something else changed");
            });
            test("story-relock-14-data-with-no-owned-act-stays", delegate {
                OfflinePlayerStateData d = Save(1100);
                User(d).ownedActs = new int[0];
                string before = Text(d);
                Require(OfflineCampaignService.RelockUnplayed(d, Content()) == 0, "the count isn't 0");
                Require(Text(d) == before, "the save changed");
            });
            test("story-relock-15-other-stories-and-similar-numbers-dont-count", delegate {
                OfflinePlayerStateData d = Save(1100);
                d.grantedEvents.Add(5111); d.grantedMasterEvents.Add(1211);
                d.grantedChoices.Add("11112:Intro"); d.grantedChoices.Add("111:Intro"); d.grantedChoices.Add("mod-deck:1111"); d.grantedChoices.Add("");
                d.filledStoryChoices.Add("11131"); d.filledStoryChoices.Add("5113:master");
                string rest = Rest(d);
                Require(OfflineCampaignService.RelockUnplayed(d, Content()) == 1 && User(d) == null, "the act wasn't relocked");
                Require(Rest(d) == rest, "something else changed");
            });
            test("story-relock-16-forgotten-hero-and-mod-stories-are-left-alone", delegate {
                const int mod = 2000000;
                WithContent(new SPTESL.Campaign[] { Content(), Content(OfflineCampaignService.ForgottenHeroCampaignId), Content(mod) }, delegate {
                    bool added = OfflineStories.CampaignIds.Add(mod);
                    try
                    {
                        OfflinePlayerStateData d = Save(1100);
                        foreach (int id in new int[] { OfflineCampaignService.ForgottenHeroCampaignId, mod })
                        {
                            UserCampaign other = Entry(1100); other.campaignId = id; d.campaigns.Add(other);
                        }
                        string hero = Text(d.campaigns[1]), modStory = Text(d.campaigns[2]);
                        Require(OfflineGoldStore.SetStoriesForGold(d, true) == 1 && d.storiesForGold, "the count or the option is wrong");
                        Require(User(d) == null && d.campaigns.Count == 2, "the original story wasn't relocked");
                        Require(Text(d.campaigns[0]) == hero && Text(d.campaigns[1]) == modStory, "another story changed");
                    }
                    finally { if (added) OfflineStories.CampaignIds.Remove(mod); }
                });
            });
            test("story-relock-17-on-and-off-twice", delegate {
                WithContent(new SPTESL.Campaign[] { Content() }, delegate {
                    OfflinePlayerStateData d = Save(1100, 1200, 1300);
                    // act 1100 is played, and acts 1200 and 1300 were never played
                    User(d).actData[0].chapterData[0].chapterEventData[1].isComplete = true;
                    d.grantedEvents.Add(1112); d.grantedChoices.Add("1113:Intro"); d.gold = 321;
                    string played = Text(User(d).actData[0]), rest = Rest(d);
                    for (int round = 1; round <= 2; round++)
                    {
                        Require(OfflineGoldStore.SetStoriesForGold(d, true) == 2, "round " + round + ": on relocked the wrong number");
                        Require(User(d) != null && User(d).actData.Length == 1 && Text(User(d).actData[0]) == played && User(d).ownedActs.Length == 1,
                            "round " + round + ": the played act changed when the option was turned on");
                        Require(OfflineGoldStore.SetStoriesForGold(d, false) == 2, "round " + round + ": off gave back the wrong number");
                        Require(User(d).actData.Length == 3 && Text(User(d).actData[0]) == played, "round " + round + ": the played act changed when it was turned off");
                        Require(User(d).actData[1].chapterData.Length == 1 && User(d).actData[1].chapterData[0].chapterId == 1210
                            && User(d).actData[2].chapterData[0].chapterId == 1310 && User(d).ownedActs.Length == 3, "round " + round + ": an act didn't start again");
                        Require(Rest(d) == rest, "round " + round + ": something else changed");
                    }
                });
            });
            test("story-relock-18-no-entry-or-nothing-owned", delegate {
                OfflinePlayerStateData d = Save(1100);
                d.campaigns.Clear();
                string rest = Rest(d);
                Require(OfflineCampaignService.RelockUnplayed(d, Content()) == 0, "no entry: the count isn't 0");
                d.campaigns.Add(new UserCampaign { campaignId = Story, ownedActs = new int[0], actData = new UserAct[0] });
                Require(OfflineCampaignService.RelockUnplayed(d, Content()) == 0 && User(d) == null, "an entry with nothing owned or saved stayed");
                Require(Rest(d) == rest, "something else changed");
            });
            test("story-relock-20-a-never-played-prologue-with-no-events-goes", delegate {
                OfflinePlayerStateData d = Save(1100);
                User(d).actData[0].chapterData[0].chapterEventData = new UserEvent[0];
                string rest = Rest(d);
                Require(OfflineCampaignService.RelockUnplayed(d, Prologue()) == 1 && User(d) == null, "the act wasn't relocked");
                Require(Rest(d) == rest, "something else changed");
            });
            test("story-relock-20b-a-prologue-whose-intro-was-seen-stays", delegate {
                OfflinePlayerStateData d = Save(1100);
                User(d).actData[0].chapterData[0].chapterEventData = new UserEvent[0];
                User(d).actData[0].chapterData[0].hasIntroBeenShown = true;
                string before = Text(d);
                Require(OfflineCampaignService.RelockUnplayed(d, Prologue()) == 0 && Text(d) == before, "the save changed");
            });
        }

        private sealed class Change
        {
            public readonly string Name; public readonly Action<OfflinePlayerStateData, UserAct> Apply;
            public Change(string name, Action<OfflinePlayerStateData, UserAct> apply) { Name = name; Apply = apply; }
        }

        // Makes the first chapter's saved rows these ones of its three, each its own untouched copy.
        private static void Rows(UserAct act, params int[] rows)
        {
            UserEvent[] saved = new UserEvent[rows.Length];
            for (int i = 0; i < rows.Length; i++) saved[i] = new UserEvent { chapterEventId = act.chapterData[0].chapterId + 1 + rows[i], chapterId = act.chapterData[0].chapterId };
            act.chapterData[0].chapterEventData = saved;
        }

        private static void WithContent(SPTESL.Campaign[] stories, Action action)
        {
            List<SPTESL.Campaign> saved = OfflineCampaignService.Content;
            OfflineCampaignService.PublishContent(new List<SPTESL.Campaign>(stories));
            try { action(); } finally { OfflineCampaignService.PublishContent(saved); }
        }

        private static SPTESL.UniqueResourceId Id(int id) { return new SPTESL.UniqueResourceId { Id = id, UniqueName = "TEST_" + id }; }

        private static SPTESL.Campaign Content() { return Content(Story); }
        private static SPTESL.Campaign Prologue()
        {
            SPTESL.Campaign story = Content();
            story.Acts[0].Chapters[0].ChapterEvents.Clear();
            return story;
        }
        private static SPTESL.Campaign Content(int storyId)
        {
            SPTESL.Campaign story = new SPTESL.Campaign { ResourceId = Id(storyId), Production = true, Acts = new List<SPTESL.Act>() };
            for (int a = 1100; a <= 1300; a += 100)
            {
                SPTESL.Act act = new SPTESL.Act { ResourceId = Id(a), Chapters = new List<SPTESL.Chapter>() };
                for (int c = a + 10; c <= a + 20; c += 10)
                {
                    SPTESL.Chapter chapter = new SPTESL.Chapter { ResourceId = Id(c), ChapterEvents = new List<SPTESL.ChapterEvent>() };
                    for (int e = c + 1; e <= c + 3; e++) chapter.ChapterEvents.Add(new SPTESL.ChapterEvent { ResourceId = Id(e) });
                    act.Chapters.Add(chapter);
                }
                story.Acts.Add(act);
            }
            return story;
        }

        private static UserChapter Chapter(int id)
        {
            UserChapter chapter = new UserChapter { chapterId = id, chapterSeenCinematicTypeHashes = new int[0], chapterEventData = new UserEvent[3] };
            for (int i = 0; i < 3; i++) chapter.chapterEventData[i] = new UserEvent { chapterEventId = id + 1 + i, chapterId = id };
            return chapter;
        }

        private static UserAct Act(int id, bool mastery, int chapters)
        {
            UserAct act = new UserAct { actId = id, isMastery = mastery, chapterData = new UserChapter[chapters] };
            for (int i = 0; i < chapters; i++) act.chapterData[i] = Chapter(id + 10 * (i + 1));
            return act;
        }

        private static UserCampaign Entry(params int[] acts)
        {
            UserCampaign user = new UserCampaign { campaignId = Story, ownedActs = acts, actData = new UserAct[acts.Length] };
            for (int i = 0; i < acts.Length; i++) user.actData[i] = Act(acts[i], false, 1);
            return user;
        }

        private static OfflinePlayerStateData Save(params int[] acts)
        {
            OfflinePlayerStateData d = new OfflinePlayerStateData { gold = 500, level = 7, nextRewardId = 12 };
            d.grantedEvents.Add(5555); d.grantedChoices.Add("5556:Intro"); d.ownedTitles.Add("title_test");
            d.campaigns.Add(Entry((int[])acts.Clone()));
            return d;
        }

        private static UserCampaign User(OfflinePlayerStateData d) { return d.campaigns.Find(delegate(UserCampaign c) { return c.campaignId == Story; }); }

        private static void Add(OfflinePlayerStateData d, UserAct act)
        {
            List<UserAct> acts = new List<UserAct>(User(d).actData); acts.Add(act); User(d).actData = acts.ToArray();
        }

        // Everything in the save except this story's own entry and the "stories cost gold" option itself.
        private static string Rest(OfflinePlayerStateData d)
        {
            List<UserCampaign> campaigns = d.campaigns; bool option = d.storiesForGold;
            d.campaigns = campaigns.FindAll(delegate(UserCampaign c) { return c.campaignId != Story; });
            d.storiesForGold = false;
            try { return Text(d); } finally { d.campaigns = campaigns; d.storiesForGold = option; }
        }

        // Every public field, however deep. (JsonUtility hides the difference between a missing list and an empty one, and needs the game.)
        private static string Text(object value)
        {
            if (value == null) return "null";
            Type type = value.GetType();
            if (value is string) return "\"" + value + "\"";
            if (type.IsPrimitive || type.IsEnum) return value.ToString();
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            System.Collections.IEnumerable list = value as System.Collections.IEnumerable;
            if (list != null)
            {
                text.Append('[');
                foreach (object item in list) text.Append(Text(item)).Append(',');
                return text.Append(']').ToString();
            }
            text.Append('{');
            foreach (System.Reflection.FieldInfo field in type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                text.Append(field.Name).Append('=').Append(Text(field.GetValue(value))).Append(';');
            return text.Append('}').ToString();
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
