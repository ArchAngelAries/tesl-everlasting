using System;
using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-60 (Nexus bug 1188453): the three released items with a Last Gasp, each of which finds the item's own discard copy
    // (IsDiscardCopy, Self) in its original graph:
    //   Heirloom Greatsword "Last Gasp: Returns to your hand."  Gateslayer Axe "Last Gasp: Return Gateslayer Axe to your hand."
    //   Stolen Pants "Summon: Summon a 0/1 Sheepish Dunmer in the other lane. Last Gasp: Give Sheepish Dunmer his pants."
    // The item must come back (or move to the Dunmer); the dead wielder stays dead.
    public static class ItemLastGaspTests
    {
        private const int Crab = 620729069, Leviathan = 1427457192, Wisp = -1865310602;
        private const int Greatsword = -1969527019, Axe = -2009306651, Pants = 125253507, Dunmer = 1234022777;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (int l in new int[] { 0, 1 })
            {
                int lane = l;
                // The player's case: the wielder attacks a creature; both die in the same fight (the case ENG-28 fix A orders).
                test("item-last-gasp-greatsword-wielder-and-target-die-lane" + lane, delegate { BothDie(config, Greatsword, lane); });
                test("item-last-gasp-axe-wielder-and-target-die-lane" + lane, delegate { BothDie(config, Axe, lane); });
                // The wielder is attacked and dies; the attacker lives.
                test("item-last-gasp-greatsword-wielder-killed-by-attacker-lane" + lane, delegate { Defender(config, Greatsword, lane); });
                test("item-last-gasp-axe-wielder-killed-by-attacker-lane" + lane, delegate { Defender(config, Axe, lane); });
                test("item-last-gasp-stolen-pants-move-to-the-dunmer-lane" + lane, delegate { StolenPants(config, lane); });
            }
        }

        private static void BothDie(GameConfiguration config, int item, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                ServerCard wisp = f.CreateIn(Wisp, me, GameZoneName.CreatureBoard, lane);
                ServerCard target = f.CreateIn(Crab, enemy, GameZoneName.CreatureBoard, lane);
                // The target wields a Heirloom Greatsword too (Mudcrab 2/1 -> 7/1), so it kills the wielder (Wisp 3/2 with
                // Greatsword +5/+0 = 8/2, with Gateslayer Axe +3/+3 = 6/5) and dies; its own Last Gasp tests the other seat.
                f.EndTurn();
                ServerCard theirs = f.Create(Greatsword, enemy, GameZoneName.Hand);
                f.Mana(enemy, 30); f.Refresh(enemy); f.PlayEquip(theirs, target, enemy);
                f.EndTurn();
                ServerCard weapon = f.Create(item, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me); f.PlayEquip(weapon, wisp, me);
                f.Attack(wisp, target, me);
                int theirSword = Count(f, enemy, GameZoneName.Hand, Greatsword), theirCrab = target.CurrentGameZoneName == GameZoneName.Hand ? 1 : 0;   // the decks are Mudcrabs: look at the target itself
                Check(f, me, item, wisp, "lane " + lane + ", the wielder attacked and both died (the target's Greatsword in its owner's hand " + theirSword
                    + ", the target in its owner's hand " + theirCrab + ")", target.CurrentGameZoneName != GameZoneName.CreatureBoard);
                Require(theirSword == 1 && theirCrab == 0, "The target's Greatsword (other seat) did not return alone: in its owner's hand Greatsword " + theirSword + ", the target " + theirCrab);
            }
        }

        private static void Defender(GameConfiguration config, int item, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                ServerCard knight = f.CreateIn(Wisp, me, GameZoneName.CreatureBoard, lane);
                ServerCard big = f.CreateIn(Leviathan, enemy, GameZoneName.CreatureBoard, lane);
                ServerCard weapon = f.Create(item, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me); f.PlayEquip(weapon, knight, me);
                f.EndTurn();
                f.Attack(big, knight, enemy);
                Check(f, me, item, knight, "lane " + lane + ", the wielder was attacked and died (the attacker " + (big.CurrentGameZoneName == GameZoneName.CreatureBoard ? "lived" : "died too") + ")", true);
            }
        }

        private static void Check(OriginalTargetedSummonTests.LifecycleFixture f, int me, int item, ServerCard wielder, string what, bool fixture)
        {
            bool dead = wielder.CurrentGameZoneName != GameZoneName.CreatureBoard;
            int itemsInHand = Count(f, me, GameZoneName.Hand, item), wieldersInHand = Count(f, me, GameZoneName.Hand, wielder.CardId),
                itemsInDiscard = Count(f, me, GameZoneName.Cemetery, item), wieldersInDiscard = Count(f, me, GameZoneName.Cemetery, wielder.CardId);
            string state = GameManager.Instance.GetCard(item).Name + ", " + what + ": wielder dead " + dead + "; in the hand: item " + itemsInHand + ", wielder " + wieldersInHand
                + "; in the discard pile: item " + itemsInDiscard + ", wielder " + wieldersInDiscard;
            UnityEngine.Debug.Log("ENG-60: " + state);
            Require(dead && fixture, "Fixture: " + state);
            Require(itemsInHand == 1 && wieldersInHand == 0 && itemsInDiscard == 0 && wieldersInDiscard == 1, "Wrong card returned: " + state);
        }

        // Stolen Pants on a creature: its Summon makes a Sheepish Dunmer in the other lane; when the wielder dies, the pants go to the Dunmer.
        private static void StolenPants(GameConfiguration config, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                ServerCard knight = f.CreateIn(Wisp, me, GameZoneName.CreatureBoard, lane);
                ServerCard big = f.CreateIn(Leviathan, enemy, GameZoneName.CreatureBoard, lane);
                ServerCard pants = f.Create(Pants, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me); f.PlayEquip(pants, knight, me);
                List<ServerCard> dunmers = f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == Dunmer; }, f.Sim.Players[me].NetId, GameZoneName.CreatureBoard);
                string summon = "Summon: " + dunmers.Count + " Sheepish Dunmer" + (dunmers.Count == 1 ? " in lane " + dunmers[0].CurrentLaneIndex : "");
                Require(dunmers.Count == 1 && dunmers[0].CurrentLaneIndex == 1 - lane, "Stolen Pants' Summon: " + summon);
                f.EndTurn();
                f.Attack(big, knight, enemy);
                ServerCard dunmer = dunmers[0];
                List<ServerCard> worn = OfflineItemTriggers.ItemsOf(f.Sim.CardCatalog, dunmer);
                bool dunmerWears = worn.Exists(delegate(ServerCard c) { return c.CardId == Pants; });
                string state = "Stolen Pants, lane " + lane + ": " + summon + "; wielder dead " + (knight.CurrentGameZoneName != GameZoneName.CreatureBoard)
                    + "; the Dunmer wears the pants " + dunmerWears + ", Dunmer power " + dunmer.QueryAttribute(AttributeType.Attack).Value + "/" + dunmer.CurrentHealth
                    + "; pants in the discard pile " + Count(f, me, GameZoneName.Cemetery, Pants) + ", Wisps in the hand " + Count(f, me, GameZoneName.Hand, Wisp);
                UnityEngine.Debug.Log("ENG-60: " + state);
                Require(knight.CurrentGameZoneName != GameZoneName.CreatureBoard, "Fixture: " + state);
                Require(dunmerWears && Count(f, me, GameZoneName.Hand, Wisp) == 0, "Stolen Pants' Last Gasp: " + state);
            }
        }

        private static int Count(OriginalTargetedSummonTests.LifecycleFixture f, int owner, GameZoneName zone, int id)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, f.Sim.Players[owner].NetId, zone).Count; }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
