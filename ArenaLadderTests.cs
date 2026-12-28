using System;
using System.Collections.Generic;
using SparkleServices;

namespace OfflineEngine
{
    // ENG-116: every Solo Arena opponent not beaten yet can be chosen, in any order (the client's SoloArena.UpdateOpponentCoins and
    // HandleOpponentCoinPressed accept any coin with canSelect); the boss opens only when the other eight are won (IsBossLocked).
    public static class ArenaLadderTests
    {
        public static void Run(SPTESL.GameConfiguration config, Action<string, Action> test)
        {
            test("arena-ladder-one-card-pick-per-win", delegate {
                OfflineArenaService.Publish(config);
                System.Reflection.MethodInfo next = HarmonyLib.AccessTools.Method(typeof(OfflineArenaService), "NextLadderPick");
                Arena.ArenaClientInstance run = (Arena.ArenaClientInstance)HarmonyLib.AccessTools.Method(typeof(OfflineArenaService), "NewRun").Invoke(null, new object[] { OfflineArenaService.Solo });
                run.selectedClassTypeHash = run.potentialClassTypeHashes[0]; run.phase = Arena.ArenaPhase.MatchSelection;
                Require(!OfflineArenaService.OwesPick(run), "A run without opponents owes a pick.");
                for (int i = 0; i < OfflineArenaService.Picks; i++) run.cardTypeHashes.Add(1);
                for (int i = 0; i < 9; i++) run.matches.Add(new Arena.ArenaClientMatch { orderIndex = i });
                OfflinePlayerStateData d = new OfflinePlayerStateData(); d.arena = run;
                OfflineArenaService.RecordResult(d, 3, false);
                Require(!OfflineArenaService.OwesPick(run), "A loss gave a pick.");
                OfflineArenaService.RecordResult(d, 3, true); OfflineArenaService.RecordResult(d, 5, true);   // two wins, no pick yet: an older save
                for (int pick = 0; pick < 2; pick++)
                {
                    Require(OfflineArenaService.OwesPick(run), "Pick " + pick + " is not owed.");
                    next.Invoke(null, new object[] { run });
                    Require(run.phase == Arena.ArenaPhase.CardSelection && run.cardSelectionTypeHashes.Count == 3, "Pick " + pick + " did not offer three cards.");
                    run.cardTypeHashes.Add(run.cardSelectionTypeHashes[0]);
                }
                next.Invoke(null, new object[] { run });
                Require(run.phase == Arena.ArenaPhase.MatchSelection && run.cardSelectionTypeHashes.Count == 0 && run.matches.Count == 9 && run.matches[3].completed,
                    "The ladder did not continue after the last pick.");
                run.arenaType = OfflineArenaService.Versus; run.cardTypeHashes.Clear();
                Require(!OfflineArenaService.OwesPick(run), "Versus Arena owes a pick.");
            });
            test("arena-ladder-every-opponent-open-boss-last", delegate {
                OfflinePlayerStateData d = NewRun(true);
                List<Arena.ArenaClientMatch> m = d.arena.matches;
                OfflineArenaService.OpenLadder(m);
                for (int i = 0; i < 8; i++) Require(m[i].canSelect, "Opponent " + i + " is not selectable at the start.");
                Require(!m[8].canSelect && !m[8].completed, "The boss is open at the start.");
                List<int> deck; Arena.ArenaClientMatch match;
                Require(!OfflineArenaService.MatchSetup(d, 8, out deck, out match), "A locked boss match could be started.");
                // Beat them out of order, with a loss in between: the loss keeps its coin open, each win closes only its own.
                int[] order = { 5, 2, 7, 0, 3, 1, 6 };
                OfflineArenaService.RecordResult(d, 4, false);
                Require(m[4].canSelect && m[4].losses == 1, "A lost opponent closed.");
                foreach (int i in order)
                {
                    Require(OfflineArenaService.MatchSetup(d, i, out deck, out match) && match.orderIndex == i, "Opponent " + i + " could not be started.");
                    OfflineArenaService.RecordResult(d, i, true);
                    Require(m[i].completed && !m[i].canSelect, "Opponent " + i + " is still open after its win.");
                    for (int j = 0; j < 8; j++) Require(m[j].canSelect == !m[j].completed, "Opponent " + j + " open " + m[j].canSelect + " after winning " + i + ".");
                    Require(!m[8].canSelect, "The boss opened after " + i + " with opponent 4 not won.");
                }
                Require(!OfflineArenaService.MatchSetup(d, 5, out deck, out match), "A won match could be started again.");
                OfflineArenaService.RecordResult(d, 4, true);
                Require(m[8].canSelect, "The boss did not open after all eight wins.");
                Require(OfflineArenaService.MatchSetup(d, 8, out deck, out match) && match.orderIndex == 8, "The open boss could not be started.");
                OfflineArenaService.RecordResult(d, 8, true);
                Require(d.arena.isCompleted, "Nine wins did not finish the run.");
            });
            test("arena-ladder-older-save-opens-on-load", delegate {
                // A run saved by 1.0.9 or older: only opponent 0 open. Starting a match or serving the run opens the rest the same way.
                OfflinePlayerStateData d = NewRun(false);
                d.arena.matches[0].canSelect = true;
                List<int> deck; Arena.ArenaClientMatch match;
                Require(OfflineArenaService.MatchSetup(d, 6, out deck, out match), "Opponent 6 of an older save could not be started.");
                for (int i = 0; i < 8; i++) Require(d.arena.matches[i].canSelect, "Older save: opponent " + i + " is not open.");
                Require(!d.arena.matches[8].canSelect, "Older save: the boss opened.");
                // Three losses still end the run.
                OfflinePlayerStateData l = NewRun(true);
                OfflineArenaService.RecordResult(l, 1, false); OfflineArenaService.RecordResult(l, 3, false); OfflineArenaService.RecordResult(l, 1, false);
                Require(l.arena.isCompleted, "Three losses did not finish the run.");
            });
        }

        private static OfflinePlayerStateData NewRun(bool open)
        {
            OfflinePlayerStateData d = new OfflinePlayerStateData();
            d.arena = new Arena.ArenaClientInstance();
            d.arena.arenaType = OfflineArenaService.Solo; d.arena.phase = Arena.ArenaPhase.MatchSelection;
            d.arena.cardTypeHashes = new List<int> { 1, 2, 3 };
            d.arena.matches = new List<Arena.ArenaClientMatch>();
            for (int i = 0; i < 9; i++) d.arena.matches.Add(new Arena.ArenaClientMatch { orderIndex = i });
            if (open) OfflineArenaService.OpenLadder(d.arena.matches);
            return d;
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
