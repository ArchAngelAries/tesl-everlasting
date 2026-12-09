using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-82: "If you started the game with no duplicate cards in your deck" (Siege of Stros M'Kai, Morokei, the Deathless, Seht's
    // Masterwork) reads the player's SingletonDeck. It is set at the start, from the deck the match starts with; a card and its
    // alternate version are one card (as the client's deck builder counts them). Both seats.
    public static class SingletonDeckTests
    {
        private const int Crab = 620729069, Leviathan = 1427457192;
        private const int Siege = -1921374145, Morokei = -78481545, Seht = 2082170389;
        private delegate void Body(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at);

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("singleton-deck-75-cards-sets-the-value", delegate {
                Seats(config, Unique(config, 75), delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at) {
                    Require(f.Sim.Players[me].StartingDeck.Count == 75, "Setup: starting deck " + f.Sim.Players[me].StartingDeck.Count + " cards" + at);
                    Require(Value(f, me) == 1, "75 different cards" + at + ": SingletonDeck " + Value(f, me) + ", expected 1");
                    Require(Value(f, other) == 0, "12 Mudcrabs" + at + ": SingletonDeck " + Value(f, other) + ", expected 0");
                });
            });
            test("singleton-deck-one-repeat-leaves-it-unset", delegate {
                List<int> deck = Unique(config, 74); deck.Add(deck[40]);
                Seats(config, deck, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at) {
                    Require(Value(f, me) == 0, "74 different cards and one repeat" + at + ": SingletonDeck " + Value(f, me) + ", expected 0");
                });
            });
            // Per head's ruling A: an alternate version counts as a copy of its base card, because the client's deck builder counts
            // them as one card (Inventory.CardType.NumBaseTypeUsedInDeck reads the base card's count).
            test("singleton-deck-alternate-version-is-a-copy-of-its-base-card", delegate {
                int alternate, baseId; AlternatePair(config, out alternate, out baseId);
                List<int> alone = Unique(config, 40, baseId); alone.Add(alternate);
                Seats(config, alone, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at) {
                    Require(Value(f, me) == 1, "40 different cards and the alternate " + alternate + " alone" + at + ": SingletonDeck " + Value(f, me) + ", expected 1");
                });
                List<int> pair = Unique(config, 40, baseId); pair.Add(alternate); pair.Add(baseId);
                Seats(config, pair, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at) {
                    Require(Value(f, me) == 0, "the alternate " + alternate + " and its base card " + baseId + " (the only repeat)" + at + ": SingletonDeck " + Value(f, me) + ", expected 0");
                });
            });
            // Siege of Stros M'Kai's play requirement is SingletonDeck > 0: offered with a singleton deck, never with a repeat.
            test("singleton-deck-siege-playable-only-with-no-duplicates", delegate {
                Both(config, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at, bool single) {
                    ServerCard siege = f.Create(Siege, me, GameZoneName.Hand);
                    f.Mana(me, 20); f.Refresh(me);
                    Require((Offered(f, siege) != 0) == single, "Siege of Stros M'Kai" + at + ": offered " + (Offered(f, siege) != 0) + ", expected " + single);
                });
            });
            // Morokei, the Deathless: "Summon: If you started the game with no duplicate cards in your deck, you gain 5 health and restore a rune."
            test("singleton-deck-morokei-heals-and-restores-a-rune-only-with-no-duplicates", delegate {
                Both(config, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at, bool single) {
                    PlayerState p = f.Sim.Players[me];
                    int runes = p.QueryAttribute(AttributeType.NumRunes).Value;
                    f.Event(delegate { f.Avatar(me).ModifyCurrentHealth(-6, null, DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), true); });
                    f.Until(delegate { return p.QueryAttribute(AttributeType.NumRunes).Value == runes - 1 && OriginalTargetedSummonTests.Ready(f.Sim); });
                    int health = f.Avatar(me).CurrentHealth;
                    ServerCard morokei = f.Create(Morokei, me, GameZoneName.Hand);
                    f.Mana(me, 20); f.Refresh(me);
                    Require(Offered(f, morokei) != 0, "Setup: Morokei not offered" + at + " (zone " + morokei.CurrentGameZoneName + ", cost " + Cost(morokei)
                        + ", magicka " + p.QueryAttribute(AttributeType.Mana).Value + ", runes " + p.QueryAttribute(AttributeType.NumRunes).Value
                        + ", phase " + f.Sim._turnStateStack.Peek().Phase + ", turn states " + f.Sim._turnStateStack.Count + ", active " + f.Sim._turnStateStack.Peek().ActivePlayerIndex
                        + ", hand " + f.HandCount(me) + ", lanes " + f.LaneCount(me, 0) + "/" + f.LaneCount(me, 1) + ")");
                    CardCommandState command = Command(f, morokei);
                    if (command.LaneTargets.Count > 0) f.PlayLane(morokei, command.LaneTargets[0], me); else f.Play(morokei, null, me);
                    Settle(f);
                    int gained = f.Avatar(me).CurrentHealth - health, restored = p.QueryAttribute(AttributeType.NumRunes).Value - (runes - 1);
                    Require(morokei.CurrentGameZoneName == GameZoneName.CreatureBoard, "Setup: Morokei in " + morokei.CurrentGameZoneName + at);
                    Require(gained == (single ? 5 : 0) && restored == (single ? 1 : 0),
                        "Morokei" + at + ": health +" + gained + ", runes +" + restored + ", expected +" + (single ? 5 : 0) + " and +" + (single ? 1 : 0));
                });
            });
            // Seht's Masterwork: "If you started the game with no duplicate cards in your deck, your cards cost 1 less."
            test("singleton-deck-seht-masterwork-discount-only-with-no-duplicates", delegate {
                Both(config, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at, bool single) {
                    ServerCard card = f.Create(Leviathan, me, GameZoneName.Hand);
                    int cost = Cost(card);
                    f.Create(Seht, me, GameZoneName.SupportBoard); Settle(f);
                    Require(Cost(card) == cost - (single ? 1 : 0), "Seht's Masterwork" + at + ": a card in the hand costs " + cost + " -> " + Cost(card)
                        + ", expected " + (cost - (single ? 1 : 0)));
                });
            });
            // The value is fixed at the start: drawing, shuffling a copy of a deck card in and creating copies don't change it.
            test("singleton-deck-value-fixed-during-the-match", delegate {
                Both(config, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at, bool single) {
                    int before = Value(f, me);
                    Require(before == (single ? 1 : 0), "Setup: SingletonDeck " + before + at);
                    int inDeck = f.Sim.Players[me].StartingDeck[0];
                    f.Event(delegate { PlayerActions.DrawCards.StaticExecute(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), f.Sim.Players[me], 3,
                        PlayerActions.DrawCards.DrawDeck.Self, ServerCardCatalog.MoveOperationType.DefaultDraw, false, true, -1); });
                    Settle(f);
                    f.Create(inDeck, me, GameZoneName.Deck);
                    f.Create(inDeck, me, GameZoneName.Hand);
                    f.Create(Crab, me, GameZoneName.CreatureBoard);
                    f.EndTurn(); f.EndTurn(); Settle(f);
                    Require(Value(f, me) == before, "After draws, a copy shuffled in, copies created and two turns" + at + ": SingletonDeck " + Value(f, me) + ", expected " + before);
                });
            });
        }

        // The singleton deck in seat `seat`, 12 Mudcrabs in the other; `me` is the singleton seat, made the active player.
        private static void Seats(GameConfiguration config, List<int> deck, Body body)
        {
            for (int seat = 0; seat < 2; seat++)
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, seat == 0 ? deck : Crabs(), seat == 0 ? Crabs() : deck))
            {
                // The player with this deck (the players' order need not follow the deck slots), made the active player.
                int me = f.Sim.Players[0].StartingDeck.Count == deck.Count ? 0 : 1;
                Require(f.Sim.Players[me].StartingDeck.Count == deck.Count && f.Sim.Players[1 - me].StartingDeck.Count == 12,
                    "Setup: starting decks " + f.Sim.Players[0].StartingDeck.Count + " and " + f.Sim.Players[1].StartingDeck.Count);
                if (f.Sim._turnStateStack.Peek().ActivePlayerIndex != me) f.EndTurn();
                Require(f.Sim._turnStateStack.Peek().ActivePlayerIndex == me, "Setup: the deck's player is not the active player");
                body(f, me, 1 - me, " (deck slot " + seat + ", player " + me + ")");
            }
        }
        private delegate void CardBody(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at, bool single);
        // Each seat with a 75-card singleton deck, then with the same deck and one repeat.
        private static void Both(GameConfiguration config, CardBody body)
        {
            List<int> single = Unique(config, 75), repeat = Unique(config, 74); repeat.Add(repeat[40]);
            Seats(config, single, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at) { body(f, me, other, at + ", no duplicates", true); });
            Seats(config, repeat, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int other, string at) { body(f, me, other, at + ", one repeat", false); });
        }
        private static List<int> Crabs() { List<int> d = new List<int>(); for (int n = 0; n < 12; n++) d.Add(Crab); return d; }
        // Different collectible creatures (base versions, no Prophecy, so a rune break opens no Prophecy window; none of the cards
        // the tests create; never `except`).
        private static List<int> Unique(GameConfiguration config, int count) { return Unique(config, count, 0); }
        private static List<int> Unique(GameConfiguration config, int count, int except)
        {
            List<int> deck = new List<int>();
            foreach (CardSet set in config.CardCollection)
                foreach (Card c in set.Cards)
                {
                    if (deck.Count >= count) return deck;
                    int id = c.ResourceId.Id;
                    if (!c.Production || string.IsNullOrEmpty(c.ExportCode) || !IsCreature(id) || !RuleImporter.IsSupported(id)) continue;
                    if (LifecycleRestoration.BaseCardId(id) != id || Has(c, AttributeType.Prophecy) || deck.Contains(id) || id == except || id == Morokei || id == Leviathan || id == Crab) continue;
                    deck.Add(id);
                }
            if (deck.Count < count) throw new InvalidOperationException("Setup: only " + deck.Count + " different creatures for a " + count + "-card deck");
            return deck;
        }
        // An alternate version whose base card is a different collectible card (neither a Prophecy).
        private static void AlternatePair(GameConfiguration config, out int alternate, out int baseId)
        {
            foreach (CardSet set in config.CardCollection)
                foreach (Card c in set.Cards)
                {
                    int id = c.ResourceId.Id, b = LifecycleRestoration.BaseCardId(id);
                    Card baseCard = b == id ? null : GameManager.Instance.GetCard(b);
                    if (baseCard == null || Has(c, AttributeType.Prophecy) || Has(baseCard, AttributeType.Prophecy) || !IsCreature(id)) continue;
                    alternate = id; baseId = b; return;
                }
            throw new InvalidOperationException("Setup: no alternate-version creature with a base card in the configuration");
        }
        private static bool IsCreature(int id) { CardDefinition d = GameManager.Instance.LookUpCardDefinition(id); return d != null && d.Subtypes.Contains(CardSubtype.Creature); }
        private static bool Has(Card c, AttributeType type)
        {
            foreach (SPTESL.Attribute a in c.EntityAttributes)
            {
                if (a.Name != type) continue;
                IntAttribute i = a as IntAttribute; BoolAttribute b = a as BoolAttribute;
                if ((i != null && i.Value > 0) || (b != null && b.Value)) return true;
            }
            return false;
        }
        private static int Value(OriginalTargetedSummonTests.LifecycleFixture f, int player) { return f.Sim.Players[player].QueryAttribute(AttributeType.SingletonDeck).Value; }
        private static CardCommandState Command(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard card)
        {
            foreach (CardCommandState c in f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ValidCommands)
                if (c.CardNetUid == card.NetUid.Id) return c;
            throw new InvalidOperationException("Setup: no command for " + card.CardId);
        }
        private static int Offered(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard card)
        {
            foreach (CardCommandState c in f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ValidCommands)
                if (c.CardNetUid == card.NetUid.Id) return c.ValidCardCommandMask;
            return 0;
        }
        private static int Cost(ServerCard card) { return card.QueryAttribute(AttributeType.ManaCost).Value; }
        private static void Settle(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
