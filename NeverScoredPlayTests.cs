using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AI milestone 1: cards the strategic AI never considered (no candidate at all), by cause. For each: the AI, alone with the card in
    // hand, 12 magicka, two creatures on each side and a creature in each discard pile, plays it, answers its choice window or prompt,
    // and then ends its turn; the next turn starts. Studious Greybeard's choice comes at the start of the AI's next turn, so the
    // test plays on into that turn. Reanimate is not played with no creature in the discard pile (its window would offer nothing).
    public static class NeverScoredPlayTests
    {
        private const int Mudcrab = 620729069;
        private static readonly int[][] Cases = {
            new int[] { 169536295, -830129709 },                 // action, choice window TargetCemetery: Reanimate, Soul Tear
            new int[] { 1793255374 },                            // action, DiscardViewZone: Scout's Report
            new int[] { 283558568 },                             // action, DrawOneOpponent: Shadowmarking
            new int[] { -1693406656, 1552217435, 681793781, 143709468, 1729297035, 1966157501 },   // creature with a choice window in a trigger
            new int[] { 1047660371 },                            // creature with a hidden-target Summon: Galyn the Shelterer
            new int[] { -329812877 },                            // Betray: Midnight Burial
        };
        private static readonly string[] Names = { "target-cemetery-action", "discard-view-action", "draw-one-opponent-action", "trigger-choice-creature", "secret-target-creature", "betray" };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            for (int i = 0; i < Cases.Length; i++)
            {
                int[] ids = Cases[i];
                foreach (int id in ids)
                {
                    int one = id;
                    Card def = config.FindCardById(one);
                    string name = def == null ? one.ToString() : def.Name.ToLowerInvariant().Replace(' ', '-').Replace("'", "");
                    test("agt-m1-never-scored-" + Names[i] + "-" + name + "-played-and-answered", delegate { PlaysAndContinues(config, one, true); });
                }
            }
            test("agt-m1-target-cemetery-action-not-played-with-empty-discard", delegate { PlaysAndContinues(config, 169536295, false); });
            // Round 2: a card whose own effect discards the AI's hand.
            test("agt-m1-hand-discard-hit-and-run-not-played-with-a-full-hand-on-turn-four", delegate { HandDiscard(config, HitAndRun, 4, 4, false); });
            test("agt-m1-hand-discard-hit-and-run-played-with-an-empty-hand-and-magicka-left", delegate { HandDiscard(config, HitAndRun, 0, 12, true); });
            test("agt-m1-hand-discard-ashkhan-played-without-discarding-a-full-hand", delegate { HandDiscard(config, Ashkhan, 6, 12, true); });
            // Round 2: Dremora Markynaz's Summon goes to the AI's own best creature, chosen by the AI.
            test("agt-m1-markynaz-summon-target-chosen-by-the-ai", delegate { Markynaz(config); });
        }

        private static void PlaysAndContinues(GameConfiguration config, int id, bool withDiscard)
        {
            Card def = config.FindCardById(id);
            Require(def != null && RuleImporter.IsSupported(id), "Setup: card " + id + " is not installed with its rules.");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim;
                int ai = s._turnStateStack.Peek().ActivePlayerIndex, other = 1 - ai;
                foreach (ServerCard c in s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, s.Players[ai].NetId, GameZoneName.Hand))
                {
                    ServerCard moved = c;
                    f.Event(delegate { ServerCardCatalog.MoveCard(DecisionRestoration.State(s, s._turnStateStack.Peek()), new GameZoneId(moved.OwnerNetId, GameZoneType.Hand),
                        new GameZoneId(moved.OwnerNetId, GameZoneType.Deck), moved.InstanceId, 0, CardInsertionType.Bottom, ServerCardCatalog.MoveOperationType.Untyped); });
                }
                f.DrainEffects();
                f.CreateIn(Mudcrab, ai, GameZoneName.CreatureBoard, 0); f.CreateIn(Mudcrab, ai, GameZoneName.CreatureBoard, 1);
                f.CreateIn(Mudcrab, other, GameZoneName.CreatureBoard, 0); f.CreateIn(Mudcrab, other, GameZoneName.CreatureBoard, 1);
                if (withDiscard) { f.Create(Mudcrab, ai, GameZoneName.Cemetery); f.Create(Mudcrab, other, GameZoneName.Cemetery); }
                ServerCard card = f.Create(id, ai, GameZoneName.Hand);
                f.Mana(ai, 12); f.Refresh(ai);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                bool played = AiTurn(f, s, ai, card, def.Name);
                if (!withDiscard) { Require(!played, def.Name + " was played with no creature in the discard pile."); return; }
                Require(played, def.Name + " was not played (it stayed in " + card.CurrentGameZoneName + ").");
                // the match goes on: the other seat passes, and the AI's next turn starts and ends
                // the other seat passes; the AI answers any choice window at its turn start (Studious Greybeard) as in a match
                s.PlayerServiceClients[other]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.NoCommand,
                    CommandUid = s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = CardNetUid.GetInvalid().Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id });
                int answered = -1;
                f.Until(delegate
                {
                    TurnState now = s._turnStateStack.Count == 0 ? null : s._turnStateStack.Peek();
                    if (now == null || now.ActivePlayerIndex != ai || now.CurrentCommandItem == null) return false;
                    Decision choice = OfflineConsumeChoices.Choose(now.CurrentCommandItem.CommandList);
                    if (choice == null) return OriginalTargetedSummonTests.Ready(s);
                    if (answered != now.CurrentCommandItem.CommandList.ListUid) { answered = now.CurrentCommandItem.CommandList.ListUid; s.PlayerServiceClients[ai]._decisionMessages.Enqueue(choice); }
                    return false;
                });
                AiTurn(f, s, ai, null, def.Name);
            }
        }

        private const int HitAndRun = -197691234, Ashkhan = -924518099, Leviathan = 1427457192, DremoraMarkynaz = -553062902;

        // The AI holds the card and 'others' Enraged Mudcrabs, with 'magicka'. Expected: the card is played or not, and no hand is
        // discarded with more than two other cards lost (net of what the card draws right after); the turn passes and the next one starts.
        private static void HandDiscard(GameConfiguration config, int id, int others, int magicka, bool expectPlayed)
        {
            Card def = config.FindCardById(id);
            Require(def != null && RuleImporter.IsSupported(id), "Setup: card " + id + " is not installed with its rules.");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim;
                int ai = s._turnStateStack.Peek().ActivePlayerIndex;
                ClearHand(f, s, ai);
                List<ServerCard> held = new List<ServerCard>();
                for (int i = 0; i < others; i++) held.Add(f.Create(Mudcrab, ai, GameZoneName.Hand));
                ServerCard card = f.Create(id, ai, GameZoneName.Hand);
                f.Mana(ai, magicka); f.Refresh(ai);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                bool played = AiTurn(f, s, ai, card, def.Name);
                Require(played == expectPlayed, def.Name + (expectPlayed ? " was not played" : " was played") + " (others " + others + ", magicka " + magicka + ").");
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().ActivePlayerIndex != ai; });   // the AI passed
                int discarded = 0;
                foreach (ServerCard c in held) if (c.CurrentGameZoneName == GameZoneName.Cemetery) discarded++;
                int lost = discarded - (id == Ashkhan ? 3 : 0);   // Ashkhan draws three right after its discard
                Require(lost <= 2, def.Name + ": " + discarded + " held cards were discarded (" + lost + " lost).");
            }
        }

        // The AI has a Swamp Leviathan on its board and the enemy an Enraged Mudcrab; it plays Dremora Markynaz and answers the
        // Summon's target prompt itself. Expected: one creature on the AI's side doubled, the enemy's creature untouched.
        private static void Markynaz(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim;
                int ai = s._turnStateStack.Peek().ActivePlayerIndex, other = 1 - ai;
                ClearHand(f, s, ai);
                ServerCard friend = f.CreateIn(Leviathan, ai, GameZoneName.CreatureBoard, 0);
                ServerCard foe = f.CreateIn(Mudcrab, other, GameZoneName.CreatureBoard, 0);
                int friendPower = friend.QueryAttribute(AttributeType.Attack).Value, foePower = foe.QueryAttribute(AttributeType.Attack).Value;
                ServerCard card = f.Create(DremoraMarkynaz, ai, GameZoneName.Hand);
                f.Mana(ai, 12); f.Refresh(ai);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Require(AiTurn(f, s, ai, card, "Dremora Markynaz"), "Dremora Markynaz was not played.");
                Require(foe.CurrentGameZoneName != GameZoneName.CreatureBoard || foe.QueryAttribute(AttributeType.Attack).Value == foePower, "Markynaz doubled the enemy's creature.");
                Require(friend.QueryAttribute(AttributeType.Attack).Value == 2 * friendPower, "Markynaz did not double the AI's best creature (Swamp Leviathan): Leviathan " + friend.QueryAttribute(AttributeType.Attack).Value + "/" + friend.CurrentHealth
                    + ", Markynaz " + card.QueryAttribute(AttributeType.Attack).Value + "/" + card.CurrentHealth + " in " + card.CurrentGameZoneName + ", Mudcrab " + foe.QueryAttribute(AttributeType.Attack).Value + " in " + foe.CurrentGameZoneName + ".");
            }
        }

        private static void ClearHand(OriginalTargetedSummonTests.LifecycleFixture f, Simulation s, int ai)
        {
            foreach (ServerCard c in s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, s.Players[ai].NetId, GameZoneName.Hand))
            {
                ServerCard moved = c;
                f.Event(delegate { ServerCardCatalog.MoveCard(DecisionRestoration.State(s, s._turnStateStack.Peek()), new GameZoneId(moved.OwnerNetId, GameZoneType.Hand),
                    new GameZoneId(moved.OwnerNetId, GameZoneType.Deck), moved.InstanceId, 0, CardInsertionType.Bottom, ServerCardCatalog.MoveOperationType.Untyped); });
            }
            f.DrainEffects();
        }

        // One AI turn by the strategic decision until it passes; true when 'card' left the hand during it.
        private static bool AiTurn(OriginalTargetedSummonTests.LifecycleFixture f, Simulation s, int ai, ServerCard card, string name)
        {
            f.AutoAnswerTargets = false;
            HashSet<int> answered = new HashSet<int>();
            for (int step = 0; ; step++)
            {
                Require(step < 60, name + ": no pass after 60 decisions.");
                TurnState t = s._turnStateStack.Peek();
                if (t.ActivePlayerIndex != ai) return card != null && card.CurrentGameZoneName != GameZoneName.Hand;
                CardCommandList list = t.CurrentCommandItem.CommandList;
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, list);
                Require(d != null, name + ": no decision.");
                Require(CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[ai]), name + ": the AI's decision is not valid: " + d.Type + " actor " + d.ActorCardNetUid);
                s.PlayerServiceClients[ai]._decisionMessages.Enqueue(d);
                bool pass = d.Type == CcgRpc.DecisionType.NoCommand && t.Phase == TurnPhase.PlayCards && s._turnStateStack.Count == 1;
                try { f.Until(delegate { AiAnswers(s, ai, answered); return OriginalTargetedSummonTests.Ready(s) && (s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid || s._gameState.GamePhase == GamePhase.Results); }); }
                catch (Exception e) { throw new InvalidOperationException(name + " after " + d.Type + " actor " + d.ActorCardNetUid + " choice " + d.CustomChoice + ": " + Where(s) + " | " + e.Message); }
                if (s._gameState.GamePhase == GamePhase.Results) return card != null && card.CurrentGameZoneName != GameZoneName.Hand;
                if (pass) return card != null && card.CurrentGameZoneName != GameZoneName.Hand;
            }
        }

        // A prompt inside the AI's play (a target after placement, a choice window) is answered by the strategic AI, as in a match.
        private static void AiAnswers(Simulation s, int ai, HashSet<int> answered)
        {
            if (s._turnStateStack.Count < 2) return;
            TurnState top = s._turnStateStack.Peek();
            if (top.CurrentCommandItem == null || top.CurrentSequence != null || top.ActivePlayerIndex != ai) return;
            CardCommandList prompt = top.CurrentCommandItem.CommandList;
            if (answered.Contains(prompt.ListUid) || s.PlayerServiceClients[ai]._decisionMessages.Count > 0) return;
            Decision d = StrategicDecisionRestoration.ChooseDecision(s, prompt);
            if (d == null) return;
            answered.Add(prompt.ListUid);
            s.PlayerServiceClients[ai]._decisionMessages.Enqueue(d);
        }

        private static string Where(Simulation s)
        {
            if (s._turnStateStack.Count == 0) return "no turn state";
            TurnState t = s._turnStateStack.Peek();
            System.Text.StringBuilder w = new System.Text.StringBuilder("stack " + s._turnStateStack.Count + " phase " + t.Phase + " active " + t.ActivePlayerIndex
                + " sequence " + (t.CurrentSequence == null ? "none" : t.CurrentSequence.Type.ToString()));
            if (t.CurrentCommandItem != null)
                foreach (CardCommandState c in t.CurrentCommandItem.CommandList.ValidCommands)
                    w.Append(" | cmd uid ").Append(c.CardNetUid).Append(" mask ").Append((CardCommand)c.ValidCardCommandMask).Append(" ui ").Append((CustomCardUiType)c.CustomCardUiEnum)
                        .Append(" choices ").Append(c.NumActionChoices).Append(" shown ").Append(c.DisplayCards.Count);
            else w.Append(" no command item");
            return w.ToString();
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
