using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CcgRpc;
using SPTESL;
namespace OfflineEngine
{
    public static class OriginalRandomBetrayTests
    {
        private const int Leviathan = 1427457192, Mudcrab = 620729069, Rage = 1055804545;
        private const int Revealing = 1268231575, Prototype = -1756786374, Sacrament = -987206472, DrainBlood = 6794648, Flames = 834379060, Bones = -1156862687;
        private const int ThievesDen = 1659589269, Lucien = 1787748980;

        public static void Run(GameConfiguration config, Action<string,Action> test, string output)
        {
            test("original-random-card-10-exact-metadata-native-pool-audit-and-creation", delegate {
                List<Card> cards = OriginalRandomCardRules.Validate(config);
                Require(cards.Count == 10, "Original random-card inventory differs.");
                foreach (Card card in cards) Require(RuleImporter.IsSupported(card.ResourceId.Id), "Random-card creator not registered: " + card.ResourceId.Id);
                StringBuilder report = new StringBuilder("creator_id\tcreator\tpool_subtype\tpool_size\tpool_supported\n");
                foreach (Card card in cards)
                {
                    List<Card> members = OriginalRandomCardRules.Pool(card.ResourceId.Id);
                    int supported = members.FindAll(delegate(Card c) { return RuleImporter.IsSupported(c.ResourceId.Id); }).Count;
                    Require(members.Count > 0, "Native random pool is empty: " + card.ResourceId.Id);
                    report.AppendLine(card.ResourceId.Id + "\t" + card.Name + "\t" + OriginalRandomCardRules.PoolOf(card.ResourceId.Id) + "\t" + members.Count + "\t" + supported);
                }
                File.WriteAllText(Path.Combine(output, "random-card-pools.tsv"), report.ToString());
                // Native creation for every creator: created cards come from the native pool, owner only.
                foreach (Card card in cards)
                {
                    int id = card.ResourceId.Id; EffectTriggerType trigger = OriginalRandomCardRules.TriggerOf(id);
                    EngineTests.Fixture f = new EngineTests.Fixture(config);
                    ServerCard source = f.CreateId(id, trigger == EffectTriggerType.ActionEffect ? GameZoneName.Hand : GameZoneName.CreatureBoard, 0, f.One);
                    if (trigger == EffectTriggerType.ActionEffect) f.PlayEffects(source, null);
                    else
                    {
                        Require(ServerEffectUtilities.TriggerDirectEffectEvent(f.State, new ServerEffectUtilities.TriggerEvent(trigger, source, f.Players)), "Random-card trigger not gathered: " + id);
                        f.DrainTriggers();
                    }
                    List<int> pool = OriginalRandomCardRules.Pool(id).ConvertAll(delegate(Card c) { return c.ResourceId.Id; });
                    // A random pool can contain the creator itself; exclude only its original instance.
                    List<ServerCard> created = f.Catalog.GatherCardsInZone(delegate(ServerCard c) { return c.NetUid != source.NetUid; }, f.One.NetId, GameZoneName.Hand);
                    Require(created.Count == OriginalRandomCardRules.CountOf(id) && f.Catalog.FindCardCount(GameZoneName.Hand, f.Two.NetId) == 0, "Random-card count/owner differs: " + id + " created=" + created.Count + " expected=" + OriginalRandomCardRules.CountOf(id)
                        + " opponentHand=" + f.Catalog.FindCardCount(GameZoneName.Hand, f.Two.NetId) + " ids=" + string.Join(",", created.ConvertAll(delegate(ServerCard c) { return c.CardId.ToString(); }).ToArray()));
                    foreach (ServerCard c in created) Require(pool.Contains(c.CardId), "Created card is outside the native pool: " + id + " / " + c.CardId);
                }
            });

            test("original-granted-pilfer-slay-aura-real-combat", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard den = f.Create(ThievesDen, player, GameZoneName.SupportBoard);
                    ServerCard lucien = f.CreateIn(Lucien, player, GameZoneName.CreatureBoard, 1);
                    ServerCard raider = f.Create(Leviathan, player, GameZoneName.CreatureBoard), slayer = f.CreateIn(Leviathan, player, GameZoneName.CreatureBoard, 1);
                    ServerCard prey = f.CreateIn(Mudcrab, 1 - player, GameZoneName.CreatureBoard, 1);
                    f.Event(delegate {
                        ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(s, s._turnStateStack.Peek());
                        raider.OnStartTurn(s.Players[player].NetId, gs); slayer.OnStartTurn(s.Players[player].NetId, gs);
                        OfflineAuraRestoration.Apply(gs);
                    });
                    s._turnStateStack.Peek().CurrentCommandItem = s.CardCatalog.GenerateCardCommandItem(s.Players[player], s.Players[1 - player], s.Players);
                    f.Attack(raider, f.Avatar(1 - player), player);
                    Require(raider.QueryAttribute(AttributeType.Attack).Value == 9 && f.Avatar(1 - player).CurrentHealth == 30 - 8, "Thieves' Den granted Pilfer did not trigger: " + raider.QueryAttribute(AttributeType.Attack).Value);
                    f.Attack(slayer, prey, player);
                    // Thieves' Den +1/+1 (Pilfer not fired here) does not apply; Lucien grants Slay +2/+2 to other friendly creatures.
                    Require(prey.CurrentGameZoneName != GameZoneName.CreatureBoard && slayer.QueryAttribute(AttributeType.Attack).Value == 10, "Lucien Lachance granted Slay did not trigger: " + slayer.QueryAttribute(AttributeType.Attack).Value);
                    Require(lucien.QueryAttribute(AttributeType.Attack).Value == 1, "Lucien granted Slay to itself.");
                }
            });

