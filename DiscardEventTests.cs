using System;
using System.Collections;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-139 (ENG-106 family): DecisionRestoration.ProcessDiscards discards what has to leave the board (an item whose wielder
    // died, a creature at 0 health) in an engine tick with no history event open, and HistoryLog.AddInstant drops an instant
    // written then, so the client never saw those cards move. A Mudcrab with a Steel Dagger dies attacking a Protector: the
    // Dagger's discard must reach the history. The same play with DecisionRestoration.OpenEventForDiscards off shows the old
    // drop (so the test reaches that path), and a play without such a discard writes the same history either way.
    public static class DiscardEventTests
    {
        private const int Crab = 620729069, Protector = -1216391466, Dagger = 939372786, Firebolt = -1865755971;
        private static readonly System.Reflection.FieldInfo messages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");
        private static readonly System.Reflection.FieldInfo open = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_openHeaderCount");

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("discard-of-an-item-whose-wielder-died-reaches-the-history", delegate {
                for (int seat = 0; seat < 2; seat++)
                {
                    string at = " (seat " + seat + ")";
                    Require(Case(config, seat, false, at) == 0, "Setup" + at + ": with the old behaviour the Dagger's discard was not dropped, so this test does not reach the no-event path");
                    int n = Case(config, seat, true, at);
                    Require(n > 0, "The Steel Dagger's discard after its wielder died is missing from the history" + at);
                }
            });
            test("discard-event-plain-play-history-unchanged", delegate {
                for (int seat = 0; seat < 2; seat++)
                {
                    List<string> before = Plain(config, seat, false), after = Plain(config, seat, true);
                    Require(before.Count > 0, "Setup (seat " + seat + "): the plain play wrote no history");
                    int n = Math.Min(before.Count, after.Count), diff = 0;
                    while (diff < n && before[diff] == after[diff]) diff++;
                    Require(before.Count == after.Count && diff == n, "Plain play (seat " + seat + "): history differs at item " + diff + " of " + before.Count + "/" + after.Count
                        + ": " + (diff < before.Count ? before[diff] : "-") + " | " + (diff < after.Count ? after[diff] : "-"));
                }
            });
        }

        // The number of AddToDiscard / MoveCards items naming the Steel Dagger after its wielder died attacking.
        private static int Case(GameConfiguration config, int seat, bool fix, string at)
        {
            bool saved = DecisionRestoration.OpenEventForDiscards;
            DecisionRestoration.OpenEventForDiscards = fix;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    if (seat == 1) f.EndTurn();
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                    ServerCard wielder = f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                    ServerCard blocker = f.CreateIn(Protector, enemy, GameZoneName.CreatureBoard, 0);
                    ServerCard dagger = f.Create(Dagger, me, GameZoneName.Hand);
                    Settle(f);
                    f.EndTurn(); f.EndTurn(); Settle(f);
                    f.Mana(me, 12); f.Refresh(me);
                    f.PlayEquip(dagger, wielder, me); Settle(f);
                    Require(OnBoard(f, me, GameZoneName.ItemBoard, Dagger) == 1, "Setup" + at + ": the Dagger was not equipped");
                    f.Refresh(me);
                    IList log = (IList)messages.GetValue(f.Sim.HistoryLog);
                    int start = log.Count;
                    f.Attack(wielder, blocker, me);
                    Settle(f);
                    Require(OnBoard(f, me, GameZoneName.CreatureBoard, Crab) == 0 && OnBoard(f, me, GameZoneName.ItemBoard, Dagger) == 0, "Setup" + at + ": the wielder or its Dagger stayed on the board");
                    Require((int)open.GetValue(f.Sim.HistoryLog) == 0, "History" + at + ": an event is left open");
                    log = (IList)messages.GetValue(f.Sim.HistoryLog);
                    if (log.Count < start) start = 0;
                    int found = 0;
                    for (int i = start; i < log.Count; i++)
                    {
                        HistoryItem item = (HistoryItem)log[i];
                        if (item == null || (item.Type != HistoryType.ActionAddToDiscard && item.Type != HistoryType.ActionMoveCards)) continue;
                        foreach (HistoryCard card in item.AffectedCardsArray) if (card.CardId == Dagger) found++;
                    }
                    return found;
                }
            }
            finally { DecisionRestoration.OpenEventForDiscards = saved; }
        }

        // A Firebolt kill (inside the play's event, no item): the history must be the same with and without the change.
        private static List<string> Plain(GameConfiguration config, int seat, bool fix)
        {
            bool saved = DecisionRestoration.OpenEventForDiscards;
            DecisionRestoration.OpenEventForDiscards = fix;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    if (seat == 1) f.EndTurn();
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                    f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                    ServerCard target = f.CreateIn(Crab, enemy, GameZoneName.CreatureBoard, 0);
                    Settle(f);
                    ServerCard bolt = f.Create(Firebolt, me, GameZoneName.Hand);
                    f.Mana(me, 12); f.Refresh(me);
                    IList log = (IList)messages.GetValue(f.Sim.HistoryLog);
                    int start = log.Count;
                    f.Play(bolt, target, me); Settle(f);
                    f.EndTurn(); Settle(f);
                    f.EndTurn(); Settle(f);
                    log = (IList)messages.GetValue(f.Sim.HistoryLog);
                    List<string> seen = new List<string>();
                    for (int i = log.Count < start ? 0 : start; i < log.Count; i++)
                    {
                        HistoryItem item = (HistoryItem)log[i];
                        System.Text.StringBuilder line = new System.Text.StringBuilder(item.Type.ToString());
                        foreach (HistoryCard card in item.AffectedCardsArray) line.Append(' ').Append(card.CardNetUid);
                        seen.Add(line.ToString());
                    }
                    return seen;
                }
            }
            finally { DecisionRestoration.OpenEventForDiscards = saved; }
        }

        private static int OnBoard(OriginalTargetedSummonTests.LifecycleFixture f, int owner, GameZoneName zone, int id)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, f.Sim.Players[owner].NetId, zone).Count; }
        private static void Settle(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
