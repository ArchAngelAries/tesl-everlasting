using System;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AGT-10 scorer reading A: a stat change that ends this turn (War Cry: "Give friendly creatures in a lane +2/+0 this turn") is
    // worth something only to a creature of the AI's that can still attack this turn. Both boards: an enemy Fharun Defender 1/4
    // Guard in the left lane. Cast: the AI's Rampaging Minotaur 3/2 Charge there (made this turn, can attack; +2 makes its attack
    // kill the Guard). Not cast: the AI's Enraged Mudcrab there instead (made this turn, cannot attack).
    public static class ThisTurnBuffScoringTests
    {
        private const int Crab = 620729069, Minotaur = -1951249314, Defender = 995238228, Siege = -1921374145, WarCry = -1120665729;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("agt10-this-turn-buff-cast-war-cry-creature-can-attack", delegate { Expect(config, Minotaur, true); });
            test("agt10-this-turn-buff-not-cast-war-cry-none-can-attack", delegate { Expect(config, Crab, false); });
        }

        private static void Expect(GameConfiguration config, int mine, bool cast)
        {
            Card card = config.FindCardById(WarCry);
            Require(card != null && card.Name == "War Cry", "Setup: War Cry not found.");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard own = f.CreateIn(mine, me, GameZoneName.CreatureBoard, 0);
                f.CreateIn(Defender, 1 - me, GameZoneName.CreatureBoard, 0);
                ServerCard held = f.Create(WarCry, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                bool ready = CommandRestoration.CanAttack(s.CardCatalog, s.Players[me], s.Players[1 - me], own);
                Require(ready == cast, "Setup: " + own.GetCardName() + (ready ? " can" : " cannot") + " attack.");
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                bool played = d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == held.NetUid.Id;
                string said = played ? "cast" : "not cast (" + d.Type + ")";
                UnityEngine.Debug.Log("AGT-10 THIS-TURN BUFF: War Cry with " + own.GetCardName() + ": " + said);
                Require(played == cast, "War Cry with " + own.GetCardName() + (cast ? " (can attack) should be cast: " : " (cannot attack) should not be cast: ") + said);
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
