using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-124: an action whose own effect moves it (Zaria's Poison and Paint Bucket return to the hand, Mine Cart goes to the
    // opponent's hand) stays where its effect put it; only an action still in play goes to the discard pile. Both seats.
    public static class SelfMovingActionTests
    {
        private const int Crab = 620729069, Firebolt = -1865755971;
        private const int Poison = 522832963, PaintBucket = 553654387, MineCart = 593989342, KwamaEgg = 1909777226, GoldenEgg = -571709705;
        private delegate void Body(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at);

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            // "Give all friendly creatures Lethal. Return Zaria's Poison to your hand and increase its cost by 1." Its graph returns it,
            // then adds a +1 cost debuff with as many stacks as the player's ZariasPoisonCounter (1 after the first play, 2 after the second).
            Seats(config, test, "self-moving-action-zarias-poison-returns-to-hand-at-cost-4", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard crab = f.Create(Crab, me, GameZoneName.CreatureBoard);
                ServerCard poison = f.Create(Poison, me, GameZoneName.Hand);
                int cost = Cost(poison);
                f.Mana(me, 12); f.Refresh(me);
                f.Play(poison, null, me); Settle(f);
                Require(crab.QueryAttribute(AttributeType.Deathtouch).Value > 0, "Zaria's Poison gave no Lethal" + at);
                Require(poison.CurrentGameZoneName == GameZoneName.Hand, "Zaria's Poison" + at + ": in " + poison.CurrentGameZoneName + ", expected the hand");
                Require(Cost(poison) == cost + 1, "Zaria's Poison" + at + ": cost " + cost + " -> " + Cost(poison) + ", expected " + (cost + 1) + " (the debuff survives)");
                Require(!InDiscard(f, me, Poison), "Zaria's Poison is also in the discard pile" + at);
            });
            // Played again in the same turn from the hand (after a new creature without Lethal arrives): back in the hand again,
            // at the cost its graph gives (base + counter 2), and the second play costs what the card showed.
            Seats(config, test, "self-moving-action-zarias-poison-played-twice-in-a-turn", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                f.Create(Crab, me, GameZoneName.CreatureBoard);
                ServerCard poison = f.Create(Poison, me, GameZoneName.Hand);
                int cost = Cost(poison);
                f.Mana(me, 20); f.Refresh(me);
                f.Play(poison, null, me); Settle(f);
                int mana = f.Sim.Players[me].QueryAttribute(AttributeType.Mana).Value, second = Cost(poison);
                // Its play rule needs a friendly creature without Lethal: not offered while every friendly creature has it.
                f.Refresh(me);
                Require(Offered(f, poison) == 0, "Zaria's Poison" + at + ": offered again while every friendly creature has Lethal");
                f.Create(Crab, me, GameZoneName.CreatureBoard);
                f.Refresh(me);
                Require(Offered(f, poison) != 0, "Zaria's Poison, second play" + at + ": not offered (zone " + poison.CurrentGameZoneName + ", cost " + second + ", magicka " + mana + ")");
                f.Play(poison, null, me); Settle(f);
                int paid = mana - f.Sim.Players[me].QueryAttribute(AttributeType.Mana).Value;
                Require(paid == second, "Zaria's Poison, second play" + at + ": paid " + paid + ", its cost was " + second);
                Require(poison.CurrentGameZoneName == GameZoneName.Hand && !InDiscard(f, me, Poison),
                    "Zaria's Poison, second play" + at + ": in " + poison.CurrentGameZoneName + ", expected the hand");
                Require(Cost(poison) == cost + 2, "Zaria's Poison, second play" + at + ": cost " + Cost(poison) + ", expected " + (cost + 2) + " (base + 2 plays)");
            });
            // Paint Bucket on a Kwama Egg: the egg becomes a Golden Kwama Egg, and the Bucket returns to the hand.
            Seats(config, test, "self-moving-action-paint-bucket-returns-to-hand", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard egg = f.Create(KwamaEgg, me, GameZoneName.CreatureBoard);
                ServerCard bucket = f.Create(PaintBucket, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                f.Play(bucket, egg, me); Settle(f);
                Require(OnBoard(f, me, GoldenEgg), "Setup: no Golden Kwama Egg after Paint Bucket" + at);
                Require(bucket.CurrentGameZoneName == GameZoneName.Hand && !InDiscard(f, me, PaintBucket),
                    "Paint Bucket" + at + ": in " + bucket.CurrentGameZoneName + ", expected the hand");
            });
            // Mine Cart moves a friendly creature to the other lane, then goes to the opponent's hand.
            Seats(config, test, "self-moving-action-mine-cart-goes-to-the-opponents-hand", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard crab = f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                ServerCard cart = f.Create(MineCart, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                f.Play(cart, crab, me); Settle(f);
                Require(crab.CurrentLaneIndex == 1, "Setup: Mine Cart didn't move the creature (lane " + crab.CurrentLaneIndex + ")" + at);
                Require(cart.CurrentGameZoneName == GameZoneName.Hand && cart.OwnerNetId == f.Sim.Players[enemy].NetId && !InDiscard(f, me, MineCart) && !InDiscard(f, enemy, MineCart),
                    "Mine Cart" + at + ": in " + cart.CurrentGameZoneName + " of " + (cart.OwnerNetId == f.Sim.Players[enemy].NetId ? "the opponent" : "its player") + ", expected the opponent's hand");
            });
            // An ordinary action still goes to the discard pile.
            Seats(config, test, "self-moving-action-ordinary-action-goes-to-the-discard-pile", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard target = f.Create(Crab, enemy, GameZoneName.CreatureBoard);
                ServerCard bolt = f.Create(Firebolt, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                f.Play(bolt, target, me); Settle(f);
                Require(bolt.CurrentGameZoneName == GameZoneName.Cemetery, "Firebolt" + at + ": in " + bolt.CurrentGameZoneName + ", expected the discard pile");
            });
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
        private static int Offered(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard card)
        {
            foreach (CardCommandState c in f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ValidCommands)
                if (c.CardNetUid == card.NetUid.Id) return c.ValidCardCommandMask;
            return 0;
        }
        private static int Cost(ServerCard card) { return card.QueryAttribute(AttributeType.ManaCost).Value; }
        private static bool InDiscard(OriginalTargetedSummonTests.LifecycleFixture f, int player, int id)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, f.Sim.Players[player].NetId, GameZoneName.Cemetery).Count > 0; }
        private static bool OnBoard(OriginalTargetedSummonTests.LifecycleFixture f, int player, int id)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, f.Sim.Players[player].NetId, GameZoneName.CreatureBoard).Count > 0; }
        private static void Settle(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
