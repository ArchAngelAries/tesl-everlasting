using System;
using System.Collections.Generic;
using SPTESL;
namespace OfflineEngine
{
    // ENG-18 (Nexus report on 1.0.6: card draw and other animations pause briefly). The client merges an event's animations
    // only inside one history message; the engine now sends an open event when it closes (or when a move list is due), not
    // after every engine tick. Same scripted play twice: per-tick sends (cap 0) versus whole events.
    public static class HistorySendTests
    {
        private const int Mudcrab = 620729069, Leviathan = 1427457192;

        private static int[] Play(GameConfiguration config, int cap)
        {
            int saved = LifecycleRestoration.MaxDeferTicks;
            LifecycleRestoration.MaxDeferTicks = cap;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    LifecycleRestoration.ResetSendStats();
                    int sentBefore = SentIndex(s);
                    ServerCard big = f.Create(Leviathan, me, GameZoneName.CreatureBoard);
                    for (int i = 0; i < 3; i++)
                    {
                        ServerCard crab = f.Create(Mudcrab, me, GameZoneName.Hand);
                        f.Mana(me, 20); f.Refresh(me);
                        f.Play(crab, null, me);
                    }
                    for (int t = 0; t < 4; t++) f.EndTurn();   // turn starts: draws, magicka, triggers
                    f.Attack(big, f.Avatar(1 - me), me);
                    return new int[] { LifecycleRestoration.Messages, LifecycleRestoration.Items, SentIndex(s) - sentBefore, LifecycleRestoration.SentMidEvent };
                }
            }
            finally { LifecycleRestoration.MaxDeferTicks = saved; }
        }

        private static readonly System.Reflection.FieldInfo sentIndex = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_lastMessageSentIndex");
        private static int SentIndex(Simulation s) { return (int)sentIndex.GetValue(s.HistoryLog); }

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("history-sends-whole-events-fewer-messages-same-items", delegate {
                int[] tick = Play(config, 0), whole = Play(config, LifecycleRestoration.MaxDeferTicks);
                string stats = "per tick: " + tick[0] + " messages / " + tick[1] + " items; whole events: " + whole[0] + " messages / " + whole[1] + " items, "
                    + whole[3] + " sent mid-event for a move list";
                UnityEngine.Debug.Log("HISTORY SENDS TEST: " + stats);
                Require(whole[1] == tick[1] && whole[2] == tick[2], "the same play sent different history: " + stats);
                Require(whole[0] < tick[0], "whole-event sending did not reduce the messages: " + stats);
            });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
