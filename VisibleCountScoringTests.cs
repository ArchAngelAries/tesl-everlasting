using System;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AGT-10 scorer reading C1: damage whose amount is a count the player can see (Empower, the value shown on the card) or whose
    // targets are picked by SubtypeCount is scored. Cast: at an enemy Flame Atronach 5/3 (the AI's Mudcrab beside it), or for
    // Flaming Breath against two enemy Graystone Ravagers 4/1. Not cast: with only the AI's own creatures on the board.
    public static class VisibleCountScoringTests
    {
        private const int Crab = 620729069, Siege = -1921374145, FlameAtronach = 2111793965, Ravager = -33546008;
        // id, name, board for "cast", board for "not cast"
        private static readonly object[][] Cards = {
            new object[] { -1399785843, "Channeled Storm", "enemy-small", "own-crab" },
            new object[] { -6593036, "Dragon's Fury", "enemy-small", "own-crab" },
            new object[] { 2132112103, "Soulburst", "enemy-small", "own-crab" },
            new object[] { -305974074, "Flaming Breath", "enemy-ravagers", "own-ravagers" },
            new object[] { 1831263143, "Cast Into Time", "enemy-small", "own-crab" } };   // Banish of the chosen creature (head: as a destroy)

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (object[] r in Cards)
            {
                object[] row = r;
                string slug = ((string)row[1]).ToLowerInvariant().Replace("'", "").Replace(' ', '-');
                test("agt10-visible-count-cast-" + slug, delegate { Expect(config, (int)row[0], (string)row[1], (string)row[2], true); });
                test("agt10-visible-count-not-cast-" + slug + "-" + (string)row[3], delegate { Expect(config, (int)row[0], (string)row[1], (string)row[3], false); });
            }
        }

        private static void Expect(GameConfiguration config, int id, string name, string board, bool cast)
        {
            Card card = config.FindCardById(id);
            Require(card != null && card.Name == name, "Setup: " + id + " is not " + name + ".");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                if (board == "enemy-small" || board == "own-crab") f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                if (board == "enemy-small") f.CreateIn(FlameAtronach, 1 - me, GameZoneName.CreatureBoard, 0);
                if (board == "enemy-ravagers" || board == "own-ravagers")
                    for (int lane = 0; lane < 2; lane++) f.CreateIn(Ravager, board == "own-ravagers" ? me : 1 - me, GameZoneName.CreatureBoard, lane);
                ServerCard held = f.Create(id, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                bool played = d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == held.NetUid.Id;
                ServerCard target = d.TargetCardNetUid == 0 ? null : s.CardCatalog.FindDynamicCard(new CardNetUid(d.TargetCardNetUid));
                string at = target == null ? "none" : target.OwnerNetId == s.Players[me].NetId ? "mine" : "enemy";
                string said = (played ? "cast at " + (target == null ? "no target" : at + " " + target.GetCardName()) : "not cast (" + d.Type + ")") + " on " + board;
                UnityEngine.Debug.Log("AGT-10 VISIBLE-COUNT: " + name + ": " + said);
                if (cast) Require(played && at != "mine", name + " should be cast, not at the AI's own creature: " + said);
                else Require(!played, name + " cast with only the AI's own creatures: " + said);
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
