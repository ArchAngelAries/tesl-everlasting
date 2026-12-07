using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-30: the F10 match cheat "Take it into your hand" moves the chosen card from your deck to your hand, with the discard
    // picker's checks (your turn, nothing resolving, hand limit) and the client told through the move's history.
    public static class DeckCheatTests
    {
        private const int Mudcrab = 620729069, Knight = 1150554134, BoneBow = 266932556;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("cheats-match-take-chosen-card-from-deck", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    if (s.Players[me].PlayerType != (int)PlayerType.Normal) s.Players[me].PlayerType = (int)PlayerType.Normal;
                    ServerCard knight = f.Create(Knight, me, GameZoneName.Deck), bow = f.Create(BoneBow, me, GameZoneName.Deck);
                    List<ServerCard> deck = OfflineCheats.DeckCards(s);
                    Require(deck.Count == f.DeckCount(me) && deck.Contains(knight) && deck.Contains(bow), "the picker lists " + deck.Count + " of " + f.DeckCount(me) + " deck cards");
                    for (int i = 1; i < deck.Count; i++)
                        Require(deck[i - 1].QueryAttribute(AttributeType.ManaCost).Value <= deck[i].QueryAttribute(AttributeType.ManaCost).Value, "the picker is not sorted by cost");
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.TakeFromDeck, -1) == "choose a card from your deck", "a missing pick was not refused");
                    // a busy effect queue: refused with a message, nothing moves
                    ServerEffectUtilities.TriggerQueues q = s._turnStateStack.Peek().EffectTriggerQueues;
                    ServerEffectUtilities.TriggerContext busy = new ServerEffectUtilities.TriggerContext { EffectOwner = knight, TriggerEvent = new ServerEffectUtilities.TriggerEvent(EffectTriggerType.ActionEffect) };
                    q.Pending.Add(busy);
                    string refused;
                    try { refused = OfflineCheats.Apply(s, OfflineCheats.MatchCheat.TakeFromDeck, deck.IndexOf(knight)); }
                    finally { q.Pending.Remove(busy); }
                    Require(refused == "wait for effects to finish" && knight.CurrentGameZoneName == GameZoneName.Deck, "a busy effect queue: '" + refused + "', card " + knight.CurrentGameZoneName);
                    int hand = f.HandCount(me), cards = f.DeckCount(me);
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.TakeFromDeck, deck.IndexOf(knight)) == null, "take from deck refused");
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    Require(knight.CurrentGameZoneName == GameZoneName.Hand && bow.CurrentGameZoneName == GameZoneName.Deck,
                        "take from deck: chosen " + knight.CurrentGameZoneName + ", other " + bow.CurrentGameZoneName);
                    Require(f.HandCount(me) == hand + 1 && f.DeckCount(me) == cards - 1, "hand " + hand + " -> " + f.HandCount(me) + ", deck " + cards + " -> " + f.DeckCount(me));
                    Require(OfflineCheats.Unavailable(s) == null, "the turn did not continue: " + OfflineCheats.Unavailable(s));
                    // the client is told: a card move of the chosen card into the hand, as the discard cheat's
                    bool told = false;
                    foreach (HistoryItem h in s.HistoryLog.GenerateFullReplayForPlayer(s.PlayerServiceClients[me], HistoryLog.FullGameStateSendRule.Exclude).Queue)
                        if (h.Type == HistoryType.ActionMoveCards && h.AffectedCardsArray.Count > 0 && h.AffectedCardsArray[0].CardNetUid == knight.NetUid.Id
                            && h.AffectedCardsArray[0].CurrentPosition.GameZoneName == (int)GameZoneName.Hand) told = true;
                    Require(told, "the client was not told the card moved to the hand");
                    // hand limit: a full hand refuses and leaves the deck alone
                    while (f.HandCount(me) < OfflineCheats.HandLimit) f.Create(Mudcrab, me, GameZoneName.Hand);
                    cards = f.DeckCount(me);
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.TakeFromDeck, OfflineCheats.DeckCards(s).IndexOf(bow)) == "your hand is full", "a full hand was not refused");
                    Require(bow.CurrentGameZoneName == GameZoneName.Deck && f.DeckCount(me) == cards, "a refused take changed the deck");
                }
            });
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
