using System;
using System.Collections.Generic;
using System.Text;
using CcgRpc;
using SPTESL;
namespace OfflineEngine
{
    public static class OriginalTargetedSummonTests
    {
        private const int Leviathan = 1427457192, Mudcrab = 620729069; // Swamp Leviathan 8/8, Enraged Mudcrab 2/1.
        private const int Sphere = -12036977, Scout = -1871307781, Witchman = -781594103, Witch = -967450522, Camlorn = -554006585, Allena = 1735315658;

        // The 21 targeted Summons now run their original graphs (prefer-original.tsv, owner report 2026-11-06): the card is
        // played with no target, lands, and its Summon asks for the target (Reborn order; the client can show it). The old
        // reconstruction targeted on drop: the client lifted the card out of the hand, PLAY_TO_BOARD found no card and the
        // creature never appeared on screen.
        private static readonly int[] Targeted = { 1735315658, 1884147519, -1871307781, -1767873507, 1863406899, -1249810974, 1750084664,
            -781594103, 1106955994, -967450522, -463613369, -1621791439, 1826150536, -452943738, -1935845219, 2052829044,
            -12036977, -710854512, -1766587430, 575791787, -456767346,
            // Nexus report 2026-11-28 (1.0.6): Loyal Housecarl's buff applied but she never reached the board. The same drop-targeting
            // reconstruction remained in the spell/battle and removal batches: Loyal Housecarl x2, Skinned Hound, Ashlander Zealot,
            // Cliff Hunter, Skyborn Dragon, Leaflurker x2, Back-Alley Footpad, Gloomlurker.
            207833797, -1769639680, -1800065169, -1314585700, -117580191, 824194903, -663505315, -427132516, -1248991397, 496581115 };
        private static readonly int[] NeedsWounded = { -663505315, -427132516 };
        private static readonly int[] OpponentDamage = { -554006585, 380978308, -602835722, 667662641 };
        private const int Morkul = 1106955994;

