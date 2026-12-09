using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AGT-10 change 2: the strategic AI plays a support when nothing better is on offer, plays a creature first, and never
    // replaces a support on a full row just to play another. Board: a Mudcrab on each side (the AI's made this turn), 30 magicka;
    // the hand holds only cards the AI cannot play (Siege fixture deck) and the cards under test.
    public static class SupportValueTests
    {
        private const int Crab = 620729069, Siege = -1921374145, Banner = 1700506601;
        private static readonly int[] Supports = {
            539510398,    // Elixir of Vitality (uses)
            1700506601,   // Chieftain's Banner (aura)
            -2028696251,  // Gladiator Arena (trigger)
            -1384669745   // The Ruby Throne (costly, triggers)
        };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (int id in Supports) { int s = id; test("agt10-support-played-alone-" + s, delegate { Alone(config, s); }); }
            test("agt10-support-creature-first", delegate { CreatureFirst(config); });
            test("agt10-support-never-replaces-on-full-row", delegate { FullRow(config); });
        }

        private static OriginalTargetedSummonTests.LifecycleFixture Board(GameConfiguration config, out int me)
        {
            OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege);
            me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
            f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
            f.CreateIn(Crab, 1 - me, GameZoneName.CreatureBoard, 0);
            return f;
        }

        private static Decision Choose(OriginalTargetedSummonTests.LifecycleFixture f, int me, int mana)
        {
            f.Mana(me, mana); f.Refresh(me);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            return StrategicDecisionRestoration.ChooseDecision(f.Sim, f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList);
        }

        private static string Say(OriginalTargetedSummonTests.LifecycleFixture f, Decision d)
        {
            if (d.Type == CcgRpc.DecisionType.NoCommand) return "pass";
            ServerCard a = d.ActorCardNetUid == 0 ? null : f.Sim.CardCatalog.FindDynamicCard(new CardNetUid(d.ActorCardNetUid));
            return d.Type + " " + (a == null ? "?" : a.GetCardName()) + (d.DiscardCardNetUids.Count > 0 ? " replacing one" : "");
        }

        private static void Alone(GameConfiguration config, int id)
        {
            int me;
            using (OriginalTargetedSummonTests.LifecycleFixture f = Board(config, out me))
            {
                ServerCard support = f.Create(id, me, GameZoneName.Hand);
                Require(support.GetCardName() != null && config.FindCardById(id).Definition == "Support", "Setup: " + id + " is not a support.");
                Decision d = Choose(f, me, 30);
                Require(d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == support.NetUid.Id, support.GetCardName() + " alone in hand with 30 magicka: the AI chose " + Say(f, d));
            }
        }

        private static void CreatureFirst(GameConfiguration config)
        {
            int me;
            using (OriginalTargetedSummonTests.LifecycleFixture f = Board(config, out me))
            {
                ServerCard support = f.Create(Supports[0], me, GameZoneName.Hand);
                ServerCard crab = f.Create(Crab, me, GameZoneName.Hand);
                int cost = Math.Max(support.QueryAttribute(AttributeType.ManaCost).Value, crab.QueryAttribute(AttributeType.ManaCost).Value);
                Decision d = Choose(f, me, cost);
                Require(d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == crab.NetUid.Id, "A Mudcrab and " + support.GetCardName() + " in hand: the AI chose " + Say(f, d));
            }
        }

        private static void FullRow(GameConfiguration config)
        {
            int me;
            using (OriginalTargetedSummonTests.LifecycleFixture f = Board(config, out me))
            {
                ICardLane row = f.Sim.CardCatalog.FindGameZone(f.Sim.Players[me].NetId, GameZoneName.SupportBoard).LaneList[0];
                for (int i = 0; i < 30 && !row.IsLaneFull(); i++) f.Create(Banner, me, GameZoneName.SupportBoard);
                Require(row.IsLaneFull(), "Setup: the support row is not full.");
                foreach (int id in Supports)
                {
                    ServerCard support = f.Create(id, me, GameZoneName.Hand);
                    Decision d = Choose(f, me, 30);
                    Require(!(d.Type == CcgRpc.DecisionType.Play && d.DiscardCardNetUids.Count > 0), "Full support row, " + support.GetCardName() + " in hand: the AI chose " + Say(f, d));
                }
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
