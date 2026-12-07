using System;
using SPTESL;

namespace OfflineEngine
{
    // ENG-83: two Slay rules that look for the slain creature's discard copy (the original graphs' IsDiscardCopy, Role
    // EventTarget). Both need the victim to be in its owner's discard pile when the Slay runs.
    //   Night Talon Lord (-58077610) "Slay: Summon the slain creature." The victim leaves the opponent's discard pile and
    //   joins his side of the board.
    //   Dawnbreaker (-979111274) "Slay: Banish the slain creature if it's Undead." An Undead victim (Cursed Spectre) leaves
    //   the discard pile; the control, a Mudcrab victim, stays there.
    public static class SlainCopyTests
    {
        private const int Crab = 620729069, TalonLord = -58077610, Dawnbreaker = -979111274, Spectre = 767299130;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("slain-copy-night-talon-lord-summons-the-slain-creature", delegate { TalonLordCase(config); });
            test("slain-copy-dawnbreaker-banishes-a-slain-undead", delegate { DawnbreakerCase(config, Spectre, true); });
            test("slain-copy-dawnbreaker-leaves-a-slain-living-creature", delegate { DawnbreakerCase(config, Crab, false); });
        }

        private static void TalonLordCase(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                ServerCard lord = f.Create(TalonLord, me, GameZoneName.CreatureBoard);
                ServerCard victim = f.Create(Crab, enemy, GameZoneName.CreatureBoard);
                f.EndTurn(); f.EndTurn();
                int before = Crabs(f, me);
                f.Attack(lord, victim, me);
                Require(lord.CurrentGameZoneName == GameZoneName.CreatureBoard, "Setup: Night Talon Lord died in the fight.");
                Require(Crabs(f, me) == before + 1 && !f.CemeteryHas(enemy, Crab),
                    "Night Talon Lord slew a Mudcrab: Mudcrabs on his side " + before + " -> " + Crabs(f, me)
                    + ", in the opponent's discard pile: " + f.CemeteryHas(enemy, Crab) + ".");
            }
        }

        private static void DawnbreakerCase(GameConfiguration config, int victimId, bool undead)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                ServerCard wielder = f.Create(Crab, me, GameZoneName.CreatureBoard);
                ServerCard victim = f.Create(victimId, enemy, GameZoneName.CreatureBoard);
                ServerCard sword = f.Create(Dawnbreaker, me, GameZoneName.Hand);
                f.EndTurn(); f.EndTurn();
                f.Mana(me, 30); f.Refresh(me);
                f.PlayEquip(sword, wielder, me);
                f.Attack(wielder, victim, me);
                Require(wielder.CurrentGameZoneName == GameZoneName.CreatureBoard && victim.CurrentGameZoneName != GameZoneName.CreatureBoard,
                    "Setup: the fight didn't end with only the victim dead (wielder " + wielder.CurrentGameZoneName + ", victim " + victim.CurrentGameZoneName + ").");
                bool inDiscard = f.CemeteryHas(enemy, victimId);
                Require(inDiscard != undead, (undead ? "An Undead victim of Dawnbreaker wasn't banished" : "A living victim of Dawnbreaker left the discard pile")
                    + ": in the opponent's discard pile " + inDiscard + ", victim zone " + victim.CurrentGameZoneName + ".");
            }
        }

        private static int Crabs(OriginalTargetedSummonTests.LifecycleFixture f, int owner)
        {
            return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == Crab; }, f.Sim.Players[owner].NetId, GameZoneName.CreatureBoard).Count;
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
