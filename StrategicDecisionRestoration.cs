using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // New bounded strategy over restored native rules, not recovered original AI.
    // No search evaluates hidden decks, opposing hands, or consumes native RNG.
    public static class StrategicDecisionRestoration
    {
        private sealed class Candidate { public Decision Decision; public double Score; }
        private const int PlayMask = (int)CardCommand.PlayToPosition | (int)CardCommand.PlayPositionless |
            (int)CardCommand.PlayToLane | (int)CardCommand.PlayToEquip;

        public static Decision ChooseDecision(Simulation sim, CardCommandList commands)
        {
            try { return Choose(sim, commands); }
            finally { lowHealth = false; }
        }

        private static Decision Choose(Simulation sim, CardCommandList commands)
        {
            if (sim == null || sim.CardCatalog == null || commands == null || sim._turnStateStack.Count == 0)
                throw new InvalidOperationException("Strategic decision requires a native active command context.");
            TurnState turn = sim._turnStateStack.Peek();
            PlayerState self = sim.Players[turn.ActivePlayerIndex];
            Decision cemeteryChoice = OfflineConsumeChoices.Choose(commands);
            if (cemeteryChoice != null && CommandRestoration.ValidateDecision(cemeteryChoice, commands, sim.CardCatalog, self)) return cemeteryChoice;
            PlayerState enemy = sim.Players.Find(delegate(PlayerState p) { return p.NetId != self.NetId; });
            if (enemy == null) throw new NotSupportedException("Strategy requires an ordinary two-player match.");
            lowHealth = LowHealth(sim, self, enemy);
            List<Candidate> candidates = new List<Candidate>();
            ServerCard enemyAvatar = Avatar(sim, enemy);
            int readyFaceDamage = 0;
            foreach (CardCommandState command in commands.ValidCommands)
            {
                ServerCard actor = Find(sim, command.CardNetUid);
                if (actor != null && enemyAvatar != null && command.AttackTargets.Contains(enemyAvatar.NetUid.Id)
                    && (command.ValidCardCommandMask & (int)CardCommand.Attack) != 0
                    && CommandRestoration.CanAttack(sim.CardCatalog, self, enemy, actor)
                    && PlayCardHandler.AttackIsValid(sim, self, New(commands, command, CcgRpc.DecisionType.Attack, enemyAvatar.NetUid.Id)))
                    readyFaceDamage += PredictDamage(actor, enemyAvatar, Power(actor));
            }
            foreach (CardCommandState command in commands.ValidCommands)
            {
                int mask = command.ValidCardCommandMask;
                if (command.NumActionChoices > 0 || command.CustomCardUiEnum != 0) continue;
                ServerCard actor = Find(sim, command.CardNetUid);
                if ((mask & (int)CardCommand.BetrayChoice) != 0 && actor != null)
                {
                    // Reconstructed: decline unless replaying the action is worth more than the cheapest sacrifice.
                    Add(candidates, sim, self, commands, new Decision { CommandUid = commands.ListUid, ActorCardNetUid = command.CardNetUid, Type = CcgRpc.DecisionType.Betray }, 0.01);
                    double replay = BetrayReplayValue(sim, actor, self, enemy);
                    foreach (int uid in command.ActiveAbilityTargets)
                    {
                        ServerCard sacrifice = Find(sim, uid);
                        if (sacrifice == null) continue;
                        Decision betray = new Decision { CommandUid = commands.ListUid, ActorCardNetUid = command.CardNetUid, Type = CcgRpc.DecisionType.Betray };
                        betray.DiscardCardNetUids.Add(uid);
                        Add(candidates, sim, self, commands, betray, replay - CardValue(sacrifice) - 15);
                    }
                    continue;
                }
                if ((mask & (int)CardCommand.UseRing) != 0 && UsefulRing(sim, self, enemy))
                    Add(candidates, sim, self, commands, New(commands, command, CcgRpc.DecisionType.UseRing, 0), 12);
                if (actor == null) continue;
                if ((mask & (int)CardCommand.ChooseTarget) != 0)
                {
                    foreach (int uid in command.PlayTargets)
                    {
                        ServerCard target = Find(sim, uid);
                        if (!Visible(target, self)) continue;
                        Add(candidates, sim, self, commands, New(commands, command, CcgRpc.DecisionType.Play, uid),
                            ChoiceScore(sim, turn, actor, target, self, enemy));
                    }
                    foreach (BoardLaneTarget lane in command.LaneTargets)
                    {
                        Decision choice = New(commands, command, CcgRpc.DecisionType.Play, 0); choice.LaneTarget = lane;
                        Add(candidates, sim, self, commands, choice, 1);
                    }
                    continue;
                }
                if (actor.OwnerNetId != self.NetId) continue;
                if ((mask & (int)CardCommand.Attack) != 0 && !sim._disableAiAttacking)
                    foreach (int uid in command.AttackTargets)
                    {
                        ServerCard target = Find(sim, uid);
                        if (target == null || target.OwnerNetId != enemy.NetId || !Visible(target, self)) continue;
                        Decision attack = New(commands, command, CcgRpc.DecisionType.Attack, uid);
                        if (!CommandRestoration.CanAttack(sim.CardCatalog, self, enemy, actor)
                            || !PlayCardHandler.AttackIsValid(sim, self, attack)) continue;
                        double score = ScoreAttack(actor, target, enemyAvatar) + AttackTriggerBonus(sim, actor, target, self, enemy);
                        if (target != enemyAvatar && AttackKills(actor, target)) score += ThreatRemoved(target, self);
                        if (target == enemyAvatar && readyFaceDamage >= target.CurrentHealth && score > 0) score += 500000;
                        Add(candidates, sim, self, commands, attack, score);
                    }
                if ((mask & PlayMask) != 0 && SafeCard(actor, self))
                    GatherPlays(candidates, sim, turn, commands, command, actor, self, enemy);
                if ((mask & (int)CardCommand.PlayToHand) != 0)
                    Add(candidates, sim, self, commands, New(commands, command, CcgRpc.DecisionType.ToHand, 0), 1);
                if ((mask & (int)CardCommand.ActiveAbility) != 0 && actor.ActivatedAbility != null
                    && actor.ActivatedAbility.AbilityGroups.Count > 0
                    && actor.ActivatedAbility.AbilityGroups.TrueForAll(delegate(AbilityGroup g) { return g.CustomUiType == CustomCardUiType.None; }))
                {
                    List<int> targets = new List<int>(command.ActiveAbilityTargets);
                    if (targets.Count == 0) targets.Add(0);
                    foreach (int uid in targets)
                    {
                        ServerCard target = Find(sim, uid);
                        if (uid != 0 && !Visible(target, self)) continue;
                        Decision ability = New(commands, command, CcgRpc.DecisionType.Activate, uid);
                        if (!PlayCardHandler.ActivateCardIsValid(sim, self, ability)) continue;
                        double score = 0;
                        foreach (AbilityGroup group in actor.ActivatedAbility.AbilityGroups)
                            score += ScoreEffects(sim, actor, target, self, enemy, group.EffectGroup);
                        Add(candidates, sim, self, commands, ability, score);
                    }
                }
            }
            Decision pass = new Decision { CommandUid = commands.ListUid, Type = CcgRpc.DecisionType.NoCommand };
            bool passAllowed = CommandRestoration.ValidateDecision(pass, commands, sim.CardCatalog, self);
            Candidate best = null;
            foreach (Candidate candidate in candidates)
                if ((!passAllowed || candidate.Score > 0) && (best == null || candidate.Score > best.Score
                    || (candidate.Score == best.Score && Compare(candidate.Decision, best.Decision) < 0))) best = candidate;
            if (best != null) return best.Decision;
            // AGT-10 change 3 (blind plays): last, only where the AI would pass with magicka unspent.
            if (passAllowed) return BlindPlay(sim, candidates, self) ?? pass;
            // A required move that the scoring above leaves out (a Betray action, a secret target, an action with its own
            // choice window): make any legal one, because it can't pass (ENG-76).
            Decision required = RequiredPlay(sim, commands, self);
            if (required != null) return required;
            throw new NotSupportedException("Required native command has no supported strategic decision.");
        }

        private static void GatherPlays(List<Candidate> candidates, Simulation sim, TurnState turn, CardCommandList list,
            CardCommandState command, ServerCard actor, PlayerState self, PlayerState enemy)
        {
            Card card = GameManager.Instance.GetCard(actor.CardId);
            // AGT-10: every item takes the item path (a wielder each, EquipCardNetUid set; Mobilize to an empty lane), with the same
            // scoring as the 14 stat-only originals. The generic path below never sets EquipCardNetUid, so other items got no candidate.
            if (OriginalItemRules.IsOriginalId(actor.CardId) || actor.HasSubtype(CardSubtype.Item))
            {
                GatherItemPlays(candidates, sim, turn, list, command, actor, self, enemy);
                return;
            }
            int level = self.GetActionLevel(actor.CardId);
            PlayCardAbility ability = card.ActionPlayInformation.Count > level ? card.ActionPlayInformation[level] : null;
            // AI milestone 1: an action with its own choice window is scored by what the window gives, from public information only.
            double choice = 0;
            if (ability != null && ability.CustomUiType != CustomCardUiType.None && !ChoiceValue(sim, actor, self, ability.CustomUiType, out choice)) return;
            List<int> targets = new List<int>(command.PlayTargets);
            if (targets.Count == 0) targets.Add(0);
            List<BoardLaneTarget> laneTargets = new List<BoardLaneTarget>(command.LaneTargets);
            if (laneTargets.Count == 0) laneTargets.Add(BoardLaneTarget.None);
            GameZone board = sim.CardCatalog.FindGameZone(self.NetId, actor.FindGameZoneName(GameZoneType.Board));
            if (board == null) return;
            bool slotted = (command.ValidCardCommandMask & (int)CardCommand.PlayToPosition) != 0;
            for (int lane = 0; lane < (slotted ? board.LaneList.Count : 1); lane++)
            {
                if (slotted && (command.ValidBoardLanes & (1 << lane)) == 0) continue;
                bool full = slotted && board.LaneList[lane].IsLaneFull();
                List<int> sacrifices = new List<int>();
                if (full)
                    foreach (int uid in list.FullLaneCardUids)
                    {
                        ServerCard discard = Find(sim, uid);
                        if (discard != null && discard.OwnerNetId == self.NetId && discard.CurrentLaneIndex == lane
                            && discard.CurrentGameZoneName == board.Name && discard.QueryAttribute(AttributeType.Indestructible).Value == 0)
                            sacrifices.Add(uid);
                    }
                else sacrifices.Add(0);
                foreach (int uid in targets)
                {
                    ServerCard target = Find(sim, uid);
                    if (uid != 0 && !Visible(target, self)) continue;
                    foreach (BoardLaneTarget laneTarget in laneTargets)
                        foreach (int discardUid in sacrifices)
                            for (int position = 0; position <= (slotted ? board.LaneList[lane].GetCurrentLength() : 0); position++)
                            {
                                Decision play = New(list, command, CcgRpc.DecisionType.Play, uid);
                                play.LaneIndex = lane; play.PositionIndex = position; play.LaneTarget = laneTarget;
                                if (discardUid != 0) play.DiscardCardNetUids.Add(discardUid);
                                ServerCard discard = Find(sim, discardUid);
                                if (!CommandRestoration.ValidateDecision(play, list, sim.CardCatalog, self)
                                    || !PlayCardHandler.PlayCardIsValid(sim, self, actor, target, null, discard, play)) continue;
                                GameZone.Position nativePosition;
                                if (!CommandRestoration.TryGetPlayPosition(sim.CardCatalog, self, actor, play, out nativePosition)) continue;
                                try
                                {
                                    ServerEffectUtilities.TriggerGameState state = new ServerEffectUtilities.TriggerGameState(sim.HistoryLog, sim.RandomGenerator,
                                        sim.CardCatalog, sim.Players, turn.EffectTriggerQueues, sim.ActiveQuests, turn.CustomUICards, sim._scenarioId);
                                    CatalogMovementRestoration.ValidateTransferDependencies(state, actor,
                                        sim.CardCatalog.FindGameZone(actor.OwnerNetId, actor.CurrentGameZoneName), board,
                                        self.NetId, lane, ServerCardCatalog.MoveOperationType.Untyped);
                                    if (discard != null)
                                    {
                                        GameZone deathrattle = sim.CardCatalog.FindGameZone(self.NetId, discard.FindGameZoneName(GameZoneType.Deathrattle));
                                        GameZone cemetery = sim.CardCatalog.FindGameZone(self.NetId, GameZoneName.Cemetery);
                                        if (deathrattle == null || cemetery == null || deathrattle.LaneList.Count == 0 || cemetery.LaneList.Count == 0
                                            || deathrattle.LaneList[0].IsLaneFull() || cemetery.LaneList[0].IsLaneFull()) continue;
                                        CatalogMovementRestoration.ValidateTransferDependencies(state, discard, board, deathrattle,
                                            self.NetId, 0, ServerCardCatalog.MoveOperationType.Untyped);
                                    }
                                }
                                catch (NotSupportedException) { continue; }
                                double score = actor.HasSubtype(CardSubtype.Creature) ? CardValue(actor) + 8 + LaneTempo(sim, actor, self, enemy, lane) + GuardThreat(sim, actor, enemy, lane)
                                    : card.Definition == "Support" ? SupportValue(actor) : 0;
                                if (ability != null) score += ScorePlayed(sim, actor, target, self, enemy, ability.EffectGroup, Lane(self, enemy, laneTarget));
                                score += choice;
                                score -= HandLoss(sim, actor, card, self, ability);
                                if (card.TriggeredEffects != null)
                                    foreach (TriggeredEffect trigger in card.TriggeredEffects)
                                        if (trigger.TriggerType == EffectTriggerType.Summon && trigger.CustomUiType == CustomCardUiType.None)
                                            score += ScorePlayed(sim, actor, target, self, enemy, trigger.EffectGroup);
                                if (actor.HasSubtype(CardSubtype.Creature))
                                    score += 0.5 * LaterTriggers(sim, actor, self, enemy);
                                if (discard != null) score -= CardValue(discard) + 15;
                                score -= Math.Max(0, actor.QueryAttribute(AttributeType.ManaCost).Value) * 0.25;
                                Add(candidates, sim, self, list, play, score);
                            }
                }
            }
        }

        private static void GatherItemPlays(List<Candidate> candidates, Simulation sim, TurnState turn, CardCommandList list,
            CardCommandState command, ServerCard item, PlayerState self, PlayerState enemy)
        {
            // Mobilize: a 1/1 Recruit wielding the item in an empty friendly lane (OfflineMobilize).
            if (item.QueryAttribute(AttributeType.Mobilize).Value > 0)
                foreach (BoardLaneTarget lane in command.LaneTargets)
                {
                    Decision mobilize = New(list, command, CcgRpc.DecisionType.Play, 0);
                    mobilize.LaneTarget = lane;
                    if (!CommandRestoration.ValidateDecision(mobilize, list, sim.CardCatalog, self)
                        || !PlayCardHandler.PlayCardIsValid(sim, self, item, null, null, null, mobilize)) continue;
                    Add(candidates, sim, self, list, mobilize, 8 + item.QueryAttribute(AttributeType.Attack).Value * 3
                        + item.QueryAttribute(AttributeType.MaxHealth).Value * 1.5 - item.QueryAttribute(AttributeType.ManaCost).Value * 0.25);
                }
            foreach (int uid in command.EquipTargets)
            {
                ServerCard wielder = Find(sim, uid);
                if (wielder == null || wielder.OwnerNetId != self.NetId || wielder.CurrentGameZoneName != GameZoneName.CreatureBoard) continue;
                Decision play = New(list, command, CcgRpc.DecisionType.Play, 0);
                play.EquipCardNetUid = uid;
                if (!CommandRestoration.ValidateDecision(play, list, sim.CardCatalog, self)
                    || !PlayCardHandler.PlayCardIsValid(sim, self, item, null, wielder, null, play)) continue;
                try
                {
                    CatalogMovementRestoration.ValidateTransferDependencies(DecisionRestoration.State(sim, turn), item,
                        sim.CardCatalog.FindGameZone(self.NetId, item.CurrentGameZoneName),
                        sim.CardCatalog.FindGameZone(self.NetId, GameZoneName.ItemBoard), self.NetId, 0, ServerCardCatalog.MoveOperationType.Untyped);
                }
                catch (NotSupportedException) { continue; }
                int attack = item.QueryAttribute(AttributeType.Attack).Value;
                int health = item.QueryAttribute(AttributeType.MaxHealth).Value;
                double score = attack * 3 + health * 1.5 - item.QueryAttribute(AttributeType.ManaCost).Value * 0.25;
                if (CommandRestoration.CanAttack(sim.CardCatalog, self, enemy, wielder))
                {
                    score += attack * 2;
                    ServerCard avatar = Avatar(sim, enemy);
                    if (avatar != null && CommandRestoration.AttackTargets(sim.CardCatalog, self, enemy, wielder, false).Contains(avatar.NetUid)
                        && DiesFrom(wielder, avatar, PredictDamage(wielder, avatar, Power(wielder) + attack))) score += 1000000;
                }
                Add(candidates, sim, self, list, play, score);
            }
        }

        private static Decision RequiredPlay(Simulation sim, CardCommandList commands, PlayerState self)
        {
            foreach (CardCommandState command in commands.ValidCommands)
            {
                if ((command.ValidCardCommandMask & PlayMask) == 0) continue;
                ServerCard actor = Find(sim, command.CardNetUid);
                if (actor == null || actor.OwnerNetId != self.NetId) continue;
                List<int> targets = new List<int>(), equips = new List<int>(), discards = new List<int>(commands.FullLaneCardUids);
                foreach (int uid in command.PlayTargets) if (Visible(Find(sim, uid), self)) targets.Add(uid);
                foreach (int uid in command.EquipTargets) if (Visible(Find(sim, uid), self)) equips.Add(uid);
                targets.Add(0); equips.Add(0); discards.Insert(0, 0);
                List<BoardLaneTarget> laneTargets = new List<BoardLaneTarget>(command.LaneTargets);
                laneTargets.Add(BoardLaneTarget.None);
                foreach (int target in targets) foreach (int equip in equips) foreach (BoardLaneTarget laneTarget in laneTargets)
                    foreach (int discard in discards) for (int lane = 0; lane < 2; lane++)
                    {
                        Decision play = New(commands, command, CcgRpc.DecisionType.Play, target);
                        play.EquipCardNetUid = equip; play.LaneTarget = laneTarget; play.LaneIndex = lane;
                        if (discard != 0) play.DiscardCardNetUids.Add(discard);
                        if (CommandRestoration.ValidateDecision(play, commands, sim.CardCatalog, self)
                            && PlayCardHandler.PlayCardIsValid(sim, self, actor, Find(sim, target), Find(sim, equip), Find(sim, discard), play)) return play;
                    }
            }
            return null;
        }

        // AI milestone 1: the value of an action's own choice window, from public information; false when it offers nothing useful.
        //  TargetCemetery (summon or draw a creature from your discard pile): a card gained (8) plus the best creature there.
        //  DrawOneOpponent (look at three, draw two, the opponent gets one): one card net (8), with room in hand.
        //  DiscardViewZone and other look-at-your-deck windows: a small positive value (1) for what the card itself shows.
        private static bool ChoiceValue(Simulation sim, ServerCard actor, PlayerState self, CustomCardUiType ui, out double value)
        {
            value = 0;
            if (ui == CustomCardUiType.TargetCemetery)
            {
                double best = -1;
                foreach (ServerCard dead in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Creature); }, self.NetId, GameZoneName.Cemetery))
                    best = Math.Max(best, CardValue(dead));
                if (best < 0) return false;
                value = 8 + best;
                return true;
            }
            if (ui == CustomCardUiType.DrawOneOpponent)
            {
                int hand = sim.CardCatalog.FindCardCount(GameZoneName.Hand, self.NetId) - 1;
                if (hand >= self.FindHandSize() || sim.CardCatalog.FindCardCountInDeck(self.NetId) == 0) return false;
                value = 8;
                return true;
            }
            if (sim.CardCatalog.FindCardCountInDeck(self.NetId) == 0) return false;
            value = 1;
            return true;
        }

        // AI milestone 1 round 2: a card whose own effect discards the AI's hand (Hit and Run at the end of the turn, Sharp-Eyed Ashkhan's
        // Plot when a card was already played this turn) costs the cards it loses, 8 each, the value of a card drawn (DrawScore).
        //  At once: the other cards held, less the cards the same effect draws right after.
        //  At the end of the turn: the other cards held, and the cards this play draws beyond what the magicka left can pay for at the
        //  average cost of the AI's own remaining deck (its own deck list, not the order or the next card).
        private static double HandLoss(Simulation sim, ServerCard actor, Card card, PlayerState self, PlayCardAbility ability)
        {
            bool later = false;
            EffectGroup found = null;
            if (ability != null && DiscardsOwnHand(ability.EffectGroup, 0, ref later)) found = ability.EffectGroup;
            if (found == null && card.TriggeredEffects != null)
                foreach (TriggeredEffect trigger in card.TriggeredEffects)
                    if ((trigger.TriggerType == EffectTriggerType.Summon || (trigger.TriggerType == EffectTriggerType.Plot && self.NumCardsPlayedThisTurn > 0))
                        && DiscardsOwnHand(trigger.EffectGroup, 0, ref later)) { found = trigger.EffectGroup; break; }
            if (found == null) return 0;
            int held = sim.CardCatalog.FindCardCount(GameZoneName.Hand, self.NetId) - (actor.CurrentGameZoneName == GameZoneName.Hand ? 1 : 0);
            int draws = OwnDraws(found);
            if (!later) return 8 * Math.Max(0, held - draws);
            int drawn = Math.Max(0, Math.Min(draws, Math.Min(self.FindHandSize() - held, sim.CardCatalog.FindCardCountInDeck(self.NetId))));
            int left = self.QueryAttribute(AttributeType.Mana).Value - Math.Max(0, actor.QueryAttribute(AttributeType.ManaCost).Value);
            List<ServerCard> deck = sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, self.NetId, GameZoneName.Deck);
            double cost = 0;
            foreach (ServerCard c in deck) cost += Math.Max(0, c.QueryAttribute(AttributeType.ManaCost).Value);
            double average = deck.Count == 0 ? 1 : Math.Max(1, cost / deck.Count);
            int kept = Math.Min(drawn, (int)(Math.Max(0, left) / average));
            return 8 * held + 8 * (drawn - kept);
        }

        // The player's own hand moved to the discard pile, or friendly cards in the hand destroyed, by this group or by a triggered
        // effect it grants (an enchantment: then 'later' is set, the discard comes when that trigger fires).
        private static bool DiscardsOwnHand(EffectGroup group, int depth, ref bool later)
        {
            if (group == null || depth > 3) return false;
            foreach (Effect e in group.Effects)
            {
                foreach (PlayerEffectAction a in e.PlayerActions)
                {
                    PlayerActions.MoveCards move = a.Action as PlayerActions.MoveCards;
                    if (move == null || move.FromZoneName != GameZoneName.Hand) continue;
                    foreach (IPlayerConditionalExpression x in a.Selectors)
                    {
                        PlayerConditionals.PlayerRoleType r = x as PlayerConditionals.PlayerRoleType;
                        if (r != null && r.Check == PlayerConditionals.PlayerRoleType.Requirement.Is && r.Role == PlayerRole.Self) { if (depth > 0) later = true; return true; }
                    }
                }
                foreach (CardEffectAction a in e.CardActions)
                {
                    if (a.Action is CardActions.Destroy)
                    {
                        bool hand = false, friends = false;
                        foreach (ICardConditionalExpression x in a.Selectors)
                        {
                            CardConditionals.Zone z = x as CardConditionals.Zone;
                            if (z != null && z.Check == CardConditionals.Zone.Requirement.IsIn && GameZone.IsTypeInMask(GameZoneType.Hand, z.ZoneTypeMask)) hand = true;
                            CardConditionals.Relationship r = x as CardConditionals.Relationship;
                            if (r != null && r.Are == CardConditionals.Relationship.RelationshipType.Friends) friends = true;
                        }
                        if (hand && friends) { if (depth > 0) later = true; return true; }
                    }
                    SPTESL.Enchantment granted = a.Action is CardActions.Buff ? ((CardActions.Buff)a.Action).Enchantment
                        : a.Action is CardActions.Debuff ? ((CardActions.Debuff)a.Action).Enchantment : null;
                    if (granted != null && granted.GrantedEffects != null)
                        foreach (TriggeredEffect t in granted.GrantedEffects) if (DiscardsOwnHand(t.EffectGroup, depth + 1, ref later)) return true;
                }
            }
            return false;
        }

        private static int OwnDraws(EffectGroup group)
        {
            int n = 0;
            foreach (Effect e in group.Effects)
                foreach (PlayerEffectAction a in e.PlayerActions)
                {
                    PlayerActions.DrawCards d = a.Action as PlayerActions.DrawCards;
                    if (d != null && d.DrawFrom == PlayerActions.DrawCards.DrawDeck.Self && d.NumCards.ValueMethod == ActionValueMethod.Constant) n += d.NumCards.ConstantValue;
                }
            return n;
        }

        private static bool SafeCard(ServerCard actor, PlayerState self)
        {
            // User direction (2026-10-15): every item may be played (equip, or Mobilize to an empty lane).
            // AI milestone 1: Betray cards and cards with a choice window or a hidden target in a trigger are played too; their
            // Betray offer is scored in Choose, a choice window gets the first offered option (OfflineConsumeChoices.Choose), and a
            // target prompt is scored like any other.
            Card card = GameManager.Instance.GetCard(actor.CardId);
            return card != null && card.PlayRequirements != null && card.ActionPlayInformation != null
                && (actor.CurrentGameZoneType == GameZoneType.Prophecy || actor.CurrentGameZoneType == GameZoneType.Betray
                    || actor.CanAffordCard(self.QueryAttribute(AttributeType.Mana).Value));
        }

        // ENG-70: the Exalt offer is answered like any card choice (Confirm), and it is only made when it can be paid.
        private static bool ExaltOffer(TriggeredEffect trigger)
        { return trigger.TriggerType == EffectTriggerType.PrepareExalt || trigger.TriggerType == EffectTriggerType.PrepareExaltWithRing; }

        private static bool UsefulRing(Simulation sim, PlayerState self, PlayerState enemy)
        {
            int mana = self.QueryAttribute(AttributeType.Mana).Value;
            foreach (ServerCard card in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, self.NetId, GameZoneName.Hand))
            {
                Card definition = GameManager.Instance.GetCard(card.CardId);
                if (definition == null || definition.PlayRequirements == null || definition.ActionPlayInformation == null
                    || definition.PlayRequirements.PlayerRequirements.Count != 0 || card.HasSubtype(CardSubtype.Item)
                    || card.QueryAttribute(AttributeType.Betray).Value > 0 || card.QueryAttribute(AttributeType.Mobilize).Value > 0
                    || card.CanAffordCard(mana) || !card.CanAffordCard(mana + 1)) continue;
                bool custom = false;
                foreach (PlayCardAbility ability in definition.ActionPlayInformation) if (ability.CustomUiType != CustomCardUiType.None) custom = true;
                if (custom) continue;
                bool canTarget = true;
                try
                {
                    foreach (PlayCardAbility ability in definition.ActionPlayInformation)
                        if (!CardCommandUtilities.TargetRequirementsMet(ability.PlayTargetingType,
                            CommandRestoration.SpellTargets(sim.CardCatalog, card, ability.PlayTargetingType, ability.EffectGroup.Effects,
                                ability.TargetSelectors, sim.Players, ability.IsDamageOnly, false).Count > 0
                            || CommandRestoration.LaneTargets(sim.CardCatalog, card, ability.PlayTargetingType, ability.TargetSelectors, self, enemy).Count > 0)) canTarget = false;
                }
                catch (NotSupportedException) { canTarget = false; }   // a targeting rule not restored yet: never worth the ring (it stalled the AI's turn)
                if (!canTarget || CardCommandUtilities.HasManaCostRestriction(card, self.NetId, sim.CardCatalog)) continue;
                double summonValue = 0;
                if (definition.TriggeredEffects != null)
                    foreach (TriggeredEffect trigger in definition.TriggeredEffects)
                    {
                        if ((trigger.CustomUiType != CustomCardUiType.None && trigger.CustomUiType != CustomCardUiType.TargetCemetery && !ExaltOffer(trigger)) || trigger.SecretTarget) { custom = true; break; }
                        if (trigger.TriggerType == EffectTriggerType.Summon) summonValue += ScorePlayed(sim, card, null, self, enemy, trigger.EffectGroup);
                    }
                if (custom || summonValue < -1000000) continue;
                GameZone board = sim.CardCatalog.FindGameZone(self.NetId, card.FindGameZoneName(GameZoneType.Board));
                if (board == null) continue;
                // ENG-115: only when the play the ring unlocks would be chosen. ChooseDecision passes rather than make a play
                // scoring 0 or less, so a ring spent on one was followed by ending the turn.
                if (RingPlayScore(sim, card, definition, board, self, enemy) > 0) return true;
            }
            return false;
        }

        // GatherPlays' score for the card's best target and lane, without the checks that need its command (it can't be
        // afforded yet, so it has none).
        private static double RingPlayScore(Simulation sim, ServerCard card, Card definition, GameZone board, PlayerState self, PlayerState enemy)
        {
            bool creature = card.HasSubtype(CardSubtype.Creature);
            double laneScore = double.NegativeInfinity;
            for (int lane = 0; lane < board.LaneList.Count; lane++)
                if (!board.LaneList[lane].IsLaneFull())
                    laneScore = Math.Max(laneScore, creature ? CardValue(card) + 8 + LaneTempo(sim, card, self, enemy, lane) : 0);
            if (double.IsNegativeInfinity(laneScore)) return laneScore;
            int level = self.GetActionLevel(card.CardId);
            PlayCardAbility ability = definition.ActionPlayInformation.Count > level ? definition.ActionPlayInformation[level] : null;
            List<ServerCard> targets = new List<ServerCard>();
            List<BoardLaneTarget> laneTargets = new List<BoardLaneTarget>();
            if (ability != null)
            {
                foreach (CardNetUid uid in CommandRestoration.SpellTargets(sim.CardCatalog, card, ability.PlayTargetingType, ability.EffectGroup.Effects,
                    ability.TargetSelectors, sim.Players, ability.IsDamageOnly, false))
                {
                    ServerCard target = Find(sim, uid.Id);
                    if (Visible(target, self)) targets.Add(target);
                }
                laneTargets.AddRange(CommandRestoration.LaneTargets(sim.CardCatalog, card, ability.PlayTargetingType, ability.TargetSelectors, self, enemy));
            }
            if (targets.Count == 0) targets.Add(null);
            if (laneTargets.Count == 0) laneTargets.Add(BoardLaneTarget.None);
            double best = double.NegativeInfinity;
            foreach (ServerCard target in targets)
                foreach (BoardLaneTarget laneTarget in laneTargets)
                {
                    double score = laneScore;
                    if (ability != null) score += ScorePlayed(sim, card, target, self, enemy, ability.EffectGroup, Lane(self, enemy, laneTarget));
                    if (definition.TriggeredEffects != null)
                        foreach (TriggeredEffect trigger in definition.TriggeredEffects)
                            if (trigger.TriggerType == EffectTriggerType.Summon && trigger.CustomUiType == CustomCardUiType.None)
                                score += ScorePlayed(sim, card, target, self, enemy, trigger.EffectGroup);
                    best = Math.Max(best, score);
                }
            if (creature)
                best += 0.5 * LaterTriggers(sim, card, self, enemy);
            return best - Math.Max(0, card.QueryAttribute(AttributeType.ManaCost).Value) * 0.25;
        }

        public static double ScoreAttack(ServerCard attacker, ServerCard defender, ServerCard enemyAvatar)
        {
            int damage = PredictDamage(attacker, defender, Power(attacker));
            bool defenderDies = DiesFrom(attacker, defender, damage);
            bool defendingFirst = Has(defender, AttributeType.FirstStrike) && !Has(attacker, AttributeType.FirstStrike);
            int counter = defender.CanCardCounterAttack() ? PredictDamage(defender, attacker, Power(defender)) : 0;
            bool attackerDies = DiesFrom(defender, attacker, counter);
            if (defendingFirst && attackerDies) { damage = 0; defenderDies = false; }
            if (Has(attacker, AttributeType.FirstStrike) && !Has(defender, AttributeType.FirstStrike) && defenderDies) { counter = 0; attackerDies = false; }
            if (defender.HasSubtype(CardSubtype.Avatar))
                return defenderDies ? 1000000 : damage * 6 + (Has(attacker, AttributeType.Drain) ? damage * 2 : 0) - (attackerDies ? CardValue(attacker) : 0);
            double score = (defenderDies ? CardValue(defender) + 18 : damage * 1.5) -
                (attackerDies ? CardValue(attacker) + 12 : counter * 1.5);
            if (defenderDies && defender.MustBeAttackedFirst()) score += 9;
            if (Has(defender, AttributeType.Ward) && damage == 0 && Power(attacker) > 0) score += 4;
            if (Has(attacker, AttributeType.Breakthrough) && damage > defender.CurrentHealth && enemyAvatar != null)
            {
                int excess = damage - defender.CurrentHealth;
                int face = PredictDamage(attacker, enemyAvatar, excess);
                score += DiesFrom(attacker, enemyAvatar, face) ? 1000000 : face * 6;
            }
            return score;
        }

        // Mirrors the ordinary surviving Damage/Fight attributes without mutating
        // native cards. Triggered effects and redirection are not simulated here.
        private static int PredictDamage(ServerCard source, ServerCard target, int raw)
        {
            if (raw <= 0 || !target.CanTakeDamageFromCard(source, Has(source, AttributeType.Wounded))
                || (Has(target, AttributeType.Ward) && !source.CanIgnoreEnemyKeywords(target))) return 0;
            CardAttributeQueryResult percent = target.QueryAttribute(AttributeType.PercentDamageTaken);
            int value = percent.HasAttribute ? (int)Math.Round(raw * (percent.Value / 100.0), MidpointRounding.AwayFromZero) : raw;
            if (Has(target, AttributeType.DoubleDamageFromSkeevers) && source.HasSubtype(CardSubtype.Skeever)) value *= 2;
            return Math.Max(0, value);
        }
        private static bool DiesFrom(ServerCard source, ServerCard target, int damage)
        {
            return damage > 0 && !Has(target, AttributeType.Immortal) && (damage >= target.CurrentHealth ||
                (target.HasSubtype(CardSubtype.Creature) && Has(source, AttributeType.Deathtouch)
                && !Has(target, AttributeType.ImmuneToLethal) && !target.CanIgnoreEnemyKeywords(source)));
        }

        private static double ChoiceScore(Simulation sim, TurnState turn, ServerCard actor, ServerCard target, PlayerState self, PlayerState enemy)
        {
            if (turn.EffectTriggerQueues.Active.Count > 0)
                return ScoreEffects(sim, actor, target, self, enemy, turn.EffectTriggerQueues.Active.Peek().TriggeredEffect.EffectGroup);
            // Offered targets remain legal, but unidentified effect polarity is
            // intentionally neutral rather than assuming enemy damage.
            return 1;
        }

        // Mirrors the native ServerEffectUtilities BoardLaneTarget -> LaneIdentifier conversion.
        private static LaneIdentifier Lane(PlayerState self, PlayerState enemy, BoardLaneTarget lane)
        {
            if (lane == BoardLaneTarget.None) return LaneIdentifier.GetInvalid();
            int index = lane != BoardLaneTarget.MyLeftLane && lane != BoardLaneTarget.OtherLeftLane ? 1 : 0;
            PlayerUniqueId owner = lane != BoardLaneTarget.MyLeftLane && lane != BoardLaneTarget.MyRightLane ? enemy.NetId : self.NetId;
            return new LaneIdentifier(GameZoneName.CreatureBoard, owner, index);
        }

        private static double ScoreEffects(Simulation sim, ServerCard actor, ServerCard target, PlayerState self, PlayerState enemy, EffectGroup group)
        { return ScoreEffects(sim, actor, target, self, enemy, group, LaneIdentifier.GetInvalid()); }

        // AGT-10 (scorer reading, A): the play ability and Summon of the card being played. Original graphs put "Self is on the board"
        // (a ZoneRequirement) on these effects: the card is on the board while they resolve, but it is still in the hand while the AI
        // scores the play, so the requirement failed and the whole effect scored 0 (Edict of Azura, Calm, Fireball, Arrow in the Knee
        // and eight more were never cast). Only for this card's own play ability and Summon; every other card's triggers are unchanged.
        [ThreadStatic] private static ServerCard played;
        private static double ScorePlayed(Simulation sim, ServerCard actor, ServerCard target, PlayerState self, PlayerState enemy, EffectGroup group)
        { return ScorePlayed(sim, actor, target, self, enemy, group, LaneIdentifier.GetInvalid()); }
        private static double ScorePlayed(Simulation sim, ServerCard actor, ServerCard target, PlayerState self, PlayerState enemy, EffectGroup group, LaneIdentifier lane)
        {
            ServerCard outer = played;
            played = actor;
            try { return ScoreEffects(sim, actor, target, self, enemy, group, lane); }
            finally { played = outer; }
        }

        private static bool OnBoardWhenPlayed(ICardRequirement requirement, ServerCard actor)
        {
            CardRequirements.ZoneRequirement zone = requirement as CardRequirements.ZoneRequirement;
            return zone != null && actor != null && played == actor && zone.LhsCard == CardRole.Self
                && zone.Conditional.Check == CardConditionals.Zone.Requirement.IsIn && GameZone.IsTypeInMask(GameZoneType.Board, zone.Conditional.ZoneTypeMask);
        }

        private static double ScoreEffects(Simulation sim, ServerCard actor, ServerCard target, PlayerState self, PlayerState enemy, EffectGroup group, LaneIdentifier lane)
        {
            if (group == null) return 0;
            double score = 0;
            CardConditionalArguments ca = new CardConditionalArguments(sim.CardCatalog, actor, actor, target, target, null, lane);
            PlayerConditionalArguments pa = new PlayerConditionalArguments(sim.CardCatalog, sim.Players.Find(delegate(PlayerState p) { return p.NetId == actor.OwnerNetId; }), self,
                target == null ? null : sim.Players.Find(delegate(PlayerState p) { return p.NetId == target.OwnerNetId; }),
                target == null ? null : sim.Players.Find(delegate(PlayerState p) { return p.NetId == target.OwnerNetId; }),
                sim.Players.Find(delegate(PlayerState p) { return p.NetId != actor.OwnerNetId; }));
            // AGT-10 C1 (head): Banish of a creature is scored as a destroy, but only when nothing in the same play brings a card back
            // (A Night to Remember banishes, then ReturnToBoard: not a destroy).
            bool returns = false;
            foreach (Effect e in group.Effects)
                foreach (CardEffectAction a in e.CardActions)
                    if (a.Action is CardActions.ReturnToBoard || a.Action is CardActions.ReturnToHand) returns = true;
            foreach (Effect effect in group.Effects)
            {
                if (effect.ExecuteValueRequirements.Count != 0 || effect.ExecuteLaneRequirements.Count != 0) continue;
                // Zone requirements are read-only checks (original Cliff Hunter / Ashlander Zealot: the battler must be on the
                // board); any other card requirement still makes the effect unscored.
                bool zonesMet = true;
                foreach (ICardRequirement requirement in effect.ExecuteCardRequirements)
                    if (!(requirement is CardRequirements.ZoneRequirement) || (!requirement.IsRequirementMet(ca, pa, default(TriggerConditionalArguments)) && !OnBoardWhenPlayed(requirement, actor))) { zonesMet = false; break; }
                if (!zonesMet) continue;
                // Evaluate native player requirements read-only (no history log); a failed requirement means no effect.
                bool met = true;
                foreach (IPlayerRequirement requirement in effect.ExecutePlayerRequirements)
                    if (!(requirement is PlayerRequirements.PlayerCountOfCardsRequirement || requirement is PlayerRequirements.PlayerAttributeValueRequirement)
                        || !requirement.IsRequirementMet(default(PlayerConditionalLog), pa, ca, default(TriggerConditionalArguments))) { met = false; break; }
                if (!met) continue;
                foreach (CardEffectAction action in effect.CardActions)
                {
                    CardActions.Damage damage = action.Action as CardActions.Damage;
                    CardActions.Destroy destroy = action.Action as CardActions.Destroy;
                    // Only the one creature the player chose (Soulburst, Cast Into Time); "banish all" (the story card Sheogorath's Wrath,
                    // whose play can also end the game for its caster) stays unscored.
                    bool banish = action.Action is CardActions.Banish && !returns && action.Selectors.Exists(delegate(ICardConditionalExpression x)
                        { CardConditionals.CardRoleType role = x as CardConditionals.CardRoleType; return role != null && role.Role == CardRole.DecisionTarget; });
                    CardActions.Buff buff = action.Action as CardActions.Buff;
                    CardActions.Debuff debuff = action.Action as CardActions.Debuff;
                    CardActions.Freeze freeze = action.Action as CardActions.Freeze;
                    SPTESL.Enchantment stats = buff != null ? buff.Enchantment : debuff != null ? debuff.Enchantment : null;
                    CardActions.Ward ward = action.Action as CardActions.Ward;
                    CardActions.Silence silence = action.Action as CardActions.Silence;
                    CardActions.Heal heal = action.Action as CardActions.Heal;
                    CardActions.GiveKeyword keyword = action.Action as CardActions.GiveKeyword;
                    CardActions.Fight fight = action.Action as CardActions.Fight;
                    CardActions.Cover cover = action.Action as CardActions.Cover;
                    if (ward != null || silence != null || heal != null || keyword != null || fight != null || cover != null)
                    {
                        if (heal != null && (heal.HealthGain.ValueMethod != ActionValueMethod.Constant || heal.FullHeal || heal.HealToAVDValue)) continue;
                        if (keyword != null && (keyword.RandomKeyword || keyword.KeywordAttrib != AttributeType.Taunt)) continue;
                        bool plain = true;
                        foreach (ICardConditionalExpression selector in action.Selectors)
                            if (!(selector is CardConditionals.CardRoleType) && !(selector is CardConditionals.Subtype)
                                && !(selector is CardConditionals.Zone) && !(selector is CardConditionals.Relationship)
                                && !(selector is CardConditionals.InTargetedLane) && !(selector is CardConditionals.AttributeValue)) plain = false;
                        if (!plain) continue;
                        List<ServerCard> seen = new List<ServerCard>();
                        foreach (PlayerState player in sim.Players)
                        {
                            seen.AddRange(sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, player.NetId, GameZoneName.CreatureBoard));
                            seen.AddRange(sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, player.NetId, GameZoneName.AvatarBoard));
                        }
                        List<ServerCard> chosen = CardConditionals.EvaluateSelectorsOnServerCardList(action.Selectors, seen, ca, pa, default(TriggerConditionalArguments));
                        double share = RandomShare(action, chosen.Count);
                        foreach (ServerCard recipient in chosen)
                            score += share * (ward != null ? KeywordGainScore(recipient, self, AttributeType.Ward, 4)
                                : cover != null ? (Has(recipient, AttributeType.Taunt) || Has(recipient, AttributeType.ImmuneToCover) ? 0 : KeywordGainScore(recipient, self, AttributeType.Cover, 2))
                                : keyword != null ? KeywordGainScore(recipient, self, AttributeType.Taunt, 2)
                                : silence != null ? SilenceScore(recipient, self)
                                : heal != null ? HealScore(recipient, self, heal.HealthGain.ConstantValue)
                                : FightScore(actor, recipient, self));
                        continue;
                    }
                    int amount = damage == null ? 0 : VisibleAmount(damage.HealthLoss, ca, pa);
                    if ((damage == null && destroy == null && !banish && stats == null && freeze == null) || amount < 0) continue;
                    bool simple = true;
                    // SubtypeCount reads the subtypes of cards already gathered from the board (Flaming Breath, Fireball, Soulburst).
                    foreach (ICardConditionalExpression selector in action.Selectors)
                        if (!(selector is CardConditionals.CardRoleType) && !(selector is CardConditionals.Subtype) && !(selector is CardConditionals.SubtypeCount)
                            && !(selector is CardConditionals.Zone) && !(selector is CardConditionals.Relationship)
                            && !(selector is CardConditionals.InSameLane) && !(selector is CardConditionals.AttributeValue)
                            && !(selector is CardConditionals.Damaged) && !(selector is CardConditionals.InTargetedLane)) simple = false;
                    if (!simple) continue;
                    List<ServerCard> visible = new List<ServerCard>();
                    foreach (PlayerState player in sim.Players)
                    {
                        visible.AddRange(sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, player.NetId, GameZoneName.CreatureBoard));
                        visible.AddRange(sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, player.NetId, GameZoneName.AvatarBoard));
                    }
                    List<ServerCard> recipients = CardConditionals.EvaluateSelectorsOnServerCardList(action.Selectors, visible, ca, pa, default(TriggerConditionalArguments));
                    double fraction = RandomShare(action, recipients.Count);
                    foreach (ServerCard recipient in recipients)
                        score += fraction * (destroy != null || banish ? DestroyScore(recipient, self) : damage != null ? DamageScore(actor, recipient, self, amount)
                            : stats != null ? StatScore(sim, recipient, self, enemy, stats) : ShackleScore(recipient, self, freeze));
                }
                foreach (PlayerEffectAction action in effect.PlayerActions)
                {
                    bool simple = true;
                    foreach (IPlayerConditionalExpression selector in action.Selectors) if (!(selector is PlayerConditionals.PlayerRoleType)) simple = false;
                    if (!simple) continue;
                    foreach (PlayerState player in sim.Players)
                    {
                        bool selected = true;
                        foreach (IPlayerConditionalExpression selector in action.Selectors)
                            if (!selector.Evaluate(player, pa, ca, default(TriggerConditionalArguments), default(PlayerConditionalLog))) selected = false;
                        if (!selected) continue;
                        PlayerActions.DamageAvatarOfPlayer damage = action.Action as PlayerActions.DamageAvatarOfPlayer;
                        if (damage != null && damage.Amount.ValueMethod == ActionValueMethod.Constant)
                        { ServerCard avatar = Avatar(sim, player); if (avatar != null) score += DamageScore(actor, avatar, self, damage.Amount.ConstantValue); }
                        PlayerActions.DrawCards draw = action.Action as PlayerActions.DrawCards;
                        if (draw != null && draw.NumCards.ValueMethod == ActionValueMethod.Constant)
                            score += DrawScore(sim, actor, player, self, draw);
                    }
                }
            }
            return score;
        }

        // AGT-10 scorer reading C1: a damage amount is read when it is a count the player can see -- a constant, the played card's
        // Empower count, or a value shown on the played card itself (Dragon's Fury's damage). Random and other amounts are not
        // scored (-1).
        private static int VisibleAmount(ActionValueData value, CardConditionalArguments ca, PlayerConditionalArguments pa)
        {
            if (value.ValueMethod == ActionValueMethod.Constant) return value.ConstantValue;
            bool shown = value.ValueMethod == ActionValueMethod.TotalEmpowerCount
                || ((value.ValueMethod == ActionValueMethod.ValueOfCardRareAttribute || value.ValueMethod == ActionValueMethod.ValueOfCardAttribute)
                    && value.CardRole == CardRole.Self);
            return shown ? Math.Max(0, ActionValueData.EvaluateValue(value, ca, pa, default(TriggerConditionalArguments), null)) : -1;
        }

        private static double DamageScore(ServerCard actor, ServerCard target, PlayerState self, int raw)
        {
            int damage = PredictDamage(actor, target, raw);
            double score = target.HasSubtype(CardSubtype.Avatar) ? damage * 6 : damage * 2;
            if (DiesFrom(actor, target, damage)) score += target.HasSubtype(CardSubtype.Avatar) ?
                (target.OwnerNetId == self.NetId ? 2000000 : 1000000) : CardValue(target) + 12 + ThreatRemoved(target, self);
            return target.OwnerNetId == self.NetId ? -score : score;
        }

        // Draw-pile counts are public. Never inspect card identities or simulate RNG.
        // Empty-deck health/rune arithmetic mirrors original DrawOutOfCardsCard.
        private static double DrawScore(Simulation sim, ServerCard actor, PlayerState player, PlayerState self, PlayerActions.DrawCards draw)
        {
            PlayerState deckOwner = draw.DrawFrom == PlayerActions.DrawCards.DrawDeck.Self ? player
                : sim.Players.Find(delegate(PlayerState p) { return p.NetId != player.NetId; });
            int remaining = sim.CardCatalog.FindCardCountInDeck(deckOwner.NetId);
            int hand = sim.CardCatalog.FindCardCount(GameZoneName.Hand, player.NetId);
            if (actor.OwnerNetId == player.NetId && actor.CurrentGameZoneName == GameZoneName.Hand) hand--;
            ServerCard avatar = Avatar(sim, player);
            int health = avatar == null ? 0 : avatar.CurrentHealth;
            int runes = player.QueryAttribute(AttributeType.NumRunes).Value;
            int runeHealth = player.QueryAttribute(AttributeType.RuneHealth).Value;
            double score = 0;
            for (int i = 0; i < draw.NumCards.ConstantValue; i++)
            {
                if (draw.StopAtHandLimit && hand >= player.FindHandSize()) break;
                if (remaining > 0)
                {
                    remaining--;
                    if (hand < player.FindHandSize()) { hand++; score += 8; }
                    else score -= 2;
                }
                else if (!draw.IgnoreDeckingRule && avatar != null)
                {
                    int nextHealth = Math.Min(health, runes * runeHealth);
                    score -= (health - nextHealth) * 6;
                    if (runes > 0) { runes--; score -= 5; }
                    if (nextHealth <= 0 && health > 0) score -= 2000000;
                    health = nextHealth;
                }
            }
            return player.NetId == self.NetId ? score : -score;
        }
        // Reconstructed ranking only. Match the surviving ServerCard.Kill rejection
        // predicates without executing destruction, advancing RNG or changing cards.
        private static double DestroyScore(ServerCard target, PlayerState self) { return DestroyScore(target, self, true); }
        // AGT-10 change 5: a destroy that acts now removes the threat before the enemy's attack (ThreatRemoved at low health); a
        // delayed one (Writ of Execution, at the start of the caster's next turn) does not, and scores without it.
        private static double DestroyScore(ServerCard target, PlayerState self, bool now)
        {
            if (target == null || !target.HasSubtype(CardSubtype.Creature) || target.CurrentGameZoneType != GameZoneType.Board
                || target.IsDying() || Has(target, AttributeType.Immortal) || Has(target, AttributeType.Indestructible)) return 0;
            double score = CardValue(target) + 12 + (now ? ThreatRemoved(target, self) : 0);
            return target.OwnerNetId == self.NetId ? -score : score;
        }
        // Reconstructed ranking only: constant Add stat enchantments and native Freeze
        // eligibility are read from visible board state without applying them.
        private static double StatScore(Simulation sim, ServerCard target, PlayerState self, PlayerState enemy, SPTESL.Enchantment enchantment)
        {
            if (target != null && target.HasSubtype(CardSubtype.Avatar) && target.CurrentGameZoneType == GameZoneType.Board)
            {
                int gain = 0;
                foreach (EnchantmentAttributeModification m in enchantment.AttributeModifications)
                    if (m.ModificationType == EnchantmentAttributeModificationType.Add && m.AttributeName == AttributeType.MaxMana) gain += m.Value; else return 0;
                double ramp = gain * 3;
                return target.OwnerNetId == self.NetId ? ramp : -ramp;
            }
            if (target == null || !target.HasSubtype(CardSubtype.Creature) || target.CurrentGameZoneType != GameZoneType.Board || target.IsDying()) return 0;
            // AGT-10 A: a stat change that ends this turn only matters through an attack this turn: on the AI's creature (War Cry,
            // "+2/+0 this turn") if that creature can still attack; on an enemy creature (Calm, "-4/-0 this turn") if any creature of
            // the AI's can. From the enchantment's own duration; no new weight.
            if (enchantment.ExpiresAtEndOfTurn && (target.OwnerNetId == self.NetId ? !CommandRestoration.CanAttack(sim.CardCatalog, self, enemy, target)
                : !sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, self.NetId, GameZoneName.CreatureBoard)
                    .Exists(delegate(ServerCard c) { return CommandRestoration.CanAttack(sim.CardCatalog, self, enemy, c); }))) return 0;
            // AGT-10 C2 (head): Writ of Execution marks a creature to be destroyed at the start of its caster's next turn. Scored as
            // DestroyScore -- a delayed destroy scored as certain (the creature could still leave the board first); not a threat removed
            // before the enemy's next attack (change 5).
            foreach (EnchantmentAttributeModification m in enchantment.AttributeModifications)
                if (m.ModificationType == EnchantmentAttributeModificationType.Set && m.AttributeName == AttributeType.MarkedForDeath && m.Value > 0)
                    return DestroyScore(target, self, false);
            int attack = 0, health = 0, keywords = 0;
            foreach (EnchantmentAttributeModification m in enchantment.AttributeModifications)
            {
                // A keyword set on (Loyal Housecarl's original "+2/+2 and Guard" is Add Attack, Add MaxHealth, Set Taunt 1).
                if (m.ModificationType == EnchantmentAttributeModificationType.Set && m.Value > 0 && Keyword(m.AttributeName))
                { if (!Has(target, m.AttributeName)) keywords++; continue; }
                // AGT-10 scorer reading C2: "set power/health to N" (Lay Down Arms, Be At Peace, Trespasser's Bane, Power of the
                // Almsivi) is read as the change from the target's visible power and current health, with the same weights as Add.
                if (m.ModificationType == EnchantmentAttributeModificationType.Set && m.AttributeName == AttributeType.Attack) { attack += m.Value - Power(target); continue; }
                if (m.ModificationType == EnchantmentAttributeModificationType.Set && m.AttributeName == AttributeType.MaxHealth) { health += m.Value - Math.Max(0, target.CurrentHealth); continue; }
                // AI milestone 1 round 2: "multiply" (Dremora Markynaz doubles a creature's power and health) is read as the change from the
                // target's visible power and current health, like "set"; before, it scored 0 and no target was chosen.
                if (m.ModificationType == EnchantmentAttributeModificationType.Multiply && m.AttributeName == AttributeType.Attack) { attack += Power(target) * (m.Value - 1); continue; }
                if (m.ModificationType == EnchantmentAttributeModificationType.Multiply && m.AttributeName == AttributeType.MaxHealth) { health += Math.Max(0, target.CurrentHealth) * (m.Value - 1); continue; }
                if (m.ModificationType != EnchantmentAttributeModificationType.Add) return 0;
                if (m.AttributeName == AttributeType.Attack) attack += m.Value;
                else if (m.AttributeName == AttributeType.MaxHealth) health += m.Value;
                else return 0;
            }
            double score = target.CurrentHealth + health <= 0 && !Has(target, AttributeType.Immortal)
                ? -(CardValue(target) + 12)
                : Math.Max(-Power(target), attack) * 3 + health * 1.5 + keywords * 2;
            return target.OwnerNetId == self.NetId ? score : -score;
        }
        // Best visible-target value of replaying a Betray action (read-only estimate).
        private static double BetrayReplayValue(Simulation sim, ServerCard action, PlayerState self, PlayerState enemy)
        {
            Card card = GameManager.Instance.GetCard(action.CardId);
            if (card == null || card.ActionPlayInformation == null || card.ActionPlayInformation.Count == 0) return 0;
            PlayCardAbility ability = card.ActionPlayInformation[0];
            if (ability.PlayTargetingType == PlayTargetingType.NoTarget) return ScorePlayed(sim, action, null, self, enemy, ability.EffectGroup);
            double best = 0;
            foreach (PlayerState player in sim.Players)
                foreach (ServerCard target in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, player.NetId, GameZoneName.CreatureBoard))
                    best = Math.Max(best, ScorePlayed(sim, action, target, self, enemy, ability.EffectGroup));
            if (ability.TargetSelectors.Exists(delegate(DecisionConditionalExpression d) { return d.DecisionType == SPTESL.DecisionType.Lane; }))
                foreach (BoardLaneTarget lane in new BoardLaneTarget[] { BoardLaneTarget.MyLeftLane, BoardLaneTarget.MyRightLane, BoardLaneTarget.OtherLeftLane, BoardLaneTarget.OtherRightLane })
                    best = Math.Max(best, ScorePlayed(sim, action, null, self, enemy, ability.EffectGroup, Lane(self, enemy, lane)));
            return best;
        }

        // Native SelectorSort.Random returns NumToReturn of the matches: score the expectation, not every match.
        private static double RandomShare(CardEffectAction action, int matches)
        {
            if (action.SelectorSort == null || action.SelectorSort.Method != CardListSort.SortMethod.Random || matches <= 0) return 1;
            if (action.SelectorSort.NumToReturn.ValueMethod != ActionValueMethod.Constant) return 0;
            int n = action.SelectorSort.NumToReturn.ConstantValue;
            return n <= 0 ? 1 : Math.Min(n, matches) / (double)matches;
        }

        // A played creature's Pilfer, Slay, Veteran and Last Gasp act later (on an attack or a death), not before the enemy's next
        // attack, so they are scored without the low-health bonus (change 5). Attacks made now still score Slay/Pilfer/Veteran with it.
        private static double LaterTriggers(Simulation sim, ServerCard card, PlayerState self, PlayerState enemy)
        {
            bool was = lowHealth;
            lowHealth = false;
            try
            {
                return TriggerValue(sim, card, EffectTriggerType.Pilfer, self, enemy) + TriggerValue(sim, card, EffectTriggerType.Slay, self, enemy)
                    + TriggerValue(sim, card, EffectTriggerType.Veteran, self, enemy) + TriggerValue(sim, card, EffectTriggerType.LastGaspTrigger, self, enemy);
            }
            finally { lowHealth = was; }
        }

        // Reconstructed valuation of the creature's own keyword triggers (no mutation, no hidden information).
        private static double TriggerValue(Simulation sim, ServerCard card, EffectTriggerType type, PlayerState self, PlayerState enemy)
        {
            Card definition = GameManager.Instance.GetCard(card.CardId);
            double score = 0;
            if (definition != null && definition.TriggeredEffects != null)
                foreach (TriggeredEffect trigger in definition.TriggeredEffects)
                    if (trigger.TriggerType == type && trigger.CustomUiType == CustomCardUiType.None && trigger.ClientTargetingType == PlayTargetingType.NoTarget)
                        score += ScoreEffects(sim, card, null, self, enemy, trigger.EffectGroup);
            return score;
        }

        // Pilfer on avatar damage, Slay on a predicted kill, Veteran on a first attack the attacker survives.
        private static double AttackTriggerBonus(Simulation sim, ServerCard attacker, ServerCard defender, PlayerState self, PlayerState enemy)
        {
            int damage = PredictDamage(attacker, defender, Power(attacker));
            bool defenderDies = DiesFrom(attacker, defender, damage);
            int counter = defender.HasSubtype(CardSubtype.Creature) && defender.CanCardCounterAttack() ? PredictDamage(defender, attacker, Power(defender)) : 0;
            if (Has(attacker, AttributeType.FirstStrike) && !Has(defender, AttributeType.FirstStrike) && defenderDies) counter = 0;
            bool attackerDies = DiesFrom(defender, attacker, counter);
            double bonus = 0;
            if (defender.HasSubtype(CardSubtype.Avatar) && damage > 0) bonus += TriggerValue(sim, attacker, EffectTriggerType.Pilfer, self, enemy);
            if (defender.HasSubtype(CardSubtype.Creature) && defenderDies) bonus += TriggerValue(sim, attacker, EffectTriggerType.Slay, self, enemy);
            if (!attackerDies && attacker.QueryGameJournalCount(CardJournal.Attacked) == 0) bonus += TriggerValue(sim, attacker, EffectTriggerType.Veteran, self, enemy);
            return bonus;
        }

        private static double KeywordGainScore(ServerCard target, PlayerState self, AttributeType keyword, double value)
        {
            if (target == null || !target.HasSubtype(CardSubtype.Creature) || target.CurrentGameZoneType != GameZoneType.Board || target.IsDying() || Has(target, keyword)) return 0;
            return target.OwnerNetId == self.NetId ? value : -value;
        }
        private static double SilenceScore(ServerCard target, PlayerState self)
        {
            if (target == null || !target.HasSubtype(CardSubtype.Creature) || target.CurrentGameZoneType != GameZoneType.Board || target.IsDying()
                || Has(target, AttributeType.ImmuneToSilence)) return 0;
            double value = (Has(target, AttributeType.Ward) ? 4 : 0) + (Has(target, AttributeType.Deathtouch) ? 6 : 0) + (Has(target, AttributeType.Taunt) ? 3 : 0)
                + (Has(target, AttributeType.Drain) ? 2 : 0) + (Has(target, AttributeType.Regenerate) ? 2 : 0) + (Has(target, AttributeType.Breakthrough) ? 2 : 0);
            // ENG-120: Silence also removes the creature's own stat enchantments (not lane or board auras, which come back).
            // A buff is worth removing from an enemy and a debuff worth keeping, scored the way StatScore scores a gain.
            int attack = 0, health = 0;
            foreach (EnchantmentInstance e in target.Enchantments)
            {
                if (e == null || e.Enchantment == null || target.AuraEnchantments.Contains(e)) continue;
                int stacks = Math.Max(1, e.Stacks);
                foreach (EnchantmentAttributeModification m in e.Enchantment.AttributeModifications)
                    if (m.ModificationType == EnchantmentAttributeModificationType.Add)
                    {
                        if (m.AttributeName == AttributeType.Attack) attack += m.Value * stacks;
                        else if (m.AttributeName == AttributeType.MaxHealth) health += m.Value * stacks;
                    }
            }
            if (health > 0 && target.CurrentHealth - health <= 0 && !Has(target, AttributeType.Immortal)) value += CardValue(target) + 12;
            else value += Math.Min(Power(target), attack) * 3 + health * 1.5;
            return target.OwnerNetId == self.NetId ? -value : value;
        }
        private static double HealScore(ServerCard target, PlayerState self, int amount)
        {
            if (target == null || amount <= 0 || Has(target, AttributeType.NoHealing)) return 0;
            double value = target.HasSubtype(CardSubtype.Avatar) ? Math.Min(amount, Math.Max(0, 30 - target.CurrentHealth) + 1) * 1.5 : 0;
            return target.OwnerNetId == self.NetId ? value : -value;
        }
        // Battle is scored with the existing combat predictor (instigator as attacker); no state change.
        private static double FightScore(ServerCard actor, ServerCard target, PlayerState self)
        {
            if (target == null || actor == null || !target.HasSubtype(CardSubtype.Creature) || target.CurrentGameZoneType != GameZoneType.Board) return 0;
            double score = ScoreAttack(actor, target, null);
            return target.OwnerNetId == self.NetId ? -Math.Abs(score) : score;
        }
        private static double ShackleScore(ServerCard target, PlayerState self, CardActions.Freeze freeze)
        {
            if (target == null || !target.HasSubtype(CardSubtype.Creature) || target.CurrentGameZoneType != GameZoneType.Board || target.IsDying()
                || !CardActions.Freeze.CanFreeze(target, freeze.PermanentFreeze)) return 0;
            double score = Power(target) * 2 + 2;
            return target.OwnerNetId == self.NetId ? -score : score;
        }
        private static double LaneTempo(Simulation sim, ServerCard actor, PlayerState self, PlayerState enemy, int lane)
        {
            double ours = 0, theirs = 0;
            foreach (ServerCard card in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == lane; }, self.NetId, GameZoneName.CreatureBoard)) ours += Power(card);
            foreach (ServerCard card in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == lane; }, enemy.NetId, GameZoneName.CreatureBoard)) theirs += Power(card);
            return Math.Max(-8, Math.Min(8, theirs - ours));
        }
        // AGT-10 change 2: a support stays on the board and keeps working (an ongoing aura, triggers or an Activate), which the
        // effect scorer cannot read, so every support scored -0.25 x cost and none was ever played (census: 0 of 55 collectible;
        // 0 plays in 640 strategic matches). It now scores 2 + its uses (at most 3), plus its cost back, so a support is played
        // when nothing better is on offer, and a creature (CardValue + 8 and up) is still played first. A full support row:
        // replacing one costs CardValue + 15 (GatherPlays), more than any support is worth, so a support never replaces another.
        private static double SupportValue(ServerCard card)
        {
            int uses = card.QueryAttribute(AttributeType.UnlimitedUses).Value > 0 ? 3 : Math.Min(3, Math.Max(0, card.QueryAttribute(AttributeType.TotalUsesAllowed).Value));
            return 2 + uses + Math.Max(0, card.QueryAttribute(AttributeType.ManaCost).Value) * 0.25;
        }

        private static double CardValue(ServerCard card) { return Power(card) * 3 + Math.Max(0, card.CurrentHealth) * 1.5 + (Has(card, AttributeType.Ward) ? 4 : 0) + (Has(card, AttributeType.Deathtouch) ? 6 : 0); }
        private static int Power(ServerCard card) { return Math.Max(0, card.QueryAttribute(AttributeType.Attack).Value); }
        private static bool Has(ServerCard card, AttributeType attribute) { return card.QueryAttribute(attribute).Value > 0; }
        private static bool Keyword(AttributeType a)
        {
            return a == AttributeType.Taunt || a == AttributeType.Ward || a == AttributeType.Charge || a == AttributeType.Breakthrough
                || a == AttributeType.Drain || a == AttributeType.Regenerate
                || a == AttributeType.Deathtouch;   // AGT-10 C2 (head): Lethal granted, at this list's weight of 2 (Assassin's Ritual)
        }
        // AGT-10 change 3 (blind plays, head's conditions). An action whose every effect only adds to the AI's own side (summon or
        // create for itself, draw, invade, heal its own) and that the scorer values at 0 or less is played when the AI would
        // otherwise pass with it castable. Every effect type of the card must be on the list (bookkeeping types aside), each player
        // effect must select the AI itself and each card effect a friendly card, and no part of the card may open a choice window.
        // It is played only with room: the lane it names, or every friendly lane when it names none (a summon into a full lane
        // fizzles natively). Never with a sacrifice (replace window), never at an enemy card, never at cost 0. Highest cost first.
        private static readonly string[] BlindNeutral = { "PlayCustomFx", "IncrementQuestProgress", "ModifyRareAttribute", "ModifyMatchStat", "AddHanger",
            "SetLogMessageSourceCard", "IncrementShoutLevel", "BuildCustomUiCards", "MoveToView", "AddTriggerToActiveQueue" };
        // Left off: DrawAndPlayCard (Siege of Stros M'Kai) plays random cards from the deck, and ReturnToBoard puts a creature from the
        // discard pile onto the board, where its own Summon runs; neither card is known when the AI decides.
        private static readonly string[] BlindAllowed = { "CreateToken", "DrawCards", "Invade", "EquipNewItem", "CreateCardFromTemplate", "CustomSummonToBoard",
            "PrepareChooseFromGraveyard", "CustomReturnToHand", "Heal" };
        private static readonly Dictionary<int, List<string>> blindKinds = new Dictionary<int, List<string>>();

        private static Decision BlindPlay(Simulation sim, List<Candidate> candidates, PlayerState self)
        {
            Candidate pick = null;
            int pickCost = 0;
            foreach (Candidate candidate in candidates)
            {
                Decision play = candidate.Decision;
                if (play.Type != CcgRpc.DecisionType.Play || play.DiscardCardNetUids.Count != 0) continue;
                ServerCard actor = Find(sim, play.ActorCardNetUid);
                if (actor == null || actor.OwnerNetId != self.NetId || actor.CurrentGameZoneName != GameZoneName.Hand) continue;
                // Only for what the scorer cannot read: a card whose every effect it reads (draws, heals) is left to its score, where
                // a score at or below 0 means harm (Fresh Start with an empty deck). Nor when a part it reads scores below 0: an
                // unread play scores exactly -0.25 x cost.
                List<string> kinds = BlindKinds(GameManager.Instance.GetCard(actor.CardId));
                if (kinds == null || !kinds.Exists(delegate(string k) { return k != "DrawCards" && k != "Heal"; })) continue;
                ServerCard target = Find(sim, play.TargetCardNetUid);
                if (target != null && target.OwnerNetId != self.NetId) continue;
                int cost = actor.QueryAttribute(AttributeType.ManaCost).Value;
                if (cost <= 0 || candidate.Score < -0.25 * cost - 1e-6 || !BlindRoom(sim, self, play)) continue;
                if (pick == null || cost > pickCost || (cost == pickCost && Compare(play, pick.Decision) < 0)) { pick = candidate; pickCost = cost; }
            }
            return pick == null ? null : pick.Decision;
        }

        private static bool BlindRoom(Simulation sim, PlayerState self, Decision play)
        {
            GameZone board = sim.CardCatalog.FindGameZone(self.NetId, GameZoneName.CreatureBoard);
            if (board == null) return false;
            if (play.LaneTarget != BoardLaneTarget.None)
            {
                if (play.LaneTarget != BoardLaneTarget.MyLeftLane && play.LaneTarget != BoardLaneTarget.MyRightLane) return false;
                int index = play.LaneTarget == BoardLaneTarget.MyLeftLane ? 0 : 1;
                return index < board.LaneList.Count && !board.LaneList[index].IsLaneFull();
            }
            for (int lane = 0; lane < board.LaneList.Count; lane++) if (board.LaneList[lane].IsLaneFull()) return false;
            return true;
        }

        internal static bool BlindPlayable(Card card) { return BlindKinds(card) != null; }

        // The card's effect types other than bookkeeping, or null when the card is not on the blind-play list.
        internal static List<string> BlindKinds(Card card)
        {
            if (card == null || card.Definition != "Action") return null;
            lock (blindKinds)
            {
                List<string> kinds;
                if (!blindKinds.TryGetValue(card.ResourceId.Id, out kinds)) blindKinds[card.ResourceId.Id] = kinds = ReadBlindKinds(card);
                return kinds;
            }
        }

        private static List<string> ReadBlindKinds(Card card)
        {
            List<string> kinds = new List<string>();
            return OwnSideOnly(new object[] { card.ActionPlayInformation, card.TriggeredEffects, card.ActivatedAbility }, kinds, 0) && kinds.Count > 0 ? kinds : null;
        }

        private static bool OwnSideOnly(object[] roots, List<string> kinds, int depth)
        {
            if (depth > 3) return false;
            List<object> actions = new List<object>();
            bool choice = false;
            Dictionary<object, bool> seen = new Dictionary<object, bool>(new SameObject());
            foreach (object root in roots) WalkActions(root, actions, ref choice, seen, 0);
            if (choice) return false;
            foreach (object o in actions)
            {
                CardEffectAction cardAction = o as CardEffectAction;
                PlayerEffectAction playerAction = o as PlayerEffectAction;
                object action = cardAction != null ? (object)cardAction.Action : playerAction.Action;
                if (action == null) continue;
                string name = action.GetType().Name;
                if (Array.IndexOf(BlindNeutral, name) >= 0) continue;
                if (Array.IndexOf(BlindAllowed, name) < 0) return false;
                bool own = playerAction != null
                    ? playerAction.Selectors.Exists(delegate(IPlayerConditionalExpression x)
                        { PlayerConditionals.PlayerRoleType r = x as PlayerConditionals.PlayerRoleType;
                          return r != null && r.Role == PlayerRole.Self && r.Check == PlayerConditionals.PlayerRoleType.Requirement.Is; })
                    : cardAction.Selectors.Exists(delegate(ICardConditionalExpression x)
                        { CardConditionals.Relationship r = x as CardConditionals.Relationship;
                          return r != null && r.Are == CardConditionals.Relationship.RelationshipType.Friends && r.OtherCard == CardRole.Self; });
                if (!own) return false;
                // A card made onto the board runs its own Summon at once (Chaurus Breeding Pit's Reapers hit the enemy; a random
                // creature's Summon can open a target prompt). It must be a named card whose Summon passes this same check.
                PlayerActions.CreateToken token = action as PlayerActions.CreateToken;
                PlayerActions.CreateCardFromTemplate template = action as PlayerActions.CreateCardFromTemplate;
                EditorCardReference made = token != null && token.CreateInZoneType == GameZoneType.Board ? token.CardReference
                    : template != null && template.CreateInZoneType == GameZoneType.Board ? template.CardReference : null;
                if (made != null)
                {
                    if (made.ReferenceStyle != EditorCardReferenceStyle.Specific) return false;
                    Card madeCard = GameManager.Instance.GetCard(made.CardIdReference);
                    if (madeCard == null) return false;
                    List<object> summons = new List<object>();
                    if (madeCard.TriggeredEffects != null)
                        foreach (TriggeredEffect trigger in madeCard.TriggeredEffects) if (trigger.TriggerType == EffectTriggerType.Summon) summons.Add(trigger);
                    if (summons.Count > 0 && !OwnSideOnly(summons.ToArray(), new List<string>(), depth + 1)) return false;
                }
                if (!kinds.Contains(name)) kinds.Add(name);
            }
            return true;
        }

        // Every effect action anywhere in the card's own rule data (nested triggers and hangers included); any choice window marks it.
        private static void WalkActions(object o, List<object> actions, ref bool choice, Dictionary<object, bool> seen, int depth)
        {
            if (o == null || depth > 32 || o is string || o is Card || o is ServerCard) return;
            Type type = o.GetType();
            if (type.IsPrimitive || type.IsEnum) return;
            if (!type.IsValueType) { if (seen.ContainsKey(o)) return; seen[o] = true; }
            if (o is CardEffectAction || o is PlayerEffectAction) actions.Add(o);
            System.Collections.IEnumerable list = o as System.Collections.IEnumerable;
            if (list != null) { foreach (object item in list) WalkActions(item, actions, ref choice, seen, depth + 1); return; }
            if (type.Assembly != typeof(Card).Assembly) return;
            foreach (System.Reflection.FieldInfo field in type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
            {
                object value = field.GetValue(o);
                if (value is CustomCardUiType) { if ((CustomCardUiType)value != CustomCardUiType.None) choice = true; continue; }
                WalkActions(value, actions, ref choice, seen, depth + 1);
            }
        }

        private sealed class SameObject : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
            public int GetHashCode(object o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
        }

        // AGT-10 change 5 (low health). The AI is one enemy turn from dying when the enemy's creatures together have at least its
        // health in power. Then removing a threatening creature (by damage, destroy or an attack that kills it) is worth that
        // creature's power at the avatar-damage weight of 6, and a Guard played into a lane is worth the largest enemy power in
        // that lane at the same weight. At any other health nothing changes.
        [ThreadStatic] private static bool lowHealth;

        private static bool LowHealth(Simulation sim, PlayerState self, PlayerState enemy)
        {
            ServerCard avatar = Avatar(sim, self);
            if (avatar == null) return false;
            int power = 0;
            foreach (ServerCard c in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, enemy.NetId, GameZoneName.CreatureBoard)) power += Power(c);
            return power > 0 && power >= avatar.CurrentHealth;
        }

        private static double ThreatRemoved(ServerCard target, PlayerState self)
        {
            return lowHealth && target != null && target.OwnerNetId != self.NetId && target.HasSubtype(CardSubtype.Creature) ? Power(target) * 6 : 0;
        }

        private static double GuardThreat(Simulation sim, ServerCard actor, PlayerState enemy, int lane)
        {
            if (!lowHealth || !Has(actor, AttributeType.Taunt)) return 0;
            int most = 0;
            foreach (ServerCard c in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return x.CurrentLaneIndex == lane; }, enemy.NetId, GameZoneName.CreatureBoard))
                most = Math.Max(most, Power(c));
            return most * 6;
        }

        // As ScoreAttack: the defender dies unless it strikes first and kills the attacker.
        private static bool AttackKills(ServerCard attacker, ServerCard defender)
        {
            int damage = PredictDamage(attacker, defender, Power(attacker));
            bool defendingFirst = Has(defender, AttributeType.FirstStrike) && !Has(attacker, AttributeType.FirstStrike);
            int counter = defender.CanCardCounterAttack() ? PredictDamage(defender, attacker, Power(defender)) : 0;
            return DiesFrom(attacker, defender, damage) && !(defendingFirst && DiesFrom(defender, attacker, counter));
        }

        private static ServerCard Find(Simulation sim, int uid) { return uid == 0 ? null : sim.CardCatalog.FindDynamicCard(new CardNetUid(uid)); }
        private static ServerCard Avatar(Simulation sim, PlayerState player) { return sim.CardCatalog.FindCardInDynamicZone(delegate(ServerCard card) { return card.HasSubtype(CardSubtype.Avatar); }, player.NetId, GameZoneName.AvatarBoard); }
        private static bool Visible(ServerCard card, PlayerState self) { return card != null && (card.CurrentGameZoneType == GameZoneType.Board ||
            (card.OwnerNetId == self.NetId && (card.CurrentGameZoneType == GameZoneType.Hand || card.CurrentGameZoneType == GameZoneType.Prophecy))); }
        private static Decision New(CardCommandList list, CardCommandState command, CcgRpc.DecisionType type, int target)
        { return new Decision { CommandUid = list.ListUid, ActorCardNetUid = command.CardNetUid, Type = type, TargetCardNetUid = target }; }
        private static void Add(List<Candidate> candidates, Simulation sim, PlayerState self, CardCommandList list, Decision decision, double score)
        { if (CommandRestoration.ValidateDecision(decision, list, sim.CardCatalog, self)) candidates.Add(new Candidate { Decision = decision, Score = score }); }
        private static int Compare(Decision a, Decision b)
        {
            int value = ((int)a.Type).CompareTo((int)b.Type); if (value != 0) return value;
            value = a.ActorCardNetUid.CompareTo(b.ActorCardNetUid); if (value != 0) return value;
            value = a.TargetCardNetUid.CompareTo(b.TargetCardNetUid); if (value != 0) return value;
            value = a.LaneIndex.CompareTo(b.LaneIndex); if (value != 0) return value;
            value = a.PositionIndex.CompareTo(b.PositionIndex); if (value != 0) return value;
            value = ((int)a.LaneTarget).CompareTo((int)b.LaneTarget); if (value != 0) return value;
            return (a.DiscardCardNetUids.Count == 0 ? 0 : a.DiscardCardNetUids[0]).CompareTo(b.DiscardCardNetUids.Count == 0 ? 0 : b.DiscardCardNetUids[0]);
        }
    }
}
