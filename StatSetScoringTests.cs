using System;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AGT-10 scorer reading C2: "set a creature's power (and health) to 1" is scored as the change from the target's visible stats.
    // Cast: against an enemy Swamp Leviathan 8/8 (the AI's Mudcrab beside it, made this turn), at the Leviathan. Not cast: with only
    // the AI's own Mudcrab on the board, and with only the AI's own Leviathan (where setting it to 1 would cost the most).
    public static class StatSetScoringTests
    {
        private const int Crab = 620729069, Siege = -1921374145, Leviathan = 1427457192;
        private static readonly object[][] Cards = {
            new object[] { -1987707763, "Lay Down Arms" }, new object[] { -266284141, "Be At Peace" },
            new object[] { -1235178647, "Trespasser's Bane" }, new object[] { -1686480098, "Power of the Almsivi" } };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (object[] r in Cards)
            {
                object[] row = r;
                string slug = ((string)row[1]).ToLowerInvariant().Replace("'", "").Replace(' ', '-');
                test("agt10-stat-set-cast-" + slug, delegate { Expect(config, (int)row[0], (string)row[1], "enemy-big"); });
                test("agt10-stat-set-not-cast-own-crab-" + slug, delegate { Expect(config, (int)row[0], (string)row[1], "own-crab"); });
                test("agt10-stat-set-not-cast-own-big-" + slug, delegate { Expect(config, (int)row[0], (string)row[1], "own-big"); });
            }
        }

        private static void Expect(GameConfiguration config, int id, string name, string board)
        {
            Card card = config.FindCardById(id);
            Require(card != null && card.Name == name, "Setup: " + id + " is not " + name + ".");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                bool enemyBig = board == "enemy-big";
                f.CreateIn(board == "own-big" ? Leviathan : Crab, me, GameZoneName.CreatureBoard, 0);
                ServerCard big = enemyBig ? f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 0) : null;
                ServerCard held = f.Create(id, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                bool played = d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == held.NetUid.Id;
                ServerCard target = d.TargetCardNetUid == 0 ? null : s.CardCatalog.FindDynamicCard(new CardNetUid(d.TargetCardNetUid));
                string said = played ? "cast at " + (target == null ? "no target" : target.GetCardName()) : "not cast (" + d.Type + ")";
                UnityEngine.Debug.Log("AGT-10 STAT-SET: " + name + " on " + board + ": " + said);
                if (enemyBig) Require(played && (target == null || target == big), name + " against an 8/8: " + said);
                else Require(!played, name + " with only the AI's own creature: " + said);
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
