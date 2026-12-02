using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CcgRpc;
using SPTESL;
namespace OfflineEngine
{
    // ENG-76: Altar of Spellmaking and Siege of Stros M'Kai make a player play a card from the deck. The window offers only
    // "play". A card that can't be played goes to its owner's hand (owner's decision, part C1). Version 3 requires each forced
    // card's exact final place, so a playable card that wrongly goes to the hand fails. It also requires that the match goes
    // on and every history event is closed. What happened to each card is written to forced-play-cases.tsv.
    public static class ForcedPlayTests
    {
        private const int Altar = -1529000721, Siege = -1921374145, Mudcrab = 620729069, Leviathan = 1427457192, Sword = -1808851552, Spoils = 1638037568,
            Elixir = 539510398, Javelin = -751645406, Mail = -1308321544, Sacrament = -987206472, Explore = -415371858, Nightstalker = -867455886;

        private sealed class Case { public string Name; public int Card, Fill; public bool Creatures, FullSupports, FullLanes, Unplayable, Indestructible, FullHand; public int OverLimit; }

        // Must match RuneProphecyRestoration.ForcedCardGoesOverHandLimit. Owner's decision C1, head's answer 2026-11-30: with a
        // full hand, the card is kept over the limit, as the game's own Prophecy "keep" does.
        private const bool OverHandLimit = true;

        private static readonly Case[] Cases = {
            new Case { Name = "control-creature", Card = Leviathan, Creatures = true },
            new Case { Name = "control-action-without-target", Card = Spoils },
            new Case { Name = "control-item-with-a-creature", Card = Sword, Creatures = true },
            new Case { Name = "control-mobilize-item-without-a-creature", Card = Mail },
            new Case { Name = "control-creature-with-both-lanes-full", Card = Leviathan, Creatures = true, FullLanes = true },
            new Case { Name = "action-with-no-target", Card = Javelin, Unplayable = true },
            new Case { Name = "requirement-not-met", Card = Siege, Unplayable = true },
            new Case { Name = "item-without-a-creature", Card = Sword, Unplayable = true },
            new Case { Name = "support-with-a-full-support-board", Card = Elixir, FullSupports = true },
            new Case { Name = "legal-betray-action", Card = Sacrament },
            new Case { Name = "legal-choice-window-action", Card = Explore },
            new Case { Name = "legal-secret-target-creature", Card = Nightstalker, Creatures = true },
            // both lanes full of one creature: the forced creature replaces one, whose Last Gasp then resolves
            new Case { Name = "full-lanes-replacing-a-nightblade-sword-to-hand", Card = Leviathan, FullLanes = true, Fill = 752254333 },
            new Case { Name = "full-lanes-replacing-a-house-kinsman-drain", Card = Leviathan, FullLanes = true, Fill = -1206609355 },
            new Case { Name = "full-lanes-replacing-a-draugr-token-eng41", Card = Leviathan, FullLanes = true, Fill = -481674007 },
            // cards that use our own rules (so do Piercing Javelin, Blood Sacrament and Elixir of Deflection above)
            new Case { Name = "own-rule-camlorn-hero", Card = -554006585 },
            new Case { Name = "own-rule-sharpshooter-scout-target", Card = -1871307781 },
            new Case { Name = "own-rule-northpoint-captain-token", Card = 1322155544 },
            new Case { Name = "own-rule-fire-storm-lane", Card = 1095134115 },
            new Case { Name = "own-rule-crushing-blow-avatar-target", Card = 1744549196 },
            new Case { Name = "own-rule-plunder-random-cards", Card = -1470562179 },
            new Case { Name = "own-rule-execute-with-no-target", Card = -37005376, Unplayable = true },
            // nothing can be replaced, so these can't be played either
            new Case { Name = "full-lanes-all-indestructible", Card = Leviathan, Creatures = true, FullLanes = true, Indestructible = true, Unplayable = true },
            new Case { Name = "full-supports-all-indestructible", Card = Elixir, FullSupports = true, Indestructible = true, Unplayable = true },
            // a full hand: the unplayable card follows OverHandLimit; a playable one is still played
            new Case { Name = "full-hand-action-with-no-target", Card = Javelin, FullHand = true, Unplayable = true },
            new Case { Name = "full-hand-item-without-a-creature", Card = Sword, FullHand = true, Unplayable = true },
            new Case { Name = "hand-already-over-the-limit-action-with-no-target", Card = Javelin, FullHand = true, OverLimit = 1, Unplayable = true },
            new Case { Name = "full-hand-control-creature", Card = Leviathan, FullHand = true },
        };

