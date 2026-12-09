using System;
using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-42 (Nexus bug 1188458): the Graveyard, Reanimation and Inner Fire lanes react to a creature dying in that lane, with real
    // attacks. The game's own lane texts (original localization; no lane rule graph exists in any source we have):
    //   Graveyard: "When a creature other than Rotting Draugr in this lane is destroyed, summon a 1/1 Rotting Draugr."
    //   Reanimation: "When a non-Reanimated creature in this lane dies for the first time, return it to play as a 1/1."
    //   Inner Fire: "When a creature here dies, draw a random action with that creature's cost."
    // Whose side gets the Draugr is not stated; as before the fix, the dead creature's owner (the lane rule is unchanged there).
    public static class DeathLaneCombatTests
    {
        private const int Crab = 620729069, Leviathan = 1427457192, Wisp = -1865310602;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (int s in new int[] { 0, 1 })
                foreach (int d in new int[] { 0, 1 })
                {
                    int special = s, dies = d;
                    test("death-lane-combat-graveyard-special-lane" + special + "-death-lane" + dies, delegate { Combat(config, CardLaneType.Graveyard, special, dies); });
                    test("death-lane-combat-reanimation-special-lane" + special + "-death-lane" + dies, delegate { Combat(config, CardLaneType.Reanimation, special, dies); });
                }
            foreach (int l in new int[] { 0, 1 })
            {
                int lane = l;
                test("death-lane-combat-graveyard-both-die-lane" + lane, delegate { BothDie(config, lane); });
            }
            foreach (int s in new int[] { 0, 1 })
            {
                int seat = s;
                test("death-lane-arena-path-graveyard-right-lane-seat" + seat, delegate { Arena(config, seat); });
            }
        }

        private static OriginalTargetedSummonTests.LifecycleFixture Lanes(GameConfiguration config, CardLaneType type, int special)
        {
            OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab);
            StoryLaneRules.Install(config.LaneTriggers, config); StoryLaneRules.ResetMatch();
            foreach (PlayerState p in f.Sim.Players)
                PlayerActions.ChangeLaneType.StaticExecute(f.Sim.HistoryLog, f.Sim.CardCatalog, p, f.Sim.CardCatalog.QueryCreatureBoardLaneType(p.NetId, special), type);
            return f;
        }

        // A Swamp Leviathan kills an Enraged Mudcrab in lane `dies`; the special lane is `special`.
        private static void Combat(GameConfiguration config, CardLaneType type, int special, int dies)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = Lanes(config, type, special))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                ServerCard big = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, dies);
                ServerCard crab = f.CreateIn(Crab, enemy, GameZoneName.CreatureBoard, dies);
                f.EndTurn(); f.EndTurn();
                f.Attack(big, crab, me);
                Require(crab.CurrentGameZoneName != GameZoneName.CreatureBoard, "Fixture: the attacked creature did not die.");
                int expected = special == dies ? 1 : 0, here = f.LaneCount(enemy, special), other = f.LaneCount(enemy, 1 - special);
                string state = type + ", special lane " + special + ", combat death in lane " + dies + ": the dead creature's side has " + here + " in the special lane, " + other + " in the other; attacker's side " + f.BoardCount(me);
                UnityEngine.Debug.Log("ENG-42 COMBAT: " + state);
                Require(here == expected && other == 0 && f.BoardCount(me) == 1, (expected == 1 ? "The lane did not react to its own death: " : "The lane reacted to a death in the other lane: ") + state);
            }
        }

        // Two Will-o-the-Wisps (3/2) kill each other in the Graveyard lane: each side gets one Draugr there.
        private static void BothDie(GameConfiguration config, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = Lanes(config, CardLaneType.Graveyard, lane))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                ServerCard a = f.CreateIn(Wisp, me, GameZoneName.CreatureBoard, lane);
                ServerCard b = f.CreateIn(Wisp, enemy, GameZoneName.CreatureBoard, lane);
                f.EndTurn(); f.EndTurn();
                f.Attack(a, b, me);
                Require(a.CurrentGameZoneName != GameZoneName.CreatureBoard && b.CurrentGameZoneName != GameZoneName.CreatureBoard, "Fixture: not both dead.");
                string state = "lane " + lane + ": my side " + f.LaneCount(me, lane) + " (other lane " + f.LaneCount(me, 1 - lane) + "), enemy side " + f.LaneCount(enemy, lane) + " (other lane " + f.LaneCount(enemy, 1 - lane) + ")";
                UnityEngine.Debug.Log("ENG-42 BOTH DIE: " + state);
                Require(f.LaneCount(me, lane) == 1 && f.LaneCount(enemy, lane) == 1 && f.BoardCount(me) == 1 && f.BoardCount(enemy) == 1, "Not one Draugr per side: " + state);
            }
        }

        // Solo Arena's path: OfflineNativeMatch prepares the "Default" scenario with StoryScenarioRules (which installs the lane rules),
        // and OfflineArenaService always gives lane 1 (right) the special type (laneTypeHash1 = Default, laneTypeHash2 = the special lane).
        // A creature of each seat dies in the right lane, with the engine's own death code.
        private static void Arena(GameConfiguration config, int seat)
        {
            Scenario arena = config.Scenarios.Find(delegate(Scenario s) { return s.ResourceId.UniqueName == "Default"; });
            Require(arena != null, "Fixture: no Default scenario.");
            using (StoryScenarioRules.Prepare(config, arena.ResourceId.Id))
            {
                StoryLaneRules.ResetMatch();
                EngineTests.Fixture f = new EngineTests.Fixture(config);
                foreach (PlayerState p in f.Players)
                    PlayerActions.ChangeLaneType.StaticExecute(f.State.Log, f.Catalog, p, f.Catalog.QueryCreatureBoardLaneType(p.NetId, 1), CardLaneType.Graveyard);
                PlayerState owner = seat == 0 ? f.One : f.Two;
                Require(f.Catalog.QueryCreatureBoardLaneType(owner.NetId, 1) == CardLaneType.Graveyard, "Fixture: the right lane is " + f.Catalog.QueryCreatureBoardLaneType(owner.NetId, 1));
                ServerCard crab = f.CreateId(Crab, GameZoneName.CreatureBoard, 1, owner);
                DecisionRestoration.DiscardCards(f.State, new List<ServerCard> { crab }, -1, false);
                f.DrainTriggers();
                Require(crab.CurrentGameZoneName != GameZoneName.CreatureBoard, "Fixture: the creature did not die.");
                int right = f.Catalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == 1; }, owner.NetId, GameZoneName.CreatureBoard).Count;
                int left = f.Catalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == 0; }, owner.NetId, GameZoneName.CreatureBoard).Count;
                UnityEngine.Debug.Log("ENG-42 ARENA: seat " + seat + ", Graveyard on the right, death on the right: owner's right lane " + right + ", left lane " + left);
                Require(right == 1 && left == 0, "Arena Graveyard (right lane) gave no Draugr: right " + right + ", left " + left);
            }
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