        public static void Run(GameConfiguration config, Action<string,Action> test)
        {
            foreach (int each in Targeted)
            {
                int id = each;
                test("original-targeted-summon-lands-then-prompts-" + id, delegate {
                    using (LifecycleFixture f = new LifecycleFixture(config, Mudcrab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex; f.AutoAnswerTargets = false;
                        ServerCard card = f.Create(id, me, GameZoneName.Hand);
                        ServerCard ally = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0);
                        ServerCard enemy = f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 0);
                        if (Array.IndexOf(NeedsWounded, id) >= 0)
                            f.Event(delegate {
                                ally.ModifyCurrentHealth(-1, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true);
                                enemy.ModifyCurrentHealth(-1, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true);
                            });
                        f.Mana(me, 20); f.Refresh(me);
                        CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                        CardCommandState command = Command(list, card);
                        Require(command != null && command.PlayTargets.Count == 0, id + ": the hand command still targets on drop.");
                        bool item = (command.ValidCardCommandMask & (int)CardCommand.PlayToEquip) != 0;
                        Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id,
                            LaneIndex = item ? 0 : 1, PositionIndex = 0, EquipCardNetUid = item ? ally.NetUid.Id : 0 };
                        Require(CommandRestoration.ValidateDecision(play, list, s.CardCatalog, s.Players[me]), id + ": the client's play (no target) is invalid.");
                        s.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
                        f.Until(delegate { return Prompt(s) != null || OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                        CardCommandState prompt = Prompt(s);
                        Require(prompt != null, id + ": no target prompt after the card landed (zone " + card.CurrentGameZoneName + ").");
                        Require(card.CurrentGameZoneName != GameZoneName.Hand, id + ": the card was not played before its Summon asked.");
                        Require((prompt.ValidCardCommandMask & (int)CardCommand.DeclineToPlay) != 0 && !string.IsNullOrEmpty(prompt.TargetingPromptLocKey),
                            id + ": the optional prompt lacks Cancel or its instruction (mask " + prompt.ValidCardCommandMask + ", '" + prompt.TargetingPromptLocKey + "').");
                        ServerCard target = s.CardCatalog.FindServerCard(new CardNetUid(prompt.PlayTargets[0]));
                        string before = Snapshot(target);
                        s.PlayerServiceClients[s._turnStateStack.Peek().ActivePlayerIndex]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play,
                            CommandUid = s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = prompt.CardNetUid, TargetCardNetUid = target.NetUid.Id });
                        f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                        Require(Snapshot(target) != before, id + ": the chosen target did not change (" + before + ").");
                        Require(s._turnStateStack.Peek().ActivePlayerIndex == me, id + ": the turn did not continue.");
                        foreach (HistoryItem h in s.HistoryLog.GenerateFullReplayForPlayer(s.PlayerServiceClients[me], HistoryLog.FullGameStateSendRule.Exclude).Queue)
                            if (h.Type == HistoryType.ActionPlayToBoard && h.AffectedCardsArray.Count > 0 && h.AffectedCardsArray[0].CardNetUid == card.NetUid.Id)
                                Require(h.TargetCardNetUid == 0 || h.TargetCardNetUid == CardNetUid.GetInvalid().Id, id + ": PLAY_TO_BOARD still carries a target.");
                    }
                });
            }
            test("no-creature-targets-on-drop", delegate {
                // The client cannot show a creature whose hand command carries targets: it lifts the card out of the hand to aim,
                // PLAY_TO_BOARD then finds no card and the creature never lands (owner 2026-11-06; Nexus 2026-11-28, Loyal
                // Housecarl). No original creature does it; a creature's Summon target is a prompt after it lands.
                List<string> bad = new List<string>();
                foreach (CardSet set in config.CardCollection)
                    foreach (Card c in set.Cards)
                    {
                        if (c == null || c.Definition != "Creature" || c.ActionPlayInformation == null) continue;
                        foreach (PlayCardAbility a in c.ActionPlayInformation)
                            if (a != null && a.PlayTargetingType != PlayTargetingType.NoTarget && a.TargetSelectors != null && a.TargetSelectors.Count > 0)
                            { bad.Add(c.Name + " " + c.ResourceId.Id); break; }
                    }
                Require(bad.Count == 0, bad.Count + " creatures target on drop: " + string.Join(", ", bad.ToArray()));
            });
            test("original-targeted-summon-optional-target-cancel", delegate {
                using (LifecycleFixture f = new LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex; f.AutoAnswerTargets = false;
                    ServerCard morkul = f.Create(Morkul, me, GameZoneName.Hand), ally = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0);
                    f.Mana(me, 20); f.Refresh(me);
                    CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                    s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = morkul.NetUid.Id, LaneIndex = 1 });
                    f.Until(delegate { return Prompt(s) != null; });
                    s.PlayerServiceClients[s._turnStateStack.Peek().ActivePlayerIndex]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.NoCommand,
                        CommandUid = s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid });
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    Require(morkul.CurrentGameZoneName == GameZoneName.CreatureBoard && ally.QueryAttribute(AttributeType.Attack).Value == 8
                        && s._turnStateStack.Peek().ActivePlayerIndex == me, "Cancel must land Morkul, skip the buff and keep the turn (zone "
                        + morkul.CurrentGameZoneName + ", ally attack " + ally.QueryAttribute(AttributeType.Attack).Value + ").");
                }
            });
            test("strategic-original-targeted-summon-prompt-targets", delegate {
                // the AI answers the Summon prompt: buff its own creature, debuff the killable enemy, shackle the strongest enemy
                // (2026-11-28) and for the cards moved to their original graphs: Housecarl buffs its own, Cliff Hunter battles the
                // creature it beats, Back-Alley Footpad covers its own
                int[][] cases = { new int[] { -781594103, 0 }, new int[] { -967450522, 1 }, new int[] { -12036977, 2 },
                    new int[] { 207833797, 0 }, new int[] { -117580191, 1 }, new int[] { -1248991397, 0 } };
                foreach (int[] c in cases)
                    using (LifecycleFixture f = new LifecycleFixture(config, Mudcrab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex; f.AutoAnswerTargets = false;
                        ServerCard card = f.Create(c[0], me, GameZoneName.Hand);
                        ServerCard ally = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0);
                        ServerCard small = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, 0), big = f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 1);
                        f.Mana(me, 20); f.Refresh(me);
                        CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                        s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id, LaneIndex = 1 });
                        f.Until(delegate { return Prompt(s) != null; });
                        Decision choice = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                        ServerCard want = c[1] == 0 ? ally : c[1] == 1 ? small : big;
                        ServerCard chosen = choice == null ? null : s.CardCatalog.FindServerCard(new CardNetUid(choice.TargetCardNetUid));
                        bool ok = c[1] == 0 ? chosen != null && chosen.OwnerNetId == s.Players[me].NetId && chosen.HasSubtype(CardSubtype.Creature)   // a friendly creature (itself counts)
                            : chosen == want;
                        Require(ok, c[0] + ": the AI chose " + (chosen == null ? "nothing" : chosen.GetCardName() + " of " + (chosen.OwnerNetId == s.Players[me].NetId ? "its own" : "the enemy"))
                            + " instead of " + want.GetCardName());
                    }
            });
            test("strategic-leaflurker-destroys-a-wounded-enemy-not-its-own", delegate {
                // Leaflurker (original graph since 2026-11-28): Summon destroys a Wounded creature. The AI must take the enemy,
                // and must not destroy its own creature when that is the only Wounded one.
                for (int round = 0; round < 2; round++)
                    using (LifecycleFixture f = new LifecycleFixture(config, Mudcrab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex; f.AutoAnswerTargets = false;
                        ServerCard card = f.Create(-427132516, me, GameZoneName.Hand);
                        ServerCard ally = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0), enemy = f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 0);
                        bool woundEnemy = round == 0;
                        f.Event(delegate {
                            ally.ModifyCurrentHealth(-1, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true);
                            if (woundEnemy) enemy.ModifyCurrentHealth(-1, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true);
                        });
                        f.Mana(me, 20); f.Refresh(me);
                        CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                        s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id, LaneIndex = 1 });
                        f.Until(delegate { return Prompt(s) != null; });
                        Decision choice = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                        ServerCard chosen = choice == null || choice.Type != CcgRpc.DecisionType.Play ? null : s.CardCatalog.FindServerCard(new CardNetUid(choice.TargetCardNetUid));
                        if (woundEnemy) Require(chosen == enemy, "Leaflurker: the AI chose " + (chosen == null ? "nothing" : chosen == ally ? "its own creature" : chosen.GetCardName()) + " over the Wounded enemy.");
                        else Require(chosen != ally, "Leaflurker: the AI destroyed its own creature (the only Wounded one); decision " + (choice == null ? "none" : choice.Type.ToString()));
                    }
            });
            // Prophecy plays of targeted Summons (Loyal Housecarl, Cliff Hunter, Gloomlurker, ...): played from the Prophecy
            // window in the opponent's turn with no target, the creature lands, its Summon prompts on top of the interrupt, and
            // the opponent's turn resumes. Loyal Housecarl is also played once with Cancel.
            test("original-targeted-summon-prophecy-lands-prompts-and-resumes", delegate {
                int exercised = 0;
                foreach (int each in Targeted)
                {
                    int id = each;
                    Card definition = config.FindCardById(id);
                    if (definition == null || !Prophecy(definition)) continue;
                    for (int round = 0; round < 2; round++)
                    {
                        bool cancel = round == 1;
                        if (cancel && id != 207833797) continue;
                        exercised++;
                        string stage = "setup";
                        using (LifecycleFixture f = new LifecycleFixture(config, id))
                        try
                        {
                            Simulation s = f.Sim; int parent = s._turnStateStack.Peek().ActivePlayerIndex, player = 1 - parent;
                            ServerCard enemy = f.Create(Leviathan, parent, GameZoneName.CreatureBoard);
                            ServerCard ally = f.Create(Leviathan, player, GameZoneName.CreatureBoard);
                            if (Array.IndexOf(NeedsWounded, id) >= 0)
                                f.Event(delegate { enemy.ModifyCurrentHealth(-1, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                            ServerCard avatar = f.Avatar(player);
                            stage = "rune break";
                            f.Event(delegate { PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null, s.Players[player], avatar.CurrentHealth - 25, -1); });
                            f.Until(delegate { return s._turnStateStack.Count == 2 && s._turnStateStack.Peek().Phase == TurnPhase.Interrupt
                                && s._turnStateStack.Peek().CurrentSequence == null && s._turnStateStack.Peek().CurrentCommandItem != null
                                && !RuneProphecyRestoration.HasQueuedEffects(s._turnStateStack.Peek()); });
                            ServerCard source = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.CardId == id; }, s.Players[player].NetId, GameZoneName.Prophecy);
                            Require(source != null, id + ": the rune break did not offer the Prophecy.");
                            stage = "play from Prophecy";
                            string before = Snapshot(ally) + " | " + Snapshot(enemy) + " | avatars " + f.Avatar(player).CurrentHealth + "/" + f.Avatar(parent).CurrentHealth;
                            f.AutoAnswerTargets = false;
                            CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                            CardCommandState command = Command(list, source);
                            Require(command != null && command.PlayTargets.Count == 0, id + ": the Prophecy command still targets on drop.");
                            s.PlayerServiceClients[player]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = source.NetUid.Id, LaneIndex = 1 });
                            f.Until(delegate { return AnyPrompt(s) != null || OriginalTargetedSummonTests.Ready(s); });
                            CardCommandState prompt = AnyPrompt(s);
                            Require(prompt != null && source.CurrentGameZoneName == GameZoneName.CreatureBoard, id + ": no prompt after the Prophecy landed (zone " + source.CurrentGameZoneName + ").");
                            stage = cancel ? "cancel the prompt" : "answer the prompt";
                            int listUid = s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid;
                            Decision answer = cancel ? new Decision { Type = CcgRpc.DecisionType.NoCommand, CommandUid = listUid }
                                : new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = listUid, ActorCardNetUid = prompt.CardNetUid,
                                    TargetCardNetUid = new List<int>(prompt.PlayTargets).Find(delegate(int uid) { return uid != source.NetUid.Id; }) };   // not itself (Morkul may buff itself)
                            s.PlayerServiceClients[s._turnStateStack.Peek().ActivePlayerIndex]._decisionMessages.Enqueue(answer);
                            f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                            string after = Snapshot(ally) + " | " + Snapshot(enemy) + " | avatars " + f.Avatar(player).CurrentHealth + "/" + f.Avatar(parent).CurrentHealth;
                            Require(cancel ? after == before : after != before, id + (cancel ? ": Cancel still applied the Summon (" : ": the chosen target did not change (") + before + " -> " + after + ").");
                            Require(!cancel || source.CurrentGameZoneName == GameZoneName.CreatureBoard, id + ": the cancelled Prophecy left the board.");
                            // a battler that died is retired to RemoveFromGame (a new cemetery instance takes over), so its journal is gone
                            bool died = source.CurrentGameZoneName == GameZoneName.RemoveFromGame;
                            Require((died || source.QueryGameJournalCount(CardJournal.PlayedAsProphecy) == 1) && s._turnStateStack.Count == 1 && s._turnStateStack.Peek().ActivePlayerIndex == parent,
                                id + ": the opponent's turn did not resume (stack " + s._turnStateStack.Count + ", active " + s._turnStateStack.Peek().ActivePlayerIndex + " of parent " + parent
                                + ", zone " + source.CurrentGameZoneName + ", prophecy journal " + source.QueryGameJournalCount(CardJournal.PlayedAsProphecy) + ").");
                        }
                        catch (Exception e)
                        {
                            Simulation s = f.Sim; StringBuilder state = new StringBuilder();
                            foreach (TurnState t in s._turnStateStack)
                            {
                                state.Append(" [" + t.Phase + " active " + t.ActivePlayerIndex + (t.CurrentSequence == null ? "" : " seq") + " q " + t.EffectTriggerQueues.Active.Count
                                    + "/" + t.EffectTriggerQueues.Pending.Count + "/" + t.EffectTriggerQueues.After.Count);
                                if (t.CurrentCommandItem != null && t.CurrentCommandItem.CommandList != null)
                                    foreach (CardCommandState c in t.CurrentCommandItem.CommandList.ValidCommands) state.Append(" cmd " + c.CardNetUid + ":" + c.ValidCardCommandMask + ":" + c.PlayTargets.Count);
                                state.Append("]");
                            }
                            throw new InvalidOperationException(id + (cancel ? " (cancel)" : "") + " at '" + stage + "': " + e.Message + " | stack" + state, e);
                        }
                    }
                }
                Require(exercised >= 5, "Prophecy targeted Summon inventory too small: " + exercised);
            });
            foreach (int each in OpponentDamage)
            {
                int id = each;
                test("original-summon-damage-opponent-" + id, delegate {
                    using (LifecycleFixture f = new LifecycleFixture(config, Mudcrab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                        ServerCard card = f.Create(id, me, GameZoneName.Hand);
                        f.Mana(me, 20); f.Refresh(me);
                        int health = f.Avatar(1 - me).CurrentHealth;
                        f.Play(card, null, me);
                        Require(card.CurrentGameZoneName == GameZoneName.CreatureBoard && f.Avatar(1 - me).CurrentHealth < health, id + ": Summon did not damage the opponent.");
                    }
                });
            }
        }

        private static CardCommandState Prompt(Simulation s)
        {
            if (s._turnStateStack.Count < 2) return null;
            TurnState top = s._turnStateStack.Peek();
            if (top.CurrentCommandItem == null || top.CurrentSequence != null) return null;
            foreach (CardCommandState c in top.CurrentCommandItem.CommandList.ValidCommands)
                if ((c.ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0) return c;
            return null;
        }

        // A target prompt on the top turn state even while its sequence is still open (a Summon prompt raised inside the
        // Prophecy interrupt).
        private static CardCommandState AnyPrompt(Simulation s)
        {
            if (s._turnStateStack.Count < 2) return null;
            TurnState top = s._turnStateStack.Peek();
            if (top.CurrentCommandItem == null || top.CurrentCommandItem.CommandList == null) return null;
            foreach (CardCommandState c in top.CurrentCommandItem.CommandList.ValidCommands)
                if ((c.ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0) return c;
            return null;
        }

        private static string Snapshot(ServerCard c)
        {
            return c.CurrentGameZoneName + " " + c.QueryAttribute(AttributeType.Attack).Value + "/" + c.CurrentHealth + "/" + c.QueryAttribute(AttributeType.MaxHealth).Value
                + " freeze " + c.QueryAttribute(AttributeType.Freeze).Value + " cover " + c.QueryAttribute(AttributeType.Cover).Value + " ench " + c.Enchantments.Count;
        }

        internal static ServerCard Hand(OriginalDamageStrategyTests.Fixture f, int id)
        {
            ServerCard card = ServerCardCatalog.CreateCard(f.State, id, false, GameZoneName.Hand, 0, CardInsertionType.Bottom, f.One.NetId, null, null);
            Require(card != null, "Targeted Summon hand fixture creation failed: " + id); return card;
        }
        internal static CardCommandState Command(CardCommandList list, ServerCard card)
        { foreach (CardCommandState state in list.ValidCommands) if (state.CardNetUid == card.NetUid.Id) return state; return null; }
        internal static bool Prophecy(Card card)
        {
            foreach (SPTESL.Attribute attribute in card.EntityAttributes)
            { BoolAttribute flag = attribute as BoolAttribute; if (attribute.Name == AttributeType.Prophecy && flag != null && flag.Value) return true; }
            return false;
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        internal static bool Ready(Simulation s)
        { return s._gameState.GamePhase == GamePhase.MainLoop && s._turnStateStack.Count == 1 && s._turnStateStack.Peek().Phase == TurnPhase.PlayCards
            && s._turnStateStack.Peek().CurrentSequence == null && s._turnStateStack.Peek().CurrentCommandItem != null && !RuneProphecyRestoration.HasQueuedEffects(s._turnStateStack.Peek())
            && s._turnStateStack.Peek().EffectTriggerQueues.Pending.Count == 0 && s._turnStateStack.Peek().EffectTriggerQueues.Active.Count == 0
            && s._turnStateStack.Peek().EffectTriggerQueues.After.Count == 0; } // queued (non-Instant) triggers must have resolved

        // Bounded server fixture; twelve duplicate originals per deck isolate targeted Summon and
        // rune orchestration. This is not a legal user deck, scenario setting or physical UI test.
        internal sealed class LifecycleFixture : IDisposable
        {
            public readonly Simulation Sim = new Simulation();
            private readonly IDisposable scope;
            public LifecycleFixture(GameConfiguration config, int deckId) : this(config, Twelve(deckId), Twelve(deckId)) { }
            private static List<int> Twelve(int id) { List<int> deck = new List<int>(); for (int n = 0; n < 12; n++) deck.Add(id); return deck; }
            // ENG-82: each seat's own deck list.
            public LifecycleFixture(GameConfiguration config, List<int> deck0, List<int> deck1)
            {
                scope = OrdinaryMatchRules.Prepare(config);
                try
                {
                    MatchConfiguration.StartInfo info = new MatchConfiguration.StartInfo { ScenarioId = OrdinaryMatchRules.DefaultScenarioId, RandomNumberGenerator = new RandomIntegerGenerator(12345) };
                    for (int slot = 0; slot < 2; slot++)
                    {
                        PlayerDescription d = new PlayerDescription { PlayerName = "Original targeted summon test " + slot, AvatarCardId = OrdinaryMatchRules.BaseAvatarId, AiOpponentId = 0 };
                        foreach (int id in slot == 0 ? deck0 : deck1) { d.Deck.Add(id); d.Premium.Add(false); }
                        info.Users[slot] = new MatchConfiguration.User { CustomDeck = d, Type = PlayerType.AiOpponent, EncryptionKey = new byte[32], ObserverEncryptionKey = new byte[32], SecretKey = "targeted-summon-test-" + slot, SpectatorKey = "targeted-summon-observer-" + slot };
                    }
                    LifecycleRestoration.Start(Sim, null, info); Sim._disableAiDecisions = true;
                    Until(delegate { return Sim._gameState.GamePhase == GamePhase.Mulligan; });
                    foreach (PlayerState player in Sim.Players) Sim.ReportMulliganDecision(player, new MulliganResponse { Action = MulliganAction.Commit, MulliganCardNetworkUids = new List<int>() });
                    Until(delegate { return Ready(Sim); });
                }
                catch { Dispose(); throw; }
            }
            public ServerCard Create(int id, int owner, GameZoneName zone)
            {
                ServerCard result = null;
                Event(delegate { result = ServerCardCatalog.CreateCard(DecisionRestoration.State(Sim, Sim._turnStateStack.Peek()), id, false, zone, 0,
                    CardInsertionType.Bottom, Sim.Players[owner].NetId, null, null); });
                Require(result != null, "Targeted Summon lifecycle card creation failed: " + id); return result;
            }
            public ServerCard CreateIn(int id, int owner, GameZoneName zone, int lane)
            {
                ServerCard result = null;
                Event(delegate { result = ServerCardCatalog.CreateCard(DecisionRestoration.State(Sim, Sim._turnStateStack.Peek()), id, false, zone, lane,
                    CardInsertionType.Bottom, Sim.Players[owner].NetId, null, null); });
                Require(result != null, "Lifecycle lane card creation failed: " + id); return result;
            }
            public int HandCount(int owner) { return Sim.CardCatalog.FindCardCount(GameZoneName.Hand, Sim.Players[owner].NetId); }
            public int DeckCount(int owner) { return Sim.CardCatalog.FindCardCountInDeck(Sim.Players[owner].NetId); }
            public ServerCard Avatar(int owner)
            { return Sim.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, Sim.Players[owner].NetId, GameZoneName.AvatarBoard); }
            public bool CemeteryHas(int owner, int id)
            { return Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, Sim.Players[owner].NetId, GameZoneName.Cemetery).Count > 0; }
            public int BoardCount(int owner)
            { return Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, Sim.Players[owner].NetId, GameZoneName.CreatureBoard).Count; }
            public void Event(Action action)
            { Sim.HistoryLog.StartEvent(HistoryType.EventTrigger, Sim.CurrentPlayer.NetId, CardNetUid.GetInvalid(), CardNetUid.GetInvalid(), -1); try { action(); } finally { Sim.HistoryLog.EndEvent(); } }
            public void Play(ServerCard card, ServerCard target, int player)
            {
                CardCommandList list = Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision decision = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id, TargetCardNetUid = target == null ? CardNetUid.GetInvalid().Id : target.NetUid.Id };
                Require(CommandRestoration.ValidateDecision(decision, list, Sim.CardCatalog, Sim.Players[player]), "Original targeted Summon command is invalid: " + card.CardId);
                Sim.PlayerServiceClients[player]._decisionMessages.Enqueue(decision);
                Until(delegate { AnswerTargetPrompt(); return Ready(Sim) && Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
            }
            public void PlayEquip(ServerCard item, ServerCard wielder, int player)
            {
                CardCommandList list = Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision decision = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = item.NetUid.Id, TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = wielder.NetUid.Id };
                Require(CommandRestoration.ValidateDecision(decision, list, Sim.CardCatalog, Sim.Players[player]), "Native equip command is invalid: " + item.CardId);
                Sim.PlayerServiceClients[player]._decisionMessages.Enqueue(decision);
                Until(delegate { AnswerTargetPrompt(); return Ready(Sim) && Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
            }
            public void PlayLane(ServerCard card, BoardLaneTarget lane, int player)
            {
                CardCommandList list = Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision decision = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id, LaneTarget = lane };
                Require(CommandRestoration.ValidateDecision(decision, list, Sim.CardCatalog, Sim.Players[player]), "Native lane play command is invalid: " + card.CardId + " " + lane);
                Sim.PlayerServiceClients[player]._decisionMessages.Enqueue(decision);
                Until(delegate { AnswerTargetPrompt(); return Ready(Sim) && Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
            }
            // Creature insertion uses LaneIndex; LaneTarget above selects a lane for an effect.
            public void PlayCreatureLane(ServerCard card, int lane, int player)
            {
                CardCommandList list = Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision decision = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid,
                    ActorCardNetUid = card.NetUid.Id, TargetCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = lane };
                Require(CommandRestoration.ValidateDecision(decision, list, Sim.CardCatalog, Sim.Players[player]), "Native creature placement is invalid: " + card.CardId + " " + lane);
                Sim.PlayerServiceClients[player]._decisionMessages.Enqueue(decision);
                Until(delegate { AnswerTargetPrompt(); return Ready(Sim) && Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
            }
            public void Activate(ServerCard card, ServerCard target, int player)
            {
                CardCommandList list = Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision decision = new Decision { Type = CcgRpc.DecisionType.Activate, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id, TargetCardNetUid = target == null ? CardNetUid.GetInvalid().Id : target.NetUid.Id };
                Require(CommandRestoration.ValidateDecision(decision, list, Sim.CardCatalog, Sim.Players[player]), "Native activate command is invalid: " + card.CardId);
                Sim.PlayerServiceClients[player]._decisionMessages.Enqueue(decision);
                Until(delegate { AnswerTargetPrompt(); return Ready(Sim) && Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
            }
            public int LaneCount(int owner, int lane)
            { return Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == lane; }, Sim.Players[owner].NetId, GameZoneName.CreatureBoard).Count; }
            public void Betray(ServerCard action, ServerCard sacrifice, int player)
            {
                CardCommandList list = Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision decision = new Decision { Type = CcgRpc.DecisionType.Betray, CommandUid = list.ListUid, ActorCardNetUid = action.NetUid.Id };
                if (sacrifice != null) decision.DiscardCardNetUids.Add(sacrifice.NetUid.Id);
                Require(CommandRestoration.ValidateDecision(decision, list, Sim.CardCatalog, Sim.Players[player]), "Native Betray command is invalid: " + action.CardId);
                Sim.PlayerServiceClients[player]._decisionMessages.Enqueue(decision);
                Until(delegate { AnswerTargetPrompt(); return Ready(Sim) && Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
            }
            public void Attack(ServerCard attacker, ServerCard target, int player)
            {
                CardCommandList list = Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision decision = new Decision { Type = CcgRpc.DecisionType.Attack, CommandUid = list.ListUid, ActorCardNetUid = attacker.NetUid.Id, TargetCardNetUid = target.NetUid.Id };
                Require(CommandRestoration.ValidateDecision(decision, list, Sim.CardCatalog, Sim.Players[player]), "Native attack command is invalid: " + attacker.CardId);
                Sim.PlayerServiceClients[player]._decisionMessages.Enqueue(decision);
                Until(delegate { AnswerTargetPrompt(); return Ready(Sim) && Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
            }
            public void EndTurn()
            {
                Require(Ready(Sim), "End turn requires a settled command list.");
                int current = Sim._turnStateStack.Peek().ActivePlayerIndex;
                Sim.PlayerServiceClients[current]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.NoCommand,
                    CommandUid = Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = CardNetUid.GetInvalid().Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id });
                Until(delegate { return Ready(Sim) && Sim._turnStateStack.Peek().ActivePlayerIndex != current; });
            }
            // Settles triggers queued by a test-injected event (outside a decision) with the native queue executor.
            public void DrainEffects()
            {
                for (int guard = 0; ; guard++)
                {
                    TurnState turn = Sim._turnStateStack.Peek(); ServerEffectUtilities.TriggerQueues q = turn.EffectTriggerQueues;
                    if (q.Pending.Count == 0 && q.Active.Count == 0) return;
                    Require(guard < 64, "Injected trigger queue did not settle.");
                    q.Pending.Sort(ServerEffectUtilities.TriggerContext.SortComparison);
                    foreach (ServerEffectUtilities.TriggerContext pending in q.Pending) q.Active.Enqueue(pending);
                    q.Pending.Clear();
                    ServerEffectUtilities.TriggerContext context = q.Active.Dequeue();
                    Event(delegate { ServerEffectUtilities.TestAndExecuteTriggeredEffectFromQueue(DecisionRestoration.State(Sim, turn), context, null); });
                }
            }
            // A triggered ChooseTarget prompt (child decision state) is answered with its first offered target, or no target.
            // Only target prompts are answered here; Prophecy/Betray/interrupt prompts are left to the test.
            public bool AutoAnswerTargets = true;
            public void AnswerTargetPrompt()
            {
                if (!AutoAnswerTargets || Sim._turnStateStack.Count < 2) return;
                TurnState top = Sim._turnStateStack.Peek();
                if (top.CurrentCommandItem == null || top.CurrentSequence != null) return;
                CardCommandList prompt = top.CurrentCommandItem.CommandList;
                Decision custom = OfflineConsumeChoices.Choose(prompt);
                if (custom != null)
                {
                    PlayerServiceClient chooser = Sim.PlayerServiceClients[top.ActivePlayerIndex];
                    if (chooser._decisionMessages.Count == 0) chooser._decisionMessages.Enqueue(custom);
                    return;
                }
                if (prompt.ValidCommands.Count != 1 || (prompt.ValidCommands[0].ValidCardCommandMask & (int)CardCommand.ChooseTarget) == 0) return;
                PlayerServiceClient client = Sim.PlayerServiceClients[top.ActivePlayerIndex];
                if (client._decisionMessages.Count > 0) return;
                CardCommandState c = prompt.ValidCommands[0];
                Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = prompt.ListUid, ActorCardNetUid = c.CardNetUid,
                    TargetCardNetUid = c.PlayTargets.Count > 0 ? c.PlayTargets[0] : CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                if (c.PlayTargets.Count == 0 && c.LaneTargets.Count > 0) d.LaneTarget = c.LaneTargets[0];
                client._decisionMessages.Enqueue(d);
            }
            public void Mana(int player, int amount)
            { Event(delegate { PlayerActions.SetMana.StaticExecute(DecisionRestoration.State(Sim, Sim._turnStateStack.Peek()), Sim.Players[player], amount); }); }
            public void Refresh(int player)
            { Sim._turnStateStack.Peek().CurrentCommandItem = Sim.CardCatalog.GenerateCardCommandItem(Sim.Players[player], Sim.Players[1 - player], Sim.Players); }
            public void Until(Func<bool> done)
            { for (int tick = 0; tick < 500; tick++) { if (done()) return; LifecycleRestoration.FixedUpdate(Sim); } throw new InvalidOperationException("Targeted Summon native sequence did not settle: " + Sim._gameState.GamePhase); }
            public void Dispose()
            { RuneProphecyRestoration.Clear(Sim); if (Sim.PlayerServiceClients != null) foreach (PlayerServiceClient client in Sim.PlayerServiceClients) if (client != null) client.Stop(); scope.Dispose(); }
        }
    }
}
