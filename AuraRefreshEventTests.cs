using System;
using System.Collections;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-106 family (ENG-127, Nexus 1188507): after a death, ProcessDiscards recomputes auras in an engine tick with no history
    // event open, and the client was never sent the new stats (HistoryLog.AddInstant drops an instant outside an event).
    // Vastarie has +1/+0 for each friendly Skeleton: a creature kills one of three in combat (the traced path; a Firebolt kill
    // refreshes her inside the play's event), and her refresh must reach the history.
    // The same play with OfflineAuraRestoration.OpenEventForRefresh off shows the old drop (so the test reaches that path).
    public static class AuraRefreshEventTests
    {
        private const int Crab = 620729069, Protector = -1216391466, Vastarie = 1548841746, Skeleton = 214815022, Firebolt = -1865755971;
        private static readonly System.Reflection.FieldInfo messages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");
        private static readonly System.Reflection.FieldInfo open = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_openHeaderCount");

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("aura-refresh-after-a-death-reaches-the-history", delegate {
                for (int seat = 0; seat < 2; seat++)
                {
                    string at = " (seat " + seat + ")";
                    Require(!Case(config, seat, false, at), "Setup" + at + ": with the old behaviour Vastarie's refresh was not dropped, so this test does not reach the no-event path");
                    Require(Case(config, seat, true, at), "Vastarie's refresh after a Skeleton's death is missing from the history" + at);
                }
            });
            test("aura-refresh-plain-play-history-unchanged", delegate {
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

        // A play with no aura change: the history must be the same with and without the event (types and cards, in order).
        private static List<string> Plain(GameConfiguration config, int seat, bool fix)
        {
            bool saved = OfflineAuraRestoration.OpenEventForRefresh;
            OfflineAuraRestoration.OpenEventForRefresh = fix;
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
            finally { OfflineAuraRestoration.OpenEventForRefresh = saved; }
        }

        // True when the history written after the attack holds a full refresh of Vastarie.
        private static bool Case(GameConfiguration config, int seat, bool fix, string at)
        {
            bool saved = OfflineAuraRestoration.OpenEventForRefresh;
            OfflineAuraRestoration.OpenEventForRefresh = fix;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    if (seat == 1) f.EndTurn();
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                    ServerCard vastarie = f.CreateIn(Vastarie, enemy, GameZoneName.CreatureBoard, 0);
                    ServerCard first = f.CreateIn(Skeleton, enemy, GameZoneName.CreatureBoard, 0);
                    f.CreateIn(Skeleton, enemy, GameZoneName.CreatureBoard, 0);
                    f.CreateIn(Skeleton, enemy, GameZoneName.CreatureBoard, 0);
                    Settle(f);
                    int before = Power(vastarie);
                    Require(before == 4, "Setup" + at + ": Vastarie is " + before + "/" + vastarie.CurrentHealth + " with three Skeletons, expected power 4");
                    ServerCard attacker = f.CreateIn(Protector, me, GameZoneName.CreatureBoard, 0);
                    f.EndTurn(); f.EndTurn(); Settle(f);
                    f.Refresh(me);
                    IList log = (IList)messages.GetValue(f.Sim.HistoryLog);
                    int start = log.Count;
                    f.Attack(attacker, first, me);
                    Settle(f);
                    Require(first.CurrentGameZoneType != GameZoneType.Board, "Setup" + at + ": the Skeleton survived the attack");
                    Require(Power(vastarie) == 3, "Vastarie" + at + ": power " + Power(vastarie) + " after one Skeleton died, expected 3");
                    Require((int)open.GetValue(f.Sim.HistoryLog) == 0, "History" + at + ": an event is left open");
                    log = (IList)messages.GetValue(f.Sim.HistoryLog);
                    if (log.Count < start) start = 0;
                    for (int i = start; i < log.Count; i++)
                    {
                        HistoryItem item = (HistoryItem)log[i];
                        if (item.Type != HistoryType.ActionFullCardRefresh) continue;
                        foreach (HistoryCard card in item.AffectedCardsArray) if (card.CardNetUid == vastarie.NetUid.Id) return true;
                    }
                    return false;
                }
            }
            finally { OfflineAuraRestoration.OpenEventForRefresh = saved; }
        }

        private static int Power(ServerCard card) { return card.QueryAttribute(AttributeType.Attack).Value; }
        private static void Settle(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
