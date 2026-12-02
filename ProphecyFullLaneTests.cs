using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CcgRpc;
using SPTESL;
namespace OfflineEngine
{
    // ENG-92: the client opens its replace window only when every card in the full lane is in FullLaneCardUids. Each kind of
    // Prophecy window must list them: a rune break (either player's), a card drawn by Fate Weaver, a hand card chosen for
    // Assassin Beetle (both RequireProphecyToPlay), and a forced play (a guard; ENG-76 already lists them there).
    // Nothing else in the window may change. What each window offered is written to prophecy-full-lane-windows.tsv.
    public static class ProphecyFullLaneTests
    {
        private const int Mudcrab = 620729069, Spoils = 1638037568, Elixir = 539510398, Defender = 995238228, Draugr = -481674007,
            Skeleton = 214815022, FateWeaver = 378495215, AssassinBeetle = -1125414247, Leviathan = 1427457192, Illusionist = 652289987, FieryImp = 1193892832, Perch = -623041352, Golem = -109578059, Kinsman = -1206609355, Sword = -1808851552, Sacrament = -987206472;

        // "forced" is Fate Weaver's own DrawAndPlayCard, copied with RequireProphecyToPlay off (test setup; the real forced
        // plays are tested in ForcedPlayTests). Damage from the test breaks the rune.
        private static readonly string[] Kinds = { "rune-own-turn", "rune-opponents-turn", "drawn-fate-weaver", "hand-assassin-beetle", "forced" };
        private static readonly StringBuilder tsv = new StringBuilder();
        private static string path;

        public static void Run(GameConfiguration config, string output, Action<string, Action> test)
        {
            tsv.Length = 0;
            tsv.Append("test\twindow\n");
            path = Path.Combine(output, "prophecy-full-lane-windows.tsv");
            foreach (string k in Kinds)
            {
                string kind = k;
                test("prophecy-full-lane-" + kind + "-control-open-lanes", delegate { OpenLanes(config, kind); });
                foreach (bool b in new bool[] { false, true })
                {
                    bool both = b;
                    string name = "prophecy-full-lane-" + kind + (both ? "-both-full" : "-one-full");
                    test(name + "-list", delegate { ListOnly(config, kind, both); });
                    test(name + "-replace", delegate { Replace(config, kind, both, false); });
                    test(name + "-replace-then-target", delegate { ReplaceWithTarget(config, kind, both); });
                    test(name + "-replace-draugr", delegate { Replace(config, kind, both, true); });
                    if (kind != "forced") test(name + "-to-hand", delegate { ToHand(config, kind, both); });
                    test(name + "-ai", delegate { Computer(config, kind, both, false, Defender); });
                }
                test("prophecy-full-lane-" + kind + "-both-full-strong-creature-ai", delegate { Computer(config, kind, true, false, Leviathan); });
                test("prophecy-full-lane-" + kind + "-support-full-supports", delegate { Support(config, kind); });
                test("prophecy-full-lane-" + kind + "-solid-lane-other-open", delegate { SolidLane(config, kind, false); });
                test("prophecy-full-lane-" + kind + "-solid-lane-other-open-ai", delegate { SolidLane(config, kind, true); });
                test("prophecy-full-lane-" + kind + "-one-indestructible", delegate { OneIndestructible(config, kind); });
                if (kind != "forced")
                {
                    test("prophecy-full-lane-" + kind + "-all-indestructible", delegate { AllIndestructible(config, kind); });
                    test("prophecy-full-lane-" + kind + "-all-indestructible-ai", delegate { Computer(config, kind, true, true, Defender); });
                }
            }
            foreach (bool first in new bool[] { true, false })
                foreach (bool b in new bool[] { false, true })
                {
                    bool seat = first, both = b;
                    string name = "prophecy-full-lane-attack-" + (seat ? "first" : "other") + "-player-attacks-" + (both ? "both" : "one") + "-full";
                    test(name + "-replace-the-attacked", delegate { Attack(config, seat, both, "target"); });
                    test(name + "-replace-another", delegate { Attack(config, seat, both, "other"); });
                    test(name + "-to-hand", delegate { Attack(config, seat, both, "hand"); });
                    test(name + "-ai", delegate { Attack(config, seat, both, "ai"); });
                }
            foreach (string x in new string[] { "perch", "imp-and-perch", "replace-the-attacker" })
            {
                string route = x;
                test("prophecy-full-lane-attack-route-" + route, delegate { AttackRoute(config, route); });
            }
            test("prophecy-full-lane-record-attack-triggers", delegate { AttackTriggers(config); });
            foreach (string k in Kinds)
            {
                string kind = k;
                test("prophecy-full-lane-" + kind + "-right-lane-full-left-open", delegate { RightLane(config, kind); });
                test("prophecy-full-lane-" + kind + "-action-and-item-full-boards", delegate { ActionOrItem(config, kind, Spoils); ActionOrItem(config, kind, Sword); });
                test("prophecy-full-lane-" + kind + "-support-full-supports-ai", delegate { ComputerSupport(config, kind); });
            }
            test("prophecy-full-lane-two-runes-own-turn", delegate { TwoRunes(config, "rune-own-turn"); });
            test("prophecy-full-lane-two-runes-opponents-turn", delegate { TwoRunes(config, "rune-opponents-turn"); });
            test("prophecy-full-lane-record-real-prophecy-supports", delegate { ProphecySupports(config); });
            test("prophecy-full-lane-betray-second-play-full-boards", delegate { Betray(config); });
        }

        // One open window: the fixture, the player it belongs to, and the offered card.
        private sealed class Window : IDisposable
        {
            public OriginalTargetedSummonTests.LifecycleFixture F;
            public Simulation S;
            public int Turn, Who, SourceLane;
            public ServerCard Card;
            public CardCommandList List { get { return S._turnStateStack.Peek().CurrentCommandItem.CommandList; } }
            public void Dispose() { F.Dispose(); }
        }

        private static Window Start(GameConfiguration config, string kind)
        {
            Window w = new Window { F = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils) };
            w.S = w.F.Sim; w.Turn = Active(w.S); w.Who = kind == "rune-opponents-turn" ? 1 - w.Turn : w.Turn;
            return w;
        }

        private static bool Plays(string kind) { return kind == "drawn-fate-weaver" || kind == "hand-assassin-beetle"; }

        // Fills lane 0 (or both). Fate Weaver and Assassin Beetle are really played into lane 0, so they leave it one place.
        private static void Fill(Window w, string kind, bool both, int creature)
        {
            if (creature != Mudcrab) w.F.CreateIn(creature, w.Who, GameZoneName.CreatureBoard, 0);
            while (w.F.LaneCount(w.Who, 0) < (Plays(kind) ? 3 : 4)) w.F.CreateIn(Mudcrab, w.Who, GameZoneName.CreatureBoard, 0);
            while (both && w.F.LaneCount(w.Who, 1) < 4) w.F.CreateIn(Mudcrab, w.Who, GameZoneName.CreatureBoard, 1);
        }

