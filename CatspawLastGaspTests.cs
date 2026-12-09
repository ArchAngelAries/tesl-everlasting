using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-74: Telvanni Catspaw, "Last Gasp: Draw a card. If Telvanni Catspaw was sacrificed, draw two cards instead." Its original
    // rule draws 2 when the Last Gasp event's value is 1 and 1 when it is 0; DiscardCards now sends 1 for a sacrificed creature.
    // Each test runs in both seats; draws are counted from the owner's deck.
    public static class CatspawLastGaspTests
    {
        private const int Catspaw = -597507882, Crab = 620729069, Leviathan = 1427457192, Firebolt = -1865755971;
        private const int DrainBlood = 6794648, Mastermind = -1771848528, Greatsword = -1969527019;
        private delegate void Body(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at);

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            // A Destroy that says Sacrifice (32 original cards do): 2 cards.
            Seats(config, test, "catspaw-last-gasp-sacrificed-by-a-sacrifice-effect-draws-2", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard cat = f.Create(Catspaw, me, GameZoneName.CreatureBoard);
                int deck = f.DeckCount(me);
                Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) { CardActions.Destroy.StaticExecute(gs, new List<ServerCard> { cat }, null, -1, true); });
                Drawn(f, me, deck, cat, 2, "sacrifice effect" + at);
            });
            // Betray: Drain Blood on the enemy, then Catspaw sacrificed to its Betray: 2 cards.
            Seats(config, test, "catspaw-last-gasp-sacrificed-to-betray-draws-2", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard cat = f.Create(Catspaw, me, GameZoneName.CreatureBoard);
                ServerCard spell = f.Create(DrainBlood, me, GameZoneName.Hand);
                ServerCard foe = f.Create(Leviathan, enemy, GameZoneName.CreatureBoard);
                f.Mana(me, 12); f.Refresh(me);
                f.Play(spell, foe, me);
                int deck = f.DeckCount(me);
                f.Betray(spell, cat, me); Settle(f);
                Drawn(f, me, deck, cat, 2, "Betray" + at);
            });
            // Replaced when a creature is played into a full lane: 2 cards.
            Seats(config, test, "catspaw-last-gasp-replaced-in-a-full-lane-draws-2", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard cat = f.CreateIn(Catspaw, me, GameZoneName.CreatureBoard, 0);
                while (f.LaneCount(me, 0) < 4) f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                ServerCard big = f.Create(Leviathan, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                CardCommandList list = f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = big.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0, PositionIndex = 3 };
                play.DiscardCardNetUids.Add(cat.NetUid.Id);
                Require(CommandRestoration.ValidateDecision(play, list, f.Sim.CardCatalog, f.Sim.Players[me]), "Setup: the full-lane replacement is refused" + at);
                int deck = f.DeckCount(me);
                f.Sim.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
                f.Until(delegate { f.AnswerTargetPrompt(); return OriginalTargetedSummonTests.Ready(f.Sim) && f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                Settle(f);
                Require(big.CurrentGameZoneName == GameZoneName.CreatureBoard, "Setup: the new creature isn't on the board" + at);
                Drawn(f, me, deck, cat, 2, "full-lane replacement" + at);
            });
            // Deaths that aren't sacrifices: a plain Destroy, Firebolt's damage, and combat: 1 card each.
            Seats(config, test, "catspaw-last-gasp-other-deaths-draw-1", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard foe = f.Create(Leviathan, enemy, GameZoneName.CreatureBoard);
                ServerCard cat = f.Create(Catspaw, me, GameZoneName.CreatureBoard);
                int deck = f.DeckCount(me);
                Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) { CardActions.Destroy.StaticExecute(gs, new List<ServerCard> { cat }, foe, -1, false); });
                Drawn(f, me, deck, cat, 1, "Destroy" + at);
                cat = f.Create(Catspaw, enemy, GameZoneName.CreatureBoard);
                ServerCard bolt = f.Create(Firebolt, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                deck = f.DeckCount(enemy);
                f.Play(bolt, cat, me); Settle(f);
                Drawn(f, enemy, deck, cat, 1, "Firebolt (the enemy's Catspaw)" + at);
                cat = f.Create(Catspaw, me, GameZoneName.CreatureBoard);
                f.EndTurn(); f.EndTurn();
                deck = f.DeckCount(me);
                f.Refresh(me); f.Attack(cat, foe, me); Settle(f);
                Drawn(f, me, deck, cat, 1, "combat" + at);
            });
            // Necrom Mastermind's Summon triggers the Last Gasps of friendly creatures (its own event's value, 0): Catspaw draws 1 and lives.
            Seats(config, test, "catspaw-last-gasp-necrom-mastermind-draws-1", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard cat = f.Create(Catspaw, me, GameZoneName.CreatureBoard);
                ServerCard necrom = f.Create(Mastermind, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                int deck = f.DeckCount(me);
                f.PlayCreatureLane(necrom, 1, me); Settle(f);
                Require(necrom.CurrentGameZoneName == GameZoneName.CreatureBoard && cat.CurrentGameZoneName == GameZoneName.CreatureBoard,
                    "Setup: Mastermind " + necrom.CurrentGameZoneName + ", Catspaw " + cat.CurrentGameZoneName + at);
                Require(f.DeckCount(me) == deck - 1, "Necrom Mastermind" + at + ": deck " + deck + " -> " + f.DeckCount(me) + ", expected 1 card drawn");
            });
            // A Silenced Catspaw has no Last Gasp: nothing drawn, sacrificed or not (unchanged by ENG-74).
            Seats(config, test, "catspaw-last-gasp-silenced-draws-nothing-either-way", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                foreach (bool sacrificed in new bool[] { false, true })
                {
                    ServerCard cat = f.Create(Catspaw, me, GameZoneName.CreatureBoard);
                    f.Event(delegate { CardActions.Silence.StaticExecuteSingleTarget(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), null, cat, f.Sim.Players[me], -1); });
                    Require(cat.Silenced, "Setup: Catspaw isn't Silenced" + at);
                    int deck = f.DeckCount(me);
                    Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) { CardActions.Destroy.StaticExecute(gs, new List<ServerCard> { cat }, null, -1, sacrificed); });
                    Drawn(f, me, deck, cat, 0, "Silenced, sacrificed " + sacrificed + at);
                }
            });
            // An item's Last Gasp (Heirloom Greatsword) on a sacrificed wielder ends where it ends on a normal death.
            Seats(config, test, "catspaw-last-gasp-item-on-a-sacrificed-wielder-as-on-a-normal-death", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                string[] ends = new string[2];
                for (int run = 0; run < 2; run++)
                {
                    bool sacrificed = run == 1;
                    ServerCard wielder = f.Create(Leviathan, me, GameZoneName.CreatureBoard);
                    ServerCard sword = f.Create(Greatsword, me, GameZoneName.Hand);
                    f.Mana(me, 20); f.Refresh(me);
                    f.PlayEquip(sword, wielder, me); Settle(f);
                    Require(sword.CurrentGameZoneName == GameZoneName.ItemBoard, "Setup: the Greatsword isn't equipped (" + sword.CurrentGameZoneName + ")" + at);
                    int hand = f.HandCount(me), deck = f.DeckCount(me);
                    Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) { CardActions.Destroy.StaticExecute(gs, new List<ServerCard> { wielder }, null, -1, sacrificed); });
                    Settle(f);
                    ends[run] = sword.CurrentGameZoneName + ", hand " + (f.HandCount(me) - hand) + ", deck " + (f.DeckCount(me) - deck);
                }
                Require(ends[0] == ends[1], "Greatsword" + at + ": normal death " + ends[0] + "; sacrificed " + ends[1]);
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
        private static void Drawn(OriginalTargetedSummonTests.LifecycleFixture f, int owner, int deckBefore, ServerCard cat, int expected, string what)
        {
            Require(cat.CurrentGameZoneName != GameZoneName.CreatureBoard, "Setup: Catspaw didn't die (" + what + ")");
            Require(f.DeckCount(owner) == deckBefore - expected,
                "Catspaw, " + what + ": deck " + deckBefore + " -> " + f.DeckCount(owner) + ", expected " + expected + " card" + (expected == 1 ? "" : "s") + " drawn");
        }
        private static void Kill(OriginalTargetedSummonTests.LifecycleFixture f, Action<ServerEffectUtilities.TriggerGameState> kill)
        {
            f.Event(delegate { kill(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek())); });
            f.DrainEffects();
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static void Settle(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