            test("original-betray-4-metadata-and-offer-sacrifice-free-replay", delegate {
                List<Card> cards = OriginalBetrayRules.Validate(config);
                Require(cards.Count == 4, "Original Betray inventory differs.");
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard spell = f.Create(DrainBlood, player, GameZoneName.Hand);
                    ServerCard fodder = f.Create(Mudcrab, player, GameZoneName.CreatureBoard), keeper = f.CreateIn(Leviathan, player, GameZoneName.CreatureBoard, 1);
                    ServerCard enemy = f.Create(Leviathan, 1 - player, GameZoneName.CreatureBoard);
                    int cost = spell.QueryAttribute(AttributeType.ManaCost).Value;
                    f.Event(delegate { PlayerActions.SetMana.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), s.Players[player], 12); });
                    s._turnStateStack.Peek().CurrentCommandItem = s.CardCatalog.GenerateCardCommandItem(s.Players[player], s.Players[1 - player], s.Players);
                    f.Play(spell, enemy, player);
                    CardCommandList offer = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    Require(offer.ValidCommands.Count == 1 && offer.MustSelectCommand && (offer.ValidCommands[0].ValidCardCommandMask & (int)CardCommand.BetrayChoice) != 0
                        && offer.ValidCommands[0].CardNetUid == spell.NetUid.Id && offer.ValidCommands[0].ActiveAbilityTargets.Count == 2 && offer.ValidCommands[0].DisplayCards.Count == 1,
                        "Betray offer command differs: pending=" + OfflineBetrayRestoration.HasPending(s) + " count=" + offer.ValidCommands.Count
                        + " mask0=" + (offer.ValidCommands.Count > 0 ? offer.ValidCommands[0].ValidCardCommandMask : -1) + " must=" + offer.MustSelectCommand
                        + " zone=" + spell.CurrentGameZoneName + "/" + spell.CurrentGameZoneType + " betray=" + spell.QueryAttribute(AttributeType.Betray).Value
                        + " spell=" + spell.HasSubtype(CardSubtype.Spell) + " phase=" + s._turnStateStack.Peek().Phase + " stack=" + s._turnStateStack.Count);
                    Decision attack = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = offer.ListUid, ActorCardNetUid = fodder.NetUid.Id };
                    Require(!CommandRestoration.ValidateDecision(attack, offer, s.CardCatalog, s.Players[player]), "Ordinary command admitted during a Betray offer.");
                    int historyBefore = Messages(s.HistoryLog).Count;
                    f.Betray(spell, fodder, player);
                    // ENG-25: the client shows the replay (and lets it be dragged) only from a MOVE_CARDS into its Betray zone.
                    List<HistoryItem> sent = Messages(s.HistoryLog);
                    int betrayEvent = -1, shown = -1;
                    for (int i = historyBefore; i < sent.Count; i++)
                    {
                        if (sent[i].Type == HistoryType.EventBetray && betrayEvent < 0) betrayEvent = i;
                        if (sent[i].Type == HistoryType.ActionMoveCards && sent[i].AffectedCardsArray.Count == 1 && sent[i].AffectedCardsArray[0].CardNetUid == spell.NetUid.Id
                            && sent[i].AffectedCardsArray[0].CurrentPosition.GameZoneName == (int)GameZoneName.Betray) shown = i;
                    }
                    Require(betrayEvent >= 0 && shown > betrayEvent, "The Betray replay was not announced to the client: event " + betrayEvent + ", move to the Betray zone " + shown);
                    CardCommandList replay = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    Require(spell.CurrentGameZoneType == GameZoneType.Betray && fodder.CurrentGameZoneName != GameZoneName.CreatureBoard && f.CemeteryHas(player, Mudcrab)
                        && replay.ValidCommands.Count == 1 && (replay.ValidCommands[0].ValidCardCommandMask & (int)CardCommand.BetrayPlay) != 0
                        && replay.ValidCommands[0].PlayTargets.Contains(enemy.NetUid.Id), "Betray sacrifice/replay command differs.");
                    f.Play(spell, enemy, player);
                    Require(enemy.QueryAttribute(AttributeType.Attack).Value == 4 && enemy.CurrentHealth == 4 && spell.CurrentGameZoneName == GameZoneName.Cemetery
                        && s.Players[player].QueryAttribute(AttributeType.Mana).Value == 12 - cost && keeper.CurrentGameZoneName == GameZoneName.CreatureBoard
                        && !OfflineBetrayRestoration.HasPending(s), "Betray free replay differs: enemy=" + enemy.QueryAttribute(AttributeType.Attack).Value + "/" + enemy.CurrentHealth
                        + " mana=" + s.Players[player].QueryAttribute(AttributeType.Mana).Value);
                    CardCommandList after = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    bool reoffered = false;
                    foreach (CardCommandState c in after.ValidCommands) if ((c.ValidCardCommandMask & (int)CardCommand.BetrayChoice) != 0) reoffered = true;
                    Require(!reoffered, "Replay offered Betray again.");
                }
            });

            // ENG-25 (Nexus, 1.0.6): after a Betray sacrifice the replay could not happen and the turn locked (no plays, no end
            // turn). Here the first Drain Blood kills the only enemy creature and the sacrifice is the last friendly one, so the
            // free replay has no legal target: the action must return to the cemetery and the turn must go on normally.
            test("betray-replay-without-a-target-ends-cleanly-and-the-turn-goes-on", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard spell = f.Create(DrainBlood, player, GameZoneName.Hand), spare = f.Create(Mudcrab, player, GameZoneName.Hand);
                    ServerCard fodder = f.Create(Mudcrab, player, GameZoneName.CreatureBoard);
                    ServerCard enemy = f.Create(Mudcrab, 1 - player, GameZoneName.CreatureBoard);
                    f.Event(delegate { PlayerActions.SetMana.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), s.Players[player], 12); });
                    s._turnStateStack.Peek().CurrentCommandItem = s.CardCatalog.GenerateCardCommandItem(s.Players[player], s.Players[1 - player], s.Players);
                    f.Play(spell, enemy, player);
                    Require(enemy.CurrentGameZoneName != GameZoneName.CreatureBoard, "Drain Blood did not kill the enemy Mudcrab (health " + enemy.CurrentHealth + ").");
                    Require(OfflineBetrayRestoration.HasPending(s), "No Betray offer after the first play.");
                    f.Betray(spell, fodder, player);
                    CardCommandList after = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    bool betrayCommand = false, playSpare = false;
                    foreach (CardCommandState c in after.ValidCommands)
                    {
                        if ((c.ValidCardCommandMask & ((int)CardCommand.BetrayChoice | (int)CardCommand.BetrayPlay)) != 0) betrayCommand = true;
                        if (c.CardNetUid == spare.NetUid.Id && (c.ValidCardCommandMask & 15) != 0) playSpare = true;
                    }
                    Require(!OfflineBetrayRestoration.HasPending(s) && !betrayCommand && !after.MustSelectCommand && spell.CurrentGameZoneName == GameZoneName.Cemetery
                        && fodder.CurrentGameZoneName != GameZoneName.CreatureBoard,
                        "Betray without a replay target left the turn locked: pending=" + OfflineBetrayRestoration.HasPending(s) + " betrayCommand=" + betrayCommand
                        + " must=" + after.MustSelectCommand + " spell=" + spell.CurrentGameZoneName + " commands=" + after.ValidCommands.Count);
                    Require(playSpare, "Ordinary plays were not offered after the Betray ended.");
                    f.PlayCreatureLane(spare, 0, player);
                    f.EndTurn();
                    Require(s._turnStateStack.Peek().ActivePlayerIndex != player, "The turn could not end after the Betray.");
                }
            });
            // Gauntlet 2026-11-29: Blood Sacrament's damage breaks the opponent's rune while its own Betray is pending. The opponent's
            // free Prophecy play was rejected (ProcessPlayCard check 5) and the window ended with "Prophecy finished without playing".
            test("betray-pending-does-not-block-the-opponents-prophecy", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, NativeKeywordRules.LurkingCrocodileId))
                {
                    Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - player;
                    ServerCard spell = f.Create(Sacrament, player, GameZoneName.Hand), fodder = f.Create(Mudcrab, player, GameZoneName.CreatureBoard);
                    f.Event(delegate { f.Avatar(foe).SetAvatarHealthPreGame(26); });
                    f.Mana(player, 12); f.Refresh(player);
                    CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    s.PlayerServiceClients[player]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = spell.NetUid.Id });
                    f.Until(delegate { TurnState top = s._turnStateStack.Peek(); return top.Phase == TurnPhase.Interrupt && top.CurrentCommandItem != null && top.CurrentSequence == null; });
                    Require(OfflineBetrayRestoration.HasPending(s), "The Betray was not pending during the opponent's Prophecy window.");
                    CardCommandList window = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    ServerCard prophecy = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return true; }, s.Players[foe].NetId, GameZoneName.Prophecy);
                    Require(prophecy != null && s._turnStateStack.Peek().ActivePlayerIndex == foe, "The opponent was not offered a Prophecy.");
                    Decision free = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = window.ListUid, ActorCardNetUid = prophecy.NetUid.Id, LaneIndex = 0, PositionIndex = 0 };
                    Require(CommandRestoration.ValidateDecision(free, window, s.CardCatalog, s.Players[foe]), "The Prophecy play is not a valid command.");
                    s.PlayerServiceClients[foe]._decisionMessages.Enqueue(free);
                    f.Until(delegate { return s._turnStateStack.Count == 1 && OriginalTargetedSummonTests.Ready(s); });
                    Require(prophecy.CurrentGameZoneName == GameZoneName.CreatureBoard, "The opponent's Prophecy was not played: " + prophecy.CurrentGameZoneName);
                    CardCommandList offer = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    Require(s._turnStateStack.Peek().ActivePlayerIndex == player && offer.ValidCommands.Count == 1
                        && (offer.ValidCommands[0].ValidCardCommandMask & (int)CardCommand.BetrayChoice) != 0, "The Betray offer was lost after the Prophecy.");
                    f.Betray(spell, fodder, player);
                    f.Play(spell, null, player);
                    Require(!OfflineBetrayRestoration.HasPending(s) && f.Avatar(foe).CurrentHealth == 22 && spell.CurrentGameZoneName == GameZoneName.Cemetery,
                        "The Betray replay after the Prophecy differs: health " + f.Avatar(foe).CurrentHealth + ", spell " + spell.CurrentGameZoneName);
                }
            });
            // ENG-32: the other ways a Prophecy can meet a pending Betray.
            test("betray-pending-opponent-action-prophecy", delegate { ActionProphecy(config, true); });
            test("betray-pending-action-prophecy-kills-the-only-sacrifice", delegate { ActionProphecy(config, false); });
            test("betray-pending-opponent-declines-the-prophecy", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, NativeKeywordRules.LurkingCrocodileId))
                {
                    Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - player;
                    ServerCard fodder, spell = Sacramental(f, player, out fodder);
                    ServerCard prophecy = Window(f, foe);
                    Answer(f, foe, prophecy, null, true);
                    Require(prophecy.CurrentGameZoneName == GameZoneName.Hand, "The declined Prophecy is not in hand: " + prophecy.CurrentGameZoneName);
                    FinishSacrament(f, spell, fodder, player);
                }
            });
            // The caster's own Prophecy: Drain Blood kills an enemy Black Hand Messenger, whose Last Gasp breaks the caster's rune.
            foreach (bool decline in new bool[] { false, true })
            {
                bool keep = decline;
                test("betray-pending-casters-own-prophecy-" + (keep ? "kept" : "played"), delegate {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, NativeKeywordRules.LurkingCrocodileId))
                    {
                        Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - player;
                        ServerCard spell = f.Create(DrainBlood, player, GameZoneName.Hand), fodder = f.Create(Mudcrab, player, GameZoneName.CreatureBoard);
                        ServerCard messenger = f.Create(BlackHandMessenger, foe, GameZoneName.CreatureBoard), second = f.CreateIn(Leviathan, foe, GameZoneName.CreatureBoard, 1);
                        Require(messenger.CurrentHealth <= 2, "The fixture's Messenger survives Drain Blood: health " + messenger.CurrentHealth);
                        f.Event(delegate { f.Avatar(player).SetAvatarHealthPreGame(26); });
                        f.Mana(player, 12); f.Refresh(player);
                        Cast(f, spell, messenger, player);
                        ServerCard prophecy = Window(f, player);
                        Answer(f, player, prophecy, null, keep);
                        Require(prophecy.CurrentGameZoneName == (keep ? GameZoneName.Hand : GameZoneName.CreatureBoard), "The caster's Prophecy did not resolve: " + prophecy.CurrentGameZoneName);
                        Offered(f, player);
                        f.Betray(spell, fodder, player);
                        f.Play(spell, second, player);
                        Require(!OfflineBetrayRestoration.HasPending(s) && second.CurrentHealth == 6 && spell.CurrentGameZoneName == GameZoneName.Cemetery,
                            "The replay after the caster's own Prophecy differs: " + second.CurrentHealth + " " + spell.CurrentGameZoneName);
                        f.EndTurn();
                    }
                });
            }
            // The sacrifice itself breaks the rune: the opponent's Prophecy comes while the replay is owed.
            test("betray-sacrifice-breaks-a-rune-and-the-replay-still-comes", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, NativeKeywordRules.LurkingCrocodileId))
                {
                    Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - player;
                    ServerCard spell = f.Create(DrainBlood, player, GameZoneName.Hand), messenger = f.Create(BlackHandMessenger, player, GameZoneName.CreatureBoard);
                    ServerCard enemy = f.Create(Leviathan, foe, GameZoneName.CreatureBoard);
                    f.Event(delegate { f.Avatar(foe).SetAvatarHealthPreGame(26); });
                    f.Mana(player, 12); f.Refresh(player);
                    f.Play(spell, enemy, player);
                    CardCommandList offer = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    Decision betray = new Decision { Type = CcgRpc.DecisionType.Betray, CommandUid = offer.ListUid, ActorCardNetUid = spell.NetUid.Id };
                    betray.DiscardCardNetUids.Add(messenger.NetUid.Id);
                    Require(CommandRestoration.ValidateDecision(betray, offer, s.CardCatalog, s.Players[player]), "The Betray choice is invalid.");
                    s.PlayerServiceClients[player]._decisionMessages.Enqueue(betray);
                    ServerCard prophecy = Window(f, foe);
                    Answer(f, foe, prophecy, null, false);
                    Require(prophecy.CurrentGameZoneName == GameZoneName.CreatureBoard, "The Prophecy was not played: " + prophecy.CurrentGameZoneName);
                    f.Play(spell, enemy, player);
                    Require(!OfflineBetrayRestoration.HasPending(s) && enemy.CurrentHealth == 4 && spell.CurrentGameZoneName == GameZoneName.Cemetery,
                        "The replay after the sacrifice's Prophecy differs: " + enemy.CurrentHealth + " " + spell.CurrentGameZoneName);
                    f.EndTurn();
                }
            });
            test("original-betray-decline-no-creature-and-lane-replays", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard sacrament = f.Create(Sacrament, player, GameZoneName.Hand), other = f.Create(Sacrament, player, GameZoneName.Hand);
                    ServerCard ally = f.Create(Leviathan, player, GameZoneName.CreatureBoard);
                    ServerCard avatar = f.Avatar(player), enemyAvatar = f.Avatar(1 - player);
                    f.Event(delegate { PlayerActions.SetMana.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), s.Players[player], 12); avatar.SetAvatarHealthPreGame(29); });
                    s._turnStateStack.Peek().CurrentCommandItem = s.CardCatalog.GenerateCardCommandItem(s.Players[player], s.Players[1 - player], s.Players);
                    f.Play(sacrament, null, player);
                    f.Betray(sacrament, null, player);
                    Require(enemyAvatar.CurrentHealth == 28 && avatar.CurrentHealth == 31 && ally.CurrentGameZoneName == GameZoneName.CreatureBoard && !OfflineBetrayRestoration.HasPending(s)
                        && sacrament.CurrentGameZoneName == GameZoneName.Cemetery, "Betray decline differs.");
                    f.Play(rageFree(f, player), ally, player);
                    f.Play(other, null, player);
                    Require(!OfflineBetrayRestoration.HasPending(s) && OriginalTargetedSummonTests.Command(s._turnStateStack.Peek().CurrentCommandItem.CommandList, other) == null
                        && enemyAvatar.CurrentHealth == 26, "Betray offered without a creature to sacrifice.");
                }
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard bones = f.Create(Bones, player, GameZoneName.Hand), flames = f.Create(Flames, player, GameZoneName.Hand);
                    ServerCard e1 = f.Create(Leviathan, 1 - player, GameZoneName.CreatureBoard), e2 = f.CreateIn(Leviathan, 1 - player, GameZoneName.CreatureBoard, 1);
                    int horror = OriginalBetrayRules.RisenHorror(config);
                    f.Event(delegate { PlayerActions.SetMana.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), s.Players[player], 20); });
                    s._turnStateStack.Peek().CurrentCommandItem = s.CardCatalog.GenerateCardCommandItem(s.Players[player], s.Players[1 - player], s.Players);
                    f.PlayLane(bones, BoardLaneTarget.MyLeftLane, player);
                    ServerCard first = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.CardId == horror; }, s.Players[player].NetId, GameZoneName.CreatureBoard);
                    Require(first != null && first.CurrentLaneIndex == 0, "Rising of Bones did not summon in the chosen lane.");
                    f.Betray(bones, first, player);
                    f.PlayLane(bones, BoardLaneTarget.MyRightLane, player);
                    Require(f.LaneCount(player, 0) == 0 && f.LaneCount(player, 1) == 1, "Rising of Bones Betray replay lane differs.");
                    ServerCard second = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.CardId == horror; }, s.Players[player].NetId, GameZoneName.CreatureBoard);
                    f.PlayLane(flames, BoardLaneTarget.OtherLeftLane, player);
                    f.Betray(flames, second, player);
                    f.PlayLane(flames, BoardLaneTarget.OtherRightLane, player);
                    Require(e1.CurrentHealth == 6 && e2.CurrentHealth == 6 && f.BoardCount(player) == 0, "Traitor's Flames Betray lane replay differs: " + e1.CurrentHealth + "/" + e2.CurrentHealth);
                }
            });

            test("strategic-original-betray-sacrifices-only-when-worth-it", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard spell = f.Create(DrainBlood, player, GameZoneName.Hand);
                    ServerCard big = f.Create(Leviathan, player, GameZoneName.CreatureBoard);
                    ServerCard enemy = f.Create(Mudcrab, 1 - player, GameZoneName.CreatureBoard), enemy2 = f.CreateIn(Mudcrab, 1 - player, GameZoneName.CreatureBoard, 1);
                    f.Event(delegate { PlayerActions.SetMana.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), s.Players[player], 12); });
                    s._turnStateStack.Peek().CurrentCommandItem = s.CardCatalog.GenerateCardCommandItem(s.Players[player], s.Players[1 - player], s.Players);
                    f.Play(spell, enemy, player);
                    Decision choice = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                    Require(choice.Type == CcgRpc.DecisionType.Betray && choice.DiscardCardNetUids.Count == 0, "AI sacrificed an 8/8 to replay a -2/-2.");
                }
            });
        }
        private static ServerCard rageFree(OriginalTargetedSummonTests.LifecycleFixture f, int player)
        {
            ServerCard rage = f.Create(Rage, player, GameZoneName.Hand);
            f.Sim._turnStateStack.Peek().CurrentCommandItem = f.Sim.CardCatalog.GenerateCardCommandItem(f.Sim.Players[player], f.Sim.Players[1 - player], f.Sim.Players);
            return rage;
        }
        private static int Hand(EngineTests.Fixture f, PlayerState p) { return f.Catalog.FindCardCount(GameZoneName.Hand, p.NetId); }
        private const int BlackHandMessenger = -1118032492, PiercingJavelin = -751645406;
        private static void Cast(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard spell, ServerCard target, int player)
        {
            CardCommandList list = f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
            Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = spell.NetUid.Id,
                TargetCardNetUid = target == null ? CardNetUid.GetInvalid().Id : target.NetUid.Id };
            Require(CommandRestoration.ValidateDecision(play, list, f.Sim.CardCatalog, f.Sim.Players[player]), "The Betray action is not a valid play.");
            f.Sim.PlayerServiceClients[player]._decisionMessages.Enqueue(play);
        }
        private static ServerCard Sacramental(OriginalTargetedSummonTests.LifecycleFixture f, int player, out ServerCard fodder)
        {
            ServerCard spell = f.Create(Sacrament, player, GameZoneName.Hand);
            fodder = f.Create(Mudcrab, player, GameZoneName.CreatureBoard);
            f.Event(delegate { f.Avatar(1 - player).SetAvatarHealthPreGame(26); });
            f.Mana(player, 12); f.Refresh(player);
            Cast(f, spell, null, player);
            return spell;
        }
        // Waits for the seat's Prophecy window, which must open while the Betray is pending.
        private static ServerCard Window(OriginalTargetedSummonTests.LifecycleFixture f, int seat)
        {
            Simulation s = f.Sim;
            f.Until(delegate { TurnState top = s._turnStateStack.Peek(); return top.Phase == TurnPhase.Interrupt && top.CurrentCommandItem != null && top.CurrentSequence == null; });
            ServerCard prophecy = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return true; }, s.Players[seat].NetId, GameZoneName.Prophecy);
            Require(OfflineBetrayRestoration.HasPending(s) && s._turnStateStack.Peek().ActivePlayerIndex == seat && prophecy != null,
                "No Prophecy window for seat " + seat + " during the Betray: pending " + OfflineBetrayRestoration.HasPending(s));
            return prophecy;
        }
        private static void Answer(OriginalTargetedSummonTests.LifecycleFixture f, int seat, ServerCard prophecy, ServerCard target, bool keep)
        {
            Simulation s = f.Sim;
            CardCommandList window = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
            Decision d = new Decision { Type = keep ? CcgRpc.DecisionType.ToHand : CcgRpc.DecisionType.Play, CommandUid = window.ListUid,
                ActorCardNetUid = prophecy.NetUid.Id, TargetCardNetUid = target == null ? CardNetUid.GetInvalid().Id : target.NetUid.Id };
            Require(CommandRestoration.ValidateDecision(d, window, s.CardCatalog, s.Players[seat]), "The Prophecy answer is not a valid command: " + d.Type);
            s.PlayerServiceClients[seat]._decisionMessages.Enqueue(d);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
        }
        private static void Offered(OriginalTargetedSummonTests.LifecycleFixture f, int player)
        {
            TurnState t = f.Sim._turnStateStack.Peek();
            CardCommandList offer = t.CurrentCommandItem.CommandList;
            Require(t.ActivePlayerIndex == player && offer.ValidCommands.Count == 1 && (offer.ValidCommands[0].ValidCardCommandMask & (int)CardCommand.BetrayChoice) != 0,
                "The Betray offer did not come back after the Prophecy.");
        }
        private static void FinishSacrament(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard spell, ServerCard fodder, int player)
        {
            Offered(f, player);
            f.Betray(spell, fodder, player);
            f.Play(spell, null, player);
            Require(!OfflineBetrayRestoration.HasPending(f.Sim) && f.Avatar(1 - player).CurrentHealth == 22 && spell.CurrentGameZoneName == GameZoneName.Cemetery,
                "The replay after the Prophecy differs: health " + f.Avatar(1 - player).CurrentHealth + ", spell " + spell.CurrentGameZoneName);
            f.EndTurn();
        }
        private static void ActionProphecy(GameConfiguration config, bool spare)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, PiercingJavelin))
            {
                Simulation s = f.Sim; int player = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - player;
                ServerCard other = spare ? f.CreateIn(Leviathan, player, GameZoneName.CreatureBoard, 1) : null;
                ServerCard fodder, spell = Sacramental(f, player, out fodder);
                ServerCard prophecy = Window(f, foe);
                Answer(f, foe, prophecy, fodder, false);
                Require(fodder.CurrentGameZoneName != GameZoneName.CreatureBoard && prophecy.CurrentGameZoneName == GameZoneName.Cemetery,
                    "The action Prophecy did not resolve: target " + fodder.CurrentGameZoneName + ", Prophecy " + prophecy.CurrentGameZoneName);
                if (spare) { FinishSacrament(f, spell, other, player); return; }
                // Nothing is left to sacrifice: the Betray ends and the turn goes on.
                CardCommandList after = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Require(!OfflineBetrayRestoration.HasPending(s) && !after.MustSelectCommand && spell.CurrentGameZoneName == GameZoneName.Cemetery,
                    "A Betray with nothing left to sacrifice locked the turn: pending " + OfflineBetrayRestoration.HasPending(s) + ", must " + after.MustSelectCommand);
                f.EndTurn();
            }
        }
        private static List<HistoryItem> Messages(HistoryLog log)
        { return (List<HistoryItem>)HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog").GetValue(log); }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
