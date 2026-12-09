using System;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AGT-10 scorer reading C2 (head's rulings): Assassin's Ritual's granted Lethal counts at the granted-keyword weight (2);
    // Writ of Execution's mark is scored as a destroy (delayed, scored as certain).
    // Writ: cast at the enemy's Swamp Leviathan 8/8 while an enemy Mudcrab also stands; not cast with only the AI's own creature.
    // Assassin's Ritual: cast at the AI's own Mudcrab (against an enemy Leviathan); not cast with only an enemy creature.
    public static class GrantedKeywordScoringTests
    {
        private const int Crab = 620729069, Siege = -1921374145, Leviathan = 1427457192, Writ = -1665155366, Ritual = -2043856038,
            Felldew = 1790691369, Minotaur = -1951249314, Tiger = 134431766;   // Minotaur 3/2 Charge; Senche-Tiger 4/7 Guard

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("agt10-c2-writ-cast-at-the-big-enemy", delegate { Expect(config, Writ, "Writ of Execution", "big-and-small", "enemy-big"); });
            test("agt10-c2-writ-not-cast-own-only", delegate { Expect(config, Writ, "Writ of Execution", "own-only", null); });
            test("agt10-c2-assassins-ritual-cast-at-own", delegate { Expect(config, Ritual, "Assassin's Ritual", "enemy-big", "mine"); });
            test("agt10-c2-assassins-ritual-not-cast-enemy-only", delegate { Expect(config, Ritual, "Assassin's Ritual", "enemy-only", null); });
            // Felldew: "Give a creature Lethal this turn" -- worth something only to a creature of the AI's that can attack this turn.
            test("agt10-c2-felldew-cast-creature-can-attack", delegate { Expect(config, Felldew, "Felldew", "ready-vs-guard", "mine"); });
            test("agt10-c2-felldew-not-cast-none-can-attack", delegate { Expect(config, Felldew, "Felldew", "enemy-big", null); });
        }

        // want: "enemy-big" (the Leviathan), "mine" (the AI's creature), null (not cast)
        private static void Expect(GameConfiguration config, int id, string name, string board, string want)
        {
            Card card = config.FindCardById(id);
            Require(card != null && card.Name == name, "Setup: " + id + " is not " + name + ".");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                if (board != "enemy-only") f.CreateIn(board == "ready-vs-guard" ? Minotaur : Crab, me, GameZoneName.CreatureBoard, 0);
                ServerCard big = board == "own-only" ? null : f.CreateIn(board == "ready-vs-guard" ? Tiger : Leviathan, 1 - me, GameZoneName.CreatureBoard, 0);
                if (board == "big-and-small") f.CreateIn(Crab, 1 - me, GameZoneName.CreatureBoard, 1);
                ServerCard held = f.Create(id, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                bool played = d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == held.NetUid.Id;
                ServerCard target = d.TargetCardNetUid == 0 ? null : s.CardCatalog.FindDynamicCard(new CardNetUid(d.TargetCardNetUid));
                string at = target == null ? "none" : target.OwnerNetId == s.Players[me].NetId ? "mine" : target == big ? "enemy-big" : "enemy";
                string said = (played ? "cast at " + at + (target == null ? "" : " " + target.GetCardName()) : "not cast (" + d.Type + ")") + " on " + board;
                UnityEngine.Debug.Log("AGT-10 C2 KEYWORD: " + name + ": " + said);
                if (want == null) Require(!played, name + " should not be cast: " + said);
                else Require(played && at == want, name + " should be cast at " + want + ": " + said);
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
