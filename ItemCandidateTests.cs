using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AGT-10 (Nexus bug 1188491, the AI holding cards): the strategic AI's move generation for items. Every production item that the
    // native command lets the AI equip (EquipTargets) or Mobilize (LaneTargets) must get candidates through GatherItemPlays (a wielder
    // each, EquipCardNetUid set), scored as the 14 stat-only originals are; no candidates when the native command offers none.
    public static class ItemCandidateTests
    {
        private const int Crab = 620729069;
        private const int Crescent = 529495682, Umbra = -1512604633, Greaves = -1975997249;
        private static readonly BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (int s in new int[] { 0, 1 })
            {
                int seat = s;
                test("agt10-item-candidates-census-with-a-wielder-seat" + seat, delegate { Census(config, seat, true); });
                test("agt10-item-candidates-census-empty-board-seat" + seat, delegate { Census(config, seat, false); });
                foreach (int id in new int[] { Crescent, Umbra, Greaves })
                {
                    int item = id;
                    test("agt10-item-chosen-and-equipped-" + Slug(item) + "-seat" + seat, delegate { Named(config, seat, item); });
                }
                test("agt10-item-mobilize-into-an-empty-lane-seat" + seat, delegate { Mobilize(config, seat); });
            }
        }

        private static string Slug(int id) { return GameManager.Instance.GetCard(id).Name.ToLowerInvariant().Replace("'", "").Replace(' ', '-'); }

        private static List<Card> ProductionItems(GameConfiguration config)
        {
            List<Card> items = new List<Card>();
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                    if (card != null && card.Production && card.HasSubtype(CardSubtype.Item) && !items.Exists(delegate(Card c) { return c.ResourceId.Id == card.ResourceId.Id; }))
                        items.Add(card);
            return items;
        }

        private static OriginalTargetedSummonTests.LifecycleFixture Seat(GameConfiguration config, int seat, int deck)
        {
            OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, deck);
            if (seat == 1) f.EndTurn();
            return f;
        }

        // withWielder: my Mudcrab in the left lane (made this turn, so it cannot attack), the right lane empty. Without: my board empty.
        private static void Census(GameConfiguration config, int seat, bool withWielder)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = Seat(config, seat, Crab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                if (withWielder) f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                List<Card> items = ProductionItems(config);
                List<ServerCard> hand = new List<ServerCard>();
                foreach (Card card in items) hand.Add(f.Create(card.ResourceId.Id, me, GameZoneName.Hand));
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
                StringBuilder table = new StringBuilder("AGT-10 ITEM CENSUS (seat " + seat + ", " + (withWielder ? "a wielder in the left lane, right lane empty" : "empty board")
                    + "): id\tname\tcost\tstats\tMobilize\tnative equip targets\tnative lane targets\tSafeCard\tcandidates\tbest score\n");
                List<string> wrong = new List<string>(), atOrBelowZero = new List<string>();
                int offered = 0; List<string> unsafeItems = new List<string>();
                foreach (ServerCard item in hand)
                {
                    Row r = Layers(f.Sim, item, me);
                    bool expected = r.Command && r.Safe && (r.OwnEquip > 0 || (r.Mobilize && r.Lanes > 0));
                    table.Append(item.CardId).Append('\t').Append(GameManager.Instance.GetCard(item.CardId).Name).Append('\t').Append(item.QueryAttribute(AttributeType.ManaCost).Value)
                        .Append("\t+").Append(item.QueryAttribute(AttributeType.Attack).Value).Append("/+").Append(item.QueryAttribute(AttributeType.MaxHealth).Value)
                        .Append('\t').Append(r.Mobilize).Append('\t').Append(r.Command ? r.OwnEquip.ToString() : "no command").Append('\t').Append(r.Lanes).Append('\t').Append(r.Safe)
                        .Append('\t').Append(r.Candidates).Append('\t').Append(r.Candidates > 0 ? r.Best.ToString("0.##") : "-").Append('\n');
                    string name = GameManager.Instance.GetCard(item.CardId).Name + " (" + item.CardId + ")";
                    if (expected != (r.Candidates > 0)) wrong.Add(name + ": native offers " + expected + ", candidates " + r.Candidates);
                    if (r.Command && !r.Safe && (r.OwnEquip > 0 || (r.Mobilize && r.Lanes > 0))) unsafeItems.Add(name);
                    if (r.Candidates > 0) { offered++; if (r.Best <= 0) atOrBelowZero.Add(name + " " + r.Best.ToString("0.##")); }
                }
                table.Append("items ").Append(hand.Count).Append(", with candidates ").Append(offered).Append(", best score at or below 0: ").Append(atOrBelowZero.Count)
                    .Append(atOrBelowZero.Count > 0 ? " (" + string.Join("; ", atOrBelowZero.ToArray()) + ")" : "").Append("; offered natively but refused by SafeCard: ").Append(unsafeItems.Count).Append(unsafeItems.Count > 0 ? " (" + string.Join("; ", unsafeItems.ToArray()) + ")" : "").Append('\n');
                UnityEngine.Debug.Log(table.ToString());
                Require(wrong.Count == 0, "Candidates differ from the native command for " + wrong.Count + " of " + hand.Count + " items: " + string.Join("; ", wrong.ToArray()));
            }
        }

        // Both decks are made of the reported item, so the hand holds only copies of it; my Mudcrab (made this turn) is the only
        // wielder: the AI chooses to equip a copy to it, and it is equipped.
        private static void Named(GameConfiguration config, int seat, int id)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = Seat(config, seat, id))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard crab = f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                ServerCard item = f.Create(id, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
                Row r = Layers(f.Sim, item, me);
                Decision chosen = StrategicDecisionRestoration.ChooseDecision(f.Sim, f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList);
                string state = GameManager.Instance.GetCard(id).Name + ", seat " + seat + ": candidates " + r.Candidates + ", best score " + r.Best.ToString("0.##")
                    + "; ChooseDecision " + chosen.Type + " actor " + chosen.ActorCardNetUid + " (the item " + id + ") equip " + chosen.EquipCardNetUid + " (Mudcrab " + crab.NetUid.Id + ")";
                ServerCard actor = chosen.ActorCardNetUid == 0 ? null : f.Sim.CardCatalog.FindDynamicCard(new CardNetUid(chosen.ActorCardNetUid));
                Require(chosen.Type == CcgRpc.DecisionType.Play && actor != null && actor.CardId == id && chosen.EquipCardNetUid == crab.NetUid.Id, "Not chosen: " + state);
                item = actor;
                f.AutoAnswerTargets = true;
                f.Sim.PlayerServiceClients[me]._decisionMessages.Enqueue(chosen);
                f.Until(delegate { f.AnswerTargetPrompt(); return OriginalTargetedSummonTests.Ready(f.Sim) && item.CurrentGameZoneName != GameZoneName.Hand; });
                bool equipped = OfflineItemTriggers.ItemsOf(f.Sim.CardCatalog, crab).Exists(delegate(ServerCard c) { return c.NetUid.Id == item.NetUid.Id; });
                state += "; after the play: item in " + item.CurrentGameZoneName + ", equipped to the Mudcrab " + equipped + ", magicka " + f.Sim.Players[me].QueryAttribute(AttributeType.Mana).Value;
                UnityEngine.Debug.Log("AGT-10 ITEM PLAYED: " + state);
                Require(equipped, "Not equipped: " + state);
            }
        }

        // An item with Mobilize, my board empty: the AI Mobilizes it into a lane, and a Recruit wields it there.
        private static void Mobilize(GameConfiguration config, int seat)
        {
            Card mobile = ProductionItems(config).Find(delegate(Card c) {
                return c.MobilizeRecruitId != null && c.MobilizeRecruitId.GetSpecificCardId() != UniqueResourceId.GetInvalid().Id; });
            Require(mobile != null, "Fixture: no production item with Mobilize.");
            using (OriginalTargetedSummonTests.LifecycleFixture f = Seat(config, seat, mobile.ResourceId.Id))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard item = f.Create(mobile.ResourceId.Id, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
                Row r = Layers(f.Sim, item, me);
                Decision chosen = StrategicDecisionRestoration.ChooseDecision(f.Sim, f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList);
                string state = mobile.Name + ", seat " + seat + ": native lane targets " + r.Lanes + ", candidates " + r.Candidates + ", best score " + r.Best.ToString("0.##")
                    + "; ChooseDecision " + chosen.Type + " lane target " + chosen.LaneTarget;
                ServerCard actor = chosen.ActorCardNetUid == 0 ? null : f.Sim.CardCatalog.FindDynamicCard(new CardNetUid(chosen.ActorCardNetUid));
                Require(chosen.Type == CcgRpc.DecisionType.Play && actor != null && actor.CardId == mobile.ResourceId.Id, "Not chosen: " + state);
                item = actor;
                f.AutoAnswerTargets = true;
                f.Sim.PlayerServiceClients[me]._decisionMessages.Enqueue(chosen);
                f.Until(delegate { f.AnswerTargetPrompt(); return OriginalTargetedSummonTests.Ready(f.Sim) && item.CurrentGameZoneName != GameZoneName.Hand; });
                List<ServerCard> board = f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, f.Sim.Players[me].NetId, GameZoneName.CreatureBoard);
                bool wields = board.Count == 1 && OfflineItemTriggers.ItemsOf(f.Sim.CardCatalog, board[0]).Exists(delegate(ServerCard c) { return c.NetUid.Id == item.NetUid.Id; });
                state += "; after the play: my board " + board.Count + (board.Count == 1 ? " (" + GameManager.Instance.GetCard(board[0].CardId).Name + " in lane " + board[0].CurrentLaneIndex + ")" : "") + ", wields the item " + wields;
                UnityEngine.Debug.Log("AGT-10 MOBILIZE: " + state);
                Require(wields, "Mobilize did not make a wielder: " + state);
            }
        }

        private sealed class Row { public bool Command, Safe, Mobilize; public int OwnEquip, Lanes, Candidates; public double Best = double.MinValue; }

        private static Row Layers(Simulation sim, ServerCard card, int seat)
        {
            Type t = typeof(StrategicDecisionRestoration);
            TurnState turn = sim._turnStateStack.Peek();
            CardCommandList list = turn.CurrentCommandItem.CommandList;
            PlayerState self = sim.Players[seat], enemy = sim.Players[1 - seat];
            Row r = new Row { Mobilize = card.QueryAttribute(AttributeType.Mobilize).Value > 0 };
            int playMask = (int)t.GetField("PlayMask", Hidden).GetValue(null);
            CardCommandState command = null;
            foreach (CardCommandState c in list.ValidCommands) if (c.CardNetUid == card.NetUid.Id && (c.ValidCardCommandMask & playMask) != 0) command = c;
            if (command == null) return r;
            r.Command = true;
            foreach (int uid in command.EquipTargets)
            {
                ServerCard w = sim.CardCatalog.FindDynamicCard(new CardNetUid(uid));
                if (w != null && w.OwnerNetId == self.NetId && w.CurrentGameZoneName == GameZoneName.CreatureBoard) r.OwnEquip++;
            }
            r.Lanes = command.LaneTargets.Count;
            r.Safe = (bool)t.GetMethod("SafeCard", Hidden).Invoke(null, new object[] { card, self });
            if (!r.Safe) return r;
            Type candidate = t.GetNestedType("Candidate", BindingFlags.NonPublic);
            IList candidates = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(candidate));
            t.GetMethod("GatherPlays", Hidden).Invoke(null, new object[] { candidates, sim, turn, list, command, card, self, enemy });
            r.Candidates = candidates.Count;
            foreach (object c in candidates) r.Best = Math.Max(r.Best, (double)candidate.GetField("Score").GetValue(c));
            return r;
        }

        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
