using System;
using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-86: no Solo Arena boss scenario has an AI opponent of its own, so a boss match must take its Arena deck's name and avatar,
    // as every other Arena match does. Outside Arena, a missing opponent is still an error. Real match starts are checked in hidden runs.
    public static class ArenaBossTests
    {
        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("eng86-every-arena-boss-uses-its-arena-deck-s-opponent", delegate {
                int bosses = 0;
                foreach (UniqueResourceReference boss in config.SoloArenaData.BossScenarios)
                {
                    Scenario s = config.Scenarios.Find(delegate(Scenario x) { return x.ResourceId.Id == boss.resourceId; });
                    Require(s != null, "Boss scenario " + boss.resourceId + " is missing");
                    bool own = config.AiOpponents.Exists(delegate(AiOpponent a) { return a != null && a.ResourceId.Id == s.AiOpponent.resourceId; });
                    Require(own != OfflineNativeMatch.NamedByDeck(s, true), s.ResourceId.UniqueName + ": opponent of its own " + own);
                    bosses++;
                }
                Require(bosses == 6, "Bosses: " + bosses);
            });
            test("eng86-outside-arena-a-boss-without-an-opponent-is-still-an-error", delegate {
                foreach (UniqueResourceReference boss in config.SoloArenaData.BossScenarios)
                {
                    Scenario s = config.Scenarios.Find(delegate(Scenario x) { return x.ResourceId.Id == boss.resourceId; });
                    Require(s != null && !OfflineNativeMatch.NamedByDeck(s, false), "Boss scenario " + boss.resourceId + " outside Arena");
                }
            });
            test("eng86-an-opponent-that-is-set-but-not-installed-is-still-an-error", delegate {
                Scenario s = new Scenario { ResourceId = new UniqueResourceId { Id = 860001, UniqueName = "Scen_Eng86" } };
                s.AiOpponent.resourceId = 860002;   // set, but no such opponent is installed
                Require(!config.AiOpponents.Exists(delegate(AiOpponent a) { return a != null && a.ResourceId.Id == 860002; }), "The test id is in use");
                Require(!OfflineNativeMatch.NamedByDeck(s, true) && !OfflineNativeMatch.NamedByDeck(s, false), "A missing opponent was let through");
                Scenario ordinary = config.Scenarios.Find(delegate(Scenario x) { return x.ResourceId.UniqueName == "Default"; });
                Require(ordinary != null && OfflineNativeMatch.NamedByDeck(ordinary, false) && OfflineNativeMatch.NamedByDeck(ordinary, true), "The Default scenario changed");
            });
        }

        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
