using System;
using System.Collections;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-130: an action's effects are not lane triggers. The client draws any history item marked UseActingLane from the
    // lane's icon (SequenceFxUtils, SetLaneTriggerFxData); natively only lane triggers carry a lane index (card triggers get -1).
    // After each play, no new history item may carry the lane flag, and the effect must still land. Fire Storm (aimed at a lane)
    // must still hit only the lane it was aimed at. Both seats.
    public static class ActionLaneFxTests
    {
        private const int Crab = 620729069, Protector = -1216391466, Skeleton = 214815022;
        private const int BurningTouch = -1094245595, Execute = -37005376, ChanneledStorm = -1399785843, FireStorm = 1095134115;
        private delegate void Body(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at);
        private static readonly System.Reflection.FieldInfo messages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            Seats(config, test, "action-lane-fx-burning-touch-not-from-the-lane", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard target = f.CreateIn(Protector, enemy, GameZoneName.CreatureBoard, 0);
                ServerCard spell = f.Create(BurningTouch, me, GameZoneName.Hand);
                int health = target.CurrentHealth;
                Played(f, me, "Burning Touch" + at, delegate { f.Play(spell, target, me); });
                Require(target.CurrentHealth == health - 2, "Burning Touch" + at + ": target health " + health + " -> " + target.CurrentHealth + ", expected -2");
            });
            Seats(config, test, "action-lane-fx-execute-not-from-the-lane", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard target = f.CreateIn(Skeleton, enemy, GameZoneName.CreatureBoard, 0);
                ServerCard spell = f.Create(Execute, me, GameZoneName.Hand);
                Played(f, me, "Execute" + at, delegate { f.Play(spell, target, me); });
                Require(target.CurrentGameZoneType != GameZoneType.Board, "Execute" + at + ": the Skeleton is still on the board");
            });
            Seats(config, test, "action-lane-fx-channeled-storm-not-from-the-lane", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard target = f.CreateIn(Protector, enemy, GameZoneName.CreatureBoard, 0);
                ServerCard spell = f.Create(ChanneledStorm, me, GameZoneName.Hand);
                int health = target.CurrentHealth;
                Played(f, me, "Channeled Storm" + at, delegate { f.Play(spell, target, me); });
                Require(target.CurrentHealth < health, "Channeled Storm" + at + ": no damage (" + health + " -> " + target.CurrentHealth + ")");
            });
            Seats(config, test, "action-lane-fx-fire-storm-hits-its-lane-only", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard left = f.CreateIn(Protector, enemy, GameZoneName.CreatureBoard, 0);
                ServerCard right = f.CreateIn(Protector, enemy, GameZoneName.CreatureBoard, 1);
                ServerCard mine = f.CreateIn(Protector, me, GameZoneName.CreatureBoard, 1);
                ServerCard spell = f.Create(FireStorm, me, GameZoneName.Hand);
                int l = left.CurrentHealth, r = right.CurrentHealth, m = mine.CurrentHealth;
                Played(f, me, "Fire Storm" + at, delegate { f.PlayLane(spell, BoardLaneTarget.OtherRightLane, me); });
                Require(left.CurrentHealth == l && right.CurrentHealth == r - 2 && mine.CurrentHealth == m - 2,
                    "Fire Storm" + at + ": left " + l + "->" + left.CurrentHealth + ", right " + r + "->" + right.CurrentHealth + ", mine (right) " + m + "->" + mine.CurrentHealth + "; expected only the right lane -2");
            });
        }

        // Plays, settles, and fails if any history item written by the play carries the lane flag.
        private static void Played(OriginalTargetedSummonTests.LifecycleFixture f, int me, string what, Action play)
        {
            f.Mana(me, 12); f.Refresh(me);
            IList log = (IList)messages.GetValue(f.Sim.HistoryLog);
            int start = log.Count;
            play();
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            log = (IList)messages.GetValue(f.Sim.HistoryLog);
            if (log.Count < start) start = 0;
            List<string> flagged = new List<string>();
            for (int i = start; i < log.Count; i++)
            {
                HistoryItem item = (HistoryItem)log[i];
                if (item.UseActingLane) flagged.Add(item.Type + " lane " + item.ActingLaneIndex + "/" + item.ActingLaneType);
            }
            Require(log.Count > start, what + ": the play wrote no history");
            Require(flagged.Count == 0, what + ": " + flagged.Count + " item(s) drawn from a lane icon: " + string.Join(", ", flagged.ToArray()));
        }

        private static void Seats(GameConfiguration config, Action<string, Action> test, string name, Body body)
        {
            test(name, delegate {
                for (int seat = 0; seat < 2; seat++)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    if (seat == 1) f.EndTurn();
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    body(f, me, 1 - me, " (seat " + seat + ")");
                }
            });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
