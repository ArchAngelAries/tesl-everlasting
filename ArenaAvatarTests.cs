using System;
using System.Collections.Generic;
using System.IO;
using SPTESL;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-121: an arena coin shows matches[i].avatarTypeHash (the client's ArenaUtils.GetAvatarImage); the match must show
    // the same opponent. New Solo ladders and Versus opponents draw it from the deck's ValidAvatars (a boss: its scenario's
    // AiOpponent), saved runs are repaired without touching anything else, and the match applies the coin's avatar.
    public static class ArenaAvatarTests
    {
        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            OfflineArenaService.Publish(config);   // the arena tables from the installed configuration, as at load (also under TESL_TEST_FILTER)
            test("arena-avatar-new-ladders-coin-equals-match", delegate {
                for (int n = 0; n < 20; n++)
                {
                    List<Arena.ArenaClientMatch> ladder = OfflineArenaService.Ladder();
                    Require(ladder.Count == OfflineArenaService.Matches, "Ladder has " + ladder.Count + " matches.");
                    foreach (Arena.ArenaClientMatch m in ladder) CoinEqualsMatch(config, m, "new ladder " + n);
                }
            });
            test("arena-avatar-saved-run-repaired-nothing-else-changes", delegate {
                string path = Path.Combine(Path.Combine(Path.Combine(OfflinePaths.EngineRoot(), "fixtures"), "arena"), "saved-solo-run-coin-avatars.json");
                OfflinePlayerStateData d = JsonUtility.FromJson<OfflinePlayerStateData>(File.ReadAllText(path));
                Require(d.arena != null && d.arena.matches.Count == 9, "Saved run fixture did not load.");
                int wrong = 0;
                foreach (Arena.ArenaClientMatch m in d.arena.matches) if (!Shows(config, m)) wrong++;
                Require(wrong == 9, "The saved run should show the mismatch on all nine coins before the repair; it does on " + wrong + ".");
                List<string> before = Rest(d.arena);
                string runBefore = Without(d.arena);
                List<int> deck; Arena.ArenaClientMatch chosen;
                Require(OfflineArenaService.MatchSetup(d, 0, out deck, out chosen) && chosen.orderIndex == 0, "Opponent 0 of the saved run could not be started.");
                List<string> after = Rest(d.arena);
                for (int i = 0; i < 9; i++) Require(before[i] == after[i], "The repair changed more than the avatar of match " + i + ":\n" + before[i] + "\n" + after[i]);
                Require(runBefore == Without(d.arena), "The repair changed the run outside its matches' avatars.");
                foreach (Arena.ArenaClientMatch m in d.arena.matches) CoinEqualsMatch(config, m, "saved run");
                // Serving the run repairs it the same way (and again changes nothing more).
                OfflinePlayerStateData e = JsonUtility.FromJson<OfflinePlayerStateData>(File.ReadAllText(path));
                OfflineArenaService.RepairAvatars(e.arena.matches);
                for (int i = 0; i < 9; i++) Require(e.arena.matches[i].avatarTypeHash == d.arena.matches[i].avatarTypeHash, "Serving and starting repair match " + i + " differently.");
            });
            test("arena-avatar-versus-opponents-coin-equals-match", delegate {
                List<Arena.ArenaClientMatch> v = OfflineArenaService.VersusMatches();
                for (int n = 0; n < 40; n++) { CoinEqualsMatch(config, v[0], "versus " + n); OfflineArenaService.NextVersusOpponent(v[0]); }
            });
        }

        // The client's own coin image for this match against the image of the opponent the match would show.
        private static void CoinEqualsMatch(GameConfiguration config, Arena.ArenaClientMatch m, string where)
        {
            Require(Shows(config, m), where + ": match " + m.orderIndex + " coin " + Name(config, m.avatarTypeHash) + " (" + ArenaUtils.GetAvatarImage(m) + ") but the match shows "
                + Name(config, MatchAvatar(config, m)) + ".");
        }

        private static bool Shows(GameConfiguration config, Arena.ArenaClientMatch m)
        {
            int shown = MatchAvatar(config, m);
            AiOpponent ai = config.AiOpponents.Find(delegate(AiOpponent x) { return x != null && x.ResourceId.Id == shown; });
            return shown == m.avatarTypeHash && ai != null && ai.Image == ArenaUtils.GetAvatarImage(m);
        }

        // As OfflineNativeMatch.StartServer: the deck's avatar (CustomDeckUtilities.SetAIAvatarData), then the coin's avatar.
        private static int MatchAvatar(GameConfiguration config, Arena.ArenaClientMatch m)
        {
            bool boss = m.scenarioTypeHash != UniqueResourceId.GetInvalid().Id;
            Scenario scenario = boss ? GameManager.Instance.FindScenario(m.scenarioTypeHash) : null;
            CustomDeck deck = config.CustomDecks.Find(delegate(CustomDeck x) { return x.ResourceId.Id == m.deckTypeHash; });
            Require(deck != null && (!boss || scenario != null), "Match " + m.orderIndex + ": deck or boss scenario absent.");
            CcgRpc.PlayerDescription p = new CcgRpc.PlayerDescription();
            CustomDeckUtilities.SetAIAvatarData(p, new RandomIntegerGenerator(m.orderIndex + 7), deck);
            OfflineArenaService.ApplyCoinAvatar(config, p, deck, m, scenario);
            return p.AiOpponentId;
        }

        private static string Name(GameConfiguration config, int id)
        {
            AiOpponent ai = config.AiOpponents.Find(delegate(AiOpponent x) { return x != null && x.ResourceId.Id == id; });
            return ai == null ? id.ToString() : ai.ResourceId.UniqueName;
        }

        // Each match with its avatar blanked, and the run with its matches removed: what the repair must leave byte-equal.
        private static List<string> Rest(Arena.ArenaClientInstance run)
        {
            List<string> rest = new List<string>();
            foreach (Arena.ArenaClientMatch m in run.matches)
            {
                int avatar = m.avatarTypeHash;
                m.avatarTypeHash = 0;
                rest.Add(JsonUtility.ToJson(m));
                m.avatarTypeHash = avatar;
            }
            return rest;
        }

        private static string Without(Arena.ArenaClientInstance run)
        {
            List<Arena.ArenaClientMatch> matches = run.matches; run.matches = null;
            try { return JsonUtility.ToJson(run); } finally { run.matches = matches; }
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