        public static void Run(GameConfiguration config, string output, Action<string, Action> test)
        {
            StringBuilder tsv = new StringBuilder("test\tresult\tforced_cards\n");
            string path = Path.Combine(output, "forced-play-cases.tsv");
            foreach (Case item in Cases)
                foreach (bool ai in new bool[] { false, true })
                {
                    Case c = item; bool computer = ai;
                    string name = "forced-play-altar-" + c.Name + (computer ? "-ai" : "-human");
                    test(name, delegate {
                        string result = "not run", cards = "";
                        try { result = AltarTurn(config, c, computer, out cards); }
                        catch (Exception e) { result = "TEST ERROR " + e.GetType().Name + ": " + e.Message; }
                        finally { tsv.Append(name).Append('\t').Append(result).Append('\t').Append(cards).Append('\n'); File.WriteAllText(path, tsv.ToString()); }
                        Require(result == "goes on", result + " | " + cards);
                    });
                }
            StringBuilder prophecies = new StringBuilder("lanes\twindow\tplay\tkeep\n");
            test("prophecy-rune-break-with-open-lanes", delegate { Prophecy(config, output, false, prophecies); });
            test("prophecy-rune-break-with-both-lanes-full", delegate { Prophecy(config, output, true, prophecies); });
            test("ordinary-support-on-a-full-support-board", delegate { OrdinarySupport(config); });
            foreach (string siegeCase in new string[] { "control-all-legal", "first-creature-unplayable", "item-without-a-creature-then-two-more", "last-action-unplayable", "item-without-a-creature-with-a-full-hand" })
                foreach (bool ai in new bool[] { false, true })
                {
                    string which = siegeCase; bool computer = ai;
                    string name = "forced-play-siege-" + which + (computer ? "-ai" : "-human");
                    test(name, delegate {
                        string result = "not run", cards = "";
                        try { result = SiegeTurn(config, which, computer, out cards); }
                        catch (Exception e) { result = "TEST ERROR " + e.GetType().Name + ": " + e.Message; }
                        finally { tsv.Append(name).Append('\t').Append(result).Append('\t').Append(cards).Append('\n'); File.WriteAllText(path, tsv.ToString()); }
                        Require(result == "goes on", result + " | " + cards);
                    });
                }
        }

        private const int FharunDefender = 995238228;   // a plain Prophecy creature

