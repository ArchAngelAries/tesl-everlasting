using System;
using System.Collections;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-140 (ENG-127): what a decision leaves to the next tick's ProcessDiscards / FlushDeathrattleZone (an aura refresh after
    // a combat death, the discard of an item whose wielder died) was written after the decision's list was sent, and nothing
    // was sent while that list existed, so the client got it only with the next action. It is now sent with the same list.
    // These tests look at what was SENT (history up to HistoryLog._lastMessageSentIndex) once the match waits for the next
    // decision; LifecycleRestoration.SendWaitingWithSameList = false is the old timing, so each case shows it reaches that path.
    public static class SentWaitingTests
    {
        private const int Crab = 620729069, Protector = -1216391466, Dagger = 939372786, Firebolt = -1865755971, Skeleton = 214815022,
            Leviathan = 1427457192, Vastarie = 1548841746, Vigor = 1705848025, LightningBolt = -759393216;
        private static readonly System.Reflection.FieldInfo messages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");
        private static readonly System.Reflection.FieldInfo sentIndex = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_lastMessageSentIndex");
        private static readonly System.Reflection.FieldInfo open = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_openHeaderCount");

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("sent-waiting-aura-refresh-after-a-combat-death", delegate {
                for (int seat = 0; seat < 2; seat++)
                {
                    string at = " (seat " + seat + ")";
                    Require(AuraCase(config, seat, false, at) != null, "Setup" + at + ": with the old timing Vastarie's refresh was already sent, so this test does not reach the late send");
                    string now = AuraCase(config, seat, true, at);
                    Require(now == null, "Vastarie's refresh after a Skeleton's death" + at + ": " + now);
                }
            });
            test("sent-waiting-item-whose-wielder-died", delegate {
                for (int seat = 0; seat < 2; seat++)
                {
                    string at = " (seat " + seat + ")";
                    Require(ItemCase(config, seat, false, at) != null, "Setup" + at + ": with the old timing the Dagger's discard was already sent, so this test does not reach the late send");
                    string now = ItemCase(config, seat, true, at);
                    Require(now == null, "The Steel Dagger's discard after its wielder died" + at + ": " + now);
                }
            });
            // Paths this change must not touch: the sent items (type and card ids, lists as "list" + uid offset), in order, are
            // the same with the change on and off.
            string[] plainCases = { "plain-play", "attack-with-deaths", "rune-break-prophecy", "activation", "end-turn", "ai-turn" };
            foreach (string name in plainCases)
            {
                string scenario = name;
                test("sent-waiting-unchanged-" + scenario, delegate {
                    for (int seat = 0; seat < 2; seat++)
                    {
                        string at = " (" + scenario + ", seat " + seat + ")";
                        List<string> off = Sequence(config, seat, false, scenario, at);
                        List<string> on = Sequence(config, seat, true, scenario, at);
                        Require(off.Count > 0, "Setup" + at + ": nothing was sent");
                        int n = Math.Min(off.Count, on.Count), diff = 0;
                        while (diff < n && off[diff] == on[diff]) diff++;
                        Require(off.Count == on.Count && diff == n, "Sent items differ" + at + " at " + diff + " of " + off.Count + "/" + on.Count + ": "
                            + (diff < off.Count ? off[diff] : "-") + " | " + (diff < on.Count ? on[diff] : "-"));
                    }
                });
            }
            test("sent-waiting-human-acts-after-the-late-send", delegate {
                for (int seat = 0; seat < 2; seat++) HumanAfter(config, seat, " (seat " + seat + ")");
            });
            test("sent-waiting-ai-turn-with-a-wielder-death", delegate {
                for (int seat = 0; seat < 2; seat++) AiAfter(config, seat, " (seat " + seat + ")");
            });
        }

        private delegate T Body<T>(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy);
        private static T With<T>(GameConfiguration config, int seat, bool fix, Body<T> body)
        {
            bool saved = LifecycleRestoration.SendWaitingWithSameList;
            LifecycleRestoration.SendWaitingWithSameList = fix;
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    if (seat == 1) f.EndTurn();
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    return body(f, me, 1 - me);
                }
            }
            finally { LifecycleRestoration.SendWaitingWithSameList = saved; }
        }

        // Null when the item at index `found` was sent, with a sent list before it (after start) and a sent list after it that
        // carry the same ListUid as the current list; otherwise what is wrong.
        private static string SentWithSameList(OriginalTargetedSummonTests.LifecycleFixture f, int start, int found, string what)
        {
            if (found < 0) return what + " is not sent before the next decision";
            IList log = Log(f);
            int sent = Sent(f), current = f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid, before = -1, after = -1;
            for (int i = Math.Max(0, start); i <= sent && i < log.Count; i++)
            {
                CardCommandList list = ListOf((HistoryItem)log[i]);
                if (list == null) continue;
                if (i < found) before = list.ListUid; else if (after < 0) after = list.ListUid;
            }
            if (before != current || after != current) return what + " is sent, but the lists around it are " + before + " and " + after + " (current " + current + ")";
            return null;
        }

        // A Protector kills one of three Skeletons beside Vastarie in combat.
        private static string AuraCase(GameConfiguration config, int seat, bool fix, string at)
        {
            return With(config, seat, fix, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy) {
                ServerCard vastarie = f.CreateIn(Vastarie, enemy, GameZoneName.CreatureBoard, 0);
                ServerCard first = f.CreateIn(Skeleton, enemy, GameZoneName.CreatureBoard, 0);
                f.CreateIn(Skeleton, enemy, GameZoneName.CreatureBoard, 0);
                f.CreateIn(Skeleton, enemy, GameZoneName.CreatureBoard, 0);
                ServerCard attacker = f.CreateIn(Protector, me, GameZoneName.CreatureBoard, 0);
                Settle(f);
                f.EndTurn(); f.EndTurn(); Settle(f);
                Refresh(f, me);
                int start = Log(f).Count;
                f.Attack(attacker, first, me);
                Settle(f);
                Require(first.CurrentGameZoneType != GameZoneType.Board, "Setup" + at + ": the Skeleton survived the attack");
                Require(OpenEvents(f) == 0, "History" + at + ": an event is left open");
                return SentWithSameList(f, start, Find(f, start, vastarie.NetUid.Id, -1, HistoryType.ActionFullCardRefresh), "Vastarie's refresh");
            });
        }

        // A Mudcrab with a Steel Dagger dies attacking a Whiterun Protector.
        private static string ItemCase(GameConfiguration config, int seat, bool fix, string at)
        {
            return With(config, seat, fix, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy) {
                ServerCard wielder, blocker;
                int start = DaggerAttack(f, me, enemy, at, out wielder, out blocker);
                Require(OnBoard(f, me, GameZoneName.ItemBoard, Dagger) == 0, "Setup" + at + ": the Dagger stayed on the board");
                Require(OpenEvents(f) == 0, "History" + at + ": an event is left open");
                string discard = SentWithSameList(f, start, Find(f, start, 0, Dagger, HistoryType.ActionAddToDiscard), "the Dagger's AddToDiscard");
                if (discard != null) return discard;
                return SentWithSameList(f, start, Find(f, start, 0, Dagger, HistoryType.ActionMoveCards), "the Dagger's MoveCards");
            });
        }

        private static int DaggerAttack(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy, string at, out ServerCard wielder, out ServerCard blocker)
        {
            wielder = f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
            blocker = f.CreateIn(Protector, enemy, GameZoneName.CreatureBoard, 0);
            ServerCard dagger = f.Create(Dagger, me, GameZoneName.Hand);
            Settle(f);
            f.EndTurn(); f.EndTurn(); Settle(f);
            f.Mana(me, 12); Refresh(f, me);
            f.PlayEquip(dagger, wielder, me); Settle(f);
            Require(OnBoard(f, me, GameZoneName.ItemBoard, Dagger) == 1, "Setup" + at + ": the Dagger was not equipped");
            Refresh(f, me);
            int start = Log(f).Count;
            f.Attack(wielder, blocker, me);
            Settle(f);
            return start;
        }

        // The sent items of one scenario, from its first action to the end.
        private static List<string> Sequence(GameConfiguration config, int seat, bool fix, string scenario, string at)
        {
            return With(config, seat, fix, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy) {
                Simulation s = f.Sim;
                ServerCard mine = f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                ServerCard theirs = f.CreateIn(Crab, enemy, GameZoneName.CreatureBoard, 0);
                Settle(f);
                f.EndTurn(); f.EndTurn(); Settle(f);
                f.Mana(me, 12); Refresh(f, me);
                int start = Sent(f) + 1;
                switch (scenario)
                {
                    case "plain-play":
                        { ServerCard bolt = f.Create(Firebolt, me, GameZoneName.Hand); Refresh(f, me); start = Sent(f) + 1; f.Play(bolt, theirs, me); Settle(f); break; }
                    case "attack-with-deaths":
                        f.Attack(mine, theirs, me); Settle(f);
                        Require(mine.CurrentGameZoneType != GameZoneType.Board && theirs.CurrentGameZoneType != GameZoneType.Board, "Setup" + at + ": a Mudcrab survived");
                        break;
                    case "rune-break-prophecy":
                    {
                        ServerCard big = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 1);
                        f.EndTurn(); f.EndTurn(); Settle(f);
                        f.Event(delegate { ServerCardCatalog.CreateCard(DecisionRestoration.State(s, s._turnStateStack.Peek()), LightningBolt, false, GameZoneName.Deck, 0, CardInsertionType.Top, s.Players[enemy].NetId, null, null); });
                        Settle(f); Refresh(f, me);
                        start = Sent(f) + 1;
                        CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                        Decision hit = new Decision { Type = CcgRpc.DecisionType.Attack, CommandUid = list.ListUid, ActorCardNetUid = big.NetUid.Id, TargetCardNetUid = f.Avatar(enemy).NetUid.Id };
                        Require(CommandRestoration.ValidateDecision(hit, list, s.CardCatalog, s.Players[me]), "Setup" + at + ": the Leviathan can't attack the avatar");
                        s.PlayerServiceClients[me]._decisionMessages.Enqueue(hit);
                        bool window = false;
                        for (int tick = 0; tick < 400 && !window; tick++)
                        {
                            LifecycleRestoration.FixedUpdate(s);
                            TurnState t = s._turnStateStack.Peek();
                            if (t.Phase == TurnPhase.Interrupt && t.CurrentSequence == null && t.CurrentCommandItem != null && t.ActivePlayerIndex == enemy) window = true;
                        }
                        Require(window, "Setup" + at + ": no Prophecy window for the enemy after the rune break");
                        // the enemy plays the Prophecy as the AI would
                        Decision answer = DecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                        Require(answer != null, "Setup" + at + ": no answer for the Prophecy window");
                        s.PlayerServiceClients[enemy]._decisionMessages.Enqueue(answer);
                        Settle(f);
                        break;
                    }
                    case "activation":
                    {
                        ServerCard elixir = f.CreateIn(Vigor, me, GameZoneName.SupportBoard, 0);
                        Settle(f); Refresh(f, me);
                        start = Sent(f) + 1;
                        f.Activate(elixir, mine, me); Settle(f);
                        break;
                    }
                    case "end-turn":
                        f.EndTurn(); Settle(f); f.EndTurn(); Settle(f);
                        break;
                    case "ai-turn":
                    {
                        f.Create(Firebolt, enemy, GameZoneName.Hand);
                        f.Mana(enemy, 12);
                        f.Sim.SendSequenceHistoryToClients();   // setup is sent, as the engine's own setup paths do
                        start = Sent(f) + 1;
                        f.EndTurn(); Settle(f);
                        AiPlays(f, enemy, at);
                        break;
                    }
                }
                Require(OpenEvents(f) == 0, "History" + at + ": an event is left open");
                List<string> seen = new List<string>();
                IList log = Log(f);
                int sent = Sent(f), firstList = -1;
                for (int i = Math.Max(0, start); i <= sent && i < log.Count; i++)
                {
                    HistoryItem item = (HistoryItem)log[i];
                    CardCommandList list = ListOf(item);
                    if (list != null && firstList < 0) firstList = list.ListUid;
                    seen.Add(list != null ? item.Type + " list +" + (list.ListUid - firstList) : Describe(item));
                }
                return seen;
            });
        }

        // The strategic AI plays the enemy seat until its turn ends (at most 30 decisions).
        private static void AiPlays(OriginalTargetedSummonTests.LifecycleFixture f, int enemy, string at)
        {
            Simulation s = f.Sim;
            for (int n = 0; n < 30 && s._turnStateStack.Peek().ActivePlayerIndex == enemy; n++)
            {
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                if (s._turnStateStack.Peek().ActivePlayerIndex != enemy) break;
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                Require(d != null, "Setup" + at + ": the AI chose nothing");
                int list = s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid;
                s.PlayerServiceClients[enemy]._decisionMessages.Enqueue(d);
                f.Until(delegate { return s._turnStateStack.Peek().ActivePlayerIndex != enemy
                    || (OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list); });
            }
            Require(s._turnStateStack.Peek().ActivePlayerIndex != enemy, "Setup" + at + ": the AI's turn did not end");
            Settle(f);
        }

        // After the late send, the human seat answers the list it holds (the one sent again): it is accepted (no resend) and
        // carried out.
        private static void HumanAfter(GameConfiguration config, int seat, string at)
        {
            With(config, seat, true, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy) {
                Simulation s = f.Sim;
                ServerCard other = f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                ServerCard wielder, blocker;
                int start = DaggerAttack(f, me, enemy, at, out wielder, out blocker);
                Require(wielder.CurrentGameZoneType != GameZoneType.Board && Find(f, start, 0, Dagger, HistoryType.ActionAddToDiscard) >= 0, "Setup" + at + ": the Dagger's discard was not sent");
                CardCommandList held = LastSentList(f);
                Require(held != null && held.ListUid == s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid, "Setup" + at + ": the last sent list is not the current one");
                ServerCard target = blocker.CurrentGameZoneType == GameZoneType.Board ? blocker : f.Avatar(enemy);
                int resends = DecisionRestoration.Resends, health = target.CurrentHealth;
                Refresh(f, me);
                f.Attack(other, target, me); Settle(f);
                Require(DecisionRestoration.Resends == resends, "The next decision" + at + " was refused " + (DecisionRestoration.Resends - resends) + " times");
                Require(target.CurrentGameZoneType != GameZoneType.Board || target.CurrentHealth < health, "The next attack" + at + " did nothing");
                Require(OpenEvents(f) == 0, "History" + at + ": an event is left open");
                return 0;
            });
        }

        // The AI's turn with an equipped creature that may die attacking: every AI decision is accepted (no resend), its turn
        // ends normally, and no event is left open.
        private static void AiAfter(GameConfiguration config, int seat, string at)
        {
            With(config, seat, true, delegate(OriginalTargetedSummonTests.LifecycleFixture f, int me, int enemy) {
                Simulation s = f.Sim;
                ServerCard wielder = f.CreateIn(Crab, enemy, GameZoneName.CreatureBoard, 0);
                f.CreateIn(Protector, me, GameZoneName.CreatureBoard, 0);
                ServerCard dagger = f.Create(Dagger, enemy, GameZoneName.Hand);
                Settle(f);
                f.EndTurn(); Settle(f);
                f.Mana(enemy, 12); Refresh(f, enemy);
                f.PlayEquip(dagger, wielder, enemy); Settle(f);
                int resends = DecisionRestoration.Resends;
                AiPlays(f, enemy, at);
                Require(DecisionRestoration.Resends == resends, "The AI's decision" + at + " was refused " + (DecisionRestoration.Resends - resends) + " times");
                Require(OpenEvents(f) == 0, "History" + at + ": an event is left open");
                return 0;
            });
        }

        // The fixture's Refresh replaces the list without sending it; every place in the engine that replaces a list sends it
        // (start of turn via the sequence branch, cheats, setup scripts), so the tests do too. Without this the change would
        // send the unsent list on the next tick, a test-only difference.
        private static void Refresh(OriginalTargetedSummonTests.LifecycleFixture f, int player)
        { f.Refresh(player); f.Sim.SendSequenceHistoryToClients(); }

        private static CardCommandList ListOf(HistoryItem item)
        { return item != null && item.CardCommandItem != null ? item.CardCommandItem.CommandList : null; }

        private static string Describe(HistoryItem item)
        {
            if (item == null) return "null";
            System.Text.StringBuilder b = new System.Text.StringBuilder(item.Type.ToString());
            foreach (HistoryCard card in item.AffectedCardsArray) b.Append(' ').Append(card.CardId);
            return b.ToString();
        }

        private static IList Log(OriginalTargetedSummonTests.LifecycleFixture f) { return (IList)messages.GetValue(f.Sim.HistoryLog); }
        private static int Sent(OriginalTargetedSummonTests.LifecycleFixture f) { return (int)sentIndex.GetValue(f.Sim.HistoryLog); }
        private static int OpenEvents(OriginalTargetedSummonTests.LifecycleFixture f) { return (int)open.GetValue(f.Sim.HistoryLog); }

        // The index of the first SENT item of this type (after start) that names the card by uid (when not 0) or by card id (when not -1 or 0).
        private static int Find(OriginalTargetedSummonTests.LifecycleFixture f, int start, int uid, int cardId, HistoryType type)
        {
            IList log = Log(f);
            int sent = Sent(f);
            for (int i = Math.Max(0, start); i <= sent && i < log.Count; i++)
            {
                HistoryItem item = (HistoryItem)log[i];
                if (item == null || item.Type != type) continue;
                foreach (HistoryCard card in item.AffectedCardsArray)
                    if ((uid != 0 && card.CardNetUid == uid) || (cardId != -1 && cardId != 0 && card.CardId == cardId)) return i;
            }
            return -1;
        }

        private static CardCommandList LastSentList(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            IList log = Log(f);
            for (int i = Math.Min(Sent(f), log.Count - 1); i >= 0; i--)
            {
                CardCommandList list = ListOf((HistoryItem)log[i]);
                if (list != null) return list;
            }
            return null;
        }

        private static int OnBoard(OriginalTargetedSummonTests.LifecycleFixture f, int owner, GameZoneName zone, int id)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, f.Sim.Players[owner].NetId, zone).Count; }
        private static void Settle(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