        private static void Open(GameConfiguration config, Window w, string kind, int cardId)
        {
            Simulation s = w.S;
            w.Card = kind == "hand-assassin-beetle" ? w.F.Create(cardId, w.Who, GameZoneName.Hand) : OnTop(w, cardId);
            if (cardId == Elixir || cardId == Leviathan || cardId == Spoils || cardId == Sword) w.Card.SetAttribute(AttributeType.Prophecy, 1);   // test setup: these cards aren't Prophecies
            Require(w.Card.QueryAttribute(AttributeType.Prophecy).Value > 0, "Setup: the card isn't a Prophecy.");
            if (Plays(kind))
            {
                ServerCard source = w.F.Create(kind == "drawn-fate-weaver" ? FateWeaver : AssassinBeetle, w.Who, GameZoneName.Hand);
                w.F.Mana(w.Who, 30); w.F.Refresh(w.Who);
                Decision play = New(w.List, source, CcgRpc.DecisionType.Play);
                play.LaneIndex = w.SourceLane;
                Require(Valid(w, play, source), "Setup: " + source.GetCardName() + " can't be played.");
                s.PlayerServiceClients[w.Who]._decisionMessages.Enqueue(play);
            }
            else if (kind == "forced")
            {
                PlayerActions.DrawAndPlayCard real = Action(FateWeaver);
                PlayerActions.DrawAndPlayCard forced = new PlayerActions.DrawAndPlayCard { CardSelectors = real.CardSelectors, SelectorSort = real.SelectorSort,
                    IgnoreManaCostRestrictions = true, RequireProphecyToPlay = false };
                w.F.Event(delegate {
                    forced.Execute(new PlayerActionArguments(DecisionRestoration.State(s, s._turnStateStack.Peek()), new List<PlayerState> { s.Players[w.Who] },
                        new CardConditionalArguments(s.CardCatalog, w.F.Avatar(w.Who), null, null, null, null, LaneIdentifier.GetInvalid()),
                        new PlayerConditionalArguments(s.CardCatalog, s.Players[w.Who], null, null, null, s.Players[1 - w.Who]), new TriggerConditionalArguments(0, AttributeType.None), -1));
                });
            }
            else
                w.F.Event(delegate { PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null, s.Players[w.Who], 5, -1); });
            bool open = false;
            for (int tick = 0; tick < 500 && !open; tick++)
            {
                TurnState top = s._turnStateStack.Peek();
                open = s._turnStateStack.Count >= 2 && top.CurrentSequence == null && top.CurrentCommandItem != null && top.ActivePlayerIndex == w.Who   // Beetle's target prompt adds a level
                    && w.Card.CurrentGameZoneName == GameZoneName.Prophecy;
                if (!open) { w.F.AnswerTargetPrompt(); LifecycleRestoration.FixedUpdate(s); }
            }
            Require(open, "Setup: the window never opened; the card is in " + w.Card.CurrentGameZoneName + ", depth " + s._turnStateStack.Count);
        }

        // Checks the whole window: the list is exactly the cards in full lanes and on a full support board, and everything else
        // is what the game's own command builder makes (for a forced play, without "to hand" and "decline").
        private static void Check(Window w, string kind, string label, int creatures, int supports)
        {
            Simulation s = w.S;
            CardCommandList list = w.List;
            List<int> wanted = new List<int>(), got = new List<int>(list.FullLaneCardUids);
            int foundCreatures = 0, foundSupports = 0;
            foreach (GameZoneName zone in new GameZoneName[] { GameZoneName.CreatureBoard, GameZoneName.SupportBoard })
                foreach (ICardLane lane in s.CardCatalog.FindGameZone(s.Players[w.Who].NetId, zone).LaneList)
                    for (int i = 0; lane.IsLaneFull() && i < lane.FindCardCount(); i++)
                    {
                        wanted.Add(s.CardCatalog.FindDynamicCard(lane.GetCard(i)).NetUid.Id);
                        if (zone == GameZoneName.CreatureBoard) foundCreatures++; else foundSupports++;
                    }
            Require(foundCreatures == creatures && (supports < 0 ? foundSupports > 0 : foundSupports == supports),
                "Setup: " + foundCreatures + " creatures in full lanes and " + foundSupports + " supports on a full board.");
            Require(list.ValidCommands.Count == 1 && list.ValidCommands[0].CardNetUid == w.Card.NetUid.Id, "Setup: the window offers " + list.ValidCommands.Count + " commands.");
            CardCommandState offer = list.ValidCommands[0];
            tsv.Append(label).Append("\tmask ").Append(offer.ValidCardCommandMask).Append(", lanes ").Append(offer.ValidBoardLanes).Append(", full ").Append(offer.FullBoardLanes)
                .Append(", must answer ").Append(list.MustSelectCommand).Append(", listed ").Append(got.Count).Append(" of ").Append(wanted.Count).Append('\n');
            File.WriteAllText(path, tsv.ToString());
            CardCommandItem plain = s.CardCatalog.GenerateProphecyCardCommandItem(s.Players[w.Who], s.Players[1 - w.Who], s.Players, w.Card, true);
            CardCommandState same = plain.CommandList.ValidCommands[0];
            Require((same.ValidCardCommandMask & (int)CardCommand.PlayToHand) != 0 && plain.CommandList.FullLaneCardUids.Count == 0, "Setup: the builder's own list changed.");
            if (kind == "forced") same.ValidCardCommandMask &= ~((int)CardCommand.PlayToHand | (int)CardCommand.DeclineToPlay);
            Require(offer.Equals(same) && list.MustSelectCommand == plain.CommandList.MustSelectCommand, "Something else in the window changed: mask " + offer.ValidCardCommandMask + " instead of " + same.ValidCardCommandMask);
            wanted.Sort(); got.Sort();
            bool equal = wanted.Count == got.Count;
            for (int i = 0; equal && i < wanted.Count; i++) equal = wanted[i] == got[i];
            Require(equal, "ENG-92: the window lists " + got.Count + " of the " + wanted.Count + " cards in full lanes or on a full support board.");
        }

        private static void OpenLanes(GameConfiguration config, string kind)
        {
            using (Window w = Start(config, kind))
            {
                ServerCard crab = w.F.CreateIn(Mudcrab, w.Who, GameZoneName.CreatureBoard, 1);
                Open(config, w, kind, Defender);
                Check(w, kind, kind + " open", 0, 0);
                Decision replace = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                replace.LaneIndex = 1; replace.DiscardCardNetUids.Add(crab.NetUid.Id);
                Require(!Valid(w, replace, w.Card), "A creature can be replaced while its lane has room.");
                Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                play.LaneIndex = 1;
                int before = w.F.BoardCount(w.Who);
                Send(w, play);
                Require(w.Card.CurrentGameZoneName == GameZoneName.CreatureBoard && w.Card.CurrentLaneIndex == 1 && w.F.BoardCount(w.Who) == before + 1 && crab.CurrentGameZoneName == GameZoneName.CreatureBoard,
                    "The play into an open lane went to " + w.Card.CurrentGameZoneName);
                After(w);
            }
        }

        private static void ListOnly(GameConfiguration config, string kind, bool both)
        {
            using (Window w = Start(config, kind))
            {
                Fill(w, kind, both, Mudcrab);
                Open(config, w, kind, Defender);
                Check(w, kind, kind + (both ? " both full" : " one full"), both ? 8 : 4, 0);
            }
        }

        // Replaces the second creature of lane 0 with the Prophecy, at an exact place; nothing else may move or be lost.
        // With Draugr, its Skeleton goes to the other lane if there's room (ENG-41), and is lost if both lanes are full.
        private static void Replace(GameConfiguration config, string kind, bool both, bool draugr)
        {
            using (Window w = Start(config, kind))
            {
                Fill(w, kind, both, draugr ? Draugr : Mudcrab);
                Open(config, w, kind, Defender);
                Simulation s = w.S;
                List<ServerCard> lane = Lane(w, 0), other = Lane(w, 1), hand = Zone(w, GameZoneName.Hand), supports = Zone(w, GameZoneName.SupportBoard),
                    foeBoard = ZoneOf(s, 1 - w.Who, GameZoneName.CreatureBoard), foeHand = ZoneOf(s, 1 - w.Who, GameZoneName.Hand);
                Require(lane.Count == 4 && other.Count == (both ? 4 : 0), "Setup: lanes " + lane.Count + "/" + other.Count);
                ServerCard replaced = draugr ? lane.Find(delegate(ServerCard c) { return c.CardId == Draugr; }) : lane[1];
                int at = lane.IndexOf(replaced), mana = s.Players[w.Who].QueryAttribute(AttributeType.Mana).Value;
                int[] pile = { w.F.CemeteryHas(w.Who, replaced.CardId) ? 1 : 0, Count(s, w.Who, replaced.CardId, GameZoneName.Cemetery) };
                Decision empty = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                Require(!Valid(w, empty, w.Card), "The Prophecy can be played into a full lane without replacing a creature.");
                // the place is counted with the replaced creature still there, as the client does
                Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                play.PositionIndex = 3; play.DiscardCardNetUids.Add(replaced.NetUid.Id);
                Require(Valid(w, play, w.Card), "ENG-92: the server refuses to replace a creature (listed " + w.List.FullLaneCardUids.Count + ").");
                if (both)
                {
                    Decision wrong = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                    wrong.DiscardCardNetUids.Add(other[0].NetUid.Id);
                    Require(!Valid(w, wrong, w.Card), "A creature in the other lane can be replaced.");
                }
                Send(w, play);
                List<ServerCard> expected = new List<ServerCard>(lane);
                expected.Remove(replaced); expected.Insert(at < 3 ? 2 : 3, w.Card);
                List<ServerCard> now = Lane(w, 0), otherNow = Lane(w, 1);
                string state = "lane 0 " + Names(now) + " (wanted " + Names(expected) + "), lane 1 " + Names(otherNow) + ", replaced one in " + replaced.CurrentGameZoneName;
                Require(InOrder(now, expected), state);
                Require(replaced.CurrentGameZoneName != GameZoneName.CreatureBoard && replaced.CurrentGameZoneName != GameZoneName.Hand
                    && Count(s, w.Who, replaced.CardId, GameZoneName.Cemetery) == pile[1] + 1, state + "; discarded copies " + pile[1] + " -> " + Count(s, w.Who, replaced.CardId, GameZoneName.Cemetery));
                List<ServerCard> tokens = otherNow.FindAll(delegate(ServerCard c) { return c.CardId == Skeleton && !other.Contains(c); });
                Require(tokens.Count == (draugr && !both ? 1 : 0), tokens.Count + " Skeletons in the other lane; " + state);
                foreach (ServerCard t in tokens) Require(t.QueryAttribute(AttributeType.Attack).Value == 1 && t.CurrentHealth == 1 && t.OwnerNetId == s.Players[w.Who].NetId, "The Skeleton isn't a 1/1 for its owner.");
                Require(InOrder(otherNow.FindAll(delegate(ServerCard c) { return !tokens.Contains(c); }), other), "The other lane changed; " + state);
                Require(InOrder(Zone(w, GameZoneName.Hand), hand) && InOrder(Zone(w, GameZoneName.SupportBoard), supports) && InOrder(ZoneOf(s, 1 - w.Who, GameZoneName.CreatureBoard), foeBoard)
                    && InOrder(ZoneOf(s, 1 - w.Who, GameZoneName.Hand), foeHand), "A hand, the supports or the opponent's board changed; " + state);
                Require(s.Players[w.Who].QueryAttribute(AttributeType.Mana).Value == mana, "The Prophecy wasn't free.");
                After(w);
                Require(w.Card.CurrentGameZoneName == GameZoneName.CreatureBoard && InOrder(Lane(w, 0), expected), "The next turns changed lane 0: " + Names(Lane(w, 0)));
            }
        }

        // Cloudrest Illusionist (a real Prophecy): Summon: give a creature -4/-0. After it replaces a creature, its choice must
        // still be asked, without the replaced creature, and only the chosen creature may change.
        private static void ReplaceWithTarget(GameConfiguration config, string kind, bool both)
        {
            using (Window w = Start(config, kind))
            {
                Simulation s = w.S;
                Fill(w, kind, both, Mudcrab);
                ServerCard foe = w.F.CreateIn(Leviathan, 1 - w.Who, GameZoneName.CreatureBoard, 0);
                int power = foe.QueryAttribute(AttributeType.Attack).Value, health = foe.CurrentHealth;
                Require(power >= 4, "Setup: the target has only " + power + " power.");
                Open(config, w, kind, Illusionist);
                Check(w, kind, kind + (both ? " both full" : " one full") + " with a target", both ? 8 : 4, 0);
                List<ServerCard> lane = Lane(w, 0), other = Lane(w, 1);
                ServerCard replaced = lane[1];
                CardCommandList window = w.List;
                Decision play = New(window, w.Card, CcgRpc.DecisionType.Play);
                play.PositionIndex = 3; play.DiscardCardNetUids.Add(replaced.NetUid.Id);
                Require(Valid(w, play, w.Card), "ENG-92: the server refuses to replace a creature.");
                s.PlayerServiceClients[w.Who]._decisionMessages.Enqueue(play);
                CardCommandState prompt = null;
                for (int tick = 0; tick < 500 && prompt == null; tick++)
                {
                    LifecycleRestoration.FixedUpdate(s);
                    TurnState top = s._turnStateStack.Peek();
                    if (top.CurrentCommandItem == null || top.ActivePlayerIndex != w.Who || w.List.ListUid == window.ListUid) continue;   // its play is still being resolved
                    foreach (CardCommandState c in w.List.ValidCommands)
                        if (c.CardNetUid == w.Card.NetUid.Id && (c.ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0) prompt = c;
                }
                Require(prompt != null, "The Summon's target was never asked for; the card is in " + w.Card.CurrentGameZoneName + ".");
                Require(prompt.PlayTargets.Contains(foe.NetUid.Id) && !prompt.PlayTargets.Contains(replaced.NetUid.Id), "The target choice offers the replaced creature, or not the opponent's.");
                Decision choose = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                choose.TargetCardNetUid = foe.NetUid.Id;
                Require(CommandRestoration.ValidateDecision(choose, w.List, s.CardCatalog, s.Players[w.Who]), "The target is refused.");
                Send(w, choose);
                List<ServerCard> expected = new List<ServerCard>(lane);
                expected.Remove(replaced); expected.Insert(2, w.Card);
                string state = "lane 0 " + Names(Lane(w, 0)) + " (wanted " + Names(expected) + "), target's power " + power + " -> " + foe.QueryAttribute(AttributeType.Attack).Value;
                Require(InOrder(Lane(w, 0), expected) && InOrder(Lane(w, 1), other) && Count(s, w.Who, Mudcrab, GameZoneName.Cemetery) == 1, state);
                Require(foe.QueryAttribute(AttributeType.Attack).Value == power - 4 && foe.CurrentHealth == health && foe.CurrentGameZoneName == GameZoneName.CreatureBoard, state);
                foreach (ServerCard c in Lane(w, 0)) if (c.CardId == Mudcrab) Require(c.QueryAttribute(AttributeType.Attack).Value == 2 && c.CurrentHealth == 1, "Another creature changed; " + state);
                After(w);
            }
        }

        // Every creature in the full lane is Indestructible and the other lane is open: nothing in the full lane can be
        // replaced, and the open lane works. What the computer does is recorded: it may use the open lane or keep the card.
        private static void SolidLane(GameConfiguration config, string kind, bool computer)
        {
            using (Window w = Start(config, kind))
            {
                Fill(w, kind, false, Mudcrab);
                foreach (ServerCard c in Lane(w, 0)) c.SetAttribute(AttributeType.Indestructible, 1);
                Open(config, w, kind, Defender);
                List<ServerCard> lane = Lane(w, 0);
                foreach (ServerCard c in lane) c.SetAttribute(AttributeType.Indestructible, 1);   // Weaver or Beetle too
                Check(w, kind, kind + " full lane all Indestructible, other open", 4, 0);
                foreach (ServerCard c in lane)
                {
                    Decision refused = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                    refused.DiscardCardNetUids.Add(c.NetUid.Id);
                    Require(!Valid(w, refused, w.Card), "An Indestructible creature can be replaced.");
                }
                if (computer)
                {
                    w.S._disableAiDecisions = false;
                    for (int tick = 0; tick < 1500 && w.Card.CurrentGameZoneName == GameZoneName.Prophecy; tick++) LifecycleRestoration.FixedUpdate(w.S);
                    w.S._disableAiDecisions = true;
                    Require(w.Card.CurrentGameZoneName != GameZoneName.Prophecy, "The computer never answered.");
                    w.F.Until(delegate { return OriginalTargetedSummonTests.Ready(w.S); });
                    tsv.Append(kind).Append(" full lane all Indestructible, other open AI\tthe computer put the card in ").Append(w.Card.CurrentGameZoneName)
                        .Append(" lane ").Append(w.Card.CurrentLaneIndex).Append('\n');
                    File.WriteAllText(path, tsv.ToString());
                }
                else
                {
                    Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                    play.LaneIndex = 1;
                    Require(Valid(w, play, w.Card), "The open lane is refused.");
                    Send(w, play);
                    Require(w.Card.CurrentGameZoneName == GameZoneName.CreatureBoard, "The card is in " + w.Card.CurrentGameZoneName);
                }
                Require(InOrder(Lane(w, 0), lane), "The full lane changed: " + Names(Lane(w, 0)));
                Require(w.Card.CurrentGameZoneName == GameZoneName.CreatureBoard ? w.Card.CurrentLaneIndex == 1 && Lane(w, 1).Count == 1
                    : computer && kind != "forced" && w.Card.CurrentGameZoneName == GameZoneName.Hand, "The card is in " + w.Card.CurrentGameZoneName + " lane " + w.Card.CurrentLaneIndex);
                After(w);
            }
        }

        // Fiery Imp (a real card): when it attacks, 2 damage to the opponent. It breaks a rune before combat, and the defender's
        // Prophecy window opens in the middle of the attack. Their lane 0 is full: the attacked creature is the second one
        // (a Draugr). Replacing it must cancel the attack: one cancel item, no attack item and no combat damage. Replacing another
        // creature, or keeping the card, must leave the attack as it was. The real cards that can do this are in the record below.
        private static void Attack(GameConfiguration config, bool firstPlayer, bool both, string answer)
        {
            using (Window w = new Window { F = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils) })
            {
                Simulation s = w.S = w.F.Sim;
                if (!firstPlayer) w.F.EndTurn();
                int attacking = Active(s);
                w.Turn = attacking; w.Who = 1 - attacking;
                ServerCard imp = w.F.CreateIn(FieryImp, attacking, GameZoneName.CreatureBoard, 0);
                w.F.CreateIn(Mudcrab, w.Who, GameZoneName.CreatureBoard, 0);
                ServerCard target = w.F.CreateIn(Draugr, w.Who, GameZoneName.CreatureBoard, 0);
                w.F.EndTurn(); w.F.EndTurn();
                while (w.F.LaneCount(w.Who, 0) < 4) w.F.CreateIn(Mudcrab, w.Who, GameZoneName.CreatureBoard, 0);
                while (both && w.F.LaneCount(w.Who, 1) < 4) w.F.CreateIn(Mudcrab, w.Who, GameZoneName.CreatureBoard, 1);
                w.F.Event(delegate { w.F.Avatar(w.Who).ModifyCurrentHealth(26 - w.F.Avatar(w.Who).CurrentHealth, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                w.F.DrainEffects();
                w.Card = OnTop(w, Defender);
                w.F.Refresh(attacking);
                for (int i = 0; i < 24; i++) LifecycleRestoration.FixedUpdate(s);
                int impPower = imp.QueryAttribute(AttributeType.Attack).Value, impHealth = imp.CurrentHealth, targetPower = target.QueryAttribute(AttributeType.Attack).Value,
                    targetHealth = target.CurrentHealth, pile = Count(s, w.Who, Draugr, GameZoneName.Cemetery), mine = w.F.Avatar(attacking).CurrentHealth;
                Require(Active(s) == attacking && OriginalTargetedSummonTests.Ready(s) && w.F.Avatar(w.Who).CurrentHealth == 26 && Lane(w, 0)[1] == target && impPower > 0
                    && s.Players[w.Who].QueryAttribute(AttributeType.NumRunesLost).Value == 0, "Setup: health " + w.F.Avatar(w.Who).CurrentHealth + ", lane 0 " + Names(Lane(w, 0)));
                Decision attack = New(w.List, imp, CcgRpc.DecisionType.Attack);
                attack.TargetCardNetUid = target.NetUid.Id;
                Require(CommandRestoration.ValidateDecision(attack, w.List, s.CardCatalog, s.Players[attacking]) && PlayCardHandler.AttackIsValid(s, s.Players[attacking], attack), "Setup: the attack isn't legal.");
                s.PlayerServiceClients[attacking]._decisionMessages.Enqueue(attack);
                bool opened = false;
                for (int tick = 0; tick < 500 && !opened; tick++)
                {
                    LifecycleRestoration.FixedUpdate(s);
                    TurnState top = s._turnStateStack.Peek();
                    opened = s._turnStateStack.Count >= 2 && top.CurrentSequence == null && top.CurrentCommandItem != null && top.ActivePlayerIndex == w.Who && w.Card.CurrentGameZoneName == GameZoneName.Prophecy;
                }
                Require(opened, "Setup: no Prophecy window opened; the card is in " + w.Card.CurrentGameZoneName + ", health " + w.F.Avatar(w.Who).CurrentHealth);
                Require(w.F.Avatar(w.Who).CurrentHealth == 24 && imp.CurrentHealth == impHealth && target.CurrentHealth == targetHealth && Strikes(s, attacking, imp) == "prep 1, strike 0, cancel 0",
                    "Setup: the window isn't before combat: " + Strikes(s, attacking, imp));
                Check(w, "rune", "attack by the " + (firstPlayer ? "first" : "other") + " player, " + (both ? "both" : "one") + " full, " + answer, both ? 8 : 4, 0);
                List<ServerCard> lane = Lane(w, 0), other = Lane(w, 1), attackers = ZoneOf(s, attacking, GameZoneName.CreatureBoard);
                ServerCard replaced = answer == "target" ? target : answer == "other" ? lane[3] : null;
                if (answer == "ai")
                {
                    s._disableAiDecisions = false;
                    for (int tick = 0; tick < 1500 && w.Card.CurrentGameZoneName == GameZoneName.Prophecy; tick++) LifecycleRestoration.FixedUpdate(s);
                    s._disableAiDecisions = true;
                    Require(w.Card.CurrentGameZoneName != GameZoneName.Prophecy, "The computer never answered.");
                    replaced = w.Card.CurrentGameZoneName == GameZoneName.CreatureBoard && w.Card.CurrentLaneIndex == 0 ? lane.Find(delegate(ServerCard c) { return !Lane(w, 0).Contains(c); }) : null;
                    w.F.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                }
                else if (answer == "hand") Send(w, New(w.List, w.Card, CcgRpc.DecisionType.ToHand));
                else
                {
                    Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                    play.DiscardCardNetUids.Add(replaced.NetUid.Id);
                    Require(Valid(w, play, w.Card), "ENG-92: the server refuses to replace a creature.");
                    Send(w, play);
                }
                bool cancelled = replaced == target;
                string strikes = Strikes(s, attacking, imp);
                string state = strikes + "; imp " + impPower + "/" + impHealth + " -> " + imp.CurrentHealth + " in " + imp.CurrentGameZoneName + "; target " + targetPower + "/" + targetHealth + " -> "
                    + target.CurrentHealth + " in " + target.CurrentGameZoneName + "; new card in " + w.Card.CurrentGameZoneName + " (" + w.Card.CurrentHealth + " health); lane 0 " + Names(Lane(w, 0))
                    + ", lane 1 " + Names(Lane(w, 1)) + "; Draugrs discarded " + pile + " -> " + Count(s, w.Who, Draugr, GameZoneName.Cemetery);
                tsv.Append("attack result, ").Append(firstPlayer ? "first" : "other").Append(" player attacks, ").Append(both ? "both" : "one").Append(" full, ").Append(answer).Append('\t').Append(state).Append('\n');
                File.WriteAllText(path, tsv.ToString());
                Require(strikes == (cancelled ? "prep 1, strike 0, cancel 1" : "prep 1, strike 1, cancel 0"), state);
                Require(w.F.Avatar(w.Who).CurrentHealth == 24 && w.F.Avatar(attacking).CurrentHealth == mine, "A player took other damage; " + state);
                bool targetDies = !cancelled && targetHealth <= impPower;
                Require(Count(s, w.Who, Draugr, GameZoneName.Cemetery) == pile + (cancelled || targetDies ? 1 : 0), "The Draugr wasn't discarded exactly once; " + state);
                if (cancelled) Require(imp.CurrentGameZoneName == GameZoneName.CreatureBoard && imp.CurrentHealth == impHealth, "The attacker was damaged; " + state);
                else Require(impHealth > targetPower ? imp.CurrentHealth == impHealth - targetPower : imp.CurrentGameZoneName != GameZoneName.CreatureBoard, "The attacker's damage is wrong; " + state);
                if (w.Card.CurrentGameZoneName == GameZoneName.CreatureBoard) Require(w.Card.CurrentHealth == w.Card.QueryAttribute(AttributeType.MaxHealth).Value, "The new creature was damaged; " + state);
                // the Draugr's Last Gasp: one Skeleton if there's room. A replaced Draugr's place is taken; one that dies in combat leaves its own.
                int skeletons = Count(s, w.Who, Skeleton, GameZoneName.CreatureBoard);
                Require(skeletons == (cancelled ? (both ? 0 : 1) : targetDies ? 1 : 0), skeletons + " Skeletons; " + state);
                foreach (ServerCard c in new List<ServerCard>(lane))
                    if (c != replaced && c != target) Require(Lane(w, 0).Contains(c) && c.CurrentHealth == c.QueryAttribute(AttributeType.MaxHealth).Value, "Another creature was lost or damaged; " + state);
                foreach (ServerCard c in other) if (c != replaced && !(w.Card.CurrentLaneIndex == 1 && w.Card.CurrentGameZoneName == GameZoneName.CreatureBoard)) Require(Lane(w, 1).Contains(c), "The other lane changed; " + state);
                foreach (ServerCard c in attackers) if (c != imp) Require(ZoneOf(s, attacking, GameZoneName.CreatureBoard).Contains(c), "The attacker's side changed; " + state);
                After(w);
            }
        }

        // Three more real ways a window can open before combat. Each replaces a creature in the attack, so the attack must be
        // cancelled once, with no combat damage.
        //  perch: Archer's Perch (when a friendly creature attacks, 1 damage to the opponent) opens it one step later than Fiery Imp.
        //  imp-and-perch: Imp's window is first, and its target is replaced. The server only checks for a dying creature before it
        //    raises the attack triggers, so Perch may still deal its 1 damage to the player. That's recorded, not required.
        //  replace-the-attacker: Seething Flesh Golem (when it attacks, damage equal to its power to each enemy creature in the lane) kills
        //    House Kinsman, whose Last Gasp drains the attacking player and breaks their rune. They replace the Golem.
        private static void AttackRoute(GameConfiguration config, string route)
        {
            using (Window w = new Window { F = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils) })
            {
                Simulation s = w.S = w.F.Sim;
                bool own = route == "replace-the-attacker";
                int attacking = Active(s), defending = 1 - attacking;
                w.Turn = attacking; w.Who = own ? attacking : defending;
                ServerCard attacker = w.F.CreateIn(own ? Golem : route == "perch" ? Mudcrab : FieryImp, attacking, GameZoneName.CreatureBoard, 0);
                if (!own) w.F.Create(Perch, attacking, GameZoneName.SupportBoard);
                if (!own) w.F.CreateIn(Mudcrab, defending, GameZoneName.CreatureBoard, 0);
                ServerCard target = w.F.CreateIn(own ? Leviathan : Draugr, defending, GameZoneName.CreatureBoard, 0);
                if (own) w.F.CreateIn(Kinsman, defending, GameZoneName.CreatureBoard, 0);
                w.F.EndTurn(); w.F.EndTurn();
                while (w.F.LaneCount(w.Who, 0) < 4) w.F.CreateIn(Mudcrab, w.Who, GameZoneName.CreatureBoard, 0);
                w.F.Event(delegate { w.F.Avatar(w.Who).ModifyCurrentHealth(26 - w.F.Avatar(w.Who).CurrentHealth, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                w.F.DrainEffects();
                w.Card = OnTop(w, Defender);
                w.F.Refresh(attacking);
                for (int i = 0; i < 24; i++) LifecycleRestoration.FixedUpdate(s);
                Decision attack = New(w.List, attacker, CcgRpc.DecisionType.Attack);
                attack.TargetCardNetUid = target.NetUid.Id;
                Require(w.F.Avatar(w.Who).CurrentHealth == 26 && CommandRestoration.ValidateDecision(attack, w.List, s.CardCatalog, s.Players[attacking])
                    && PlayCardHandler.AttackIsValid(s, s.Players[attacking], attack), "Setup: the attack isn't legal, or health is " + w.F.Avatar(w.Who).CurrentHealth);
                s.PlayerServiceClients[attacking]._decisionMessages.Enqueue(attack);
                WaitWindow(w);
                Require(Strikes(s, attacking, attacker) == "prep 1, strike 0, cancel 0", "Setup: the window isn't before combat: " + Strikes(s, attacking, attacker));
                Check(w, "rune", "attack route " + route, 4, 0);
                int targetHealth = target.CurrentHealth, attackerHealth = attacker.CurrentHealth;
                int[] health = { w.F.Avatar(0).CurrentHealth, w.F.Avatar(1).CurrentHealth };
                Require(target.CurrentGameZoneName == GameZoneName.CreatureBoard && !target.IsDying() && attacker.CurrentGameZoneName == GameZoneName.CreatureBoard && !attacker.IsDying(),
                    "Setup: the attacker or target is already gone (" + attackerHealth + ", " + targetHealth + ").");
                ServerCard replaced = own ? attacker : target, stays = own ? target : attacker;
                List<ServerCard> lane = Lane(w, 0);
                int pile = Count(s, w.Who, replaced.CardId, GameZoneName.Cemetery);
                Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                play.DiscardCardNetUids.Add(replaced.NetUid.Id);
                Require(Valid(w, play, w.Card), "ENG-92: the server refuses to replace a creature.");
                Send(w, play);
                string state = Strikes(s, attacking, attacker) + "; attacker " + attackerHealth + " -> " + attacker.CurrentHealth + " in " + attacker.CurrentGameZoneName + "; target "
                    + targetHealth + " -> " + target.CurrentHealth + " in " + target.CurrentGameZoneName + "; new card " + w.Card.CurrentHealth + " health in " + w.Card.CurrentGameZoneName
                    + "; players' health in the window " + health[attacking] + " (attacking) and " + health[defending] + " (defending), afterwards " + w.F.Avatar(attacking).CurrentHealth + " and "
                    + w.F.Avatar(defending).CurrentHealth + "; lane 0 " + Names(Lane(w, 0)) + ", lane 1 " + Names(Lane(w, 1));
                tsv.Append("attack route result, ").Append(route).Append('\t').Append(state).Append('\n');
                File.WriteAllText(path, tsv.ToString());
                Require(Strikes(s, attacking, attacker) == "prep 1, strike 0, cancel 1", state);
                Require(stays.CurrentGameZoneName == GameZoneName.CreatureBoard && stays.CurrentHealth == (own ? targetHealth : attackerHealth), "The creature that stayed was damaged; " + state);
                Require(w.Card.CurrentGameZoneName == GameZoneName.CreatureBoard && w.Card.CurrentHealth == w.Card.QueryAttribute(AttributeType.MaxHealth).Value, "The new creature was damaged; " + state);
                Require(Count(s, w.Who, replaced.CardId, GameZoneName.Cemetery) == pile + 1, "The replaced creature wasn't discarded exactly once; " + state);
                foreach (ServerCard c in lane) if (c != replaced) Require(Lane(w, 0).Contains(c) && c.CurrentHealth == c.QueryAttribute(AttributeType.MaxHealth).Value, "Another creature was lost or damaged; " + state);
                Require(Lane(w, 0).Count == 4 && Lane(w, 1).Count == (own ? 0 : 1) && Count(s, w.Who, Skeleton, GameZoneName.CreatureBoard) == (own ? 0 : 1), "The lanes or the Skeleton are wrong; " + state);
                Require(w.F.Avatar(attacking).CurrentHealth == health[attacking] && (route == "imp-and-perch" || w.F.Avatar(defending).CurrentHealth == health[defending]), "A player took other damage; " + state);
                After(w);
            }
        }

        private static string Strikes(Simulation s, int seat, ServerCard attacker)
        {
            int prep = 0, strike = 0, cancel = 0;
            foreach (HistoryItem h in s.HistoryLog.GenerateFullReplayForPlayer(s.PlayerServiceClients[seat], HistoryLog.FullGameStateSendRule.Exclude).Queue)
            {
                if (h.ActorCardNetUid != attacker.NetUid.Id) continue;
                if (h.Type == HistoryType.ActionPrepAttack) prep++;
                if (h.Type == HistoryType.ActionDoAttack || h.Type == HistoryType.ActionEndAttack) strike++;
                if (h.Type == HistoryType.ActionCancelAttack) cancel++;
            }
            return "prep " + prep + ", strike " + strike + ", cancel " + cancel;
        }

        // A record only: every real card with a trigger that runs before combat, and what it does. An entry that damages a player or
        // draws a card can open a Prophecy window in the middle of an attack.
        private static void AttackTriggers(GameConfiguration config)
        {
            int cards = 0;
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                {
                    if (card == null || !card.Production || card.TriggeredEffects == null) continue;
                    foreach (TriggeredEffect e in card.TriggeredEffects)
                    {
                        if (e.TriggerType != EffectTriggerType.WhenCardPreparesAttack && e.TriggerType != EffectTriggerType.WhenCardAttacks && e.TriggerType != EffectTriggerType.WhenCardDefends) continue;
                        List<string> does = new List<string>();
                        foreach (Effect x in e.EffectGroup.Effects)
                        {
                            foreach (CardEffectAction a in x.CardActions) if (a.Action != null) does.Add("card:" + a.Action.GetType().Name);
                            foreach (PlayerEffectAction a in x.PlayerActions) if (a.Action != null) does.Add("player:" + a.Action.GetType().Name);
                        }
                        if (does.Exists(delegate(string d) { return d.StartsWith("player:", StringComparison.Ordinal) || d.IndexOf("Damage", StringComparison.Ordinal) >= 0
                            || d.IndexOf("Draw", StringComparison.Ordinal) >= 0 || d.IndexOf("Destroy", StringComparison.Ordinal) >= 0; }))
                        {
                            cards++;
                            tsv.Append("attack trigger\t").Append(OfflineCardNames(card)).Append(' ').Append(card.ResourceId.Id).Append(' ').Append(card.Definition).Append(": ").Append(e.TriggerType)
                                .Append(" -> ").Append(string.Join(", ", does.ToArray())).Append('\n');
                        }
                    }
                }
            File.WriteAllText(path, tsv.ToString());
            Require(cards > 0, "Setup: no attack trigger was found, not even Fiery Imp's.");
        }

        private static string OfflineCardNames(Card card) { return card.NameKey.ToString(); }

        // Every other test fills lane 0 first. Here lane 1 is the full one: the replaced creature and the new one are in lane 1.
        private static void RightLane(GameConfiguration config, string kind)
        {
            using (Window w = Start(config, kind))
            {
                w.SourceLane = 1;
                while (w.F.LaneCount(w.Who, 1) < (Plays(kind) ? 3 : 4)) w.F.CreateIn(Mudcrab, w.Who, GameZoneName.CreatureBoard, 1);
                Open(config, w, kind, Defender);
                Check(w, kind, kind + " lane 1 full, lane 0 open", 4, 0);
                List<ServerCard> lane = Lane(w, 1), expected = new List<ServerCard>(lane);
                Decision wrong = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                wrong.DiscardCardNetUids.Add(lane[1].NetUid.Id);
                Require(!Valid(w, wrong, w.Card), "A creature in lane 1 can be replaced by a play into lane 0.");
                Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                play.LaneIndex = 1; play.PositionIndex = 3; play.DiscardCardNetUids.Add(lane[1].NetUid.Id);
                Require(Valid(w, play, w.Card), "ENG-92: the server refuses to replace a creature in lane 1.");
                Send(w, play);
                expected.RemoveAt(1); expected.Insert(2, w.Card);
                Require(InOrder(Lane(w, 1), expected) && Lane(w, 0).Count == 0, "Lane 1 " + Names(Lane(w, 1)) + ", wanted " + Names(expected) + "; lane 0 " + Names(Lane(w, 0)));
                After(w);
            }
        }

        // Full lanes and supports don't matter to an action or an item: no replacement is needed or allowed.
        private static void ActionOrItem(GameConfiguration config, string kind, int card)
        {
            using (Window w = Start(config, kind))
            {
                Fill(w, kind, true, Mudcrab);
                ICardLane places = w.S.CardCatalog.FindGameZone(w.S.Players[w.Who].NetId, GameZoneName.SupportBoard).LaneList[0];
                for (int i = 0; i < 30 && !places.IsLaneFull(); i++) w.F.Create(Elixir, w.Who, GameZoneName.SupportBoard);
                Open(config, w, kind, card);
                Check(w, kind, kind + (card == Sword ? " item" : " action") + ", full boards", 8, -1);
                List<ServerCard> board = Zone(w, GameZoneName.CreatureBoard), supports = Zone(w, GameZoneName.SupportBoard);
                CardCommandState offer = w.List.ValidCommands[0];
                Require(offer.FullBoardLanes == 0, "The card's own board counts as full: " + offer.FullBoardLanes);
                Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play), wrong = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                if (card == Sword) play.EquipCardNetUid = wrong.EquipCardNetUid = board[1].NetUid.Id;
                wrong.DiscardCardNetUids.Add(board[0].NetUid.Id);
                Require(!CommandRestoration.ValidateDecision(wrong, w.List, w.S.CardCatalog, w.S.Players[w.Who]), "An action or item can replace a creature.");
                Require(CommandRestoration.ValidateDecision(play, w.List, w.S.CardCatalog, w.S.Players[w.Who]), "The action or item can't be played.");
                Send(w, play);
                Require(InOrder(Zone(w, GameZoneName.CreatureBoard), board) && InOrder(Zone(w, GameZoneName.SupportBoard), supports)
                    && w.Card.CurrentGameZoneName != GameZoneName.Prophecy && w.Card.CurrentGameZoneName != GameZoneName.Hand, "The board changed, or the card is in " + w.Card.CurrentGameZoneName);
                After(w);
            }
        }

        // What the computer does with a support is recorded: it may replace one or keep the card, and nothing else may be lost.
        private static void ComputerSupport(GameConfiguration config, string kind)
        {
            using (Window w = Start(config, kind))
            {
                ICardLane places = w.S.CardCatalog.FindGameZone(w.S.Players[w.Who].NetId, GameZoneName.SupportBoard).LaneList[0];
                for (int i = 0; i < 30 && !places.IsLaneFull(); i++) w.F.Create(Elixir, w.Who, GameZoneName.SupportBoard);
                Open(config, w, kind, Elixir);
                Check(w, kind, kind + " support (AI)", 0, -1);
                List<ServerCard> before = Zone(w, GameZoneName.SupportBoard);
                w.S._disableAiDecisions = false;
                for (int tick = 0; tick < 1500 && w.Card.CurrentGameZoneName == GameZoneName.Prophecy; tick++) LifecycleRestoration.FixedUpdate(w.S);
                w.S._disableAiDecisions = true;
                Require(w.Card.CurrentGameZoneName != GameZoneName.Prophecy, "The computer never answered.");
                w.F.Until(delegate { return OriginalTargetedSummonTests.Ready(w.S); });
                List<ServerCard> now = Zone(w, GameZoneName.SupportBoard);
                int gone = before.FindAll(delegate(ServerCard c) { return !now.Contains(c); }).Count;
                string result = "the computer put the support in " + w.Card.CurrentGameZoneName + ", replaced " + gone;
                tsv.Append(kind).Append(" support AI\t").Append(result).Append('\n');
                File.WriteAllText(path, tsv.ToString());
                Require(now.Count == before.Count && (w.Card.CurrentGameZoneName == GameZoneName.SupportBoard ? gone == 1 : w.Card.CurrentGameZoneName == GameZoneName.Hand && kind != "forced" && gone == 0), result);
                After(w);
            }
        }

        // Two runes break at once. In the first window the Draugr in the full lane is replaced, and its Skeleton fills the last
        // place of the other lane. The second window must list both lanes as they are then.
        private static void TwoRunes(GameConfiguration config, string kind)
        {
            using (Window w = Start(config, kind))
            {
                Simulation s = w.S;
                Fill(w, kind, false, Draugr);
                while (w.F.LaneCount(w.Who, 1) < 3) w.F.CreateIn(Mudcrab, w.Who, GameZoneName.CreatureBoard, 1);
                ServerCard second = OnTop(w, Defender), first = OnTop(w, Defender);
                ServerCard draugr = Lane(w, 0).Find(delegate(ServerCard c) { return c.CardId == Draugr; });
                w.F.Event(delegate { PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(s, s._turnStateStack.Peek()), null, s.Players[w.Who], 10, -1); });
                w.Card = first;
                WaitWindow(w);
                Check(w, kind, kind + " two runes, first window", 4, 0);
                Decision play = New(w.List, first, CcgRpc.DecisionType.Play);
                play.DiscardCardNetUids.Add(draugr.NetUid.Id);
                Require(Valid(w, play, first), "ENG-92: the server refuses to replace the Draugr.");
                int list = w.List.ListUid;
                s.PlayerServiceClients[w.Who]._decisionMessages.Enqueue(play);
                for (int tick = 0; tick < 500 && second.CurrentGameZoneName != GameZoneName.Prophecy; tick++) LifecycleRestoration.FixedUpdate(s);
                w.Card = second;
                WaitWindow(w);
                Require(w.List.ListUid != list && first.CurrentGameZoneName == GameZoneName.CreatureBoard, "Setup: the first card is in " + first.CurrentGameZoneName);
                Check(w, kind, kind + " two runes, second window", 8, 0);
                List<ServerCard> lane = Lane(w, 1), left = Lane(w, 0);
                ServerCard skeleton = lane.Find(delegate(ServerCard c) { return c.CardId == Skeleton; });
                Require(lane.Count == 4 && skeleton != null && w.List.FullLaneCardUids.Contains(skeleton.NetUid.Id) && w.List.FullLaneCardUids.Contains(first.NetUid.Id)
                    && !w.List.FullLaneCardUids.Contains(draugr.NetUid.Id), "The second window doesn't list the board as it is now: lane 1 " + Names(lane));
                Decision next = New(w.List, second, CcgRpc.DecisionType.Play);
                next.LaneIndex = 1; next.DiscardCardNetUids.Add(skeleton.NetUid.Id);
                Require(Valid(w, next, second), "ENG-92: the server refuses to replace the Skeleton.");
                Send(w, next);
                Require(InOrder(Lane(w, 0), left) && Lane(w, 1).Count == 4 && Lane(w, 1).Contains(second) && !Lane(w, 1).Contains(skeleton)
                    && Count(s, w.Who, Draugr, GameZoneName.Cemetery) == 1, "Lane 0 " + Names(Lane(w, 0)) + ", lane 1 " + Names(Lane(w, 1)));
                After(w);
            }
        }

        private static void WaitWindow(Window w)
        {
            for (int tick = 0; tick < 500; tick++)
            {
                TurnState top = w.S._turnStateStack.Peek();
                if (w.S._turnStateStack.Count >= 2 && top.CurrentSequence == null && top.CurrentCommandItem != null && top.ActivePlayerIndex == w.Who
                    && w.Card.CurrentGameZoneName == GameZoneName.Prophecy && w.List.ValidCommands.Count == 1 && w.List.ValidCommands[0].CardNetUid == w.Card.NetUid.Id) return;
                LifecycleRestoration.FixedUpdate(w.S);
            }
            throw new InvalidOperationException("Setup: the window never opened; the card is in " + w.Card.CurrentGameZoneName);
        }

        // A record only: which real (production) supports are Prophecies?
        private static void ProphecySupports(GameConfiguration config)
        {
            List<string> found = new List<string>(); int supports = 0, prophecies = 0;
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils))
                foreach (CardSet set in config.CardCollection)
                    foreach (Card card in set.Cards)
                    {
                        if (card == null || !card.Production || (card.Definition != "Support" && card.Definition != "Creature")) continue;
                        ServerCard made = f.Create(card.ResourceId.Id, 0, GameZoneName.Deck);
                        bool prophecy = made.QueryAttribute(AttributeType.Prophecy).Value > 0;
                        if (card.Definition == "Creature") { if (prophecy) prophecies++; continue; }
                        supports++;
                        if (prophecy) found.Add(made.GetCardName() + " " + card.ResourceId.Id);
                    }
            tsv.Append("real Prophecy supports\t").Append(found.Count).Append(" of ").Append(supports).Append(" supports: ").Append(string.Join(", ", found.ToArray()))
                .Append(" (and ").Append(prophecies).Append(" Prophecy creatures)\n");
            File.WriteAllText(path, tsv.ToString());
            Require(prophecies > 0 && supports > 0, "Setup: the search for Prophecies doesn't work.");
        }

        private static void ToHand(GameConfiguration config, string kind, bool both)
        {
            using (Window w = Start(config, kind))
            {
                Fill(w, kind, both, Mudcrab);
                Open(config, w, kind, Defender);
                List<ServerCard> board = Zone(w, GameZoneName.CreatureBoard), hand = Zone(w, GameZoneName.Hand);
                Keep(w, hand, board);
                After(w);
            }
        }

        private static void Keep(Window w, List<ServerCard> hand, List<ServerCard> board)
        {
            Decision decline = New(w.List, w.Card, CcgRpc.DecisionType.NoCommand);
            decline.ActorCardNetUid = 0;
            Require(!CommandRestoration.ValidateDecision(decline, w.List, w.S.CardCatalog, w.S.Players[w.Who]), "The window can now be declined without 'to hand'.");
            Decision keep = New(w.List, w.Card, CcgRpc.DecisionType.ToHand);
            Require(CommandRestoration.ValidateDecision(keep, w.List, w.S.CardCatalog, w.S.Players[w.Who]), "'To hand' is refused.");
            Send(w, keep);
            List<ServerCard> wanted = new List<ServerCard>(hand);
            wanted.Add(w.Card);
            Require(Same(Zone(w, GameZoneName.Hand), wanted) && InOrder(Zone(w, GameZoneName.CreatureBoard), board), "After 'to hand', the card is in " + w.Card.CurrentGameZoneName
                + ", hand " + hand.Count + " -> " + w.F.HandCount(w.Who) + ", creatures " + board.Count + " -> " + w.F.BoardCount(w.Who));
        }

        private static void Support(GameConfiguration config, string kind)
        {
            using (Window w = Start(config, kind))
            {
                ICardLane places = w.S.CardCatalog.FindGameZone(w.S.Players[w.Who].NetId, GameZoneName.SupportBoard).LaneList[0];
                for (int i = 0; i < 30 && !places.IsLaneFull(); i++) w.F.Create(Elixir, w.Who, GameZoneName.SupportBoard);
                Require(places.IsLaneFull(), "Setup: the support board isn't full.");
                Open(config, w, kind, Elixir);
                Check(w, kind, kind + " support", 0, -1);
                List<ServerCard> before = Zone(w, GameZoneName.SupportBoard);
                int discarded = Count(w.S, w.Who, Elixir, GameZoneName.Cemetery);
                Require(!Valid(w, New(w.List, w.Card, CcgRpc.DecisionType.Play), w.Card), "A support fits on a full board without replacing one.");
                Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                play.DiscardCardNetUids.Add(before[0].NetUid.Id);
                Require(Valid(w, play, w.Card), "ENG-92: the server refuses to replace a support.");
                Send(w, play);
                List<ServerCard> now = Zone(w, GameZoneName.SupportBoard), wanted = new List<ServerCard>(before);
                wanted.Remove(before[0]); wanted.Add(w.Card);
                Require(Same(now, wanted) && Count(w.S, w.Who, Elixir, GameZoneName.Cemetery) == discarded + 1, "Supports " + before.Count + " -> " + now.Count + ", new one in " + w.Card.CurrentGameZoneName
                    + ", discarded " + discarded + " -> " + Count(w.S, w.Who, Elixir, GameZoneName.Cemetery));
                After(w);
            }
        }

        // An Indestructible creature stays in the list (the client needs the whole lane, then leaves it out of the choices),
        // but the server refuses to replace it.
        private static void OneIndestructible(GameConfiguration config, string kind)
        {
            using (Window w = Start(config, kind))
            {
                Fill(w, kind, false, Mudcrab);
                ServerCard solid = Lane(w, 0)[0];
                solid.SetAttribute(AttributeType.Indestructible, 1);
                Open(config, w, kind, Defender);
                Check(w, kind, kind + " one Indestructible", 4, 0);
                Decision refused = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                refused.DiscardCardNetUids.Add(solid.NetUid.Id);
                Require(!Valid(w, refused, w.Card), "An Indestructible creature can be replaced.");
                ServerCard replaced = Lane(w, 0).Find(delegate(ServerCard c) { return c.CardId == Mudcrab && c != solid; });
                Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                play.DiscardCardNetUids.Add(replaced.NetUid.Id);
                Require(Valid(w, play, w.Card), "ENG-92: the server refuses to replace the other creature.");
                Send(w, play);
                Require(Lane(w, 0).Contains(solid) && Lane(w, 0).Contains(w.Card) && !Lane(w, 0).Contains(replaced) && Lane(w, 0).Count == 4, "Lane 0: " + Names(Lane(w, 0)));
                After(w);
            }
        }

        private static void AllIndestructible(GameConfiguration config, string kind)
        {
            using (Window w = Start(config, kind))
            {
                FillIndestructible(w, kind);
                Open(config, w, kind, Defender);
                foreach (ServerCard c in Zone(w, GameZoneName.CreatureBoard)) c.SetAttribute(AttributeType.Indestructible, 1);
                Check(w, kind, kind + " all Indestructible", 8, 0);
                foreach (ServerCard c in Zone(w, GameZoneName.CreatureBoard))
                {
                    Decision play = New(w.List, w.Card, CcgRpc.DecisionType.Play);
                    play.LaneIndex = c.CurrentLaneIndex; play.DiscardCardNetUids.Add(c.NetUid.Id);
                    Require(!Valid(w, play, w.Card), "An Indestructible creature can be replaced.");
                }
                Keep(w, Zone(w, GameZoneName.Hand), Zone(w, GameZoneName.CreatureBoard));
                After(w);
            }
        }

        private static void FillIndestructible(Window w, string kind)
        {
            Fill(w, kind, true, Mudcrab);
            foreach (ServerCard c in Zone(w, GameZoneName.CreatureBoard)) c.SetAttribute(AttributeType.Indestructible, 1);
        }

        // The computer answers the window by itself. It may replace one creature or keep the card, but never an Indestructible
        // one, and no other creature may be lost. Its answer is written down; which one it picks is not checked.
        private static void Computer(GameConfiguration config, string kind, bool both, bool indestructible, int card)
        {
            using (Window w = Start(config, kind))
            {
                if (indestructible) FillIndestructible(w, kind); else Fill(w, kind, both, Mudcrab);
                Open(config, w, kind, card);
                if (indestructible) foreach (ServerCard c in Zone(w, GameZoneName.CreatureBoard)) c.SetAttribute(AttributeType.Indestructible, 1);
                string label = kind + (card == Leviathan ? " strong creature" : "") + (indestructible ? " all Indestructible" : both ? " both full" : " one full") + " AI";
                List<ServerCard> board = Zone(w, GameZoneName.CreatureBoard), lane = Lane(w, 0), hand = Zone(w, GameZoneName.Hand);
                int listed = w.List.FullLaneCardUids.Count;
                w.S._disableAiDecisions = false;
                for (int tick = 0; tick < 1500 && w.Card.CurrentGameZoneName == GameZoneName.Prophecy; tick++) LifecycleRestoration.FixedUpdate(w.S);
                w.S._disableAiDecisions = true;
                Require(w.Card.CurrentGameZoneName != GameZoneName.Prophecy, "The computer never answered.");
                w.F.Until(delegate { return OriginalTargetedSummonTests.Ready(w.S); });
                List<ServerCard> now = Zone(w, GameZoneName.CreatureBoard);
                List<ServerCard> gone = board.FindAll(delegate(ServerCard c) { return !now.Contains(c); });
                string result = "listed " + listed + "; the computer put the card in " + w.Card.CurrentGameZoneName + " lane " + w.Card.CurrentLaneIndex + ", replaced " + gone.Count;
                tsv.Append(label).Append('\t').Append(result).Append('\n');
                File.WriteAllText(path, tsv.ToString());
                if (w.Card.CurrentGameZoneName == GameZoneName.Hand)
                {
                    List<ServerCard> wanted = new List<ServerCard>(hand);
                    wanted.Add(w.Card);
                    Require(kind != "forced" && gone.Count == 0 && now.Count == board.Count && Same(Zone(w, GameZoneName.Hand), wanted), result);
                }
                else
                {
                    Require(!indestructible && w.Card.CurrentGameZoneName == GameZoneName.CreatureBoard, result);
                    bool replaces = both || w.Card.CurrentLaneIndex == 0;
                    Require(gone.Count == (replaces ? 1 : 0) && now.Count == board.Count + (replaces ? 0 : 1) && now.Contains(w.Card), result + ", creatures " + board.Count + " -> " + now.Count);
                    Require(!replaces || lane.Contains(gone[0]) == (w.Card.CurrentLaneIndex == 0), result + " in the wrong lane");
                    Require(Same(Zone(w, GameZoneName.Hand), hand), result + "; the hand changed");
                }
                After(w);
            }
        }

        // Reading only, for the report: can Betray's second play ever offer a full place? It isn't part of ENG-92's fix.
        private static void Betray(GameConfiguration config)
        {
            List<string> boards = new List<string>();
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils))
            {
                Simulation s = f.Sim; int me = Active(s);
                foreach (CardSet set in config.CardCollection)
                    foreach (Card card in set.Cards)
                    {
                        if (card == null || !card.HasSubtype(CardSubtype.Spell)) continue;
                        GameZoneName zone = GameManager.Instance.LookUpCardDefinition(card).ZoneLookupBoard;
                        GameZone board = s.CardCatalog.FindGameZone(s.Players[me].NetId, zone);
                        string text = zone + ":" + (board == null ? "none" : board.LaneList.Count + " " + board.LaneList[0].GetType().Name);
                        if (!boards.Contains(text)) boards.Add(text);
                    }
                for (int lane = 0; lane < 2; lane++) while (f.LaneCount(me, lane) < 4) f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, lane);
                ICardLane supports = s.CardCatalog.FindGameZone(s.Players[me].NetId, GameZoneName.SupportBoard).LaneList[0];
                for (int i = 0; i < 30 && !supports.IsLaneFull(); i++) f.Create(Elixir, me, GameZoneName.SupportBoard);
                List<GameZoneName> zones = new List<GameZoneName>();
                foreach (CardSet set in config.CardCollection)
                    foreach (Card card in set.Cards)
                        if (card != null && card.HasSubtype(CardSubtype.Spell) && !zones.Contains(GameManager.Instance.LookUpCardDefinition(card).ZoneLookupBoard))
                            zones.Add(GameManager.Instance.LookUpCardDefinition(card).ZoneLookupBoard);
                foreach (GameZoneName zone in zones)
                    Require(s.CardCatalog.GatherFilledBoardLanesMask(s.Players[me].NetId, zone).Value == 0, "An action's board (" + zone + ") can be full.");
                Require(s.CardCatalog.GatherFilledBoardLanesMask(s.Players[me].NetId, GameZoneName.CreatureBoard).Value == 3
                    && s.CardCatalog.GatherFilledBoardLanesMask(s.Players[me].NetId, GameZoneName.SupportBoard).Value != 0, "Setup: the lanes or supports aren't full.");
                ServerCard spell = f.Create(Sacrament, me, GameZoneName.Hand), crab = null;
                f.Mana(me, 12); f.Refresh(me);
                f.Play(spell, null, me);
                crab = ZoneOf(s, me, GameZoneName.CreatureBoard)[0];
                f.Betray(spell, crab, me);
                CardCommandList list = List(s);
                CardCommandState replay = null;
                foreach (CardCommandState c in list.ValidCommands) if (c.CardNetUid == spell.NetUid.Id && (c.ValidCardCommandMask & (int)CardCommand.BetrayPlay) != 0) replay = c;
                string row = "boards for actions: " + string.Join(", ", boards.ToArray()) + "; second play: " + (replay == null ? "not offered" : "mask " + replay.ValidCardCommandMask
                    + ", lanes " + replay.ValidBoardLanes + ", full " + replay.FullBoardLanes) + ", listed " + list.FullLaneCardUids.Count;
                tsv.Append("betray second play, lanes (before the sacrifice) and supports full\t").Append(row).Append('\n');
                File.WriteAllText(path, tsv.ToString());
                Require(replay != null && replay.FullBoardLanes == 0, row);
            }
        }

        // The window has closed: the right player's turn goes on, every history event is closed for both players, and the next
        // turns work.
        private static void After(Window w)
        {
            Simulation s = w.S;
            Require(Active(s) == w.Turn && s._turnStateStack.Count == 1, "The turn changed.");
            Require(ZoneOf(s, w.Who, GameZoneName.Prophecy).Count == 0, "A card is still in the window.");
            Closed(w, "after the window");
            w.F.EndTurn();
            Require(Active(s) == 1 - w.Turn, "The next turn didn't start.");
            w.F.EndTurn();
            Require(Active(s) == w.Turn, "The turn after that didn't start.");
            Closed(w, "two turns later");
        }

        private static void Closed(Window w, string when)
        {
            Simulation s = w.S;
            Require((int)open.GetValue(s.HistoryLog) == 0, open.GetValue(s.HistoryLog) + " history events are open " + when);
            for (int seat = 0; seat < 2; seat++)
            {
                int depth = 0, offered = 0;
                foreach (HistoryItem item in s.HistoryLog.GenerateFullReplayForPlayer(s.PlayerServiceClients[seat], HistoryLog.FullGameStateSendRule.Exclude).Queue)
                {
                    if (HistoryUtilities.IsHeader(item.Type)) depth++;
                    if (HistoryUtilities.IsFooter(item.Type)) depth--;
                    if (item.Type == HistoryType.ActionMoveCards && item.UseProphecyBanner)
                        foreach (HistoryCard card in item.AffectedCardsArray) if (card.CardNetUid == w.Card.NetUid.Id) offered++;
                }
                Require(depth == 0 && offered == 1, "Player " + seat + "'s replay " + when + ": depth " + depth + ", offered " + offered);
            }
        }

        private static void Send(Window w, Decision decision)
        {
            w.S.PlayerServiceClients[w.Who]._decisionMessages.Enqueue(decision);
            w.F.Until(delegate { return w.S.PlayerServiceClients[w.Who]._decisionMessages.Count == 0 && OriginalTargetedSummonTests.Ready(w.S); });
        }

        private static bool Valid(Window w, Decision d, ServerCard card)
        {
            ServerCard discard = d.DiscardCardNetUids.Count == 0 ? null : w.S.CardCatalog.FindDynamicCard(new CardNetUid(d.DiscardCardNetUids[0]));
            return CommandRestoration.ValidateDecision(d, w.List, w.S.CardCatalog, w.S.Players[w.Who])
                && PlayCardHandler.PlayCardIsValid(w.S, w.S.Players[w.Who], card, null, null, discard, d);
        }

        private static Decision New(CardCommandList list, ServerCard card, CcgRpc.DecisionType type)
        {
            return new Decision { Type = type, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id,
                TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
        }

        private static PlayerActions.DrawAndPlayCard Action(int id)
        {
            foreach (TriggeredEffect te in GameManager.Instance.GetCard(id).TriggeredEffects)
                foreach (Effect e in te.EffectGroup.Effects)
                    foreach (PlayerEffectAction pa in e.PlayerActions)
                    {
                        PlayerActions.DrawAndPlayCard x = pa.Action as PlayerActions.DrawAndPlayCard;
                        if (x != null) return x;
                    }
            throw new InvalidOperationException("Setup: card " + id + " has no DrawAndPlayCard.");
        }

        private static ServerCard OnTop(Window w, int id)
        {
            ServerCard result = null;
            w.F.Event(delegate { result = ServerCardCatalog.CreateCard(DecisionRestoration.State(w.S, w.S._turnStateStack.Peek()), id, false, GameZoneName.Deck, 0,
                CardInsertionType.Top, w.S.Players[w.Who].NetId, null, null); });
            Require(result != null && Zone(w, GameZoneName.Deck)[0] == result, "Setup: the card isn't on top of the deck.");
            return result;
        }

        private static List<ServerCard> Lane(Window w, int lane)
        {
            List<ServerCard> cards = new List<ServerCard>();
            ICardLane places = w.S.CardCatalog.FindGameZone(w.S.Players[w.Who].NetId, GameZoneName.CreatureBoard).LaneList[lane];
            for (int i = 0; i < places.FindCardCount(); i++) cards.Add(w.S.CardCatalog.FindDynamicCard(places.GetCard(i)));
            return cards;
        }

        private static List<ServerCard> Zone(Window w, GameZoneName zone) { return ZoneOf(w.S, w.Who, zone); }
        private static List<ServerCard> ZoneOf(Simulation s, int player, GameZoneName zone)
        { return new List<ServerCard>(s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, s.Players[player].NetId, zone)); }
        private static int Count(Simulation s, int player, int card, GameZoneName zone)
        { return ZoneOf(s, player, zone).FindAll(delegate(ServerCard x) { return x.CardId == card; }).Count; }
        private static string Names(List<ServerCard> cards)
        { return "[" + string.Join(", ", cards.ConvertAll(delegate(ServerCard c) { return c.GetCardName() + " " + c.NetUid.Id; }).ToArray()) + "]"; }
        private static bool Same(List<ServerCard> a, List<ServerCard> b)
        { return a.Count == b.Count && a.TrueForAll(delegate(ServerCard x) { return b.Contains(x); }); }
        private static bool InOrder(List<ServerCard> a, List<ServerCard> b)
        {
            bool same = a.Count == b.Count;
            for (int i = 0; same && i < a.Count; i++) same = a[i] == b[i];
            return same;
        }
        private static readonly System.Reflection.FieldInfo open = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_openHeaderCount");
        private static int Active(Simulation s) { return s._turnStateStack.Peek().ActivePlayerIndex; }
        private static CardCommandList List(Simulation s) { return s._turnStateStack.Peek().CurrentCommandItem.CommandList; }
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
