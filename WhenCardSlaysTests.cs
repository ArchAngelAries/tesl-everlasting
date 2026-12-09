using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-72: the WhenCardSlays event (OfflineSlayEvents). Inciter = the card that killed, EventTarget = the dead card, raised once
    // per death at the game's kill sites, on either turn (OfflineSlayEvents.EveryKill). Each test runs in both seats.
    public static class WhenCardSlaysTests
    {
        private const int Crab = 620729069, Leviathan = 1427457192, Renegade = -296994425, Firebolt = -1865755971;
        private const int Roll = 1843354014, Poison = -2121511460, Alisanne = 130852977, Sanctuary = -587717065, Weeding = 1993884933;
        private const int AnimatedItem = -533423601;   // the first item Weeding the Garden equips (its first effect's EventTarget)
        private delegate void Body(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at);

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            // "When a creature eats Sweet Roll, heal that creature." On my turn the enemy's wounded Leviathan kills my Roll (a Destroy
            // with the Leviathan as the killer; a Roll can't attack): a kill off the eater's turn, healed with every kill, not with the
            // narrower rule (only where Slay fires).
            Seats(config, test, "when-card-slays-sweet-roll-heals-its-eater-off-its-turn", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                foreach (bool everyKill in new bool[] { true, false })
                {
                    ServerCard roll = f.Create(Roll, me, GameZoneName.CreatureBoard);
                    ServerCard eater = f.Create(Leviathan, enemy, GameZoneName.CreatureBoard);
                    Wound(f, eater, 4);
                    bool before = OfflineSlayEvents.EveryKill; OfflineSlayEvents.EveryKill = everyKill;
                    try { Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) { CardActions.Destroy.StaticExecute(gs, new List<ServerCard> { roll }, eater, -1, false); }); }
                    finally { OfflineSlayEvents.EveryKill = before; }
                    Require(Gone(roll), "Sweet Roll didn't die" + at);
                    int expected = everyKill ? 8 : 4;
                    Require(eater.CurrentHealth == expected, "Sweet Roll eaten off the eater's turn (every kill " + everyKill + ")" + at + ": eater health " + eater.CurrentHealth + ", expected " + expected);
                }
            });
            // "When you have killed 6 creatures with Lethal, win the game." Counts a Lethal kill by my creature on my turn and on the
            // enemy's turn; not a kill without Lethal, and not the enemy's Lethal kill.
            Seats(config, test, "when-card-slays-test-the-poison-counts-lethal-kills", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard poison = f.Create(Poison, me, GameZoneName.SupportBoard);
                ServerCard lethal = Lethal(f, f.Create(Crab, me, GameZoneName.CreatureBoard));
                ServerCard big = f.Create(Leviathan, me, GameZoneName.CreatureBoard);
                ServerCard victim1 = f.Create(Crab, enemy, GameZoneName.CreatureBoard), victim2 = f.Create(Crab, enemy, GameZoneName.CreatureBoard);
                ServerCard theirLethal = Lethal(f, f.Create(Crab, enemy, GameZoneName.CreatureBoard));
                ServerCard myVictim = f.Create(Leviathan, me, GameZoneName.CreatureBoard);
                f.EndTurn(); f.EndTurn();
                f.Refresh(me); f.Attack(lethal, victim1, me); Settle(f);
                Require(Count(poison) == 1, "Lethal kill on my turn" + at + ": count " + Count(poison) + ", expected 1");
                f.Refresh(me); f.Attack(big, victim2, me); Settle(f);
                Require(Count(poison) == 1, "Kill without Lethal" + at + ": count " + Count(poison) + ", expected 1");
                f.EndTurn();
                // the enemy's turn: their Lethal Mudcrab attacks my Leviathan (their Lethal kill, not mine)
                f.Refresh(enemy); f.Attack(theirLethal, myVictim, enemy); Settle(f);
                Require(Gone(myVictim) && Count(poison) == 1, "The enemy's Lethal kill" + at + ": count " + Count(poison) + ", expected 1");
                ServerCard attacker = f.Create(Leviathan, enemy, GameZoneName.CreatureBoard);
                ServerCard blocker = Lethal(f, f.Create(Crab, me, GameZoneName.CreatureBoard));
                f.EndTurn(); f.EndTurn();
                // the enemy's turn again: their Leviathan attacks my Lethal Mudcrab, which kills it in return (my Lethal kill, their turn)
                f.Refresh(enemy); f.Attack(attacker, blocker, enemy); Settle(f);
                Require(Gone(attacker) && Count(poison) == 2, "My Lethal kill on the enemy's turn" + at + ": count " + Count(poison) + ", expected 2");
            });
            // Six Lethal kills win; a second hit on a creature that is already dying doesn't count.
            Seats(config, test, "when-card-slays-test-the-poison-wins-at-six-and-counts-each-death-once", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard poison = f.Create(Poison, me, GameZoneName.SupportBoard);
                ServerCard killer = Lethal(f, f.Create(Crab, me, GameZoneName.CreatureBoard)), second = Lethal(f, f.Create(Crab, me, GameZoneName.CreatureBoard));
                for (int n = 0; n < 5; n++)
                {
                    ServerCard victim = f.Create(Leviathan, enemy, GameZoneName.CreatureBoard);
                    Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) {
                        CardActions.Damage.StaticExecuteSingleTarget(gs, killer, victim, 1, false, new HistoryItem());
                        CardActions.Damage.StaticExecuteSingleTarget(gs, second, victim, 1, false, new HistoryItem());   // already dying
                    });
                    Require(Count(poison) == n + 1, "Kill " + (n + 1) + " (hit twice)" + at + ": count " + Count(poison));
                }
                Require(f.Sim.WinnerId != f.Sim.Players[me].NetId, "Won before the sixth kill" + at);
                ServerCard last = f.Create(Leviathan, enemy, GameZoneName.CreatureBoard);
                Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) { CardActions.Damage.StaticExecuteSingleTarget(gs, killer, last, 1, false, new HistoryItem()); });
                for (int tick = 0; tick < 200 && f.Sim._gameState.GamePhase != GamePhase.Results; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
                Require(f.Sim.WinnerId == f.Sim.Players[me].NetId, "Six Lethal kills" + at + ": count " + Count(poison) + ", phase " + f.Sim._gameState.GamePhase + ", winner is me " + (f.Sim.WinnerId == f.Sim.Players[me].NetId));
            });
            // "+1 max magicka for each enemy killed by your creatures on your turn" (her count): yes on my turn, no on the enemy's.
            Seats(config, test, "when-card-slays-alisanne-counts-kills-on-her-turn-only", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard alisanne = f.Create(Alisanne, me, GameZoneName.SupportBoard);
                ServerCard mine = f.Create(Leviathan, me, GameZoneName.CreatureBoard);
                ServerCard victim = f.Create(Crab, enemy, GameZoneName.CreatureBoard), attacker = f.Create(Crab, enemy, GameZoneName.CreatureBoard);
                f.EndTurn(); f.EndTurn();
                int before = Bonus(alisanne);
                f.Refresh(me); f.Attack(mine, victim, me); Settle(f);
                Require(Bonus(alisanne) == before + 1, "Alisanne, kill on my turn" + at + ": " + before + " -> " + Bonus(alisanne));
                f.EndTurn();
                f.Refresh(enemy); f.Attack(attacker, mine, enemy); Settle(f);   // my Leviathan kills the attacking Mudcrab on the enemy's turn
                Require(Gone(attacker) && Bonus(alisanne) == before + 1, "Alisanne, kill on the enemy's turn" + at + ": " + Bonus(alisanne));
            });
            // "When a friendly creature Slays, it receives its reward an extra time." Pahmar-raht Renegade (Slay: draw a card) draws
            // 1 card with no Sanctuary, 2 with one, 3 with two (each in a fresh match).
            for (int count = 0; count <= 2; count++)
            {
                int sanctuaries = count;
                Seats(config, test, "when-card-slays-brotherhood-sanctuary-" + sanctuaries + "-slay-reward-x" + (1 + sanctuaries), delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                    for (int n = 0; n < sanctuaries; n++) f.Create(Sanctuary, me, GameZoneName.SupportBoard);
                    ServerCard renegade = f.Create(Renegade, me, GameZoneName.CreatureBoard);
                    ServerCard victim = f.Create(Crab, enemy, GameZoneName.CreatureBoard);
                    victim.SetAttribute(AttributeType.Attack, 0);
                    f.EndTurn(); f.EndTurn();
                    if (victim.CurrentHealth > 1) Wound(f, victim, victim.CurrentHealth - 1);
                    int hand = f.HandCount(me);
                    f.Refresh(me); f.Attack(renegade, victim, me); Settle(f);
                    Require(Gone(victim) && f.HandCount(me) == hand + 1 + sanctuaries,
                        "Slay with " + sanctuaries + " Sanctuaries" + at + ": hand " + hand + " -> " + f.HandCount(me) + ", expected +" + (1 + sanctuaries));
                });
            }
            // "When a friendly creature slays an Animated Item and survives, it equips that item." Its graph equips a new copy and banishes
            // the slain item's discard copy, so the dead item must already be in the discard pile when the effect runs (fix A, 305ffab),
            // and the Inciter must be on the board: a slayer that died in the same fight gets nothing, and the copy stays.
            Seats(config, test, "when-card-slays-weeding-the-garden-equips-a-survivor-only", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                f.Create(Weeding, me, GameZoneName.SupportBoard);
                ServerCard survivor = f.Create(Leviathan, me, GameZoneName.CreatureBoard), trader = f.Create(Crab, me, GameZoneName.CreatureBoard);
                ServerCard item1 = f.Create(AnimatedItem, enemy, GameZoneName.CreatureBoard), item2 = f.Create(AnimatedItem, enemy, GameZoneName.CreatureBoard);
                f.EndTurn(); f.EndTurn();
                int items = Items(f, me);
                f.Refresh(me); f.Attack(survivor, item1, me); Settle(f);
                Require(Gone(item1) && Items(f, me) == items + 1, "Weeding, clean kill" + at + ": my items " + items + " -> " + Items(f, me));
                Require(InDiscard(f, enemy, AnimatedItem) == 0, "Weeding, clean kill" + at + ": the slain item's discard copy wasn't banished (" + InDiscard(f, enemy, AnimatedItem) + " in the discard pile)");
                if (trader.CurrentHealth > 1) Wound(f, trader, trader.CurrentHealth - 1);   // dies to any hit back
                Require(item2.QueryAttribute(AttributeType.Attack).Value > 0, "The Animated Item has no power to trade with" + at);
                if (item2.CurrentHealth > 1) Wound(f, item2, item2.CurrentHealth - 1);
                int before = Items(f, me);
                f.Refresh(me); f.Attack(trader, item2, me); Settle(f);
                Require(Gone(trader) && Gone(item2) && Items(f, me) == before,
                    "Weeding, even trade" + at + ": my items " + before + " -> " + Items(f, me) + " (expected no item)");
                Require(InDiscard(f, enemy, AnimatedItem) == 1, "Weeding, even trade" + at + ": " + InDiscard(f, enemy, AnimatedItem) + " Animated Items in the discard pile, expected 1 (not banished)");
            });
            // Census: every death with a killer raises exactly one event, with Inciter = the killer and EventTarget = the dead card,
            // while the dead card is still on the board (before it is discarded); a death with no killer raises none. One kill on each
            // path the game raises Slay at: attack, a Lethal trade (both die), Destroy one, Destroy many, an action's damage.
            Seats(config, test, "when-card-slays-census-one-event-per-death-with-a-killer", delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at) {
                ServerCard big = f.Create(Leviathan, me, GameZoneName.CreatureBoard), lethal = Lethal(f, f.Create(Crab, me, GameZoneName.CreatureBoard));
                ServerCard a = f.Create(Crab, enemy, GameZoneName.CreatureBoard), b = f.Create(Leviathan, enemy, GameZoneName.CreatureBoard);
                ServerCard c = f.Create(Crab, enemy, GameZoneName.CreatureBoard), d = f.Create(Crab, enemy, GameZoneName.CreatureBoard);
                ServerCard e = f.CreateIn(Crab, enemy, GameZoneName.CreatureBoard, 1), g = f.CreateIn(Crab, enemy, GameZoneName.CreatureBoard, 1), h = f.CreateIn(Crab, enemy, GameZoneName.CreatureBoard, 1);
                ServerCard bolt = f.Create(Firebolt, me, GameZoneName.Hand);
                f.EndTurn(); f.EndTurn();
                List<OfflineSlayEvents.Raise> record = new List<OfflineSlayEvents.Raise>();
                OfflineSlayEvents.Record = record;
                try
                {
                    f.Refresh(me); f.Attack(big, a, me); Settle(f);
                    f.Refresh(me); f.Attack(lethal, b, me); Settle(f);
                    Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) { CardActions.Destroy.StaticExecuteSingleTarget(gs, c, big, -1, false); });
                    Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) { CardActions.Destroy.StaticExecute(gs, new List<ServerCard> { d, e }, big, -1, false); });
                    f.Mana(me, 20); f.Refresh(me); f.Play(bolt, g, me); Settle(f);
                    Kill(f, delegate(ServerEffectUtilities.TriggerGameState gs) { CardActions.Destroy.StaticExecute(gs, new List<ServerCard> { h }, null, -1, false); });
                }
                finally { OfflineSlayEvents.Record = null; }
                ServerCard[][] expected = new ServerCard[][] { new ServerCard[] { big, a }, new ServerCard[] { lethal, b }, new ServerCard[] { b, lethal },
                    new ServerCard[] { big, c }, new ServerCard[] { big, d }, new ServerCard[] { big, e }, new ServerCard[] { bolt, g } };
                ServerCard[] all = new ServerCard[] { a, b, lethal, c, d, e, g, h };
                int deaths = 0; foreach (ServerCard x in all) if (Gone(x)) deaths++;
                int matched = 0, onBoard = 0;
                foreach (ServerCard[] pair in expected)
                    if (record.Exists(delegate(OfflineSlayEvents.Raise r) { return r.Killer == pair[0] && r.Dead == pair[1]; })) matched++;
                foreach (OfflineSlayEvents.Raise r in record) if (r.DeadZone == GameZoneName.CreatureBoard) onBoard++;
                string census = "ENG-72 CENSUS" + at + ": deaths " + deaths + ", with a killer " + expected.Length + ", events " + record.Count
                    + ", matching killer and dead " + matched + ", dead still on the board when raised " + onBoard + ", events for the death with no killer "
                    + record.FindAll(delegate(OfflineSlayEvents.Raise r) { return r.Dead == h; }).Count;
                UnityEngine.Debug.Log(census);
                Require(deaths == all.Length && record.Count == expected.Length && matched == expected.Length && onBoard == record.Count, census);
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
        private static ServerCard Lethal(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard card)
        { card.SetAttribute(AttributeType.Deathtouch, 1); Require(card.QueryAttribute(AttributeType.Deathtouch).Value > 0, "Lethal didn't stick"); return card; }
        private static void Wound(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard card, int amount)
        { f.Event(delegate { card.ModifyCurrentHealth(-amount, null, DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), true); }); }
        private static void Kill(OriginalTargetedSummonTests.LifecycleFixture f, Action<ServerEffectUtilities.TriggerGameState> kill)
        {
            f.Event(delegate { kill(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek())); });
            f.DrainEffects();
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim) || f.Sim._gameState.GamePhase == GamePhase.Results; });
        }
        // Lets the death step run after an attack (the attack helper returns before the dead leave the board).
        private static void Settle(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static bool Gone(ServerCard card) { return card.CurrentGameZoneName != GameZoneName.CreatureBoard || card.IsDying(); }
        private static int Count(ServerCard poison) { return poison.QueryAttribute(RareAttributeType.TestThePoisonTracker).Value; }
        private static int Bonus(ServerCard alisanne) { return alisanne.QueryAttribute(RareAttributeType.AlisanneBonusManaCount).Value; }
        private static int InDiscard(OriginalTargetedSummonTests.LifecycleFixture f, int player, int id)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, f.Sim.Players[player].NetId, GameZoneName.Cemetery).Count; }
        private static int Items(OriginalTargetedSummonTests.LifecycleFixture f, int player)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, f.Sim.Players[player].NetId, GameZoneName.ItemBoard).Count; }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
