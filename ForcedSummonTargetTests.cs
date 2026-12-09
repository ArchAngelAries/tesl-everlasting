using System;
using System.Collections.Generic;
using System.Text;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-137 (found in ENG-82's hidden match): Siege of Stros M'Kai's forced play pulled Ancano ("Summon: Deal 5 damage") from
    // the deck, and the match sat in an Interrupt with a prompt "from Ancano" that listed no targets. These tests compare the
    // forced play with an ordinary play from the hand in three boards: (a) an enemy creature is a legal target, (b) only the two
    // avatars are, (c) nothing is (every avatar Immune, no creature). For each they record the prompts the player gets, answer
    // them as a player can, and check that Ancano lands, its Summon deals 5 to the chosen target (or is skipped with nothing
    // legal), Siege finishes and the turn goes on. Both seats; the AI's side too.
    public static class ForcedSummonTargetTests
    {
        private const int Siege = -1921374145, Ancano = 755762199, Elixir = 539510398, Mudcrab = 620729069;
        private static readonly string[] Boards = { "enemy-creature", "faces-only", "nothing-legal" };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (string board in Boards)
                for (int s = 0; s < 2; s++)
                {
                    string b = board; int seat = s;
                    test("eng137-forced-ancano-" + b + "-seat" + seat, delegate { Human(config, b, seat); });
                }
            for (int s = 0; s < 2; s++)
            {
                int seat = s;
                test("eng137-forced-ancano-ai-seat" + seat, delegate { Computer(config, seat); });
            }
            test("eng137-forced-window-left-unanswered", delegate { Unanswered(config); });
        }

        // The board: the fixture deck is Elixir of Deflection (a support), so Siege's creature is the Ancano on top.
        private static ServerCard Setup(OriginalTargetedSummonTests.LifecycleFixture f, string board, int seat, out int me)
        {
            if (seat == 1) f.EndTurn();
            me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
            if (board == "enemy-creature") f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, 0);
            if (board == "nothing-legal")
                for (int p = 0; p < 2; p++) f.Avatar(p).SetAttribute(AttributeType.Immune, 1);
            return null;
        }

        private static string Label(OriginalTargetedSummonTests.LifecycleFixture f, int me, int uid)
        {
            ServerCard c = f.Sim.CardCatalog.FindDynamicCard(new CardNetUid(uid));
            if (c == null) return "?" + uid;
            string who = c.OwnerNetId == f.Sim.Players[me].NetId ? "my " : "enemy ";
            return who + (c.HasSubtype(CardSubtype.Avatar) ? "avatar" : c.GetCardName());
        }

        private static List<string> Targets(OriginalTargetedSummonTests.LifecycleFixture f, int me, CardCommandState c)
        {
            List<string> list = new List<string>();
            foreach (int uid in c.PlayTargets) list.Add(Label(f, me, uid));
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static int Pick(OriginalTargetedSummonTests.LifecycleFixture f, int me, CardCommandState c, string board)
        {
            foreach (int uid in c.PlayTargets)
            {
                ServerCard t = f.Sim.CardCatalog.FindDynamicCard(new CardNetUid(uid));
                if (t == null || t.OwnerNetId == f.Sim.Players[me].NetId) continue;
                if (board == "enemy-creature" ? !t.HasSubtype(CardSubtype.Avatar) : t.HasSubtype(CardSubtype.Avatar)) return uid;
            }
            return 0;
        }

        private sealed class Seen { public List<string> HandTargets, ForcedTargets; public bool HandPrompt, ForcedPrompt; public string Log = ""; public int HandEnemyLoss; }

        // An ordinary play from the hand: Ancano placed in the left lane; the Summon prompt is recorded and answered.
        private static Seen FromHand(GameConfiguration config, string board, int seat)
        {
            Seen seen = new Seen();
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Elixir))
            {
                int me; Setup(f, board, seat, out me);
                ServerCard ancano = f.Create(Ancano, me, GameZoneName.Hand);
                f.Mana(me, 20); f.Refresh(me);
                f.AutoAnswerTargets = false;
                CardCommandList list = f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                foreach (CardCommandState c in list.ValidCommands)
                    if (c.CardNetUid == ancano.NetUid.Id) seen.Log += "hand command mask " + c.ValidCardCommandMask + " play targets " + c.PlayTargets.Count;
                Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = ancano.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 };
                Require(CommandRestoration.ValidateDecision(play, list, f.Sim.CardCatalog, f.Sim.Players[me]), "Setup: Ancano can't be played from the hand.");
                f.Sim.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
                int health = f.Avatar(1 - me).CurrentHealth;
                for (int tick = 0; tick < 400; tick++)
                {
                    LifecycleRestoration.FixedUpdate(f.Sim);
                    TurnState top = f.Sim._turnStateStack.Peek();
                    if (f.Sim._turnStateStack.Count == 1 && OriginalTargetedSummonTests.Ready(f.Sim) && ancano.CurrentGameZoneName == GameZoneName.CreatureBoard && tick > 2) break;
                    if (top.CurrentCommandItem == null || top.CurrentSequence != null || f.Sim.PlayerServiceClients[me]._decisionMessages.Count > 0) continue;
                    foreach (CardCommandState c in top.CurrentCommandItem.CommandList.ValidCommands)
                        if ((c.ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0 && c.CardNetUid == ancano.NetUid.Id && !seen.HandPrompt)
                        {
                            seen.HandPrompt = true; seen.HandTargets = Targets(f, me, c);
                            seen.Log += "; hand Summon prompt: must answer " + top.CurrentCommandItem.CommandList.MustSelectCommand + ", targets [" + string.Join(", ", seen.HandTargets.ToArray()) + "]";
                            int pick = Pick(f, me, c, board);
                            f.Sim.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = top.CurrentCommandItem.CommandList.ListUid,
                                ActorCardNetUid = c.CardNetUid, TargetCardNetUid = pick == 0 ? CardNetUid.GetInvalid().Id : pick, EquipCardNetUid = CardNetUid.GetInvalid().Id });
                        }
                }
                if (!seen.HandPrompt) seen.HandTargets = new List<string>();
                seen.HandEnemyLoss = health - f.Avatar(1 - me).CurrentHealth;
                seen.Log += "; hand: Ancano in " + ancano.CurrentGameZoneName + ", enemy health " + health + " -> " + f.Avatar(1 - me).CurrentHealth;
            }
            return seen;
        }

        // Siege's forced play: the Prophecy-zone window for Ancano is answered with a lane, then its Summon prompt as above.
        private static string Forced(OriginalTargetedSummonTests.LifecycleFixture f, string board, int me, bool ai, Seen seen, out ServerCard ancano, out ServerCard siege)
        {
            Simulation s = f.Sim;
            s.Players[me].SetAttribute(AttributeType.SingletonDeck, 1);
            ServerCard top0 = null;
            f.Event(delegate { top0 = ServerCardCatalog.CreateCard(DecisionRestoration.State(s, s._turnStateStack.Peek()), Ancano, false, GameZoneName.Deck, 0,
                CardInsertionType.Top, s.Players[me].NetId, null, null); });
            ancano = top0;
            siege = f.Create(Siege, me, GameZoneName.Hand);
            f.Mana(me, 20); f.Refresh(me);
            f.AutoAnswerTargets = false;
            CardCommandList first = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
            Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = first.ListUid, ActorCardNetUid = siege.NetUid.Id,
                TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
            Require(CommandRestoration.ValidateDecision(d, first, s.CardCatalog, s.Players[me]), "Setup: Siege can't be played.");
            s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
            for (int i = 0; i < 20 && s.PlayerServiceClients[me]._decisionMessages.Count > 0; i++) LifecycleRestoration.FixedUpdate(s);
            if (ai) s._disableAiDecisions = false;
            int lastList = -1;
            try
            {
                for (int tick = 0; tick < 1500; tick++)
                {
                    LifecycleRestoration.FixedUpdate(s);
                    if (s._gameState.GamePhase == GamePhase.Results) return "the match ended";
                    TurnState top = s._turnStateStack.Peek();
                    if (s._turnStateStack.Count == 1 && top.CurrentSequence == null && top.CurrentCommandItem != null && top.Phase == TurnPhase.PlayCards && tick > 2
                        && !RuneProphecyRestoration.HasQueuedEffects(top) && siege.CurrentGameZoneName == GameZoneName.Cemetery) return "goes on";
                    if (top.CurrentCommandItem == null || top.ActivePlayerIndex != me) continue;
                    CardCommandList list = top.CurrentCommandItem.CommandList;
                    // a card's target prompt opens while its play is still being resolved (as in ForcedPlayTests.Finish)
                    bool prompt = false;
                    foreach (CardCommandState c in list.ValidCommands) prompt |= (c.ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0;
                    if (top.CurrentSequence != null && !prompt) continue;
                    if (list.ListUid == lastList || s.PlayerServiceClients[me]._decisionMessages.Count > 0) continue;
                    foreach (CardCommandState c in list.ValidCommands)
                    {
                        if (c.CardNetUid != ancano.NetUid.Id) continue;
                        if ((c.ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0)
                        {
                            lastList = list.ListUid;
                            seen.ForcedPrompt = true; seen.ForcedTargets = Targets(f, me, c);
                            seen.Log += "; forced Summon prompt: must answer " + list.MustSelectCommand + ", targets [" + string.Join(", ", seen.ForcedTargets.ToArray()) + "]";
                            if (ai) break;
                            int pick = Pick(f, me, c, board);
                            s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid,
                                ActorCardNetUid = c.CardNetUid, TargetCardNetUid = pick == 0 ? CardNetUid.GetInvalid().Id : pick, EquipCardNetUid = CardNetUid.GetInvalid().Id });
                        }
                        else if (ancano.CurrentGameZoneName == GameZoneName.Prophecy)
                        {
                            lastList = list.ListUid;
                            seen.Log += "; forced window for Ancano: must answer " + list.MustSelectCommand + ", mask " + c.ValidCardCommandMask + ", play targets " + c.PlayTargets.Count
                                + ", lanes " + c.ValidBoardLanes;
                            if (ai) break;
                            Decision place = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = c.CardNetUid,
                                TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 };
                            Require(CommandRestoration.ValidateDecision(place, list, s.CardCatalog, s.Players[me]), "A player can't place the forced Ancano in the left lane.");
                            s.PlayerServiceClients[me]._decisionMessages.Enqueue(place);
                        }
                    }
                    // Elixir's window (and anything else Siege forces) is answered as the ENG-76 tests do.
                    if (lastList != list.ListUid && !ai)
                    {
                        Decision other = OtherAnswer(s, list, s.Players[me]);
                        if (other != null) { lastList = list.ListUid; s.PlayerServiceClients[me]._decisionMessages.Enqueue(other); }
                    }
                }
            }
            finally { s._disableAiDecisions = true; }
            string stuck = "stuck after 1500 ticks";
            foreach (TurnState t in s._turnStateStack)
                stuck += " {" + t.Phase + ", active " + (t.ActivePlayerIndex == me ? "me" : "foe") + ", sequence " + (t.CurrentSequence == null ? "none" : t.CurrentSequence.Type + " stage " + t.CurrentSequence.Stage)
                    + ", list " + (t.CurrentCommandItem == null ? "none" : Describe(s, t.CurrentCommandItem.CommandList)) + "}";
            return stuck;
        }

        private static string Describe(Simulation s, CardCommandList list)
        {
            StringBuilder text = new StringBuilder(list.MustSelectCommand ? "must answer:" : "may pass:");
            foreach (CardCommandState c in list.ValidCommands)
            {
                ServerCard card = s.CardCatalog.FindDynamicCard(new CardNetUid(c.CardNetUid));
                text.Append(' ').Append(card == null ? "card " + c.CardNetUid : card.GetCardName() + "@" + card.CurrentGameZoneName).Append(" mask ").Append(c.ValidCardCommandMask)
                    .Append(" targets ").Append(c.PlayTargets.Count);
            }
            return text.ToString();
        }

        private static Decision OtherAnswer(Simulation s, CardCommandList list, PlayerState player)
        {
            foreach (CardCommandState c in list.ValidCommands)
                for (int lane = 0; lane < 2; lane++)
                {
                    Decision d = new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.Play, ActorCardNetUid = c.CardNetUid,
                        TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = lane };
                    ServerCard actor = s.CardCatalog.FindDynamicCard(new CardNetUid(c.CardNetUid));
                    if (actor != null && actor.CurrentGameZoneName == GameZoneName.Prophecy && CommandRestoration.ValidateDecision(d, list, s.CardCatalog, player)
                        && PlayCardHandler.PlayCardIsValid(s, player, actor, null, null, null, d)) return d;
                }
            return null;
        }

        private static void Human(GameConfiguration config, string board, int seat)
        {
            Seen seen = FromHand(config, board, seat);
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Elixir))
            {
                int me; Setup(f, board, seat, out me);
                List<ServerCard> crabs = f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == Mudcrab; }, f.Sim.Players[1 - me].NetId, GameZoneName.CreatureBoard);
                int enemy = f.Avatar(1 - me).CurrentHealth, mine = f.Avatar(me).CurrentHealth;
                ServerCard ancano, siege;
                string result = Forced(f, board, me, false, seen, out ancano, out siege);
                if (!seen.ForcedPrompt) seen.ForcedTargets = new List<string>();
                string state = "Ancano in " + ancano.CurrentGameZoneName + ", Siege in " + siege.CurrentGameZoneName + ", enemy health " + enemy + " -> " + f.Avatar(1 - me).CurrentHealth
                    + ", my health " + mine + " -> " + f.Avatar(me).CurrentHealth + (crabs.Count > 0 ? ", enemy Mudcrab in " + crabs[0].CurrentGameZoneName : "");
                UnityEngine.Debug.Log("ENG-137 " + board + " seat " + seat + ": " + seen.Log + "; forced: " + result + ", " + state);
                Require(result == "goes on", "The forced play did not finish: " + result + "; " + state + "; " + seen.Log);
                Require(ancano.CurrentGameZoneName == GameZoneName.CreatureBoard, "The forced Ancano did not land: " + state);
                Require(seen.HandPrompt == seen.ForcedPrompt, "A Summon prompt in one path only: hand " + seen.HandPrompt + ", forced " + seen.ForcedPrompt);
                Require(string.Join("|", seen.HandTargets.ToArray()) == string.Join("|", seen.ForcedTargets.ToArray()),
                    "The forced Summon offers other targets than a play from the hand: [" + string.Join(", ", seen.ForcedTargets.ToArray()) + "] vs [" + string.Join(", ", seen.HandTargets.ToArray()) + "]");
                // Ancano has Breakthrough: 5 damage to the 1-health Mudcrab, 4 more to the enemy avatar, as from the hand
                if (board == "enemy-creature") Require(crabs[0].CurrentGameZoneName != GameZoneName.CreatureBoard && enemy - f.Avatar(1 - me).CurrentHealth == seen.HandEnemyLoss && seen.HandEnemyLoss == 4,
                    "Ancano's 5 damage did not reach the chosen Mudcrab as it does from the hand: " + state + "; from the hand the enemy lost " + seen.HandEnemyLoss);
                if (board == "faces-only") Require(f.Avatar(1 - me).CurrentHealth == enemy - 5, "Ancano's 5 damage did not reach the enemy avatar: " + state);
                if (board == "nothing-legal") Require(!seen.ForcedPrompt && f.Avatar(1 - me).CurrentHealth == enemy && f.Avatar(me).CurrentHealth == mine, "With nothing legal the Summon was not skipped: " + state);
                if (board != "nothing-legal") Require(seen.ForcedPrompt && seen.ForcedTargets.Count > 0, "No Summon prompt with targets after the forced play: " + seen.Log);
            }
        }

        private static void Computer(GameConfiguration config, int seat)
        {
            Seen seen = new Seen();
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Elixir))
            {
                int me; Setup(f, "faces-only", seat, out me);
                int enemy = f.Avatar(1 - me).CurrentHealth, mine = f.Avatar(me).CurrentHealth;
                ServerCard ancano, siege;
                string result = Forced(f, "faces-only", me, true, seen, out ancano, out siege);
                string state = "Ancano in " + ancano.CurrentGameZoneName + ", Siege in " + siege.CurrentGameZoneName + ", enemy health " + enemy + " -> " + f.Avatar(1 - me).CurrentHealth
                    + ", my health " + mine + " -> " + f.Avatar(me).CurrentHealth;
                UnityEngine.Debug.Log("ENG-137 AI seat " + seat + ": " + seen.Log + "; forced: " + result + ", " + state);
                Require(result == "goes on", "The AI's forced play did not finish: " + result + "; " + state);
                Require(ancano.CurrentGameZoneName == GameZoneName.CreatureBoard, "The AI's forced Ancano did not land: " + state);
                Require(f.Avatar(1 - me).CurrentHealth == enemy - 5 && f.Avatar(me).CurrentHealth == mine, "The AI's Ancano did not hit the enemy avatar for 5: " + state);
            }
        }

        // Nobody answers the forced window: what happens (no turn timer runs in an Interrupt offline; this records the state).
        private static void Unanswered(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Elixir))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                s.Players[me].SetAttribute(AttributeType.SingletonDeck, 1);
                ServerCard ancano = null;
                f.Event(delegate { ancano = ServerCardCatalog.CreateCard(DecisionRestoration.State(s, s._turnStateStack.Peek()), Ancano, false, GameZoneName.Deck, 0,
                    CardInsertionType.Top, s.Players[me].NetId, null, null); });
                ServerCard siege = f.Create(Siege, me, GameZoneName.Hand);
                f.Mana(me, 20); f.Refresh(me);
                CardCommandList first = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = first.ListUid, ActorCardNetUid = siege.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id });
                for (int tick = 0; tick < 1500; tick++) LifecycleRestoration.FixedUpdate(s);
                TurnState top = s._turnStateStack.Peek();
                StringBuilder log = new StringBuilder("ENG-137 UNANSWERED after 1500 ticks: Ancano in " + ancano.CurrentGameZoneName + ", stack " + s._turnStateStack.Count + ", phase " + top.Phase);
                bool canPass = false, canPlay = false;
                if (top.CurrentCommandItem != null)
                {
                    CardCommandList list = top.CurrentCommandItem.CommandList;
                    log.Append(", must answer ").Append(list.MustSelectCommand);
                    foreach (CardCommandState c in list.ValidCommands)
                        log.Append(", command for ").Append(Label(f, me, c.CardNetUid)).Append(" mask ").Append(c.ValidCardCommandMask).Append(" lanes ").Append(c.ValidBoardLanes);
                    canPass = CommandRestoration.ValidateDecision(new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.NoCommand }, list, s.CardCatalog, s.Players[me]);
                    canPlay = CommandRestoration.ValidateDecision(new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.Play, ActorCardNetUid = ancano.NetUid.Id,
                        TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 }, list, s.CardCatalog, s.Players[me]);
                }
                log.Append(", pass accepted ").Append(canPass).Append(", placing Ancano accepted ").Append(canPlay);
                UnityEngine.Debug.Log(log.ToString());
                Require(ancano.CurrentGameZoneName == GameZoneName.Prophecy && top.Phase == TurnPhase.Interrupt, "Expected the forced window to wait for the player: " + log);
                Require(canPlay, "The waiting window does not accept placing Ancano: " + log);
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
