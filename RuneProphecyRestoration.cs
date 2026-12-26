using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // Reconstructed scheduling around surviving native movement, draw, commands,
    // turn-control histories and decline execution. This is not recovered server code.
    public static class RuneProphecyRestoration
    {
        private static readonly Dictionary<TurnState, ServerCard> windows = new Dictionary<TurnState, ServerCard>();

        // Two kinds of card-draw interrupt are restored:
        //  - a rune break: the top card of the deck is drawn; a Prophecy is offered to play for free;
        //  - DrawAndPlayCard (Fate Weaver: the top card of your deck; Assassin Beetle: the hand card chosen as the Summon's
        //    target): the first card matching the selectors (in their sort order) is drawn, or offered in the Prophecy window
        //    when it is a Prophecy (from the deck or the hand).
        private static bool IsRune(ServerEffectUtilities.CardInterruptContext c)
        {
            return c.FromRuneBreak && c.RequireProphecyToPlay && c.IgnoreManaCostRestrictions && !c.PlaySpecificCard && c.SpecificCard == null
                && (c.Selectors == null || c.Selectors.Count == 0);
        }

        private static bool IsSelected(ServerEffectUtilities.CardInterruptContext c)
        {
            // RequireProphecyToPlay false: a forced, free play of the selected card (Isle of Madness finale: Sheogorath casts
            // Sheogorath's Wrath). It is offered from the Prophecy zone (no magicka needed there) with Play as the only choice.
            return !c.FromRuneBreak && !c.PlaySpecificCard && c.SpecificCard == null && c.Selectors != null && c.Selectors.Count > 0;
        }

        // ENG-149: the native DrawAndPlayMultipleCards pushes one interrupt per card it found, naming that card (PlaySpecificCard, no
        // selectors): Hannibal Traven's Last Gasp plays each learned action from the discard pile. Offered like a selected forced play.
        private static bool IsSpecific(ServerEffectUtilities.CardInterruptContext c)
        {
            return !c.FromRuneBreak && c.PlaySpecificCard && c.SpecificCard != null;
        }

        // Cards offered from the discard pile go back there when they can't be played (not to the hand).
        private static readonly List<ServerCard> fromDiscard = new List<ServerCard>();

        private static void ValidateContext(Simulation sim, ServerEffectUtilities.CardInterruptContext context)
        {
            if (context == null || (!IsRune(context) && !IsSelected(context) && !IsSpecific(context)))
                throw new NotSupportedException("This card-draw interrupt kind is not restored."
                    + (context == null ? "" : " [rune " + context.FromRuneBreak + ", prophecy " + context.RequireProphecyToPlay + ", ignoreCost " + context.IgnoreManaCostRestrictions
                    + ", specific " + context.PlaySpecificCard + "/" + (context.SpecificCard == null ? "none" : context.SpecificCard.CardId + "@" + context.SpecificCard.CurrentGameZoneName)
                    + ", selectors " + (context.Selectors == null ? 0 : context.Selectors.Count) + (context.Selectors == null ? "" : ":" + string.Join(",", context.Selectors.ConvertAll(delegate(ICardConditionalExpression x) { return x.GetType().Name + FullSerializer.fsJsonPrinter.CompressedJson(Serialize(x)); }).ToArray()))
                    + ", sort " + (context.SelectorSort == null ? "none" : context.SelectorSort.Method + "/" + context.SelectorSort.Order + "/" + context.SelectorSort.SortAttribute) + "]"));
            PlayerState player = sim.Players.Find(delegate(PlayerState p) { return p.NetId == context.PlayerId; });
            if (player == null) throw new InvalidOperationException("Rune draw names an unregistered player.");
            if (sim.CardCatalog.FindCardCount(GameZoneName.Prophecy, player.NetId) != 0)
                throw new NotSupportedException("A rune interrupt cannot overwrite an occupied native prophecy zone.");
            List<ServerCard> deck = sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, player.NetId, GameZoneName.Deck);
            // Reject missing rules before pushing control, removing the pending
            // draw or touching the deck. Nonprophecy draws do not execute card rules.
            if (deck.Count > 0 && deck[0].QueryAttribute(AttributeType.Prophecy).Value > 0 && !RuleImporter.IsSupported(deck[0].CardId))
                RuleImporter.NoteMetadataOnlyUse(deck[0].CardId, "prophecy");
        }

        // DrawAndPlayCard's card: the first one matching its selectors, in its sort order (as the native DrawAndPlayMultipleCards does).
        private static ServerCard Pick(Simulation sim, ServerEffectUtilities.CardInterruptContext c)
        {
            List<ServerCard> list = CardConditionals.EvaluateSelectorsOnServerCardList(c.Selectors, sim.CardCatalog.GatherCardList(delegate(ServerCard x) { return true; }),
                c.CardArguments, c.PlayerArguments, c.TriggerArguments);
            if (c.SelectorSort != null) CardListSort.SortList(list, c.SelectorSort, sim.CardCatalog, c.CardArguments, c.PlayerArguments, c.TriggerArguments, sim.RandomGenerator);
            return list.Count > 0 ? list[0] : null;
        }

        // Puts a Prophecy in the Prophecy zone and opens its play-or-keep window.
        private static void Offer(Simulation sim, TurnState turn, ServerEffectUtilities.TriggerGameState state, PlayerState player, ServerCard card, int assetHash)
        {
            GameZoneOperationResult result = ServerCardCatalog.MoveCard(state,
                new GameZoneId(player.NetId, card.CurrentGameZoneType), new GameZoneId(player.NetId, GameZoneType.Prophecy),
                card.InstanceId, 0, CardInsertionType.Bottom, ServerCardCatalog.MoveOperationType.Untyped);
            if (result != GameZoneOperationResult.Succeeded)
                throw new InvalidOperationException("Native transfer to the prophecy zone failed: " + result);
            HistoryItem draw = new HistoryItem { Type = HistoryType.ActionMoveCards, AssetHash = assetHash, UseProphecyBanner = true };
            draw.AffectedCardsArray.Add(card.HistoryCreate_FullStateCard(sim.CardCatalog));
            sim.HistoryLog.PlayerDiffLogger.DiffDeckCountsAndAddToHistoryItem(sim.Players, sim.CardCatalog, draw);
            sim.HistoryLog.AddInstant(draw);
            windows.Add(turn, card);
        }

        private static FullSerializer.fsData Serialize(object x)
        {
            FullSerializer.fsData data;
            new FullSerializer.fsSerializer().TrySerialize(x.GetType(), x, out data);
            return data ?? new FullSerializer.fsData("?");
        }

        public static bool TryPushInterrupt(Simulation sim, TurnState parent)
        {
            if (parent.EffectTriggerQueues.CardDrawInterrupt.Count == 0) return false;
            ServerEffectUtilities.CardInterruptContext context = parent.EffectTriggerQueues.CardDrawInterrupt[0];
            ValidateContext(sim, context);
            int index = sim.Players.FindIndex(delegate(PlayerState p) { return p.NetId == context.PlayerId; });
            TurnState child = new TurnState {
                ActivePlayerIndex = index, TurnPlayerIndex = parent.TurnPlayerIndex,
                Phase = TurnPhase.Interrupt, CustomUICards = parent.CustomUICards,
                CurrentSequence = new SequenceData { Type = SequenceType.CardInterrupt, CardInterruptContext = context }
            };
            // Native Push/Pop provides balanced EventSetTurnControl and suspends
            // the attacker's clock. The original parent sequence remains suspended.
            sim.PushTurnState(child);
            parent.EffectTriggerQueues.CardDrawInterrupt.RemoveAt(0);
            parent.CurrentCommandItem = null;
            return true;
        }

        public static Simulation.SequenceStatus ProcessCardInterrupt(Simulation sim, TurnState turn)
        {
            SequenceData sequence = turn.CurrentSequence;
            if (sequence == null || sequence.Type != SequenceType.CardInterrupt)
                throw new InvalidOperationException("Rune draw requires its native card-interrupt sequence.");
            PlayerState player = sim.Players[turn.ActivePlayerIndex];
            ServerEffectUtilities.TriggerGameState state = DecisionRestoration.State(sim, turn);
            if (sequence.Stage == 0)
            {
                ValidateContext(sim, sequence.CardInterruptContext);
                // The rune counter/history was already emitted by CheckForRuneBreaks.
                // Draw movement has its own balanced native event and does not emit
                // a second rune break. The original protocol needs an event boundary.
                sequence.EventStarted = true;
                sim.HistoryLog.StartEvent(HistoryType.EventTrigger, player.NetId,
                    CardNetUid.GetInvalid(), CardNetUid.GetInvalid(), sequence.CardInterruptContext.AssetHash);
                ServerEffectUtilities.CardInterruptContext context = sequence.CardInterruptContext;
                int handCount = sim.CardCatalog.FindCardCount(GameZoneName.Hand, player.NetId);
                if (!context.FromRuneBreak)
                {
                    ServerCard pick = IsSpecific(context) ? context.SpecificCard : Pick(sim, context);
                    if (pick != null && pick.OwnerNetId == player.NetId && !context.RequireProphecyToPlay)
                    {
                        if (pick.CurrentGameZoneType == GameZoneType.Deck || pick.CurrentGameZoneType == GameZoneType.Hand)
                            Offer(sim, turn, state, player, pick, context.AssetHash);
                        else if (IsSpecific(context) && pick.CurrentGameZoneType == GameZoneType.Cemetery)
                        {
                            Offer(sim, turn, state, player, pick, context.AssetHash);
                            fromDiscard.RemoveAll(delegate(ServerCard x) { return x == null || x.CurrentGameZoneType != GameZoneType.Prophecy; });
                            if (!fromDiscard.Contains(pick)) fromDiscard.Add(pick);
                        }
                    }
                    else if (pick != null && pick.OwnerNetId == player.NetId)
                    {
                        bool prophecy = pick.QueryAttribute(AttributeType.Prophecy).Value > 0;
                        if (pick.CurrentGameZoneType == GameZoneType.Deck && (!prophecy || handCount >= player.FindHandSize()))
                            PlayerActions.DrawCards.StaticExecute(state, player, 1, PlayerActions.DrawCards.DrawDeck.Self,
                                ServerCardCatalog.MoveOperationType.Untyped, false, false, context.AssetHash);
                        else if (prophecy && (pick.CurrentGameZoneType == GameZoneType.Deck || pick.CurrentGameZoneType == GameZoneType.Hand))
                            Offer(sim, turn, state, player, pick, context.AssetHash);
                    }
                    return Simulation.SequenceStatus.Processing;
                }
                List<ServerCard> deck = sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, player.NetId, GameZoneName.Deck);
                if (deck.Count == 0 || handCount >= player.FindHandSize() || deck[0].QueryAttribute(AttributeType.Prophecy).Value <= 0)
                {
                    // Preserves native hidden-card history, full-hand reveal/burn,
                    // empty-deck rune/health loss and original draw event triggers.
                    PlayerActions.DrawCards.StaticExecute(state, player, 1, PlayerActions.DrawCards.DrawDeck.Self,
                        ServerCardCatalog.MoveOperationType.Untyped, false, false, sequence.CardInterruptContext.AssetHash);
                }
                else
                {
                    ServerCard card = deck[0];
                    Offer(sim, turn, state, player, card, context.AssetHash);
                    PlayerActions.SetAttribute.StaticExecute(sim.HistoryLog, player, AttributeType.PropheciesFromRuneBreak,
                        player.QueryAttribute(AttributeType.PropheciesFromRuneBreak).Value + 1);
                    ServerEffectUtilities.TriggerEffectEvent(state,
                        new ServerEffectUtilities.TriggerEvent(EffectTriggerType.WhenProphecyDrawnOffRuneBreak, card, sim.Players));
                }
                return Simulation.SequenceStatus.Processing;
            }
            ServerCard offered;
            if (windows.TryGetValue(turn, out offered) && offered.CurrentGameZoneName == GameZoneName.Prophecy)
            {
                turn.CurrentCommandItem = sim.CardCatalog.GenerateProphecyCardCommandItem(player, sim.Players[1 - turn.ActivePlayerIndex],
                    sim.Players, offered, true);
                // Every window needs the cards that can be replaced on a full lane or support board, as an ordinary play does
                // (ENG-76, ENG-92): without them the client never opens its replace window, and a dropped creature is stuck.
                sim.CardCatalog.AttachFullLaneCardsToCommandList(player, turn.CurrentCommandItem.CommandList);
                if (!sequence.CardInterruptContext.FromRuneBreak && !sequence.CardInterruptContext.RequireProphecyToPlay)
                {
                    foreach (CardCommandState command in turn.CurrentCommandItem.CommandList.ValidCommands)
                        command.ValidCardCommandMask &= ~((int)CardCommand.PlayToHand | (int)CardCommand.DeclineToPlay);
                    // Nothing can be played: the card goes to its owner's hand, and the next forced play can start (ENG-76).
                    if (!HasLegalPlay(sim, turn.CurrentCommandItem.CommandList, player))
                    {
                        turn.CurrentCommandItem = null;
                        if (fromDiscard.Remove(offered) && offered.HasSubtype(CardSubtype.Spell)) DecisionRestoration.ActionToCemetery(state, offered);
                        else CardActions.ReturnToHand.StaticExecute(state, offered, offered, player, false, ForcedCardGoesOverHandLimit, false,
                            offered.FindOverrideOrDefaultAssetHash(CardFxAction.ActionMoveCard), false, false);
                    }
                }
            }
            return Simulation.SequenceStatus.Complete;
        }

        // A full hand keeps the card over the limit, as the game's own Prophecy "keep" does (Simulation.ProcessToHand).
        private const bool ForcedCardGoesOverHandLimit = true;

        // Is there any play of the forced card that the server accepts? It tries every offered target, including ones only a
        // player's own choice window shows, so a card that can be played never goes to the hand.
        private static bool HasLegalPlay(Simulation sim, CardCommandList list, PlayerState player)
        {
            const int play = (int)CardCommand.PlayToPosition | (int)CardCommand.PlayPositionless | (int)CardCommand.PlayToEquip
                | (int)CardCommand.PlayToLane | (int)CardCommand.ChooseTarget;
            foreach (CardCommandState command in list.ValidCommands)
            {
                if ((command.ValidCardCommandMask & play) == 0) continue;
                ServerCard actor = FindCard(sim, command.CardNetUid);
                if (actor == null) continue;
                List<int> targets = new List<int>(command.PlayTargets), equips = new List<int>(command.EquipTargets), replaced = new List<int>(list.FullLaneCardUids);
                targets.Add(0); equips.Add(0); replaced.Add(0);
                List<BoardLaneTarget> laneTargets = new List<BoardLaneTarget>(command.LaneTargets);
                laneTargets.Add(BoardLaneTarget.None);
                foreach (int target in targets) foreach (int equip in equips) foreach (BoardLaneTarget laneTarget in laneTargets)
                    foreach (int discard in replaced) for (int lane = 0; lane < 2; lane++)
                    {
                        Decision decision = new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.Play, ActorCardNetUid = command.CardNetUid,
                            TargetCardNetUid = target, EquipCardNetUid = equip, LaneTarget = laneTarget, LaneIndex = lane };
                        if (discard != 0) decision.DiscardCardNetUids.Add(discard);
                        if (CommandRestoration.ValidateDecision(decision, list, sim.CardCatalog, player)
                            && PlayCardHandler.PlayCardIsValid(sim, player, actor, FindCard(sim, target), FindCard(sim, equip), FindCard(sim, discard), decision)) return true;
                    }
            }
            return false;
        }

        private static ServerCard FindCard(Simulation sim, int uid)
        { return uid == 0 ? null : sim.CardCatalog.FindDynamicCard(new CardNetUid(uid)); }

        // Called only after sequence/effect/discard queues have settled. The
        // parent loop must not pop a prophecy while the human command is pending.
        public static bool TryFinishInterrupt(Simulation sim, TurnState turn)
        {
            if (turn.CurrentCommandItem != null)
            {
                sim.GetPlayerDecision(turn);
                return false;
            }
            if (turn.CurrentSequence != null || turn.TriggerDecision != null
                || turn.EffectTriggerQueues.Active.Count != 0 || turn.EffectTriggerQueues.Pending.Count != 0
                || turn.EffectTriggerQueues.After.Count != 0 || turn.EffectTriggerQueues.CardDrawInterrupt.Count != 0) return false;
            ServerCard offered;
            if (windows.TryGetValue(turn, out offered))
            {
                if (offered.CurrentGameZoneName == GameZoneName.Prophecy)
                    throw new InvalidOperationException("Prophecy finished without playing or returning its offered card.");
                ServerEffectUtilities.TriggerGameState state = DecisionRestoration.State(sim, turn);
                sim.HistoryLog.StartEvent(HistoryType.EventTrigger, sim.Players[turn.ActivePlayerIndex].NetId,
                    offered.NetUid, CardNetUid.GetInvalid(), -1);
                try
                {
                    // Native enchantments explicitly support EndOfProphecy expiry.
                    foreach (ServerCard card in sim.CardCatalog.GatherDynamicCardList())
                        card.CullExpiredEnchantments(CullEnchantmentReason.EndOfProphecy, state);
                }
                finally { sim.HistoryLog.EndEvent(); }
                windows.Remove(turn);
                if (HasQueuedEffects(turn)) return false;
            }
            return true;
        }

        public static bool HasQueuedEffects(TurnState turn)
        {
            ServerEffectUtilities.TriggerQueues queues = turn.EffectTriggerQueues;
            return queues.Active.Count != 0 || queues.Pending.Count != 0
                || queues.After.Count != 0 || queues.CardDrawInterrupt.Count != 0;
        }

        public static void Clear(Simulation sim)
        {
            if (sim == null) return;
            foreach (TurnState turn in sim._turnStateStack) windows.Remove(turn);
        }
    }
}
