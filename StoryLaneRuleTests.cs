using System;
using System.Collections;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // Story lane reconstructions (StoryLaneRules) through native lane-trigger evaluation:
    // each test sets the fixture's lane types natively, fires the native event and drains triggers.
    public static class StoryLaneRuleTests
    {
        private const int Mudcrab = 620729069;
        private const int ForswornGuide = -1027754555; // a Reachman, not an Animal
        private static readonly System.Reflection.FieldInfo HistoryMessages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");
        private const int FinalBattlePart1 = 1500916628; // IOM_Act3_Ep6_FinalBattle_Part1
        private const int SheogorathsWrath = 869229223;
        private const int GarnagScenario = -1380282446; // DBH_Act3_Ep6_Garnag
        private const int GarnagSecondDeck = 124046455; // Deck_DBH_Andronica_Kill (no card list in the installed data)
        private const int WindyScenario = 1569860756; // TFH_Act2_Chapter9 (installed, Windy lanes)

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            // IOM_Act3_Ep6_FinalBattle_Part1: Sheogorath draws and plays Sheogorath's Wrath for free (DrawAndPlayCard,
            // RequireProphecyToPlay false). The 2026-11-28 Isle of Madness run froze there: that interrupt kind was refused.
            test("story-forced-draw-and-play-casts-the-card", delegate {
                Scenario scenario = config.Scenarios.Find(delegate(Scenario x) { return x.ResourceId.Id == FinalBattlePart1; });
                PlayerActions.DrawAndPlayCard forced = null;
                foreach (TriggeredEffect te in scenario.TriggeredEffects)
                    foreach (Effect e in te.EffectGroup.Effects)
                        foreach (PlayerEffectAction pa in e.PlayerActions)
                        {
                            PlayerActions.DrawAndPlayCard x = pa.Action as PlayerActions.DrawAndPlayCard;
                            if (x != null && !x.RequireProphecyToPlay) forced = x;
                        }
                Require(forced != null, "The finale has no forced DrawAndPlayCard.");
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex, foe = 1 - me;
                    if (s.Players[me].PlayerType != (int)PlayerType.Normal) s.Players[me].PlayerType = (int)PlayerType.Normal;
                    ServerCard wrath = f.Create(SheogorathsWrath, me, GameZoneName.Deck);
                    ServerCard crab = f.CreateIn(Mudcrab, foe, GameZoneName.CreatureBoard, 0);
                    f.Mana(me, 0);
                    TurnState turn = s._turnStateStack.Peek();
                    f.Event(delegate {
                        forced.Execute(new PlayerActionArguments(DecisionRestoration.State(s, turn), new List<PlayerState> { s.Players[me] },
                            new CardConditionalArguments(s.CardCatalog, f.Avatar(me), null, null, null, null, LaneIdentifier.GetInvalid()),
                            new PlayerConditionalArguments(s.CardCatalog, s.Players[me], null, null, null, s.Players[foe]), new TriggerConditionalArguments(0, AttributeType.None), -1));
                    });
                    f.Until(delegate { TurnState top = s._turnStateStack.Peek(); return wrath.CurrentGameZoneName == GameZoneName.Prophecy && top.CurrentCommandItem != null && top.CurrentSequence == null; });
                    CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    Require(list.ValidCommands.Count == 1 && list.ValidCommands[0].CardNetUid == wrath.NetUid.Id, "The forced play offered " + list.ValidCommands.Count + " commands.");
                    int mask = list.ValidCommands[0].ValidCardCommandMask;
                    Require((mask & ((int)CardCommand.PlayToHand | (int)CardCommand.DeclineToPlay)) == 0 && (mask & (int)CardCommand.PlayPositionless) != 0,
                        "The forced play is not play-only: mask " + mask);
                    // In the finale the AI (Sheogorath) is the one casting it: its chooser must pick the play, even though it
                    // banishes its own side too.
                    Decision ai = StrategicDecisionRestoration.ChooseDecision(s, list);
                    Require(ai != null && ai.Type == CcgRpc.DecisionType.Play && ai.ActorCardNetUid == wrath.NetUid.Id && CommandRestoration.ValidateDecision(ai, list, s.CardCatalog, s.Players[me]),
                        "The AI did not choose the forced play: " + (ai == null ? "null" : ai.Type + " actor " + ai.ActorCardNetUid));
                    f.Play(wrath, null, me);
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    Require(crab.CurrentGameZoneName != GameZoneName.CreatureBoard && wrath.CurrentGameZoneName != GameZoneName.Prophecy,
                        "Sheogorath's Wrath did not resolve: crab " + crab.CurrentGameZoneName + ", wrath " + wrath.CurrentGameZoneName);
                }
            });
            // DBH_Act3_Ep6_Garnag: a scenario effect changes the opponent (ChangePlayerInfo: avatar, deck, health) when hurt;
            // the 2026-11-27 Dark Brotherhood run threw a NullReferenceException inside it.
            test("story-change-player-info-runs-without-errors", delegate {
                using (StoryScenarioRules.Prepare(config, GarnagScenario))
                {
                    Scenario scenario = config.Scenarios.Find(delegate(Scenario x) { return x.ResourceId.Id == GarnagScenario; });
                    EngineTests.Fixture f = new EngineTests.Fixture(config);
                    int found = 0;
                    foreach (TriggeredEffect te in scenario.TriggeredEffects)
                        foreach (Effect e in te.EffectGroup.Effects)
                            foreach (PlayerEffectAction pa in e.PlayerActions)
                            {
                                PlayerActions.ChangePlayerInfo c = pa.Action as PlayerActions.ChangePlayerInfo;
                                if (c == null) continue;
                                found++;
                                string info = "trigger " + te.TriggerType + ", avatar " + (c.AvatarInfoId == null ? "null" : c.AvatarInfoId.resourceId.ToString())
                                    + ", deck " + (c.NewDeckId == null ? "null" : c.NewDeckId.resourceId.ToString()) + ", difficulty " + c.Difficulty + ", setHp " + c.SetNewHp
                                    + ", hp " + (c.NewHp == null ? "null" : "set");
                                CustomDeck deck = c.NewDeckId == null ? null : GameManager.Instance.Config.CustomDecks.Find(delegate(CustomDeck x) { return x.ResourceId.Id == c.NewDeckId.resourceId; });
                                info += ", deck found " + (deck != null) + (deck == null ? "" : ", colors " + (deck.Colors == null ? "null" : deck.Colors.Count.ToString()) + ", presets " + (deck.Decks == null ? "null" : deck.Decks.Count.ToString()));
                                if (deck != null && deck.Decks != null) foreach (PresetDeck pd in deck.Decks) info += " [" + pd.Difficulty + " cards " + (pd.Cards == null ? "null" : pd.Cards.Count.ToString()) + "]";
                                UnityEngine.Debug.Log("OFFLINE STORY TEST: Garnag ChangePlayerInfo " + info);
                                try
                                {
                                    c.Execute(new PlayerActionArguments(f.State, new List<PlayerState> { f.Two },
                                        new CardConditionalArguments(f.Catalog, f.AvatarTwo, null, null, null, null, LaneIdentifier.GetInvalid()),
                                        new PlayerConditionalArguments(f.Catalog, f.Two, null, null, null, f.One), new TriggerConditionalArguments(0, AttributeType.None), -1));
                                }
                                catch (Exception ex) { throw new InvalidOperationException("ChangePlayerInfo failed (" + info + "): " + ex); }
                            }
                    Require(found > 0, "Garnag has no ChangePlayerInfo effect.");
                    Require(f.Catalog.FindCardCountInDeck(f.Two.NetId) > 0, "The opponent's new deck is empty.");
                }
                CustomDeck swapped = GameManager.Instance.Config.CustomDecks.Find(delegate(CustomDeck x) { return x.ResourceId.Id == GarnagSecondDeck; });
                if (swapped != null) foreach (PresetDeck pd in swapped.Decks)
                    Require(pd.Cards == null || pd.Cards.Count == 0, "The rebuilt deck list stayed in the installed configuration after the battle.");
            });
            // Zoo turns a non-Animal creature into a random Animal; the client plays its own Zoo effect only when the
            // ActionTransformCard history item names it (ENG-132).
            Lane(config, test, "story-lane-zoo-transform-names-the-zoo-effect", CardLaneType.Zoo, delegate(EngineTests.Fixture f) {
                Require(StoryLaneRules.ZooFx != -1, "The installed data has no single ZooLane effect definition.");
                IList log = (IList)HistoryMessages.GetValue(f.State.Log);
                int start = log.Count;
                ServerCard card = f.CreateId(ForswornGuide, GameZoneName.CreatureBoard, 0, f.One);
                Require(!card.HasSubtype(CardSubtype.Animal), "The test creature is already an Animal.");
                ServerEffectUtilities.TriggerEffectEvent(f.State, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.WhenCardEntersBoard, card, f.Players));
                f.DrainTriggers();
                log = (IList)HistoryMessages.GetValue(f.State.Log);
                List<int> hashes = new List<int>();
                for (int i = start; i < log.Count; i++)
                {
                    HistoryItem item = (HistoryItem)log[i];
                    if (item.Type == HistoryType.ActionTransformCard) hashes.Add(item.AssetHash);
                }
                Require(hashes.Count == 1, "Zoo wrote " + hashes.Count + " transform item(s).");
                Require(hashes[0] == StoryLaneRules.ZooFx, "The transform item carries asset " + hashes[0] + ", not the Zoo effect " + StoryLaneRules.ZooFx + " (" + GameManager.Instance.Config.CardFxDefinitionLookups[StoryLaneRules.ZooFx] + ")."); });
            // ENG-128: the Animal a creature becomes in the Zoo lane runs its own Summon, as in the original (recording T8cdPm4_pg0,
            // 2018, 11:28-11:40: Merchant's Camel's choice opens after Abecean Navigator is played there). Afflicted Alit: 2 to each player.
            Lane(config, test, "eng128-zoo-animal-runs-its-summon", CardLaneType.Zoo, delegate(EngineTests.Fixture f) {
                const int AfflictedAlit = 157797006;
                foreach (bool fix in new bool[] { false, true })
                {
                    bool saved = StoryLaneRules.ZooAnimalSummons; StoryLaneRules.ZooAnimalSummons = fix;
                    int[] pool = StoryLaneRules.SwapZooAnimals(new int[] { AfflictedAlit });
                    try
                    {
                        int one = f.AvatarOne.CurrentHealth, two = f.AvatarTwo.CurrentHealth;
                        ServerCard card = f.CreateId(ForswornGuide, GameZoneName.CreatureBoard, 0, f.One);
                        ServerEffectUtilities.TriggerEffectEvent(f.State, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.WhenCardEntersBoard, card, f.Players));
                        f.DrainTriggers();
                        List<ServerCard> alits = f.Catalog.GatherCardsInZone(delegate(ServerCard x) { return x.CardId == AfflictedAlit && x.CurrentLaneIndex == 0; }, f.One.NetId, GameZoneName.CreatureBoard);
                        Require(card.CurrentGameZoneName != GameZoneName.CreatureBoard && alits.Count == 1, "Zoo did not turn the creature into the Animal (" + alits.Count + " Alits).");
                        f.Catalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, f.One.NetId, GameZoneName.CreatureBoard).ForEach(delegate(ServerCard x) { ServerCardCatalog.MoveToPurgatory(f.State, x); });
                        int lost = one - f.AvatarOne.CurrentHealth, lostTwo = two - f.AvatarTwo.CurrentHealth;
                        if (!fix) Require(lost == 0 && lostTwo == 0, "Old shape: the Animal's Summon already ran; the test no longer shows the bug.");
                        else Require(lost == 2 && lostTwo == 2, "The Animal's Summon did not run once: players lost " + lost + " and " + lostTwo + ".");
                    }
                    finally { StoryLaneRules.ZooAnimalSummons = saved; StoryLaneRules.SwapZooAnimals(pool); }
                }
            });
            Lane(config, test, "story-lane-torment-damages-summoned-creature", CardLaneType.Torment, delegate(EngineTests.Fixture f) {
                ServerCard crab = Enter(f, f.One, 0);
                Require(crab.CurrentHealth == crab.QueryAttribute(AttributeType.MaxHealth).Value - 1, "Torment did not deal 1 damage."); });
            Lane(config, test, "story-lane-armor-doubles-health", CardLaneType.Armor, delegate(EngineTests.Fixture f) {
                int before = GameManager.Instance.GetCard(Mudcrab).GetIntegerAttribute(AttributeType.MaxHealth);
                ServerCard crab = Enter(f, f.One, 0);
                Require(crab.QueryAttribute(AttributeType.MaxHealth).Value == before * 2, "Armor did not double health."); });
            Lane(config, test, "story-lane-order-sets-stats-to-cost", CardLaneType.Order, delegate(EngineTests.Fixture f) {
                ServerCard crab = Enter(f, f.One, 0);
                int cost = crab.QueryAttribute(AttributeType.ManaCost).Value;
                Require(crab.QueryAttribute(AttributeType.Attack).Value == cost && crab.QueryAttribute(AttributeType.MaxHealth).Value == Math.Max(1, cost), "Order stats differ from cost."); });
            Lane(config, test, "story-lane-flanking-buffs-other-lane", CardLaneType.Flanking, delegate(EngineTests.Fixture f) {
                ServerCard other = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 1, f.One);
                int attack = other.QueryAttribute(AttributeType.Attack).Value;
                Enter(f, f.One, 0);
                Require(other.QueryAttribute(AttributeType.Attack).Value == attack + 1, "Flanking did not give +1/+0 to the other lane."); });
            Lane(config, test, "story-lane-venom-aura-grants-lethal-in-lane-only", CardLaneType.Venom, delegate(EngineTests.Fixture f) {
                ServerCard here = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 0, f.One);
                ServerCard there = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 1, f.One);
                OfflineAuraRestoration.Apply(f.State);
                Require(here.QueryAttribute(AttributeType.Deathtouch).Value > 0, "Venom lane creature lacks Lethal.");
                Require(there.QueryAttribute(AttributeType.Deathtouch).Value == 0 || f.Catalog.QueryCreatureBoardLaneType(f.One.NetId, 1) == CardLaneType.Venom, "Venom leaked to another lane."); });
            Lane(config, test, "story-lane-graveyard-summons-rotting-draugr", CardLaneType.Graveyard, delegate(EngineTests.Fixture f) {
                ServerCard crab = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 0, f.One);
                int before = f.Catalog.GatherCardsInZone(delegate(ServerCard x) { return x.CurrentLaneIndex == 0; }, f.One.NetId, GameZoneName.CreatureBoard).Count;
                ServerEffectUtilities.TriggerEffectEvent(f.State, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.WhenCardDies, crab, null, f.Players));
                f.DrainTriggers();
                int after = f.Catalog.GatherCardsInZone(delegate(ServerCard x) { return x.CurrentLaneIndex == 0 && GameManager.Instance.GetCard(x.CardId).Name == "Rotting Draugr"; }, f.One.NetId, GameZoneName.CreatureBoard).Count;
                Require(before >= 1 && after == 1, "Graveyard did not summon one Rotting Draugr."); });
            Lane(config, test, "story-lane-windy-moves-opposing-creature-at-turn-end", CardLaneType.Windy, delegate(EngineTests.Fixture f) {
                // Fixture lanes may both become Windy, so the creature can move and move back: count moves.
                ServerCard crab = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 0, f.Two);
                ServerCard own = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 0, f.One);
                int moves = StoryLaneRules.WindyMoves;
                ServerEffectUtilities.TriggerEffectEvent(f.State, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.WhenPlayerTurnEnds, f.One));
                f.DrainTriggers();
                Require(StoryLaneRules.WindyMoves > moves, "Windy did not move the opposing creature.");
                Require(own.CurrentLaneIndex == 0, "Windy moved the ending player's creature."); });
            Lane(config, test, "story-lane-smelting-destroys-own-creatures-and-draws", CardLaneType.Smelting, delegate(EngineTests.Fixture f) {
                ServerCard a = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 0, f.One);
                ServerCard b = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 0, f.One);
                ServerCard theirs = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 0, f.Two);
                f.CreateId(Mudcrab, GameZoneName.Deck, 0, f.One); f.CreateId(Mudcrab, GameZoneName.Deck, 0, f.One);
                int hand = f.Catalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, f.One.NetId, GameZoneName.Hand).Count;
                ServerEffectUtilities.TriggerEffectEvent(f.State, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.WhenPlayerTurnStarts, f.One));
                f.DrainTriggers();
                int onBoard = f.Catalog.GatherCardsInZone(delegate(ServerCard x) { return x.CurrentLaneIndex == 0 && !x.IsDying(); }, f.One.NetId, GameZoneName.CreatureBoard).Count;
                int drawn = f.Catalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, f.One.NetId, GameZoneName.Hand).Count - hand;
                Require(onBoard == 0, "Smelting left the starting player's creatures in the lane.");
                Require(drawn == 2, "Smelting drew " + drawn + " cards instead of one per destroyed creature.");
                Require(theirs.CurrentGameZoneName == GameZoneName.CreatureBoard && !theirs.IsDying(), "Smelting destroyed the other player's creature."); });
            Lane(config, test, "story-lane-jail-refuses-creature-play-lane", CardLaneType.Jail, delegate(EngineTests.Fixture f) {
                ServerCard crab = f.CreateId(Mudcrab, GameZoneName.Hand, 0, f.One);
                CardCommandState state = new CardCommandState { ValidBoardLanes = 3, ValidCardCommandMask = (int)CardCommand.PlayToPosition };
                StoryLaneRules.RestrictPlayLanes(state, crab, f.One, f.Catalog);
                Require((state.ValidBoardLanes & 1) == 0, "Jail lane remained playable."); });
            Lane(config, test, "story-lane-library-discounts-hand-actions", CardLaneType.Library, delegate(EngineTests.Fixture f) {
                f.CreateId(Mudcrab, GameZoneName.CreatureBoard, 0, f.One);
                ServerCard action = null;
                foreach (CardSet set in config.CardCollection) foreach (Card c in set.Cards)
                    if (action == null && c.Definition == "Action" && RuleImporter.IsSupported(c.ResourceId.Id) && c.GetIntegerAttribute(AttributeType.ManaCost) >= 2)
                        action = f.CreateId(c.ResourceId.Id, GameZoneName.Hand, 0, f.One);
                Require(action != null, "No reviewed action for Library test.");
                int before = action.QueryAttribute(AttributeType.ManaCost).Value;
                OfflineAuraRestoration.Apply(f.State);
                Require(action.QueryAttribute(AttributeType.ManaCost).Value == before - 1, "Library discount not applied."); });
        }

        private static ServerCard Enter(EngineTests.Fixture f, PlayerState owner, int lane)
        {
            ServerCard card = f.CreateId(Mudcrab, GameZoneName.CreatureBoard, lane, owner);
            ServerEffectUtilities.TriggerEffectEvent(f.State, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.WhenCardEntersBoard, card, f.Players));
            f.DrainTriggers();
            return card;
        }

        private static void Lane(GameConfiguration config, Action<string, Action> test, string name, CardLaneType type, Action<EngineTests.Fixture> body)
        {
            test(name, delegate {
                using (StoryScenarioRules.Prepare(config, WindyScenario))
                {
                    EngineTests.Fixture f = new EngineTests.Fixture(config);
                    foreach (PlayerState p in f.Players)
                        PlayerActions.ChangeLaneType.StaticExecute(f.State.Log, f.Catalog, p, f.Catalog.QueryCreatureBoardLaneType(p.NetId, 0), type);
                    Require(f.Catalog.QueryCreatureBoardLaneType(f.One.NetId, 0) == type, "Fixture lane type was not changed to " + type);
                    body(f);
                }
            });
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
