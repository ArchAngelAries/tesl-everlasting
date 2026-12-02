using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-35: a Summon fires exactly once, whichever way its card reaches the board. Watch Commander's Summon gives each friendly
    // Guard +1/+2 as one enchantment, so the enchantments it left on a Guard count its Summons.
    public static class StartSummonTests
    {
        private const int Mudcrab = 620729069, WatchCommander = 1265664894, Guardsman = 1700638025;

        public static void Run(GameConfiguration config, string directory, Action<string, Action> test)
        {
            test("summon-fires-once-for-a-pre-placed-creature", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard guard = f.Create(Guardsman, me, GameZoneName.CreatureBoard);
                    f.Create(WatchCommander, me, GameZoneName.CreatureBoard); // like a scenario's starting card: no event of its own
                    Require(Buffs(guard) == 0, "Fixture: the Guard was buffed before the game-start Summons.");
                    f.Event(delegate { f.Sim.ProcessGameStartSummons(f.Sim._turnStateStack.Peek()); });
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
                    Once(guard, "pre-placed");
                }
            });
            test("summon-fires-once-for-an-effect-summon", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard guard = f.Create(Guardsman, me, GameZoneName.CreatureBoard);
                    Token(f, me);
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    Once(guard, "effect-summoned");
                }
            });
            test("summon-fires-once-for-a-played-creature", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard guard = f.Create(Guardsman, me, GameZoneName.CreatureBoard), commander = f.Create(WatchCommander, me, GameZoneName.Hand);
                    f.Mana(me, 12); f.Refresh(me);
                    f.PlayCreatureLane(commander, 1, me);
                    Once(guard, "played");
                }
            });
            // After the game-start pass an effect summon fires its Summon again (the pass must not leave anything switched off).
            test("effect-summons-still-fire-after-the-game-start-pass", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    f.Event(delegate { s.ProcessGameStartSummons(s._turnStateStack.Peek()); });
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    ServerCard guard = f.Create(Guardsman, me, GameZoneName.CreatureBoard);
                    Token(f, me);
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    Once(guard, "effect-summoned after the game-start pass");
                }
            });
            // ENG-34: each sourced story battle starts with its recorded values; the row's name and id are the installed scenario's.
            test("story-battle-setups-apply-their-sourced-values", delegate {
                OfflinePuzzleSetups.LoadStory(OfflinePaths.DataNear(directory, "story-setups.tsv"));
                Require(OfflinePuzzleSetups.StoryCount == 14, "Expected 14 complete, sourced story setups, loaded " + OfflinePuzzleSetups.StoryCount + ".");
                int checkedCount = 0;
                foreach (Scenario s in config.Scenarios)
                {
                    OfflinePuzzleSetups.Setup setup = s == null ? null : OfflinePuzzleSetups.Find(s.ResourceId.UniqueName);
                    if (setup == null || setup.ScenarioId == 0) continue;
                    Require(setup.ScenarioId == s.ResourceId.Id, s.ResourceId.UniqueName + " has id " + s.ResourceId.Id + ", its setup says " + setup.ScenarioId + ".");
                    CheckSetup(config, setup);
                    checkedCount++;
                }
                Require(checkedCount == 14, "Only " + checkedCount + " setups belong to an installed scenario.");
            });
            test("story-battle-setups-start-a-match-with-their-values", delegate {
                // A real start of every story setup up to the player's first decision. Start Summons and auras change some values,
                // so the expected ones are what the recordings show on turn 1: player/opponent health, player magicka, opponent max magicka.
                OfflinePuzzleSetups.LoadStory(OfflinePaths.DataNear(directory, "story-setups.tsv"));
                Dictionary<string, int[]> turnOne = new Dictionary<string, int[]> {
                    { "CWC_Act2_Ep4_SothaSil", new[] { 1, 6, 12, 0 } }, { "CWC_M_Act2_Ep4_SothaSil", new[] { 1, 1, 8, 0 } },
                    { "CWC_Act2_Ep4_DagothUr", new[] { 1, 17, 7, 0 } }, { "CWC_M_Act2_Ep4_DagothUr", new[] { 1, 13, 12, 0 } },
                    { "CWC_M_Act2_Ep4_Mecinar", new[] { 1, 12, 14, 0 } },
                    { "CWC_Act3_Ep5_HeartOfLorkhan", new[] { 5, 2, 8, 7 } }, { "CWC_M_Act3_Ep5_HeartOfLorkhan", new[] { 1, 8, 10, 9 } },
                    { "CWC_Act2_Ep3_Almalexia", new[] { 1, 30, 12, 6 } }, { "CWC_M_Act2_Ep3_Almalexia", new[] { 1, 30, 10, 7 } } };
                foreach (KeyValuePair<string, int[]> w in turnOne)
                {
                    OfflinePuzzleSetups.Setup setup = OfflinePuzzleSetups.Find(w.Key);
                    Require(setup != null, w.Key + " has no setup.");
                    StartWithSetup(config, setup, delegate(Simulation s, PlayerState me, PlayerState foe) { ExpectTurnOne(s, me, foe, setup, w.Value); });
                }
                foreach (string name in new[] { "IOM_Act3_Ep6_ImperialTrainingMemory", "IOM_M_Act3_Ep6_ImperialTrainingMemory", "IOM_Act3_Ep6_WormCultMemory",
                    "IOM_M_Act3_Ep6_WormCultMemory", "IOM_Act3_Ep6_TragedyMemory" })
                {
                    OfflinePuzzleSetups.Setup setup = OfflinePuzzleSetups.Find(name);
                    Require(setup != null, name + " has no setup.");
                    StartWithSetup(config, setup, delegate(Simulation s, PlayerState me, PlayerState foe) {
                        ExpectTurnOne(s, me, foe, setup, new[] { setup.PlayerHealth, setup.OpponentHealth, setup.Magicka, 0 }); });
                }
            });
            test("story-battle-almalexia-master-magicka-follows-hist-speaker", delegate {
                OfflinePuzzleSetups.LoadStory(OfflinePaths.DataNear(directory, "story-setups.tsv"));
                StartWithSetup(config, OfflinePuzzleSetups.Find("CWC_M_Act2_Ep3_Almalexia"), delegate(Simulation s, PlayerState me, PlayerState foe) {
                    ServerCard preserver = OnBoard(s, foe, Preserver), speaker = OnBoard(s, foe, HistSpeaker);
                    Require(Max(s, foe) == 7 && Stats(preserver) == "8/8" && preserver.QueryAttribute(AttributeType.Taunt).Value > 0,
                        "Turn 1: max magicka " + Max(s, foe) + ", Preserver " + Stats(preserver));
                    s.HistoryLog.StartEvent(HistoryType.EventTrigger, me.NetId, CardNetUid.GetInvalid(), CardNetUid.GetInvalid(), -1);
                    try { speaker.ModifyCurrentHealth(-20, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); } finally { s.HistoryLog.EndEvent(); }
                    for (int i = 0; i < 64; i++) LifecycleRestoration.FixedUpdate(s);
                    Require(speaker.CurrentGameZoneType != GameZoneType.Board && Max(s, foe) == 6 && Stats(preserver) == "6/6"
                        && preserver.QueryAttribute(AttributeType.Taunt).Value == 0, "Without Hist Speaker: max magicka " + Max(s, foe) + ", Preserver " + Stats(preserver));
                    int seat = s.Players.IndexOf(me);
                    Require(s._turnStateStack.Peek().ActivePlayerIndex == seat && s._turnStateStack.Peek().CurrentCommandItem != null, "The player cannot end the turn.");
                    s.PlayerServiceClients[seat]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.NoCommand,
                        CommandUid = s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid });
                    for (int i = 0; i < 400; i++)
                    {
                        LifecycleRestoration.FixedUpdate(s);
                        TurnState t = s._turnStateStack.Count == 0 ? null : s._turnStateStack.Peek();
                        if (t != null && s.Players[t.ActivePlayerIndex] == foe && t.Phase == TurnPhase.PlayCards && t.CurrentSequence == null && t.CurrentCommandItem != null) break;
                    }
                    TurnState now = s._turnStateStack.Peek();
                    Require(s.Players[now.ActivePlayerIndex] == foe && Max(s, foe) == 7 && foe.QueryAttribute(AttributeType.Mana).Value == 7,
                        "Her own turn: max magicka " + Max(s, foe) + ", magicka " + foe.QueryAttribute(AttributeType.Mana).Value + ", turn of " + (s.Players[now.ActivePlayerIndex] == foe ? "her" : "the player")
                        + ", phase " + now.Phase + ", sequence " + (now.CurrentSequence == null ? "none" : now.CurrentSequence.Type + " " + now.CurrentSequence.Stage) + ", stack " + s._turnStateStack.Count
                        + ", queued " + s.PlayerServiceClients[seat]._decisionMessages.Count + ", game " + s._gameState.GamePhase);
                });
            });
            test("scenario-start-boards", delegate { StartBoards(config, Path.Combine(directory, "scenario-start-boards.tsv")); });
            test("scenario-start-census", delegate { Census(config, Path.Combine(directory, "scenario-start-census.tsv")); });
        }

        // The board at the first decision of every scenario with a pre-placed Summon (for before/after comparisons). Both seats get a
        // plain deck where the scenario has none, so only what the scenario itself places and triggers is meaningful.
        private static void StartBoards(GameConfiguration config, string path)
        {
            List<string> failed = new List<string>();
            StringBuilder rows = new StringBuilder("scenario\tid\tresult\tboard\n");
            foreach (Scenario s in config.Scenarios)
            {
                if (s == null || s.GameProperties == null || s.GameZoneOverrides == null) continue;
                bool summon = false;
                foreach (GameZoneOverrideList list in s.GameZoneOverrides)
                    foreach (GameZoneOverride zone in list.ZoneList)
                        if (zone.ZoneToOverride == GameZoneName.CreatureBoard || zone.ZoneToOverride == GameZoneName.SupportBoard)
                            foreach (LaneOverride lane in zone.LaneOverrides)
                                foreach (DeckCardInfo info in lane.StartingCards)
                                {
                                    Card c = config.FindCardById(info.Id);
                                    if (c != null && c.TriggeredEffects.Exists(delegate(TriggeredEffect t) { return t.TriggerType == EffectTriggerType.Summon; })) summon = true;
                                }
                if (!summon) continue;
                string result = "ok", board = "";
                try { board = StartBoard(config, s.ResourceId.Id, out result); }
                catch (Exception e) { result = "error " + e.GetType().Name + ": " + e.Message.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }
                if (result != "ok" && result != "start prompt") failed.Add(s.ResourceId.UniqueName + " " + result);
                rows.Append(s.ResourceId.UniqueName).Append('\t').Append(s.ResourceId.Id).Append('\t').Append(result).Append('\t').Append(board).Append('\n');
            }
            File.WriteAllText(path, rows.ToString());
            Require(failed.Count == 0, failed.Count + " scenario starts did not settle: " + string.Join("; ", failed.ToArray()));
        }

        private static string StartBoard(GameConfiguration config, int scenarioId, out string result)
        {
            Simulation sim = new Simulation();
            using (StoryScenarioRules.Prepare(config, scenarioId))
            {
                try
                {
                    MatchConfiguration.StartInfo info = new MatchConfiguration.StartInfo { ScenarioId = scenarioId, RandomNumberGenerator = new RandomIntegerGenerator(7) };
                    for (int slot = 0; slot < 2; slot++)
                    {
                        PlayerDescription d = new PlayerDescription { PlayerName = "Start board " + slot, AvatarCardId = OrdinaryMatchRules.BaseAvatarId, AiOpponentId = UniqueResourceId.GetInvalid().Id };
                        for (int n = 0; n < 12; n++) { d.Deck.Add(Mudcrab); d.Premium.Add(false); }
                        info.Users[slot] = new MatchConfiguration.User { CustomDeck = d, Type = slot == 0 ? PlayerType.Normal : PlayerType.AiOpponent,
                            EncryptionKey = new byte[32], ObserverEncryptionKey = new byte[32], SecretKey = "start-board-" + slot, SpectatorKey = "start-board-observer-" + slot };
                    }
                    LifecycleRestoration.Start(sim, null, info);
                    // No transport exists here: replace the human's client, as TutorialScenarioTests does, once its side is registered.
                    PlayerState human = sim.Players.Find(delegate(PlayerState p) { return p.PlayerType == (int)PlayerType.Normal; });
                    int seat = sim.Players.IndexOf(human);
                    human.IsHuman = false;
                    sim.PlayerServiceClients[seat].Stop();
                    sim.PlayerServiceClients[seat] = new PlayerServiceClient(false, human.NetId, new byte[32], "start-board-human", "", null, false, false, false);
                    sim._disableAiDecisions = true;
                    bool committed = false, settled = false, prompt = false;
                    for (int tick = 0; tick < 1500 && !settled; tick++)
                    {
                        if (sim._gameState.GamePhase == GamePhase.Mulligan && !committed)
                        {
                            committed = true;
                            foreach (PlayerState p in sim.Players) sim.ReportMulliganDecision(p, new MulliganResponse { Action = MulliganAction.Commit, MulliganCardNetworkUids = new System.Collections.Generic.List<int>() });
                        }
                        LifecycleRestoration.FixedUpdate(sim);
                        // A start Summon that asks for a target waits for its player here (nobody answers in this dump).
                        TurnState top = sim._turnStateStack.Count == 0 ? null : sim._turnStateStack.Peek();
                        prompt = sim._gameState.GamePhase == GamePhase.Start && top != null && top.CurrentCommandItem != null && top.CurrentSequence == null;
                        if (prompt) break;
                        settled = sim._gameState.GamePhase == GamePhase.MainLoop && sim._turnStateStack.Count > 0 && sim._turnStateStack.Peek().CurrentCommandItem != null
                            && sim._turnStateStack.Peek().CurrentSequence == null;
                    }
                    TurnState last = sim._turnStateStack.Count == 0 ? null : sim._turnStateStack.Peek();
                    result = settled ? "ok" : prompt ? "start prompt" : "not settled: " + sim._gameState.GamePhase + (last == null ? "" : " stack " + sim._turnStateStack.Count + " phase " + last.Phase
                        + " sequence " + (last.CurrentSequence == null ? "none" : last.CurrentSequence.Type + " stage " + last.CurrentSequence.Stage)
                        + " decision " + (last.TriggerDecision != null) + " active " + last.EffectTriggerQueues.Active.Count + " pending " + last.EffectTriggerQueues.Pending.Count
                        + " commands " + (last.CurrentCommandItem == null ? -1 : last.CurrentCommandItem.CommandList.ValidCommands.Count));
                    List<string> cards = new List<string>();
                    foreach (PlayerState p in sim.Players)
                        foreach (ServerCard c in sim.CardCatalog.GatherCardList(delegate(ServerCard x) { return x.OwnerNetId == p.NetId && x.CurrentGameZoneType == GameZoneType.Board; }))
                            cards.Add((p.PlayerType == (int)PlayerType.Normal ? "me" : "foe") + " " + c.CurrentGameZoneName + c.CurrentLaneIndex + " " + c.GetCardName() + " "
                                + c.QueryAttribute(AttributeType.Attack).Value + "/" + c.CurrentHealth);
                    foreach (PlayerState p in sim.Players)
                        cards.Add((p.PlayerType == (int)PlayerType.Normal ? "me" : "foe") + " hand " + sim.CardCatalog.FindCardCount(GameZoneName.Hand, p.NetId)
                            + " deck " + sim.CardCatalog.FindCardCountInDeck(p.NetId) + " magicka " + p.QueryAttribute(AttributeType.Mana).Value);
                    cards.Sort(StringComparer.Ordinal);
                    return string.Join("; ", cards.ToArray());
                }
                finally { RuneProphecyRestoration.Clear(sim); if (sim.PlayerServiceClients != null) foreach (PlayerServiceClient client in sim.PlayerServiceClients) if (client != null) client.Stop(); }
            }
        }

        private static void CheckSetup(GameConfiguration config, OfflinePuzzleSetups.Setup setup)
        {
            Simulation sim = new Simulation();
            using (StoryScenarioRules.Prepare(config, setup.ScenarioId))
            {
                try
                {
                    MatchConfiguration.StartInfo info = new MatchConfiguration.StartInfo { ScenarioId = setup.ScenarioId, RandomNumberGenerator = new RandomIntegerGenerator(7) };
                    for (int slot = 0; slot < 2; slot++)
                    {
                        PlayerDescription d = new PlayerDescription { PlayerName = "Story setup " + slot, AvatarCardId = OrdinaryMatchRules.BaseAvatarId, AiOpponentId = UniqueResourceId.GetInvalid().Id };
                        info.Users[slot] = new MatchConfiguration.User { CustomDeck = d, Type = slot == 0 ? PlayerType.Normal : PlayerType.AiOpponent,
                            EncryptionKey = new byte[32], ObserverEncryptionKey = new byte[32], SecretKey = "story-setup-" + slot, SpectatorKey = "story-setup-observer-" + slot };
                    }
                    LifecycleRestoration.Start(sim, null, info);
                    OfflinePuzzleSetups.Apply(sim, setup);
                    foreach (PlayerState p in sim.Players)
                    {
                        bool human = p.PlayerType == (int)PlayerType.Normal;
                        ServerCard avatar = sim.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, p.NetId, GameZoneName.AvatarDeck);
                        Require(avatar != null, setup.Name + ": no avatar.");
                        int health = human ? setup.PlayerHealth : setup.OpponentHealth, max = 0;
                        // the buff itself: the queried MaxMana stays cached until the first turn, which adds the last point
                        foreach (EnchantmentInstance e in avatar.Enchantments)
                            foreach (EnchantmentAttributeModification m in e.Enchantment.AttributeModifications) if (m.AttributeName == AttributeType.MaxMana) max += m.Value;
                        Require(avatar.CurrentHealth == health && p.QueryAttribute(AttributeType.NumRunes).Value == (human ? setup.PlayerRunes : setup.OpponentRunes) && max == (human ? setup.Magicka - 1 : 0),
                            setup.Name + (human ? " player" : " opponent") + ": health " + avatar.CurrentHealth + " (expected " + health + "), runes "
                            + p.QueryAttribute(AttributeType.NumRunes).Value + ", max magicka buff " + max);
                    }
                }
                finally { if (sim.PlayerServiceClients != null) foreach (PlayerServiceClient client in sim.PlayerServiceClients) if (client != null) client.Stop(); }
            }
        }

        private const int Preserver = 287504025, HistSpeaker = 933761641;

        private static ServerCard Hero(Simulation s, PlayerState p)
        { return s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, p.NetId, GameZoneName.AvatarBoard); }
        private static int Max(Simulation s, PlayerState p) { return Hero(s, p).QueryAttribute(AttributeType.MaxMana).Value; }
        private static string Stats(ServerCard c) { return c.QueryAttribute(AttributeType.Attack).Value + "/" + c.CurrentHealth; }
        private static ServerCard OnBoard(Simulation s, PlayerState p, int id)
        {
            List<ServerCard> found = s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, p.NetId, GameZoneName.CreatureBoard);
            Require(found.Count > 0, "Card " + id + " is not on the board.");
            return found[0];
        }

        private static void ExpectTurnOne(Simulation s, PlayerState me, PlayerState foe, OfflinePuzzleSetups.Setup setup, int[] want)
        {
            string got = "player " + Hero(s, me).CurrentHealth + " health, " + me.QueryAttribute(AttributeType.NumRunes).Value + " runes, "
                + me.QueryAttribute(AttributeType.Mana).Value + "/" + Max(s, me) + " magicka; opponent " + Hero(s, foe).CurrentHealth + " health, "
                + foe.QueryAttribute(AttributeType.NumRunes).Value + " runes, max magicka " + Max(s, foe);
            Require(Hero(s, me).CurrentHealth == want[0] && Hero(s, foe).CurrentHealth == want[1] && me.QueryAttribute(AttributeType.Mana).Value == want[2]
                && Max(s, me) == want[2] && Max(s, foe) == want[3] && me.QueryAttribute(AttributeType.NumRunes).Value == setup.PlayerRunes
                && foe.QueryAttribute(AttributeType.NumRunes).Value == setup.OpponentRunes,
                setup.Name + ": " + got + " (expected health " + want[0] + "/" + want[1] + ", magicka " + want[2] + ", opponent max " + want[3] + ")");
        }

        // A real start with the setup applied, as OfflineNativeMatch does it, up to the player's first decision.
        private static void StartWithSetup(GameConfiguration config, OfflinePuzzleSetups.Setup setup, Action<Simulation, PlayerState, PlayerState> check)
        {
            Simulation sim = new Simulation();
            using (StoryScenarioRules.Prepare(config, setup.ScenarioId))
            {
                try
                {
                    MatchConfiguration.StartInfo info = new MatchConfiguration.StartInfo { ScenarioId = setup.ScenarioId, RandomNumberGenerator = new RandomIntegerGenerator(7) };
                    for (int slot = 0; slot < 2; slot++)
                    {
                        PlayerDescription d = new PlayerDescription { PlayerName = "Story start " + slot, AvatarCardId = OrdinaryMatchRules.BaseAvatarId, AiOpponentId = UniqueResourceId.GetInvalid().Id };
                        for (int n = 0; n < 12; n++) { d.Deck.Add(Mudcrab); d.Premium.Add(false); }
                        info.Users[slot] = new MatchConfiguration.User { CustomDeck = d, Type = slot == 0 ? PlayerType.Normal : PlayerType.AiOpponent,
                            EncryptionKey = new byte[32], ObserverEncryptionKey = new byte[32], SecretKey = "story-start-" + slot, SpectatorKey = "story-start-observer-" + slot };
                    }
                    LifecycleRestoration.HumanFirst = true;
                    try { LifecycleRestoration.Start(sim, null, info); } finally { LifecycleRestoration.HumanFirst = false; }
                    OfflinePuzzleSetups.Apply(sim, setup);
                    PlayerState me = sim.Players.Find(delegate(PlayerState p) { return p.PlayerType == (int)PlayerType.Normal; });
                    PlayerState foe = sim.Players.Find(delegate(PlayerState p) { return p != me; });
                    int seat = sim.Players.IndexOf(me);
                    me.IsHuman = false; // no transport exists here (see StartBoard)
                    sim.PlayerServiceClients[seat].Stop();
                    sim.PlayerServiceClients[seat] = new PlayerServiceClient(false, me.NetId, new byte[32], "story-start-human", "", null, false, false, false);
                    bool ready = false; // the AI still answers the targets of its own start Summons (Sotha Sil's Dwarven Dynamo)
                    for (int tick = 0; tick < 1500 && !ready; tick++)
                    {
                        LifecycleRestoration.FixedUpdate(sim);
                        TurnState t = sim._turnStateStack.Count == 0 ? null : sim._turnStateStack.Peek();
                        ready = sim._gameState.GamePhase == GamePhase.MainLoop && t != null && t.Phase == TurnPhase.PlayCards && t.CurrentSequence == null && t.CurrentCommandItem != null;
                    }
                    sim._disableAiDecisions = true;
                    me.IsHuman = true; // scenario rules ask for it (Almalexia loses when a player who is not human ends a turn)
                    Require(ready && sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == me, setup.Name + " did not reach the player's first turn (" + sim._gameState.GamePhase + ").");
                    check(sim, me, foe);
                }
                finally { RuneProphecyRestoration.Clear(sim); if (sim.PlayerServiceClients != null) foreach (PlayerServiceClient client in sim.PlayerServiceClients) if (client != null) client.Stop(); }
            }
        }

        private static void Token(OriginalTargetedSummonTests.LifecycleFixture f, int owner)
        {
            Simulation s = f.Sim;
            f.Event(delegate {
                GameZone.Position place = s.CardCatalog.FindInsertionPosition(s.Players[owner].NetId, GameZoneName.CreatureBoard, 1, CardInsertionType.Bottom);
                List<ServerCard> made = PlayerActions.CreateToken.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null,
                    GameManager.Instance.GetCard(WatchCommander), false, GameZoneType.Board, place, s.Players[owner].NetId, 1, -1, null);
                Require(made != null && made.Count == 1, "Fixture: the token was not created.");
            });
        }

        private static int Buffs(ServerCard guard)
        {
            int count = 0;
            foreach (EnchantmentInstance e in guard.Enchantments) if (e.SourceCardId == WatchCommander) count += Math.Max(1, e.Stacks);
            return count;
        }

        private static void Once(ServerCard guard, string how)
        { Require(Buffs(guard) == 1, "A " + how + " Watch Commander's Summon fired " + Buffs(guard) + " times (Guard health " + guard.CurrentHealth + ")."); }

        // Every scenario's starting setup, Normal and Master (read only): one row per starting card, "-" when there is none.
        private static void Census(GameConfiguration config, string path)
        {
            Dictionary<int, string> use = new Dictionary<int, string>();
            foreach (Campaign campaign in config.Campaigns)
                foreach (Act act in campaign.Acts)
                    foreach (Chapter chapter in act.Chapters)
                        foreach (ChapterEvent e in chapter.ChapterEvents)
                            foreach (GatedScenario g in e.GatedScenarios)
                            {
                                Note(use, g.Scenario, campaign.ResourceId.UniqueName + "/normal/" + g.Scenario.resourceId);
                                if (g.MasterScenario != null && g.MasterScenario.resourceId != g.Scenario.resourceId)
                                    Note(use, g.MasterScenario, campaign.ResourceId.UniqueName + "/master/" + g.Scenario.resourceId);
                            }
            StringBuilder rows = new StringBuilder("scenario\tid\tused_by\tno_mulligan\tskip_start_summons\tturn_end_loses\tturn_start_actions\tfirst\tdeck_overrides\tside\tzone\tlane\tcard_id\tcard\tcopies\tcost\tattack\thealth\tsummon\n");
            foreach (Scenario s in config.Scenarios)
            {
                if (s == null || s.GameProperties == null) continue;
                bool loses = false;
                if (s.GameProperties.TurnEndActions != null)
                    foreach (PlayerEffectAction a in s.GameProperties.TurnEndActions) if (a.Action is PlayerActions.LoseGame) loses = true;
                string used;
                if (!use.TryGetValue(s.ResourceId.Id, out used)) used = "other";
                string head = s.ResourceId.UniqueName + "\t" + s.ResourceId.Id + "\t" + used + "\t" + s.GameProperties.MulliganDisabled + "\t" + s.GameProperties.SkipGameStartSummonTrigger
                    + "\t" + loses + "\t" + (s.GameProperties.TurnStartActions == null ? -1 : s.GameProperties.TurnStartActions.Count) + "\t" + s.StartingPlayer
                    + "\t" + (s.DeckOverrides == null ? 0 : s.DeckOverrides.Count) + "\t";
                bool any = false;
                if (s.GameZoneOverrides != null)
                    foreach (GameZoneOverrideList list in s.GameZoneOverrides)
                        foreach (GameZoneOverride zone in list.ZoneList)
                            for (int lane = 0; lane < zone.LaneOverrides.Count; lane++)
                            {
                                if (zone.LaneOverrides[lane].StartingCards.Count == 0)
                                {
                                    any = true;
                                    rows.Append(head).Append(list.SlotMask).Append('\t').Append(zone.ZoneToOverride).Append('\t').Append(lane).Append("\t0\t(empty)\t0\t0\t0\t0\tFalse\n");
                                }
                                foreach (DeckCardInfo info in zone.LaneOverrides[lane].StartingCards)
                                {
                                    any = true;
                                    Card c = config.FindCardById(info.Id);
                                    bool summon = c != null && c.TriggeredEffects.Exists(delegate(TriggeredEffect t) { return t.TriggerType == EffectTriggerType.Summon; });
                                    rows.Append(head).Append(list.SlotMask).Append('\t').Append(zone.ZoneToOverride).Append('\t').Append(lane).Append('\t').Append(info.Id)
                                        .Append('\t').Append(c == null ? "?" : c.Name).Append('\t').Append(info.Count);
                                    rows.Append('\t').Append(Stat(c, AttributeType.ManaCost)).Append('\t').Append(Stat(c, AttributeType.Attack)).Append('\t').Append(Stat(c, AttributeType.MaxHealth))
                                        .Append('\t').Append(summon).Append('\n');
                                }
                            }
                if (!any) rows.Append(head).Append("-\t-\t-1\t0\t-\t0\t0\t0\t0\tFalse\n");
            }
            File.WriteAllText(path, rows.ToString());
        }

        private static void Note(Dictionary<int, string> use, UniqueResourceReference scenario, string text)
        {
            if (scenario == null || scenario.resourceId == 0) return;
            string old;
            use[scenario.resourceId] = use.TryGetValue(scenario.resourceId, out old) ? old + "," + text : text;
        }

        private static int Stat(Card c, AttributeType a)
        {
            if (c == null) return -1;
            try { return c.GetIntegerAttribute(a); } catch (Exception) { return -1; }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
