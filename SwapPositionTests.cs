using System;
using SPTESL;
namespace OfflineEngine
{
    // ENG-15 (AI strength baseline 2026-11-28): "MoveToDeathrattle failure: ServerCard X is in null zone". Native
    // SwapCreatureCardPositions parks the first creature in a temporary lane, resets its lane, then moves it; our movement
    // reconstruction refused that last move, so Bewildering Speed (and every native swap) left a creature in no zone.
    public static class SwapPositionTests
    {
        private const int Leviathan = 1427457192, Mudcrab = 620729069, BewilderingSpeed = -522435458;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("native-swap-creature-positions-keeps-both-in-zones", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard a = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0), b = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1);
                    GameZone board = f.Sim.CardCatalog.FindGameZone(f.Sim.Players[me].NetId, GameZoneName.CreatureBoard);
                    int lanes = board.LaneList.Count;
                    GameZoneOperationResult result = GameZoneOperationResult.Failed;
                    f.Event(delegate { result = ServerCardCatalog.SwapCreatureCardPositions(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), a, b); });
                    Require(result == GameZoneOperationResult.Succeeded && a.CurrentLaneIndex == 1 && b.CurrentLaneIndex == 0 && board.LaneList.Count == lanes
                        && f.Sim.CardCatalog.FindNameOfZoneThatContainsCardInstance(a) == GameZoneName.CreatureBoard
                        && f.Sim.CardCatalog.FindNameOfZoneThatContainsCardInstance(b) == GameZoneName.CreatureBoard,
                        "Swap: " + result + ", a lane " + a.CurrentLaneIndex + " in " + f.Sim.CardCatalog.FindNameOfZoneThatContainsCardInstance(a)
                        + ", b lane " + b.CurrentLaneIndex + " in " + f.Sim.CardCatalog.FindNameOfZoneThatContainsCardInstance(b) + ", lanes " + board.LaneList.Count + "/" + lanes);
                }
            });
            test("bewildering-speed-moves-without-losing-a-creature", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard a = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0), b = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 1);
                    ServerCard speed = f.Create(BewilderingSpeed, me, GameZoneName.Hand);
                    f.Mana(me, 20); f.Refresh(me);
                    f.Play(speed, a, me);
                    foreach (ServerCard c in new ServerCard[] { a, b })
                        Require(f.Sim.CardCatalog.FindNameOfZoneThatContainsCardInstance(c) == GameZoneName.CreatureBoard && c.QueryAttribute(AttributeType.Attack).Value == 9,
                            "Bewildering Speed: " + c.GetCardName() + " uid " + c.NetUid.Id + " lane " + c.CurrentLaneIndex + " in "
                            + f.Sim.CardCatalog.FindNameOfZoneThatContainsCardInstance(c) + ", power " + c.QueryAttribute(AttributeType.Attack).Value);
                    Require(a.CurrentLaneIndex == 1 && b.CurrentLaneIndex == 0, "Bewildering Speed did not swap the lanes: a " + a.CurrentLaneIndex + ", b " + b.CurrentLaneIndex);
                }
            });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
