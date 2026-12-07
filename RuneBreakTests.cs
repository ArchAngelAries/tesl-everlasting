using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-81: Varen Aquilarios ("When one of your runes breaks, you gain 5 health instead of drawing a card.") and The Ultimate
    // Heist ("Deal damage to your opponent destroying their front rune. Steal the card drawn from the rune."). Both set their
    // value on the avatar card; the rune break read only the player's value, and refused a player gain value.
    // Each test runs once for each seat (the second after one EndTurn).
    public static class RuneBreakTests
    {
        private const int Crab = 620729069, Librarian = 322740160, Varen = 372165261, Heist = 573251342;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("rune-break-varen-gains-health-instead-of-drawing", delegate {
                for (int seat = 0; seat < 2; seat++)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; if (seat == 1) f.EndTurn();
                    int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard prophecy = Top(f, NativeKeywordRules.LurkingCrocodileId, me);
                    ServerCard varen = f.Create(Varen, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me); f.PlayCreatureLane(varen, 0, me);
                    Require(varen.CurrentGameZoneName == GameZoneName.CreatureBoard && f.Avatar(me).QueryAttribute(AttributeType.GainHealthFromRuneBreak).Value == 5,
                        "Varen's aura is not on its avatar (seat " + seat + ").");
                    int hand = f.HandCount(me), deck = f.DeckCount(me);
                    // One rune, on Varen's owner's own turn: 30 -> 24 breaks the 25 rune, then +5.
                    DamageTo(f, me, 24);
                    Require(Runes(f, me) == 4 && f.Avatar(me).CurrentHealth == 29 && f.HandCount(me) == hand && f.DeckCount(me) == deck
                        && prophecy.CurrentGameZoneName == GameZoneName.Deck,
                        "Varen, one rune (seat " + seat + "): runes " + Runes(f, me) + ", health " + f.Avatar(me).CurrentHealth
                        + ", hand " + hand + "->" + f.HandCount(me) + ", deck " + deck + "->" + f.DeckCount(me) + ", Prophecy in " + prophecy.CurrentGameZoneName);
                    // Two runes at once, on the opponent's turn: 29 -> 14 breaks the 20 and 15 runes, then +5 twice.
                    f.EndTurn();
                    hand = f.HandCount(me); deck = f.DeckCount(me);
                    DamageTo(f, me, 14);
                    Require(Runes(f, me) == 2 && f.Avatar(me).CurrentHealth == 24 && f.HandCount(me) == hand && f.DeckCount(me) == deck
                        && prophecy.CurrentGameZoneName == GameZoneName.Deck,
                        "Varen, two runes (seat " + seat + "): runes " + Runes(f, me) + ", health " + f.Avatar(me).CurrentHealth
                        + ", hand " + hand + "->" + f.HandCount(me) + ", deck " + deck + "->" + f.DeckCount(me) + ", Prophecy in " + prophecy.CurrentGameZoneName);
                }
            });
            test("rune-break-varen-leaves-the-opponents-runes-alone", delegate {
                for (int seat = 0; seat < 2; seat++)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; if (seat == 1) f.EndTurn();
                    int me = s._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                    ServerCard varen = f.Create(Varen, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me); f.PlayCreatureLane(varen, 0, me);
                    Require(f.Avatar(enemy).QueryAttribute(AttributeType.GainHealthFromRuneBreak).Value == 0, "Varen's aura reached the enemy avatar.");
                    ServerCard top = Top(f, Librarian, enemy);
                    int hand = f.HandCount(enemy), deck = f.DeckCount(enemy);
                    DamageTo(f, enemy, 24);
                    Require(Runes(f, enemy) == 4 && f.Avatar(enemy).CurrentHealth == 24 && f.HandCount(enemy) == hand + 1 && f.DeckCount(enemy) == deck - 1
                        && top.CurrentGameZoneName == GameZoneName.Hand,
                        "Enemy rune with Varen on the other side (seat " + seat + "): health " + f.Avatar(enemy).CurrentHealth
                        + ", hand " + hand + "->" + f.HandCount(enemy) + ", drawn card in " + top.CurrentGameZoneName);
                }
            });
            test("rune-break-player-health-gain-value-no-longer-stops-the-match", delegate {
                for (int seat = 0; seat < 2; seat++)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; if (seat == 1) f.EndTurn();
                    int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    s.Players[me].SetAttribute(AttributeType.GainHealthFromRuneBreak, 3);
                    int hand = f.HandCount(me), deck = f.DeckCount(me);
                    DamageTo(f, me, 24);
                    Require(Runes(f, me) == 4 && f.Avatar(me).CurrentHealth == 27 && f.HandCount(me) == hand && f.DeckCount(me) == deck,
                        "A player gain value (seat " + seat + "): runes " + Runes(f, me) + ", health " + f.Avatar(me).CurrentHealth + ", hand " + hand + "->" + f.HandCount(me));
                }
            });
            test("rune-break-ultimate-heist-steals-the-rune-card", delegate {
                for (int seat = 0; seat < 2; seat++)
                for (int prophecyNext = 0; prophecyNext < 2; prophecyNext++)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; if (seat == 1) f.EndTurn();
                    int me = s._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                    string at = " (seat " + seat + ", Prophecy next " + prophecyNext + ")";
                    // The opponent's deck, top first: the rune card, then (in one variant) a Prophecy they must not be offered.
                    ServerCard next = prophecyNext == 1 ? Top(f, NativeKeywordRules.LurkingCrocodileId, enemy) : null;
                    ServerCard runeCard = Top(f, Librarian, enemy);
                    int theirHand = f.HandCount(enemy), theirDeck = f.DeckCount(enemy), theirRunes = Runes(f, enemy), myHand = f.HandCount(me);
                    ServerCard heist = f.Create(Heist, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me); f.Play(heist, null, me);
                    Require(Runes(f, enemy) == theirRunes - 1 && f.Avatar(enemy).CurrentHealth == 25, "The Heist didn't break exactly the front rune" + at
                        + ": runes " + theirRunes + "->" + Runes(f, enemy) + ", health " + f.Avatar(enemy).CurrentHealth);
                    Require(runeCard.CurrentGameZoneName == GameZoneName.Hand && runeCard.OwnerNetId == s.Players[me].NetId && f.HandCount(me) == myHand + 1,
                        "The rune card wasn't stolen" + at + ": in " + runeCard.CurrentGameZoneName + ", mine " + (runeCard.OwnerNetId == s.Players[me].NetId)
                        + ", my hand " + myHand + "->" + f.HandCount(me));
                    Require(f.HandCount(enemy) == theirHand && f.DeckCount(enemy) == theirDeck - 1
                        && s.CardCatalog.FindCardCount(GameZoneName.Prophecy, s.Players[enemy].NetId) == 0
                        && (next == null || next.CurrentGameZoneName == GameZoneName.Deck),
                        "The opponent also drew from the stolen rune" + at + ": hand " + theirHand + "->" + f.HandCount(enemy)
                        + ", deck " + theirDeck + "->" + f.DeckCount(enemy) + (next == null ? "" : ", next Prophecy in " + next.CurrentGameZoneName));
                    Require(f.Avatar(enemy).QueryAttribute(AttributeType.BlockDrawsFromRuneBreak).Value == 0, "The Heist's block outlived its rune" + at + ".");
                    if (next != null) continue;
                    // The block ends with that rune: two more runes at once (25 -> 14 breaks 20 and 15) draw two cards as normal.
                    theirHand = f.HandCount(enemy); theirDeck = f.DeckCount(enemy);
                    DamageTo(f, enemy, 14);
                    Require(Runes(f, enemy) == theirRunes - 3 && f.HandCount(enemy) == theirHand + 2 && f.DeckCount(enemy) == theirDeck - 2,
                        "Rune draws after the Heist" + at + ": runes " + Runes(f, enemy) + ", hand " + theirHand + "->" + f.HandCount(enemy));
                }
            });
        }

        private static int Runes(OriginalTargetedSummonTests.LifecycleFixture f, int player)
        { return f.Sim.Players[player].QueryAttribute(AttributeType.NumRunes).Value; }

        // Puts a new card on top of a deck (the card a rune break draws next).
        private static ServerCard Top(OriginalTargetedSummonTests.LifecycleFixture f, int id, int owner)
        {
            Simulation s = f.Sim; ServerCard result = null;
            f.Event(delegate { result = ServerCardCatalog.CreateCard(DecisionRestoration.State(s, s._turnStateStack.Peek()), id, false, GameZoneName.Deck, 0,
                CardInsertionType.Top, s.Players[owner].NetId, null, null); });
            List<ServerCard> deck = s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, s.Players[owner].NetId, GameZoneName.Deck);
            Require(result != null && deck.Count > 0 && deck[0] == result, "A card put on top of the deck isn't its top card: " + id);
            return result;
        }

        // Damages a player's avatar down to the given health, runs the rune-break step and lets the match settle.
        private static void DamageTo(OriginalTargetedSummonTests.LifecycleFixture f, int player, int health)
        {
            Simulation s = f.Sim;
            f.Event(delegate {
                PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null, s.Players[player], f.Avatar(player).CurrentHealth - health, -1);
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