        // Plays a creature, an item, an action and a support in one real turn, puts the case's card on top of the deck, and ends the turn.
        private static string AltarTurn(GameConfiguration config, Case c, bool ai, out string cards)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils))
            {
                Simulation s = f.Sim; int me = Active(s);
                f.Create(Altar, me, GameZoneName.SupportBoard);
                ServerCard crab = f.Create(Mudcrab, me, GameZoneName.Hand), sword = f.Create(Sword, me, GameZoneName.Hand),
                    action = f.Create(Spoils, me, GameZoneName.Hand), support = f.Create(Elixir, me, GameZoneName.Hand);
                f.Mana(me, 40); f.Refresh(me);
                f.Play(crab, null, me); f.PlayEquip(sword, crab, me); f.Play(action, null, me); f.Play(support, null, me);
                if (!c.Creatures)
                {
                    f.Event(delegate { CardActions.Destroy.StaticExecuteSingleTarget(DecisionRestoration.State(s, s._turnStateStack.Peek()), crab, crab, -1, false); });
                    for (int i = 0; i < 20; i++) LifecycleRestoration.FixedUpdate(s);
                    Require(f.BoardCount(me) == 0 && f.BoardCount(1 - me) == 0, "Setup: creatures are still on the board.");
                }
                if (c.FullLanes) for (int lane = 0; lane < 2; lane++) while (f.LaneCount(me, lane) < 4) f.CreateIn(c.Fill == 0 ? Mudcrab : c.Fill, me, GameZoneName.CreatureBoard, lane);
                if (c.FullSupports)
                {
                    ICardLane supports = s.CardCatalog.FindGameZone(s.Players[me].NetId, GameZoneName.SupportBoard).LaneList[0];
                    for (int i = 0; i < 30 && !supports.IsLaneFull(); i++) f.Create(Elixir, me, GameZoneName.SupportBoard);
                    Require(supports.IsLaneFull(), "Setup: the support board never fills (" + supports.GetCurrentLength() + ").");
                }
                if (c.Indestructible)
                    foreach (ServerCard x in s.CardCatalog.GatherCardList(delegate(ServerCard y) { return y.OwnerNetId == s.Players[me].NetId
                        && y.CurrentGameZoneName == (c.FullSupports ? GameZoneName.SupportBoard : GameZoneName.CreatureBoard); })) x.SetAttribute(AttributeType.Indestructible, 1);
                if (c.FullHand) while (f.HandCount(me) < s.Players[me].FindHandSize() + c.OverLimit) f.Create(Spoils, me, GameZoneName.Hand);
                ServerCard top = OnTop(f, c.Card, me);
                f.Refresh(me);
                int handBefore = f.HandCount(me), limit = s.Players[me].FindHandSize();
                List<ServerCard> creaturesBefore = Zone(s, me, GameZoneName.CreatureBoard), supportsBefore = Zone(s, me, GameZoneName.SupportBoard);
                List<ServerCard> handCards = Zone(s, me, GameZoneName.Hand), discardPile = Zone(s, me, GameZoneName.Cemetery);
                Require(!c.FullHand || handBefore == limit + c.OverLimit, "Setup: the hand has " + handBefore + " cards (limit " + limit + ").");
                Require(!c.FullLanes || creaturesBefore.Count == 8, "Setup: the lanes aren't full (" + creaturesBefore.Count + ").");
                int[] discarded = { Discarded(s, me, Elixir), Discarded(s, me, Altar), Discarded(s, me, c.Card) };
                int foeHealth = f.Avatar(1 - me).CurrentHealth;
                List<string> order;
                string result = Finish(f, me, ai, new List<ServerCard> { top }, true, c.Unplayable ? 0 : 1, out cards, out order);
                if (result == "goes on") result = AltarPlaces(f, me, c, top, handBefore, limit, creaturesBefore, supportsBefore, discarded, ref cards);
                if (result == "goes on" && c.Unplayable) result = Kept(f, me, top, handCards, discardPile, ref cards);
                if (result == "goes on" && c.FullHand && c.Unplayable) result = NextTurn(f, me, top, handCards, ref cards);
                if (c.Fill != 0)
                {
                    int left = s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return x.CardId == c.Fill; }, s.Players[me].NetId, GameZoneName.CreatureBoard).Count;
                    cards += "; copies left " + left + " of 8, board " + f.BoardCount(me) + ", foe health " + foeHealth + " -> " + f.Avatar(1 - me).CurrentHealth + ", hand " + f.HandCount(me)
                        + " (Iron Swords " + s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return x.CardId == Sword; }, s.Players[me].NetId, GameZoneName.Hand).Count + ")";
                    if (result == "goes on" && (left != 7 || top.CurrentGameZoneName != GameZoneName.CreatureBoard)) return "the replacement is wrong";
                }
                return result;
            }
        }

        // The forced card's exact final place, and nothing else lost or gained because of it.
        private static string AltarPlaces(OriginalTargetedSummonTests.LifecycleFixture f, int me, Case c, ServerCard top, int handBefore, int limit,
            List<ServerCard> creaturesBefore, List<ServerCard> supportsBefore, int[] discarded, ref string cards)
        {
            Simulation s = f.Sim;
            GameZoneName wanted = c.Unplayable ? (c.FullHand && !OverHandLimit ? GameZoneName.Cemetery : GameZoneName.Hand) : Board(c.Card);
            int hand = f.HandCount(me);
            List<ServerCard> creatures = Zone(s, me, GameZoneName.CreatureBoard), supports = Zone(s, me, GameZoneName.SupportBoard);
            cards += "; wanted " + wanted + ", hand " + handBefore + " -> " + hand + " (limit " + limit + "), creatures " + creaturesBefore.Count + " -> " + creatures.Count
                + ", supports " + supportsBefore.Count + " -> " + supports.Count;
            if (top.OwnerNetId != s.Players[me].NetId) return "the forced card changed owner";
            if (top.CurrentGameZoneName != wanted) return "wrong place: " + top.CurrentGameZoneName + " instead of " + wanted;
            if (c.Unplayable)
            {
                int expected = c.FullHand && !OverHandLimit ? handBefore : handBefore + 1;
                if (hand != expected) return "the hand has " + hand + " cards instead of " + expected;
                if (!Same(creaturesBefore, creatures) || !Same(supportsBefore, supports)) return "an unplayed card changed the board";
                int added = Discarded(s, me, c.Card) - discarded[2];
                if (added != (wanted == GameZoneName.Cemetery ? 1 : 0)) return added + " copies were added to the discard pile";
            }
            if (c.FullLanes && !c.Unplayable)
            {
                int gone = creaturesBefore.FindAll(delegate(ServerCard x) { return !creatures.Contains(x); }).Count;
                if (gone != 1 || !creatures.Contains(top) || (c.Fill == 0 && creatures.Count != 8)) return gone + " creatures were replaced, and there are " + creatures.Count + " now";
            }
            if (c.FullSupports && !c.Unplayable)
            {
                List<ServerCard> gone = supportsBefore.FindAll(delegate(ServerCard x) { return !supports.Contains(x); });
                int more = Discarded(s, me, Elixir) + Discarded(s, me, Altar) - discarded[0] - discarded[1];
                cards += ", replaced support in " + (gone.Count == 1 ? gone[0].CurrentGameZoneName.ToString() : "?") + ", new supports in the discard pile " + more;
                if (gone.Count != 1 || gone[0].CurrentGameZoneName != GameZoneName.RemoveFromGame || more != 1 || !supports.Contains(top) || supports.Count != supportsBefore.Count)
                    return gone.Count + " supports were replaced, " + more + " were discarded, and there are " + supports.Count + " now";
            }
            return "goes on";
        }

        // The hand is exactly the old cards plus this one, the discard pile hasn't changed, and the owner's replay shows the
        // card moving to the hand: no full-hand discard, no declined Prophecy, and every event closed.
        private static string Kept(OriginalTargetedSummonTests.LifecycleFixture f, int me, ServerCard top, List<ServerCard> handCards, List<ServerCard> discardPile, ref string cards)
        {
            Simulation s = f.Sim;
            List<ServerCard> wanted = new List<ServerCard>(handCards);
            wanted.Add(top);
            if (!Same(wanted, Zone(s, me, GameZoneName.Hand))) return "the hand isn't exactly the old cards plus the forced one";
            if (!Same(discardPile, Zone(s, me, GameZoneName.Cemetery))) return "the discard pile changed";
            for (int seat = 0; seat < 2; seat++)
            {
                int depth = 0, offered = 0, toHand = 0, burned = 0, declined = 0;
                foreach (HistoryItem item in s.HistoryLog.GenerateFullReplayForPlayer(s.PlayerServiceClients[seat], HistoryLog.FullGameStateSendRule.Exclude).Queue)
                {
                    if (HistoryUtilities.IsHeader(item.Type)) depth++;
                    if (HistoryUtilities.IsFooter(item.Type)) depth--;
                    if (item.Type == HistoryType.EventDeclineProphecy) declined++;
                    if (item.Type == HistoryType.ActionDrawHandFull) burned++;
                    if (item.Type != HistoryType.ActionMoveCards) continue;
                    foreach (HistoryCard card in item.AffectedCardsArray)
                        if (card.CardNetUid == top.NetUid.Id) { if (item.UseProphecyBanner) offered++; else if (offered > 0) toHand++; }
                }
                string seen = "; replay for " + (seat == me ? "the owner" : "the opponent") + ": offered " + offered + ", then moved " + toHand + ", burned " + burned + ", declined " + declined + ", depth " + depth;
                cards += seen;
                if (offered != 1 || toHand != 1 || burned != 0 || declined != 0 || depth != 0) return "the replay is wrong" + seen;
            }
            return "goes on";
        }

        // After a full hand: the opponent's turn, the owner's next draw (over the limit, so shown and discarded as usual) and
        // the owner's own end of turn. The kept card and every other card stay in the hand.
        private static string NextTurn(OriginalTargetedSummonTests.LifecycleFixture f, int me, ServerCard top, List<ServerCard> handCards, ref string cards)
        {
            Simulation s = f.Sim;
            List<ServerCard> wanted = new List<ServerCard>(handCards);
            wanted.Add(top);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
            if (!Same(wanted, Zone(s, me, GameZoneName.Hand))) return "the hand changed on the opponent's turn";
            int deck = f.DeckCount(me), discards = Zone(s, me, GameZoneName.Cemetery).Count;
            f.EndTurn();
            int drawn = deck - f.DeckCount(me), discarded = Zone(s, me, GameZoneName.Cemetery).Count - discards;
            cards += "; next turn: drew " + drawn + ", discarded " + discarded + ", hand " + f.HandCount(me);
            if (Active(s) != me) return "the owner's next turn didn't start";
            if (!Same(wanted, Zone(s, me, GameZoneName.Hand))) return "the next draw changed the hand";
            if (drawn != 1 || discarded != 1) return "the next draw was wrong: drew " + drawn + ", discarded " + discarded;
            f.EndTurn();
            if (Active(s) == me) return "the owner's turn didn't end";
            if (!Same(wanted, Zone(s, me, GameZoneName.Hand))) return "the end of the turn changed the hand";
            if (Open(s) != 0) return Open(s) + " history events are still open";
            return "goes on";
        }

        private static int Discarded(Simulation s, int player, int card)
        { return Zone(s, player, GameZoneName.Cemetery).FindAll(delegate(ServerCard x) { return x.CardId == card; }).Count; }

        private static GameZoneName Board(int card)
        {
            string definition = GameManager.Instance.GetCard(card).Definition;
            return definition == "Creature" ? GameZoneName.CreatureBoard : definition == "Support" ? GameZoneName.SupportBoard
                : definition == "Item" ? GameZoneName.ItemBoard : GameZoneName.Cemetery;
        }

        private static List<ServerCard> Zone(Simulation s, int player, GameZoneName zone)
        { return new List<ServerCard>(s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, s.Players[player].NetId, zone)); }

        private static bool Same(List<ServerCard> a, List<ServerCard> b)
        { return a.Count == b.Count && a.TrueForAll(delegate(ServerCard x) { return b.Contains(x); }); }

        // Nothing in the game's code or ours sets "started with no duplicates", so the test sets it (test setup, not normal play).
        private static string SiegeTurn(GameConfiguration config, string which, bool ai, out string cards)
        {
            bool last = which == "last-action-unplayable";
            // Siege picks at random among the deck's cards of each kind. The deck's filler is one kind (its card is a copy of the
            // filler); every other kind has one card or none.
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, last ? Elixir : Spoils))
            {
                Simulation s = f.Sim; int me = Active(s);
                s.Players[me].SetAttribute(AttributeType.SingletonDeck, 1);
                List<string> wanted = new List<string>();
                List<ServerCard> forced = new List<ServerCard>();
                int windows = 0;
                if (which == "control-all-legal")
                {
                    forced.Add(OnTop(f, Leviathan, me)); forced.Add(OnTop(f, Sword, me)); forced.Add(OnTop(f, Elixir, me));
                    wanted.AddRange(new string[] { Name(Leviathan) + " in CreatureBoard", Name(Sword) + " in ItemBoard", Name(Elixir) + " in SupportBoard", Name(Spoils) + " in Cemetery" });
                    windows = 4;
                }
                else if (which == "first-creature-unplayable")
                {
                    for (int lane = 0; lane < 2; lane++) while (f.LaneCount(me, lane) < 4) f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, lane);
                    foreach (ServerCard x in Zone(s, me, GameZoneName.CreatureBoard)) x.SetAttribute(AttributeType.Indestructible, 1);
                    forced.Add(OnTop(f, Leviathan, me)); forced.Add(OnTop(f, Sword, me)); forced.Add(OnTop(f, Elixir, me));
                    wanted.AddRange(new string[] { Name(Leviathan) + " in Hand", Name(Sword) + " in ItemBoard", Name(Elixir) + " in SupportBoard", Name(Spoils) + " in Cemetery" });
                    windows = 3;
                }
                else if (!last)
                {
                    forced.Add(OnTop(f, Sword, me)); forced.Add(OnTop(f, Elixir, me));
                    wanted.AddRange(new string[] { Name(Sword) + " in Hand", Name(Elixir) + " in SupportBoard", Name(Spoils) + " in Cemetery" });
                    windows = 2;
                }
                else
                {
                    forced.Add(OnTop(f, Javelin, me));
                    wanted.AddRange(new string[] { Name(Elixir) + " in SupportBoard", Name(Javelin) + " in Hand" });
                    windows = 1;
                }
                bool fullHand = which == "item-without-a-creature-with-a-full-hand";
                if (fullHand) while (f.HandCount(me) < s.Players[me].FindHandSize()) f.Create(Mudcrab, me, GameZoneName.Hand);
                List<ServerCard> handCards = Zone(s, me, GameZoneName.Hand);
                ServerCard siege = f.Create(Siege, me, GameZoneName.Hand);
                f.Mana(me, 20); f.Refresh(me);
                Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = List(s).ListUid, ActorCardNetUid = siege.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                Require(CommandRestoration.ValidateDecision(d, List(s), s.CardCatalog, s.Players[me]), "Setup: Siege can't be played even with its requirement met.");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
                forced.Add(siege);
                int spoils = CountSpoils(s, me);
                List<string> order;
                string result = Finish(f, me, ai, forced, false, windows, out cards, out order);
                cards += "; order [" + string.Join(", ", order.ToArray()) + "], wanted [" + string.Join(", ", wanted.ToArray()) + "]; Spoils of War left in deck: " + spoils + " -> " + CountSpoils(s, me);
                if (result != "goes on") return result;
                if (string.Join("|", order.ToArray()) != string.Join("|", wanted.ToArray())) return "Siege's cards or their order are wrong";
                // the cards must still be there at the end, not only on the tick they left the window
                foreach (ServerCard card in forced)
                    if (card != siege && !wanted.Contains(card.GetCardName() + " in " + card.CurrentGameZoneName)) return card.GetCardName() + " ended in " + card.CurrentGameZoneName;
                if (siege.CurrentGameZoneName != GameZoneName.Cemetery) return "Siege is in " + siege.CurrentGameZoneName;
                if (fullHand)
                {   // Siege leaves a full hand behind, so the item goes over the limit, and Spoils of War's two draws are discarded
                    handCards.Add(forced[0]);
                    if (!Same(handCards, Zone(s, me, GameZoneName.Hand))) return "the hand isn't exactly the old cards plus the item";
                    if (handCards.Count != s.Players[me].FindHandSize() + 1) return "Setup: the hand wasn't full";
                    if (Discarded(s, me, Spoils) != 3) return Discarded(s, me, Spoils) + " Spoils of War in the discard pile instead of the one played and the two drawn";
                }
                // one Spoils of War is played from the deck, and draws two more
                if (!last && CountSpoils(s, me) != spoils - 3) return "Spoils of War wasn't played exactly once";
                return "goes on";
            }
        }

        private static string Name(int card) { return GameManager.Instance.GetCard(card).Name; }

        // Runs the match until the turn (Altar) or the play (Siege) is over. A human answers each window with a legal play if
        // there is one; the AI decides by itself from the moment the turn's or Siege's own decision has been taken.
        private static string Finish(OriginalTargetedSummonTests.LifecycleFixture f, int me, bool ai, List<ServerCard> forced, bool endTurn, int wantedWindows, out string cards, out List<string> order)
        {
            Simulation s = f.Sim;
            string result = "stuck: no end after 1500 ticks";
            int windows = 0;
            order = new List<string>();
            ServerCard inWindow = null;
            StringBuilder seen = new StringBuilder();
            try
            {
                if (endTurn)
                    s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.NoCommand, CommandUid = List(s).ListUid,
                        ActorCardNetUid = CardNetUid.GetInvalid().Id, TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id });
                for (int i = 0; i < 20 && s.PlayerServiceClients[me]._decisionMessages.Count > 0; i++) { LifecycleRestoration.FixedUpdate(s); Watch(s, me, ref inWindow, order); }
                Require(s.PlayerServiceClients[me]._decisionMessages.Count == 0, "Setup: the first decision was never taken.");
                if (ai) s._disableAiDecisions = false;
                int lastList = -1;
                for (int tick = 0; tick < 1500; tick++)
                {
                    LifecycleRestoration.FixedUpdate(s);
                    Watch(s, me, ref inWindow, order);
                    if (s._gameState.GamePhase == GamePhase.Results) { result = "the match ended"; break; }
                    if (s._turnStateStack.Count == 0) continue;
                    TurnState top = s._turnStateStack.Peek();
                    bool over = s._turnStateStack.Count == 1 && (endTurn ? top.ActivePlayerIndex != me : top.CurrentSequence == null && top.CurrentCommandItem != null && top.Phase == TurnPhase.PlayCards && tick > 2);
                    if (over && !RuneProphecyRestoration.HasQueuedEffects(top)) { result = "goes on"; break; }
                    if (top.CurrentCommandItem == null || top.Phase != TurnPhase.Interrupt || top.ActivePlayerIndex != me) continue;
                    CardCommandList list = top.CurrentCommandItem.CommandList;
                    // a card's own choice window or target prompt opens while its play is still being resolved; nothing else is asked then
                    bool window = false;
                    foreach (CardCommandState c in list.ValidCommands) window |= c.CustomCardUiEnum != 0 || (c.ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0;
                    if (top.CurrentSequence != null && !window) continue;
                    if (list.ListUid == lastList) { continue; }
                    lastList = list.ListUid;
                    string offer = Describe(s, list);
                    if (Forced(list)) windows++;
                    seen.Append(seen.Length == 0 ? "" : " / ").Append(offer);
                    if (ai) continue;
                    Decision answer = Answer(s, list, s.Players[me]);
                    if (answer == null)
                    {
                        Decision pass = new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.NoCommand };
                        result = "stuck: the human has no legal play, and a pass is " + (CommandRestoration.ValidateDecision(pass, list, s.CardCatalog, s.Players[me]) ? "accepted" : "refused");
                        break;
                    }
                    s.PlayerServiceClients[me]._decisionMessages.Enqueue(answer);
                }
            }
            catch (Exception e)
            {
                // the state after the exception decides whether the next tick throws again, as it would every frame in the game
                string first = e.GetType().Name + ": " + e.Message;
                string again = "the next tick is fine";
                try { LifecycleRestoration.FixedUpdate(s); } catch (Exception x) { again = x.GetType().Name == e.GetType().Name && x.Message == e.Message ? "the next tick throws it again" : "then " + x.GetType().Name + ": " + x.Message; }
                result = "threw " + first + " (" + again + ")";
            }
            if (result.StartsWith("stuck: no end", StringComparison.Ordinal))
                foreach (TurnState t in s._turnStateStack)
                    result += " {" + t.Phase + ", active " + (t.ActivePlayerIndex == me ? "me" : "foe") + ", sequence " + (t.CurrentSequence == null ? "none" : t.CurrentSequence.Type + " stage " + t.CurrentSequence.Stage)
                        + ", list " + (t.CurrentCommandItem == null ? "none" : Describe(s, t.CurrentCommandItem.CommandList)) + ", queued " + t.EffectTriggerQueues.Active.Count + "/" + t.EffectTriggerQueues.Pending.Count
                        + ", trigger decision " + (t.TriggerDecision != null) + ", unread answers " + s.PlayerServiceClients[t.ActivePlayerIndex]._decisionMessages.Count + "}";
            s._disableAiDecisions = true;
            StringBuilder text = new StringBuilder();
            bool left = true;
            foreach (ServerCard card in forced)
            {
                text.Append(text.Length == 0 ? "" : ", ").Append(card.GetCardName()).Append(" in ").Append(card.CurrentGameZoneName);
                left &= card.CurrentGameZoneName != GameZoneName.Prophecy;
            }
            cards = text + "; forced windows " + windows + " [" + seen + "]; open history events " + Open(s);
            if (result == "goes on" && !left) return "a forced card is still in the window";
            if (result == "goes on" && windows != wantedWindows) return windows + " forced windows instead of " + wantedWindows;
            if (result == "goes on" && order.Count == 0) return "no card was forced";
            if (result == "goes on" && inWindow != null) return "a card is still in the window";
            if (result == "goes on" && Open(s) != 0) return Open(s) + " history events are still open";
            return result;
        }

        // An ordinary rune break with both of the defender's lanes full or open. Only a window that can be answered is required
        // (what a Prophecy creature may do with full lanes isn't known); the window is written to prophecy-full-lanes.tsv.
        private static void Prophecy(GameConfiguration config, string output, bool full, StringBuilder tsv)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils))
            {
                Simulation s = f.Sim; int me = Active(s), foe = 1 - me;
                if (full) for (int lane = 0; lane < 2; lane++) while (f.LaneCount(foe, lane) < 4) f.CreateIn(Mudcrab, foe, GameZoneName.CreatureBoard, lane);
                ServerCard defender = OnTop(f, FharunDefender, foe);
                f.Event(delegate { PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null, s.Players[foe], 5, -1); });
                f.Until(delegate { TurnState t = s._turnStateStack.Peek(); return s._turnStateStack.Count == 2 && t.CurrentSequence == null && t.CurrentCommandItem != null; });
                CardCommandList list = List(s);
                Decision play = Answer(s, list, s.Players[foe]);
                string row = (full ? "both lanes full" : "lanes open") + "\t" + Describe(s, list) + "\t" + (play == null ? "no legal play" : "a legal play (lane " + play.LaneIndex + ", replacing " + play.DiscardCardNetUids.Count + ")");
                Decision keep = new Decision { Type = CcgRpc.DecisionType.ToHand, CommandUid = list.ListUid, ActorCardNetUid = defender.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                bool canKeep = CommandRestoration.ValidateDecision(keep, list, s.CardCatalog, s.Players[foe]);
                tsv.Append(row).Append("\tto hand ").Append(canKeep ? "accepted" : "refused").Append('\n');
                File.WriteAllText(Path.Combine(output, "prophecy-full-lanes.tsv"), tsv.ToString());
                // With both lanes full (ENG-92), each lane must have a creature the Prophecy can legally replace, and no play without one.
                Require(canKeep && (full ? Replaceable(s, list, defender, foe, 0) && Replaceable(s, list, defender, foe, 1) : play != null), row);
                // The list is exactly the creatures in both full lanes, each once. With open lanes, it's empty.
                List<int> listed = new List<int>(list.FullLaneCardUids), wanted = new List<int>();
                if (full) foreach (ServerCard c in Zone(s, foe, GameZoneName.CreatureBoard)) wanted.Add(c.NetUid.Id);
                Require(wanted.Count == (full ? 8 : 0), "Setup: " + wanted.Count + " creatures in full lanes.");
                listed.Sort(); wanted.Sort();
                bool exact = listed.Count == wanted.Count;
                for (int i = 0; exact && i < listed.Count; i++) exact = listed[i] == wanted[i];
                Require(exact, "The Prophecy window must list exactly the " + wanted.Count + " creatures in full lanes; it lists " + listed.Count + ". " + row);
                s.PlayerServiceClients[foe]._decisionMessages.Enqueue(keep);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Require(Active(s) == me && defender.CurrentGameZoneName == GameZoneName.Hand && Open(s) == 0, "After 'to hand': " + defender.CurrentGameZoneName + ", " + Open(s) + " events open");
            }
        }

        // A full lane: a play without a replacement is refused, and at least one creature in that lane can be replaced.
        private static bool Replaceable(Simulation s, CardCommandList list, ServerCard card, int player, int lane)
        {
            List<ServerCard> choices = Zone(s, player, GameZoneName.CreatureBoard).FindAll(delegate(ServerCard c) { return c.CurrentLaneIndex == lane; });
            choices.Insert(0, null);   // no replacement
            bool replaced = false;
            foreach (ServerCard choice in choices)
            {
                Decision d = new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.Play, ActorCardNetUid = card.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = lane };
                if (choice != null) d.DiscardCardNetUids.Add(choice.NetUid.Id);
                bool legal = CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[player])
                    && PlayCardHandler.PlayCardIsValid(s, s.Players[player], card, null, null, choice, d);
                if (choice == null && legal) return false;
                replaced |= legal;
            }
            return replaced;
        }

        // An offered play must be one the server accepts: an ordinary support on a full support board, from the hand.
        private static void OrdinarySupport(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils))
            {
                Simulation s = f.Sim; int me = Active(s);
                ICardLane board = s.CardCatalog.FindGameZone(s.Players[me].NetId, GameZoneName.SupportBoard).LaneList[0];
                for (int i = 0; i < 30 && !board.IsLaneFull(); i++) f.Create(Elixir, me, GameZoneName.SupportBoard);
                int capacity = Zone(s, me, GameZoneName.SupportBoard).Count;
                ServerCard support = f.Create(Altar, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                CardCommandList list = List(s);
                CardCommandState offer = OriginalTargetedSummonTests.Command(list, support);
                Require(offer != null, "A support is not offered when all " + capacity + " places are taken.");
                Decision play = null;
                foreach (int uid in list.FullLaneCardUids)
                {
                    Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = support.NetUid.Id,
                        TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                    d.DiscardCardNetUids.Add(uid);
                    if (play == null && CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[me])
                        && PlayCardHandler.PlayCardIsValid(s, s.Players[me], support, null, null, Find(s, uid), d)) play = d;
                }
                Require(play != null, "The support is offered (mask " + offer.ValidCardCommandMask + ", full lanes " + offer.FullBoardLanes + ", " + list.FullLaneCardUids.Count
                    + " replaceable) with all " + capacity + " places taken, but every replacement is refused.");
                ServerCard replaced = Find(s, play.DiscardCardNetUids[0]);
                int discarded = Discarded(s, me, replaced.CardId);
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s) && s.PlayerServiceClients[me]._decisionMessages.Count == 0 && List(s).ListUid != list.ListUid; });
                Require(support.CurrentGameZoneName == GameZoneName.SupportBoard && replaced.CurrentGameZoneName == GameZoneName.RemoveFromGame && Discarded(s, me, replaced.CardId) == discarded + 1 && Zone(s, me, GameZoneName.SupportBoard).Count == capacity
                    && f.CemeteryHas(me, Elixir) && s.Players[me].QueryAttribute(AttributeType.Mana).Value == 10 && Open(s) == 0,
                    "New support in " + support.CurrentGameZoneName + ", replaced one in " + replaced.CurrentGameZoneName + ", " + Zone(s, me, GameZoneName.SupportBoard).Count + " supports, magicka "
                    + s.Players[me].QueryAttribute(AttributeType.Mana).Value + ", " + Open(s) + " events open");
                f.EndTurn();
            }
            // with a free place nothing may be replaced, and a play on a full board still needs a replacement
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils))
            {
                Simulation s = f.Sim; int me = Active(s);
                ServerCard old = f.Create(Elixir, me, GameZoneName.SupportBoard), support = f.Create(Altar, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = List(s).ListUid, ActorCardNetUid = support.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                d.DiscardCardNetUids.Add(old.NetUid.Id);
                Require(!CommandRestoration.ValidateDecision(d, List(s), s.CardCatalog, s.Players[me]), "A support can be replaced while there is a free place.");
                f.Play(support, null, me);
                ICardLane board = s.CardCatalog.FindGameZone(s.Players[me].NetId, GameZoneName.SupportBoard).LaneList[0];
                for (int i = 0; i < 30 && !board.IsLaneFull(); i++) f.Create(Elixir, me, GameZoneName.SupportBoard);
                ServerCard second = f.Create(Elixir, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = List(s).ListUid, ActorCardNetUid = second.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                Require(!CommandRestoration.ValidateDecision(d, List(s), s.CardCatalog, s.Players[me]), "A support fits on a full board without replacing one.");
            }
        }

        // Lists each card that enters the Prophecy window, with the first place it goes to from there. Cards a play passes
        // through for a moment (the played-card zone) aren't places: the card is followed until it reaches a real one.
        private static void Watch(Simulation s, int me, ref ServerCard inWindow, List<string> order)
        {
            if (inWindow != null)
            {
                GameZoneName now = inWindow.CurrentGameZoneName;
                if (now == GameZoneName.Hand || now == GameZoneName.CreatureBoard || now == GameZoneName.SupportBoard || now == GameZoneName.ItemBoard
                    || now == GameZoneName.Cemetery || now == GameZoneName.Deck)
                {
                    order.Add(inWindow.GetCardName() + " in " + now);
                    inWindow = null;
                }
            }
            if (inWindow != null) return;
            List<ServerCard> window = Zone(s, me, GameZoneName.Prophecy);
            if (window.Count > 0) inWindow = window[0];
        }

        private static bool Forced(CardCommandList list)
        {
            if (!list.MustSelectCommand) return false;
            foreach (CardCommandState c in list.ValidCommands)
                if ((c.ValidCardCommandMask & ((int)CardCommand.PlayToHand | (int)CardCommand.DeclineToPlay | (int)CardCommand.ChooseTarget | (int)CardCommand.BetrayChoice)) != 0 || c.CustomCardUiEnum != 0) return false;
            return true;
        }

        private static string Describe(Simulation s, CardCommandList list)
        {
            StringBuilder text = new StringBuilder(list.MustSelectCommand ? "must answer:" : "may pass:");
            foreach (CardCommandState c in list.ValidCommands)
            {
                ServerCard card = s.CardCatalog.FindDynamicCard(new CardNetUid(c.CardNetUid));
                text.Append(' ').Append(card == null ? "card " + c.CardNetUid : card.GetCardName()).Append(" mask ").Append(c.ValidCardCommandMask)
                    .Append(" targets ").Append(c.PlayTargets.Count).Append(" equips ").Append(c.EquipTargets.Count).Append(" window ").Append(c.CustomCardUiEnum)
                    .Append(" lanes ").Append(c.ValidBoardLanes).Append(" full ").Append(c.FullBoardLanes).Append(" replaceable ").Append(list.FullLaneCardUids.Count);
            }
            return text.ToString();
        }

        // Any answer the server accepts, as a player could send; null when there is none.
        private static Decision Answer(Simulation s, CardCommandList list, PlayerState player)
        {
            Decision choice = OfflineConsumeChoices.Choose(list);
            if (choice != null && CommandRestoration.ValidateDecision(choice, list, s.CardCatalog, player)) return choice;
            foreach (CardCommandState c in list.ValidCommands)
            {
                if ((c.ValidCardCommandMask & (int)CardCommand.BetrayChoice) != 0)
                {
                    Decision decline = new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.Betray, ActorCardNetUid = c.CardNetUid };
                    if (CommandRestoration.ValidateDecision(decline, list, s.CardCatalog, player)) return decline;
                }
                List<int> targets = new List<int>(c.PlayTargets); targets.Add(0);
                List<int> equips = new List<int>(c.EquipTargets); equips.Add(0);
                List<BoardLaneTarget> lanes = new List<BoardLaneTarget>(c.LaneTargets); lanes.Add(BoardLaneTarget.None);
                List<int> discards = new List<int>(list.FullLaneCardUids); discards.Add(0);
                foreach (int target in targets) foreach (int equip in equips) foreach (BoardLaneTarget lane in lanes) foreach (int discard in discards)
                    for (int board = 0; board < 2; board++)
                    {
                        Decision d = new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.Play, ActorCardNetUid = c.CardNetUid,
                            TargetCardNetUid = target, EquipCardNetUid = equip, LaneTarget = lane, LaneIndex = board };
                        if (discard != 0) d.DiscardCardNetUids.Add(discard);
                        if (!CommandRestoration.ValidateDecision(d, list, s.CardCatalog, player)) continue;
                        ServerCard actor = s.CardCatalog.FindDynamicCard(new CardNetUid(c.CardNetUid));
                        if ((c.ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0) return d;
                        if (PlayCardHandler.PlayCardIsValid(s, player, actor, Find(s, target), Find(s, equip), Find(s, discard), d)) return d;
                    }
            }
            Decision pass = new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.NoCommand };
            return !list.MustSelectCommand && CommandRestoration.ValidateDecision(pass, list, s.CardCatalog, player) ? pass : null;
        }

        private static ServerCard Find(Simulation s, int uid) { return uid == 0 ? null : s.CardCatalog.FindDynamicCard(new CardNetUid(uid)); }
        private static ServerCard OnTop(OriginalTargetedSummonTests.LifecycleFixture f, int id, int owner)
        {
            ServerCard result = null;
            f.Event(delegate { result = ServerCardCatalog.CreateCard(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), id, false, GameZoneName.Deck, 0,
                CardInsertionType.Top, f.Sim.Players[owner].NetId, null, null); });
            Require(result != null && f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, f.Sim.Players[owner].NetId, GameZoneName.Deck)[0] == result, "Setup: not on top of the deck: " + id);
            return result;
        }
        private static int CountSpoils(Simulation s, int player)
        { return s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == Spoils; }, s.Players[player].NetId, GameZoneName.Deck).Count; }
        private static readonly System.Reflection.FieldInfo open = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_openHeaderCount");
        private static int Open(Simulation s) { return (int)open.GetValue(s.HistoryLog); }
        private static int Active(Simulation s) { return s._turnStateStack.Peek().ActivePlayerIndex; }
        private static CardCommandList List(Simulation s) { return s._turnStateStack.Peek().CurrentCommandItem.CommandList; }
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
