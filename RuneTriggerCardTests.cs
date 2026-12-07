using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-123: every loaded card with a rune-break trigger (WhenCardBreaksRune or WhenProphecyDrawnOffRuneBreak), apart from
    // Varen Aquilarios and The Ultimate Heist (RuneBreakTests). Each test plays the card for the player whose turn it is, in
    // both seats, and breaks an enemy rune and (where the text names only enemy runes) one of the owner's own runes.
    // Expected results come from each card's text; the detail of a failure gives the measured values.
    public static class RuneTriggerCardTests
    {
        private const int Crab = 620729069, Crocodile = 794235553;
        private delegate void Check(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at);

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            // "After an enemy rune is destroyed, you gain 3 health." (AfterRuneBreaks)
            Card(config, test, "rune-trigger-dawnstar-healer-gains-3-on-enemy-rune", -14129695, GameZoneName.CreatureBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                DamageTo(f, me, 26);   // room under 30, no rune
                DamageTo(f, enemy, 24);
                Require(f.Avatar(me).CurrentHealth == 29, "Dawnstar Healer, enemy rune" + at + ": my health 26 -> " + f.Avatar(me).CurrentHealth + " (expected 29)");
                DamageTo(f, me, 24);
                Require(f.Avatar(me).CurrentHealth == 24, "Dawnstar Healer, my own rune" + at + ": my health " + f.Avatar(me).CurrentHealth + " (expected 24, no gain)");
            });
            // "After an enemy rune is destroyed, deal 1 damage to your opponent." (AfterRuneBreaks)
            Card(config, test, "rune-trigger-relentless-raider-deals-1-on-enemy-rune", 2044566273, GameZoneName.CreatureBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                DamageTo(f, enemy, 24);
                Require(f.Avatar(enemy).CurrentHealth == 23, "Relentless Raider, enemy rune" + at + ": enemy health " + f.Avatar(enemy).CurrentHealth + " (expected 23)");
                DamageTo(f, me, 24);
                Require(f.Avatar(enemy).CurrentHealth == 23, "Relentless Raider, my own rune" + at + ": enemy health " + f.Avatar(enemy).CurrentHealth + " (expected 23)");
            });
            // "When an enemy rune is destroyed, draw a card."
            Card(config, test, "rune-trigger-ulfrics-housecarl-draws-on-enemy-rune", -1039106056, GameZoneName.CreatureBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                HandGain(f, me, enemy, 1, 1, "Ulfric's Housecarl" + at);
            });
            // "When your opponent loses a rune, put a random 0-cost card in your hand."
            Card(config, test, "rune-trigger-moonstone-relic-adds-card-on-enemy-rune", -1063638264, GameZoneName.SupportBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                HandGain(f, me, enemy, 1, 1, "Moonstone Relic" + at);
            });
            // "When an enemy rune is destroyed, Invade."
            Card(config, test, "rune-trigger-widow-daedra-invades-on-enemy-rune", -44631800, GameZoneName.CreatureBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                int before = Gates(f, me);
                DamageTo(f, enemy, 24);
                int afterEnemy = Gates(f, me);
                DamageTo(f, me, 24);
                Require(afterEnemy == before + 1 && Gates(f, me) == afterEnemy, "Widow Daedra" + at + ": my Oblivion Gates " + before + " -> " + afterEnemy
                    + " (enemy rune, expected +1) -> " + Gates(f, me) + " (my rune, expected no change)");
            });
            // "When an enemy rune is destroyed, Morthal Executioner gains +2/+0."
            Card(config, test, "rune-trigger-morthal-executioner-gains-on-enemy-rune", -433251899, GameZoneName.CreatureBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                PowerGain(f, me, enemy, card, 2, 0, "Morthal Executioner" + at);
            });
            // "When a rune is destroyed, Cadwell the Soul Shriven gains +1/+0." (either player's)
            Card(config, test, "rune-trigger-cadwell-gains-on-any-rune", 651795925, GameZoneName.CreatureBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                PowerGain(f, me, enemy, card, 1, 1, "Cadwell the Soul Shriven" + at);
            });
            // "When a friendly creature destroys an enemy rune, equip it with a random item."
            test("rune-trigger-haafingar-marauder-equips-the-rune-breaker", delegate {
                for (int seat = 0; seat < 2; seat++)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; if (seat == 1) f.EndTurn();
                    int me = s._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me; string at = " (seat " + seat + ")";
                    f.CreateIn(-1773594582, me, GameZoneName.CreatureBoard, 0);
                    ServerCard breaker = f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 1);
                    f.EndTurn(); f.EndTurn();   // the Mudcrab can attack
                    DamageTo(f, enemy, 26);
                    int items = Items(f, me);
                    f.Attack(breaker, f.Avatar(enemy), me);
                    Require(Runes(f, enemy) == 4 && Items(f, me) == items + 1, "Haafingar Marauder" + at + ": enemy runes " + Runes(f, enemy)
                        + ", my items " + items + " -> " + Items(f, me) + " (expected +1 on the Mudcrab that broke the rune)");
                }
            });
            // "When your opponent draws a Prophecy from a rune being destroyed, draw a card." / "... put a 1/2 Septim Guardsman with Guard into your hand."
            ProphecyCard(config, test, "rune-trigger-dark-guardian-draws-on-enemy-rune-prophecy", -2143369120, "Dark Guardian");
            ProphecyCard(config, test, "rune-trigger-phalanx-exemplar-adds-guardsman-on-enemy-rune-prophecy", -1351610495, "Phalanx Exemplar");
            // Story cards (battle supports, source AI), compared with their original graphs.
            // Uther Nere: an enemy rune (EventTarget an enemy of Self) gives its owner a random 0-cost card.
            Card(config, test, "rune-trigger-uther-nere-adds-card-on-enemy-rune", -543502368, GameZoneName.SupportBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                HandGain(f, me, enemy, 1, 1, "Uther Nere" + at);
            });
            // Forelhost Poison: its owner's own rune (EventTarget a friend of Self) adds 1 to ForelhostPoisonTracker (starts at 1).
            Card(config, test, "rune-trigger-forelhost-poison-counts-own-runes", 469140646, GameZoneName.SupportBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                int start = card.QueryAttribute(RareAttributeType.ForelhostPoisonTracker).Value;
                DamageTo(f, enemy, 24);
                int afterEnemy = card.QueryAttribute(RareAttributeType.ForelhostPoisonTracker).Value;
                DamageTo(f, me, 24);
                int afterOwn = card.QueryAttribute(RareAttributeType.ForelhostPoisonTracker).Value;
                Require(afterEnemy == start && afterOwn == start + 1, "Forelhost Poison" + at + ": tracker " + start + " -> " + afterEnemy
                    + " (enemy rune, expected no change) -> " + afterOwn + " (my rune, expected +1)");
            });
            // Crime Spree's Vandalism task: set to 1 when a card friendly to Self (Inciter) breaks a rune of the Inciter's enemy.
            // A rune broken by damage with no source has the avatar itself as the Inciter (ENG-123), so only the creature variant
            // has a friendly breaker: my Mudcrab breaks the enemy rune (task done); the enemy's Mudcrab breaking mine does nothing.
            Card(config, test, "rune-trigger-crime-spree-vandalism-on-enemy-rune", -1138979531, GameZoneName.SupportBoard, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, string at) {
                DamageTo(f, me, 24);
                int afterOwn = card.QueryAttribute(RareAttributeType.CrimeSpreeVandalism).Value;
                DamageTo(f, enemy, 24);
                int afterEnemy = card.QueryAttribute(RareAttributeType.CrimeSpreeVandalism).Value;
                int expected = fromCreature ? 1 : 0;
                Require(afterOwn == 0 && afterEnemy == expected && f.Sim._gameState.GamePhase != GamePhase.Results, "Crime Spree" + at + ": Vandalism " + afterOwn
                    + " after my rune (expected 0), " + afterEnemy + " after the enemy rune (expected " + expected + "), phase " + f.Sim._gameState.GamePhase);
            });
            // The second Haafingar Marauder id (same graph as -1773594582).
            Marauder(config, test, "rune-trigger-haafingar-marauder-275431610-equips-the-rune-breaker", -275431610);
        }

        // Each card test runs twice: the rune broken by damage with no source card, then by damage from a creature of the other side
        // (a Mudcrab; the avatar's LastDamagedByCard, which the old event passed as its target: ENG-123).
        private static bool fromCreature;
        private static void Card(GameConfiguration config, Action<string, Action> test, string name, int id, GameZoneName zone, Check check)
        {
            CardOnce(config, test, name, id, zone, check, false);
            CardOnce(config, test, name + "-by-a-creature", id, zone, check, true);
        }
        private static void CardOnce(GameConfiguration config, Action<string, Action> test, string name, int id, GameZoneName zone, Check check, bool byCreature)
        {
            test(name, delegate {
                fromCreature = byCreature;
                try {
                for (int seat = 0; seat < 2; seat++)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; if (seat == 1) f.EndTurn();
                    int me = s._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                    ServerCard card = zone == GameZoneName.SupportBoard ? f.Create(id, me, zone) : f.CreateIn(id, me, zone, 0);
                    Require(card.CurrentGameZoneName == zone, "Card " + id + " isn't in play.");
                    if (byCreature) { breakers[0] = f.CreateIn(Crab, 0, GameZoneName.CreatureBoard, 1); breakers[1] = f.CreateIn(Crab, 1, GameZoneName.CreatureBoard, 1); }
                    try { check(f, me, enemy, card, " (seat " + seat + (byCreature ? ", rune broken by a creature" : "") + ")"); }
                    finally { breakers[0] = breakers[1] = null; }
                }
                } finally { fromCreature = false; }   // the flag must not reach the next test
            });
        }
        private static readonly ServerCard[] breakers = new ServerCard[2];

        // Hand change of the card's owner: an enemy rune (the trigger's card), then the owner's own rune (its normal rune draw only).
        private static void HandGain(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, int onEnemyRune, int onOwnRune, string at)
        {
            int hand = f.HandCount(me);
            DamageTo(f, enemy, 24);
            int afterEnemy = f.HandCount(me);
            DamageTo(f, me, 24);
            Require(afterEnemy == hand + onEnemyRune && f.HandCount(me) == afterEnemy + onOwnRune, at + ": my hand " + hand + " -> " + afterEnemy
                + " (enemy rune, expected +" + onEnemyRune + ") -> " + f.HandCount(me) + " (my rune, expected +" + onOwnRune + ", its rune draw)");
        }

        private static void PowerGain(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, ServerCard card, int onEnemyRune, int onOwnRune, string at)
        {
            int power = card.QueryAttribute(AttributeType.Attack).Value;
            DamageTo(f, enemy, 24);
            int afterEnemy = card.QueryAttribute(AttributeType.Attack).Value;
            DamageTo(f, me, 24);
            int afterOwn = card.QueryAttribute(AttributeType.Attack).Value;
            Require(afterEnemy == power + onEnemyRune && afterOwn == afterEnemy + onOwnRune, at + ": power " + power + " -> " + afterEnemy
                + " (enemy rune, expected +" + onEnemyRune + ") -> " + afterOwn + " (my rune, expected +" + onOwnRune + ")");
        }

        private static void ProphecyCard(GameConfiguration config, Action<string, Action> test, string name, int id, string label)
        {
            test(name, delegate {
                for (int seat = 0; seat < 2; seat++)
                for (int prophecy = 0; prophecy < 2; prophecy++)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; if (seat == 1) f.EndTurn();
                    int me = s._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                    string at = " (seat " + seat + ", Prophecy " + prophecy + ")";
                    f.CreateIn(id, me, GameZoneName.CreatureBoard, 0);
                    if (prophecy == 1) Top(f, Crocodile, enemy);
                    int hand = f.HandCount(me);
                    f.Event(delegate {
                        PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null, s.Players[enemy], f.Avatar(enemy).CurrentHealth - 24, -1);
                        DecisionRestoration.CheckForRuneBreaks(s);
                    });
                    f.DrainEffects();
                    // The enemy's Prophecy window: the enemy plays it (the native chooser), then the match settles.
                    for (int tick = 0; tick < 500 && !OriginalTargetedSummonTests.Ready(s); tick++)
                    {
                        TurnState top = s._turnStateStack.Peek();
                        if (s._turnStateStack.Count == 2 && top.Phase == TurnPhase.Interrupt && top.CurrentSequence == null && top.CurrentCommandItem != null
                            && s.PlayerServiceClients[top.ActivePlayerIndex]._decisionMessages.Count == 0)
                            s.PlayerServiceClients[top.ActivePlayerIndex]._decisionMessages.Enqueue(DecisionRestoration.ChooseDecision(s, top.CurrentCommandItem.CommandList));
                        LifecycleRestoration.FixedUpdate(s);
                    }
                    Require(OriginalTargetedSummonTests.Ready(s), label + at + ": the match didn't settle after the enemy's rune.");
                    Require(f.HandCount(me) == hand + prophecy, label + at + ": my hand " + hand + " -> " + f.HandCount(me) + " (expected +" + prophecy + ")");
                }
            });
        }

        private static void Marauder(GameConfiguration config, Action<string, Action> test, string name, int id)
        {
            test(name, delegate {
                for (int seat = 0; seat < 2; seat++)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; if (seat == 1) f.EndTurn();
                    int me = s._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me; string at = " (seat " + seat + ")";
                    f.CreateIn(id, me, GameZoneName.CreatureBoard, 0);
                    ServerCard breaker = f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 1);
                    f.EndTurn(); f.EndTurn();   // the Mudcrab can attack
                    DamageTo(f, enemy, 26);
                    int items = Items(f, me);
                    f.Attack(breaker, f.Avatar(enemy), me);
                    Require(Runes(f, enemy) == 4 && Items(f, me) == items + 1, "Haafingar Marauder " + id + at + ": enemy runes " + Runes(f, enemy)
                        + ", my items " + items + " -> " + Items(f, me) + " (expected +1 on the Mudcrab that broke the rune)");
                }
            });
        }

        private static int Runes(OriginalTargetedSummonTests.LifecycleFixture f, int player)
        { return f.Sim.Players[player].QueryAttribute(AttributeType.NumRunes).Value; }
        // Native Invade opens the Oblivion Gate on the creature board.
        private static int Gates(OriginalTargetedSummonTests.LifecycleFixture f, int player)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.OblivionGate); }, f.Sim.Players[player].NetId, GameZoneName.CreatureBoard).Count; }
        private static int Items(OriginalTargetedSummonTests.LifecycleFixture f, int player)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, f.Sim.Players[player].NetId, GameZoneName.ItemBoard).Count; }

        private static ServerCard Top(OriginalTargetedSummonTests.LifecycleFixture f, int id, int owner)
        {
            Simulation s = f.Sim; ServerCard result = null;
            f.Event(delegate { result = ServerCardCatalog.CreateCard(DecisionRestoration.State(s, s._turnStateStack.Peek()), id, false, GameZoneName.Deck, 0,
                CardInsertionType.Top, s.Players[owner].NetId, null, null); });
            Require(result != null, "Top card creation failed: " + id);
            return result;
        }

        // Damages a player's avatar down to the given health, runs the rune-break step and lets the match settle.
        private static void DamageTo(OriginalTargetedSummonTests.LifecycleFixture f, int player, int health)
        {
            Simulation s = f.Sim;
            f.Event(delegate {
                // the damage source: none, or (fromCreature) the other side's Mudcrab
                ServerCard source = fromCreature ? breakers[1 - player] : null;
                if (fromCreature) Require(source != null, "No creature to break the rune.");
                PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), source, s.Players[player], f.Avatar(player).CurrentHealth - health, -1);
                DecisionRestoration.CheckForRuneBreaks(s);
            });
            f.DrainEffects();
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(s);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
