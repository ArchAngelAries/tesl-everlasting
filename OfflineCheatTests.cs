using System;
using System.Collections.Generic;
using System.IO;
using SparkleServices;
using CcgRpc;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    public static class OfflineCheatTests
    {
        private const int Mudcrab = 620729069;
        private const int ImprisonedCriminal = -1240029623; // DBH Jail Guards: "Your opponent can't win."

        public static void Run(GameConfiguration config, Action<string, Action> test, string output)
        {
            test("cheats-currency-unlock-all-cards-and-decks", delegate {
                OfflineInventoryService.PublishCatalog(config, Path.Combine(output, "native-inventory-catalog.tsv"));
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                OfflineCheats.AddCurrency(d, 1000, 500, 5);
                OfflineCheats.AddCurrency(d, -5000, 0, 0);
                Require(d.gold == 0 && d.gems == 500 && d.tickets == 5, "Currency cheat wrong or went negative.");
                int types = 0;
                foreach (Inventory.CardTypeLoadable t in OfflineInventoryService.CatalogTypes) types++;
                Require(types > 1000, "Catalog not published (" + types + " types).");
                d.AddCards(Mudcrab, 1);
                int added = OfflineCheats.UnlockAllCards(d);
                foreach (Inventory.CardTypeLoadable t in OfflineInventoryService.CatalogTypes)
                    Require(d.TotalCopies(t.typeHash) >= t.maxCopies, "Unlock left " + t.typeName + " at " + d.TotalCopies(t.typeHash) + "/" + t.maxCopies);
                Require(added > 0 && OfflineCheats.UnlockAllCards(d) == 0, "Unlock all cards is not idempotent.");
                int decks = OfflineCheats.UnlockAllDecks(d);
                Require(decks > 0 && OfflineCheats.UnlockAllDecks(d) == 0 && d.decks.Count == decks, "Unlock all decks granted " + decks + " then not idempotent.");
            });
            // ENG-113 (Nexus): unlock all cards, the premade decks, then "make all owned cards premium" left every deck at 0/50.
            // The client counts a deck entry's regular copies only against owned regular copies (DeckCardsOverview).
            test("cheats-premium-keeps-saved-decks-playable", delegate {
                OfflineInventoryService.PublishCatalog(config, Path.Combine(output, "native-inventory-catalog.tsv"));
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                OfflineCheats.UnlockAllCards(d);
                Require(OfflineCheats.UnlockAllDecks(d) > 0, "No premade decks to test with.");
                List<int> sizes = new List<int>();
                foreach (Inventory.Deck deck in d.decks) { int n = 0; foreach (Inventory.Deck.DeckCard c in deck.cards) n += c.numRegular + c.numPremium; sizes.Add(n); }
                Require(OfflineCheats.MakeAllPremium(d) > 0, "Premium cheat changed nothing.");
                for (int k = 0; k < d.decks.Count; k++)
                {
                    int n = 0;
                    foreach (Inventory.Deck.DeckCard c in d.decks[k].cards)
                    {
                        n += c.numRegular + c.numPremium;
                        int i = d.cardIds.IndexOf(c.typeHash);
                        int regular = i < 0 ? 0 : d.cardCounts[i], premium = i < 0 ? 0 : d.cardPremiumCounts[i];
                        Require(c.numRegular <= regular && c.numPremium <= premium, "Deck " + d.decks[k].id + ": card " + c.typeHash + " needs " + c.numRegular
                            + " regular + " + c.numPremium + " premium, owned " + regular + " + " + premium + " (the client shows it missing).");
                    }
                    Require(n == sizes[k], "Deck " + d.decks[k].id + " changed size: " + sizes[k] + " -> " + n);
                }
                // A profile converted by 1.0.7 or 1.0.8 (decks still regular, no regular copies left): pressing the button again repairs it.
                foreach (Inventory.Deck deck in d.decks) foreach (Inventory.Deck.DeckCard c in deck.cards) { c.numRegular += c.numPremium; c.numPremium = 0; }
                Require(OfflineCheats.MakeAllPremium(d) == 0, "Second press converted copies again.");
                foreach (Inventory.Deck deck in d.decks) foreach (Inventory.Deck.DeckCard c in deck.cards)
                    Require(c.numRegular == 0, "Deck " + deck.id + " still asks for regular copies after the second press.");
            });
            test("cheats-free-deck-building-lifts-copy-limits-only-when-on", delegate {
                OfflineInventoryService.PublishCatalog(config, Path.Combine(output, "native-inventory-catalog.tsv"));
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                d.AddCards(Mudcrab, 2);
                Inventory.CardTypeLoadable crab = null, unique = null;
                foreach (Inventory.CardTypeLoadable t in OfflineInventoryService.List(d).inventory.cardTypes)
                {
                    if (t.typeHash == Mudcrab) crab = t;
                    if (unique == null && t.maxCopies == 1) unique = t;
                }
                Require(crab != null && crab.maxCopies == 3 && crab.numRegular == 2 && unique != null && unique.numRegular == 0,
                    "Off: the usual limits and real counts must be reported (" + (crab == null ? "no crab" : crab.maxCopies + "/" + crab.numRegular) + ").");
                d.freeDeckBuilding = true;
                foreach (Inventory.CardTypeLoadable t in OfflineInventoryService.List(d).inventory.cardTypes)
                    Require(t.maxCopies == OfflineInventoryService.FreeDeckCopies && t.numRegular >= OfflineInventoryService.FreeDeckCopies,
                        "On: " + t.typeName + " reports " + t.numRegular + " owned, limit " + t.maxCopies);
                Require(d.TotalCopies(Mudcrab) == 2, "Free deck building must not change the real collection.");
            });
            // Owner report 2026-11-05: after several cheats a played card stayed floating and End Turn did nothing. A decision
            // for an old move list must be answered with the current list (the client re-syncs), and play must go on.
            test("cheats-then-stale-play-resyncs-and-play-continues", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim;
                    int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    if (s.Players[me].PlayerType != (int)PlayerType.Normal) s.Players[me].PlayerType = (int)PlayerType.Normal;
                    ServerCard crab = f.Create(Mudcrab, me, GameZoneName.Hand), second = f.Create(Mudcrab, me, GameZoneName.Hand);
                    f.Mana(me, 10); f.Refresh(me);
                    int oldList = s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid;
                    f.Event(delegate { f.Avatar(me).ModifyCurrentHealth(-15, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                    foreach (OfflineCheats.MatchCheat c in new OfflineCheats.MatchCheat[] { OfflineCheats.MatchCheat.Magicka, OfflineCheats.MatchCheat.Magicka,
                        OfflineCheats.MatchCheat.Draw, OfflineCheats.MatchCheat.Heal, OfflineCheats.MatchCheat.Heal, OfflineCheats.MatchCheat.Magicka,
                        OfflineCheats.MatchCheat.Magicka, OfflineCheats.MatchCheat.Heal })
                    {
                        string why = OfflineCheats.Apply(s, c);
                        Require(why == null, c + " cheat unavailable: " + why);
                        f.Until(delegate { return OfflineCheats.Unavailable(s) == null; });
                    }
                    Require(s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != oldList, "Cheats did not replace the move list.");
                    int resends = DecisionRestoration.Resends;
                    s.PlayerServiceClients[me]._decisionMessages.Enqueue(new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = oldList,
                        ActorCardNetUid = crab.NetUid.Id, TargetCardNetUid = CardNetUid.GetInvalid().Id });
                    for (int tick = 0; tick < 20; tick++) LifecycleRestoration.FixedUpdate(s);
                    Require(DecisionRestoration.Resends == resends + 1, "A play for the old move list was dropped without re-sending the moves.");
                    Require(s.Players[me].LastSentCommandItem != null
                        && s.Players[me].LastSentCommandItem.CommandList.ListUid == s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid,
                        "The client was not sent the current move list.");
                    Require(crab.CurrentGameZoneName == GameZoneName.Hand, "The stale play must not happen.");
                    f.Play(crab, null, me);
                    Require(crab.CurrentGameZoneName == GameZoneName.CreatureBoard, "Play after the cheats did not reach the board.");
                    f.Play(second, null, me);
                    Require(second.CurrentGameZoneName == GameZoneName.CreatureBoard, "A second play after the cheats did not reach the board.");
                    f.EndTurn();
                }
            });
            // The client sends lane/slot -1 for actions (GameNetworkManager.PlayInstantCardWithTarget); owner 2026-11-06: Rapid
            // Shot on an enemy creature was rejected every time.
            foreach (int rapidShot in new int[] { -775726033, -2039499331 })
            {
                int id = rapidShot;
                test("client-action-play-with-invalid-position-" + id, delegate {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        Simulation s = f.Sim;
                        int me = s._turnStateStack.Peek().ActivePlayerIndex;
                        ServerCard shot = f.Create(id, me, GameZoneName.Hand), crab = f.Create(Mudcrab, 1 - me, GameZoneName.CreatureBoard);
                        f.Mana(me, 10); f.Refresh(me);
                        int resends = DecisionRestoration.Resends;
                        CcgRpc.CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                        s.PlayerServiceClients[me]._decisionMessages.Enqueue(new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid,
                            ActorCardNetUid = shot.NetUid.Id, TargetCardNetUid = crab.NetUid.Id, LaneIndex = ServerCard.InvalidPositionIndex, PositionIndex = ServerCard.InvalidPositionIndex });
                        f.Until(delegate { return s._turnStateStack.Peek().CurrentCommandItem != null && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                        Require(DecisionRestoration.Resends == resends, "The client's action play (lane/slot -1) was rejected.");
                        Require(shot.CurrentGameZoneName != GameZoneName.Hand && crab.CurrentGameZoneName != GameZoneName.CreatureBoard,
                            "Rapid Shot did not resolve on the Mudcrab: shot " + shot.CurrentGameZoneName + ", crab " + crab.CurrentGameZoneName);
                    }
                });
            }
            test("cheats-menu-window-fits-the-screen", delegate {
                Rect big = OfflineCheatMenu.Fit(new Rect(900, 500, 2000, 3000), 1280, 720);
                Require(big.xMin >= 0 && big.yMin >= 0 && big.xMax <= 1280 && big.yMax <= 720, "an oversized window left the screen: " + big);
                Require(big.height == 720 - 2 * OfflineCheatMenu.Margin && big.width == 1280 - 2 * OfflineCheatMenu.Margin, "an oversized window was not cut to the screen minus the margin: " + big);
                Rect off = OfflineCheatMenu.Fit(new Rect(-300, 900, 560, 400), 1280, 720);
                Require(off.x == 0 && off.yMax == 720 && off.width == 560 && off.height == 400, "a window dragged off the screen was not brought back whole: " + off);
                Rect tiny = OfflineCheatMenu.Fit(new Rect(10, 10, 5, 5), 1280, 720);
                Require(tiny.width == OfflineCheatMenu.MinWidth && tiny.height == OfflineCheatMenu.MinHeight, "a window resized too small stayed unusable: " + tiny);
                OfflineMenuInputGuard.Open = true; OfflineMenuInputGuard.Window = off;
                try
                {
                    BoardInputController.RawInput over = new BoardInputController.RawInput { screenPosition = new Vector3(off.x + 20, Screen.height - (off.y + 20), 0),
                        touchEvent = BoardInputController.TouchEventType.Held, lastTouchEvent = BoardInputController.TouchEventType.None };
                    OfflineMenuInputGuard.RawInputPostfix(ref over);
                    Require(over.touchEvent == BoardInputController.TouchEventType.None, "a press on the moved and resized menu reached the board");
                }
                finally { OfflineMenuInputGuard.Open = false; }
            });
            test("ai-emotes-off-in-story-battles", delegate {
                Require(OfflineEmotes.AiMayEmote(0), "the AI may not emote in a match without a scenario (practice, casual, versus, events, arena)");
                Require(!OfflineEmotes.AiMayEmote(1) && !OfflineEmotes.AiMayEmote(123456), "the AI may still emote in a story battle, the tutorial or a puzzle");
            });
            test("cheats-menu-blocks-board-input-only-over-its-window", delegate {
                Rect window = new Rect(40, 60, 360, 680);
                OfflineMenuInputGuard.Open = true; OfflineMenuInputGuard.Window = window;
                try
                {
                    BoardInputController.RawInput over = new BoardInputController.RawInput { screenPosition = new Vector3(100, Screen.height - 100, 0),
                        touchEvent = BoardInputController.TouchEventType.Held, lastTouchEvent = BoardInputController.TouchEventType.None };
                    OfflineMenuInputGuard.RawInputPostfix(ref over);
                    Require(over.touchEvent == BoardInputController.TouchEventType.None, "a press on the menu reached the board");
                    BoardInputController.RawInput outside = new BoardInputController.RawInput { screenPosition = new Vector3(window.xMax + 50, Screen.height - 100, 0),
                        touchEvent = BoardInputController.TouchEventType.Held };
                    OfflineMenuInputGuard.RawInputPostfix(ref outside);
                    Require(outside.touchEvent == BoardInputController.TouchEventType.Held, "a press beside the menu was blocked");
                    BoardInputController.RawInput drag = new BoardInputController.RawInput { screenPosition = new Vector3(100, Screen.height - 100, 0),
                        touchEvent = BoardInputController.TouchEventType.Up_Slow, lastTouchEvent = BoardInputController.TouchEventType.Held };
                    OfflineMenuInputGuard.RawInputPostfix(ref drag);
                    Require(drag.touchEvent == BoardInputController.TouchEventType.Up_Slow, "a board drag ending over the menu was cut off");
                    OfflineMenuInputGuard.Open = false;
                    BoardInputController.RawInput closed = new BoardInputController.RawInput { screenPosition = new Vector3(100, Screen.height - 100, 0),
                        touchEvent = BoardInputController.TouchEventType.Held };
                    OfflineMenuInputGuard.RawInputPostfix(ref closed);
                    Require(closed.touchEvent == BoardInputController.TouchEventType.Held, "input blocked with the menu closed");
                }
                finally { OfflineMenuInputGuard.Open = false; }
            });
            test("cheats-discard-pile-holds-dead-creatures-items-and-played-actions", delegate {
                // owner 2026-11-06: items and some dead creatures were missing from the F10 discard picker
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - me;
                    if (s.Players[me].PlayerType != (int)PlayerType.Normal) s.Players[me].PlayerType = (int)PlayerType.Normal;
                    ServerCard wall = f.CreateIn(1427457192, foe, GameZoneName.CreatureBoard, 0);
                    ServerCard crab = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0), wielder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                    f.EndTurn(); f.EndTurn(); f.Mana(me, 20); f.Refresh(me);
                    ServerCard sword = f.Create(-1808851552, me, GameZoneName.Hand), blow = f.Create(1744549196, me, GameZoneName.Hand);
                    f.Refresh(me); f.PlayEquip(sword, wielder, me);
                    f.Attack(crab, wall, me); f.Attack(wielder, wall, me);
                    f.Refresh(me); f.Play(blow, wall, me);
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    List<string> names = new List<string>();
                    foreach (ServerCard c in OfflineCheats.DiscardPile(s)) names.Add(c.GetCardName());
                    string where = "crab " + crab.CurrentGameZoneName + ", wielder " + wielder.CurrentGameZoneName + ", sword " + sword.CurrentGameZoneName + ", blow " + blow.CurrentGameZoneName;
                    Require(names.FindAll(delegate(string n) { return n == crab.GetCardName(); }).Count == 2 && names.Contains(sword.GetCardName()) && names.Contains(blow.GetCardName()),
                        "discard pile: [" + string.Join(", ", names.ToArray()) + "]; " + where);
                    // the client is told the action went to the discard pile (Reborn: ADD_TO_DISCARD; ours keeps the instance: MOVE_CARDS)
                    bool told = false;
                    foreach (HistoryItem h in s.HistoryLog.GenerateFullReplayForPlayer(s.PlayerServiceClients[me], HistoryLog.FullGameStateSendRule.Exclude).Queue)
                        if (h.Type == HistoryType.ActionMoveCards && h.AffectedCardsArray.Count > 0 && h.AffectedCardsArray[0].CardNetUid == blow.NetUid.Id
                            && h.AffectedCardsArray[0].CurrentPosition.GameZoneName == (int)GameZoneName.Cemetery) told = true;
                    Require(told, "the client was not told the played action went to the discard pile; " + where);
                }
            });
            test("cheats-match-discard-beast-form-heal-opponent-and-runes", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - me;
                    PlayerState human = s.Players[me], other = s.Players[foe];
                    if (human.PlayerType != (int)PlayerType.Normal) human.PlayerType = (int)PlayerType.Normal;
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.ReturnFromDiscard) == "your discard pile is empty", "empty discard pile not reported");
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.RestoreRune) == "all your runes are intact", "intact runes not reported");
                    // discard pile -> hand (the chosen card, not the most recent one)
                    ServerCard first = f.Create(Mudcrab, me, GameZoneName.Cemetery), second = f.Create(Mudcrab, me, GameZoneName.Cemetery);
                    List<ServerCard> pile = OfflineCheats.DiscardPile(s);
                    Require(pile.Count == 2, "discard pile shows " + pile.Count + " cards");
                    ServerCard chosen = pile[0], left = pile[1];
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.ReturnFromDiscard, 0) == null, "return from discard refused");
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    Require(chosen.CurrentGameZoneName == GameZoneName.Hand && left.CurrentGameZoneName == GameZoneName.Cemetery,
                        "return from discard: chosen " + chosen.CurrentGameZoneName + ", other " + left.CurrentGameZoneName);
                    // Beast Form without a rune break
                    ServerCard harbinger = f.CreateIn(-1497585773, me, GameZoneName.CreatureBoard, 0);
                    ServerCard enemyWolf = f.CreateIn(-1497585773, foe, GameZoneName.CreatureBoard, 0);
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.BeastForm) == null, "Beast Form refused");
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    Require(harbinger.CardId == 1629862753 && enemyWolf.CardId == -1497585773, "Beast Form: mine " + harbinger.CardId + ", enemy " + enemyWolf.CardId);
                    Require(OfflineCheats.Unavailable(s) == null, "the turn did not continue after Beast Form: " + OfflineCheats.Unavailable(s));
                    // heal the opponent
                    ServerCard foeAvatar = f.Avatar(foe);
                    f.Event(delegate { PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null, other, 12, -1); });
                    s.CheckForRuneBreaks(); f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    int foeHealth = foeAvatar.CurrentHealth;
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.HealOpponent) == null && foeAvatar.CurrentHealth == foeHealth + 10, "heal opponent: " + foeHealth + " -> " + foeAvatar.CurrentHealth);
                    // restore runes: yours (health 18 = two runes broken) and the opponent's
                    foreach (bool mine in new bool[] { true, false })
                    {
                        PlayerState p = mine ? human : other; ServerCard a = f.Avatar(mine ? me : foe);
                        f.Event(delegate { PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null, p, a.CurrentHealth - 18, -1); });
                        s.CheckForRuneBreaks(); f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                        int runes = p.QueryAttribute(AttributeType.NumRunes).Value;
                        Require(runes == 3 && a.CurrentHealth == 18, (mine ? "my" : "foe") + " setup: runes " + runes + ", health " + a.CurrentHealth);
                        Require(OfflineCheats.Apply(s, mine ? OfflineCheats.MatchCheat.RestoreRune : OfflineCheats.MatchCheat.RestoreOpponentRune) == null, "restore rune refused");
                        f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                        s.CheckForRuneBreaks(); f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                        Require(p.QueryAttribute(AttributeType.NumRunes).Value == 4 && p.QueryAttribute(AttributeType.NumRunesLost).Value == 1 && a.CurrentHealth == 23,
                            (mine ? "my" : "foe") + " rune restore: runes " + p.QueryAttribute(AttributeType.NumRunes).Value + ", lost " + p.QueryAttribute(AttributeType.NumRunesLost).Value + ", health " + a.CurrentHealth);
                    }
                }
            });
            test("cheats-match-magicka-draw-heal-win-real-simulation", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim;
                    int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    PlayerState human = s.Players[me];
                    if (human.PlayerType != (int)PlayerType.Normal) human.PlayerType = (int)PlayerType.Normal; // fixture seats are generic
                    string why = OfflineCheats.Unavailable(s);
                    Require(why == null, "Cheats unavailable at the fixture's decision prompt: " + why);
                    int mana = human.QueryAttribute(AttributeType.Mana).Value;
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.Magicka) == null && human.QueryAttribute(AttributeType.Mana).Value == mana + 5, "+5 magicka failed.");
                    int max = f.Avatar(me).QueryAttribute(AttributeType.MaxMana).Value;
                    string maxWhy = OfflineCheats.Apply(s, OfflineCheats.MatchCheat.MaxMagicka);
                    int maxAfter = f.Avatar(me).QueryAttribute(AttributeType.MaxMana).Value;
                    Require(maxWhy == null && maxAfter == max + 1, "+1 max magicka failed: " + max + " -> " + maxAfter + " (" + maxWhy + "), enchantments " + f.Avatar(me).Enchantments.Count
                        + ", avatar zone " + f.Avatar(me).CurrentGameZoneName);
                    int hand = f.HandCount(me);
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.Draw) == null && f.HandCount(me) == hand + 1, "Draw failed: hand " + hand + " -> " + f.HandCount(me));
                    f.Event(delegate { f.Avatar(me).ModifyCurrentHealth(-12, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                    int health = f.Avatar(me).CurrentHealth;
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.Heal) == null && f.Avatar(me).CurrentHealth == health + 10, "Heal 10 failed: " + health + " -> " + f.Avatar(me).CurrentHealth);
                    Require(s._turnStateStack.Peek().CurrentCommandItem != null, "Command list not regenerated after a cheat.");
                    ServerCard foeAvatar = f.Avatar(1 - me); // a defeated avatar leaves AvatarBoard, so keep the instance
                    Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.Win) == null && foeAvatar.CurrentHealth <= 0, "Win cheat did not defeat the opponent avatar.");
                }
            });
            // DBH Jail Guards: the Imprisoned Criminal ("Your opponent can't win") keeps the enemy avatar alive. A player wins by
            // killing it; the Win cheat must win even while it lives (the 2026-11-27 Dark Brotherhood run stalled there).
            test("a-prisoner-blocks-the-win-until-it-dies-and-the-win-cheat-still-wins", delegate {
                foreach (bool cheat in new bool[] { false, true })
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - me;
                    if (s.Players[me].PlayerType != (int)PlayerType.Normal) s.Players[me].PlayerType = (int)PlayerType.Normal;
                    ServerCard prisoner = f.CreateIn(ImprisonedCriminal, foe, GameZoneName.CreatureBoard, 1);
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    ServerCard foeAvatar = f.Avatar(foe);
                    if (cheat)
                    {
                        Require(OfflineCheats.Apply(s, OfflineCheats.MatchCheat.Win) == null, "Win cheat refused beside the prisoner.");
                    }
                    else
                    {
                        f.Event(delegate { PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null, s.Players[foe], foeAvatar.CurrentHealth + 5, -1); });
                        for (int i = 0; i < 200; i++) LifecycleRestoration.FixedUpdate(s);
                        Require(s._gameState.GamePhase != GamePhase.Results && foeAvatar.CurrentGameZoneName == GameZoneName.AvatarBoard,
                            "The prisoner did not keep the opponent alive (zone " + foeAvatar.CurrentGameZoneName + ", health " + foeAvatar.CurrentHealth + ").");
                        f.Event(delegate { prisoner.ModifyCurrentHealth(-prisoner.CurrentHealth - 1, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                        DecisionRestoration.ProcessDiscards(s);
                    }
                    for (int i = 0; i < 5000 && s._gameState.GamePhase != GamePhase.Results; i++) LifecycleRestoration.FixedUpdate(s);
                    Require(s._gameState.GamePhase == GamePhase.Results && s.WinnerId == s.Players[me].NetId,
                        (cheat ? "The Win cheat" : "Killing the prisoner") + " did not win (phase " + s._gameState.GamePhase + ", prisoner " + prisoner.CurrentGameZoneName
                        + ", avatar " + foeAvatar.CurrentGameZoneName + " " + foeAvatar.CurrentHealth + ").");
                }
            });
            // Owner 2026-11-27 (Reddit request for progression speed-ups): more offline-only cheats.
            test("cheats-rewards-multiplier-scales-match-xp-and-daily-quest-rewards", delegate {
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                Require(d.RewardMultiplier() == 1, "A new profile does not start at x1.");
                d.rewardMultiplier = 0; Require(d.RewardMultiplier() == 1, "A missing multiplier (older profile) is not x1.");
                d.rewardMultiplier = 5;
                OfflineLevelService.AwardMatch(d, "story", true);
                Require(d.rewards.Count == 1 && d.rewards[0].rewardPasses[0].xp == OfflineLevelService.XpFor("story", true) * 5, "Match XP was not multiplied.");
                d.rewardMultiplier = 2; d.rewards.Clear();
                d.quests.Add(new Quests.QuestDescription { typeName = "test_gold", numRequired = 3, numGold = 50 });
                d.quests.Add(new Quests.QuestDescription { typeName = "test_pack", numRequired = 3, numCardPacks = 1, cardPackType = "cardpack_core" });
                Require(OfflineQuestService.CompleteAll(d) == 2 && OfflineQuestService.CompleteAll(d) == 0, "Complete my daily quests did not finish each quest once.");
                Rewards.RewardDescription gold = d.rewards.Find(delegate(Rewards.RewardDescription r) { return r.rewardPasses[0].gold > 0; });
                Rewards.RewardDescription pack = d.rewards.Find(delegate(Rewards.RewardDescription r) { return r.rewardPasses[0].bundleKey.StartsWith("quest_pack_", StringComparison.Ordinal); });
                Require(gold != null && gold.rewardPasses[0].gold == 100 && gold.rewardPasses[0].bundleKey == "arena_gold_100", "A gold quest reward was not doubled.");
                Require(pack != null && pack.rewardPasses.Count == 2 && pack.rewardPasses[1].rewardPassIndex == 1, "A pack quest reward did not give two packs.");
            });
            test("cheats-levels-premium-cosmetics-packs-quests-arena-master", delegate {
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                Require(OfflineCheats.AddLevels(d, 10) == 10 && OfflineLevelService.Level(d.xp) == 11, "+10 levels did not reach level 11.");
                Require(d.rewards.FindAll(delegate(Rewards.RewardDescription r) { return r.source == Rewards.RewardSource.LevelUp; }).Count == 10, "Each gained level did not queue its reward.");
                OfflineCheats.AddLevels(d, 100);
                Require(OfflineLevelService.Level(d.xp) == OfflineLevelService.MaxLevel && OfflineCheats.AddLevels(d, 1) == 0, "Levels went past the top level.");
                d.AddCards(Mudcrab, 3);
                Require(OfflineCheats.MakeAllPremium(d) == 3 && d.TotalCopies(Mudcrab) == 3 && d.cardPremiumCounts[d.cardIds.IndexOf(Mudcrab)] == 3, "Premium cheat changed the copy count.");
                OfflineCosmetics.Publish(config);
                int cosmetics = OfflineCosmetics.UnlockAll(d);
                Require(cosmetics > 100 && OfflineCosmetics.UnlockAll(d) == 0, "Unlock all titles and card backs gave " + cosmetics + " then not idempotent.");
                OfflineCheats.AddPacks(d, 1, 5);
                Require(d.packages.Exists(delegate(Packages.PackageDescription p) { return p.numRemaining == 5; }), "+5 packs did not add five packs.");
                OfflineQuestService.Publish(config, Path.Combine(output, "cheat-quests.tsv"));
                Require(OfflineQuestService.AddOne(d) && OfflineQuestService.AddOne(d) && OfflineQuestService.AddOne(d) && !OfflineQuestService.AddOne(d), "New daily quest now went past three.");
                List<string> before = new List<string>(); foreach (Quests.QuestDescription q in d.quests) before.Add(q.typeName);
                Require(OfflineQuestService.RerollAll(d) == 3, "Reroll did not replace three quests.");
                Require(d.quests.TrueForAll(delegate(Quests.QuestDescription q) { return !before.Contains(q.typeName); }), "Reroll kept a quest.");
                OfflineArenaService.Publish(config);
                Require(OfflineArenaService.RerollPicks(d) == 0, "Reroll found a draft that does not exist.");
                Arena.ArenaClientInstance run = (Arena.ArenaClientInstance)HarmonyLib.AccessTools.Method(typeof(OfflineArenaService), "NewRun").Invoke(null, new object[] { "solo" });
                run.selectedClassTypeHash = run.potentialClassTypeHashes[0]; run.phase = Arena.ArenaPhase.CardSelection; run.cardSelectionTypeHashes = new List<int>();
                d.arena = run;
                Require(OfflineArenaService.RerollPicks(d) == 1 && run.cardSelectionTypeHashes.Count == 3, "Reroll did not offer three new cards.");
                List<SPTESL.Campaign> old = OfflineCampaignService.Content;
                try
                {
                    OfflineCampaignService.PublishContent(config.Campaigns);
                    OfflineCampaignService.EnsureStarted(d);
                    int stories = OfflineCampaignService.UnlockMaster(d);
                    Require(stories >= 4 && OfflineCampaignService.UnlockMaster(d) == 0, "Unlock Master mode unlocked " + stories + " stories then not idempotent.");
                    Require(d.campaigns.TrueForAll(delegate(SparkleServices.Campaign.IUserCampaignData c) {
                        return Array.Exists(c.actData, delegate(SparkleServices.Campaign.IUserActData a) { return !a.isMastery; }); }), "A story lost its Normal progress.");
                }
                finally { OfflineCampaignService.PublishContent(old); }
            });
            // ENG-51: one reroll never gives back a quest that was listed when it started. In the first three tests, each pick
            // has exactly one candidate without the fix, so they fail every time without it, whatever the random numbers. With no
            // other quest, nothing changes (with or without the fix). With enough spare quests, every slot changes.
            test("cheats-reroll-full-slots-one-spare-quest", delegate {
                WithQuestPool(config, output, 4, delegate(List<Quest> p) {
                    OfflinePlayerStateData d = Held(p[0], p[1], p[2]);
                    List<Quests.QuestDescription> was = new List<Quests.QuestDescription>(d.quests);
                    int changed = OfflineQuestService.RerollAll(d);
                    Require(changed == 1 && d.quests.Count == 3, "Expected 1 new quest in 3 slots: " + changed + ", " + Names(d));
                    Require(Is(d.quests[0], p[3]) && d.quests[0].numAchieved == 0, "Slot 1 is not the spare quest with no progress: " + Names(d));
                    Require(d.quests[1] == was[1] && d.quests[2] == was[2], "A quest with nothing to replace it did not stay as it was: " + Names(d));
                });
            });
            test("cheats-reroll-partly-filled-slots", delegate {
                WithQuestPool(config, output, 3, delegate(List<Quest> p) {
                    OfflinePlayerStateData d = Held(p[0], p[1]);
                    Quests.QuestDescription second = d.quests[1];
                    int changed = OfflineQuestService.RerollAll(d);
                    Require(changed == 1 && d.quests.Count == 2, "Expected 1 new quest in 2 slots and no added slot: " + changed + ", " + Names(d));
                    Require(Is(d.quests[0], p[2]) && d.quests[1] == second, "The removed quest came back: " + Names(d));
                });
            });
            test("cheats-reroll-partly-done-and-finished-quests", delegate {
                WithQuestPool(config, output, 4, delegate(List<Quest> p) {
                    OfflinePlayerStateData d = Held(p[0], p[1], p[2]);
                    d.quests[0].numAchieved = d.quests[0].numRequired;   // finished: kept until it is seen
                    d.quests[1].numRequired = 5; d.quests[1].numAchieved = 2;
                    d.quests[2].numRequired = 5; d.quests[2].numAchieved = 3;
                    Quests.QuestDescription finished = d.quests[0], third = d.quests[2];
                    int done = finished.numAchieved, changed = OfflineQuestService.RerollAll(d);
                    Require(changed == 1 && d.quests.Count == 3, "Expected 1 new quest: " + changed + ", " + Names(d));
                    Require(d.quests[0] == finished && finished.numAchieved == done, "The finished quest changed: " + Names(d));
                    Require(Is(d.quests[1], p[3]) && d.quests[1].numAchieved == 0, "The partly done quest was not replaced by the spare one: " + Names(d));
                    Require(d.quests[2] == third && third.numAchieved == 3, "The partly done quest came back in another slot, or lost its progress: " + Names(d));
                });
            });
            test("cheats-reroll-no-other-quest", delegate {
                WithQuestPool(config, output, 3, delegate(List<Quest> p) {
                    OfflinePlayerStateData d = Held(p[0], p[1], p[2]);
                    d.quests[1].numRequired = 5; d.quests[1].numAchieved = 2;
                    List<Quests.QuestDescription> was = new List<Quests.QuestDescription>(d.quests);
                    Require(OfflineQuestService.RerollAll(d) == 0, "A reroll with no other quest changed something: " + Names(d));
                    for (int i = 0; i < 3; i++) Require(d.quests[i] == was[i], "Slot " + (i + 1) + " changed: " + Names(d));
                    Require(d.quests[1].numAchieved == 2, "Progress was lost.");
                });
                WithQuestPool(config, output, 0, delegate(List<Quest> p) {
                    Require(OfflineQuestService.RerollAll(new OfflinePlayerStateData()) == 0, "A reroll with no quests and an empty pool changed something.");
                });
            });
            test("cheats-reroll-enough-quests-replaces-all", delegate {
                WithQuestPool(config, output, 6, delegate(List<Quest> p) {
                    OfflinePlayerStateData d = Held(p[0], p[1], p[2]);
                    int changed = OfflineQuestService.RerollAll(d);
                    Require(changed == 3 && d.quests.Count == 3, "Expected 3 new quests: " + changed + ", " + Names(d));
                    for (int i = 3; i < 6; i++)
                    {
                        Quest wanted = p[i];
                        Require(d.quests.FindAll(delegate(Quests.QuestDescription q) { return Is(q, wanted); }).Count == 1, "Each spare quest should be listed once: " + Names(d));
                    }
                    // The next reroll may use the first three again, because they were not listed when it started.
                    Require(OfflineQuestService.RerollAll(d) == 3, "A second reroll did not replace three quests: " + Names(d));
                    for (int i = 0; i < 3; i++)
                    {
                        Quest wanted = p[i];
                        Require(d.quests.FindAll(delegate(Quests.QuestDescription q) { return Is(q, wanted); }).Count == 1, "The second reroll kept a quest: " + Names(d));
                    }
                });
            });
        }

        // Runs body with only the first size daily quests on offer, then puts the full list back.
        private static void WithQuestPool(GameConfiguration config, string output, int size, Action<List<Quest>> body)
        {
            OfflineQuestService.Publish(config, Path.Combine(output, "cheat-quests.tsv"));
            System.Reflection.FieldInfo field = HarmonyLib.AccessTools.Field(typeof(OfflineQuestService), "offerable");
            List<Quest> all = (List<Quest>)field.GetValue(null);
            Require(all.Count >= size, "Only " + all.Count + " daily quests on offer.");
            List<Quest> pool = all.GetRange(0, size);
            field.SetValue(null, pool);
            try { body(pool); }
            finally { field.SetValue(null, all); }
        }

        private static OfflinePlayerStateData Held(params Quest[] quests)
        {
            OfflinePlayerStateData d = new OfflinePlayerStateData();
            foreach (Quest q in quests)
                d.quests.Add(new Quests.QuestDescription { typeName = q.ResourceId.UniqueName, typeNameHash = q.ResourceId.Id, questType = "Daily", numRequired = q.Goal.Value });
            return d;
        }

        private static bool Is(Quests.QuestDescription held, Quest quest) { return held.typeNameHash == quest.ResourceId.Id; }

        private static string Names(OfflinePlayerStateData d)
        {
            return string.Join(", ", d.quests.ConvertAll(delegate(Quests.QuestDescription q) { return q.typeName + " " + q.numAchieved + "/" + q.numRequired; }).ToArray());
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
