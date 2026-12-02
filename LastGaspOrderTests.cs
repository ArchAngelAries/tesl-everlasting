using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // ENG-41: a full-lane play replaces a creature whose Last Gasp summons into that lane. The played creature has to arrive.
    public static class LastGaspOrderTests
    {
        private const int Mudcrab = 620729069, Sacrament = -987206472;

        public static void Run(GameConfiguration config, string directory, Action<string, Action> test)
        {
            test("last-gasp-order-census", delegate { Census(config, Path.Combine(directory, "last-gasp-order.tsv")); });
            foreach (int l in new int[] { 0, 1 })
            {
                int lane = l;
                test("last-gasp-betray-sacrifice-from-a-full-lane-" + lane, delegate { BetrayFullLane(config, lane); });
                test("last-gasp-replacement-waiting-triggers-lane-" + lane, delegate { WaitingTriggers(config, lane); });
                test("last-gasp-replacement-both-lanes-full-" + lane, delegate { BothLanesFull(config, lane); });
            }
            // every released creature whose Last Gasp creates a card, replaced by a real play in each full lane
            foreach (Card card in Summoners(config))
                foreach (int l in new int[] { 0, 1 })
                {
                    int id = card.ResourceId.Id, lane = l; string name = card.Name;
                    test("last-gasp-full-lane-replacement-" + name.Replace(' ', '-').ToLowerInvariant() + "-" + id + "-lane-" + lane, delegate { Replace(config, id, name, lane); });
                }
        }

        private const int Draugr = -481674007, EagerTorturer = -987666800, Captain = 1322155544;

        // Betray sacrifices the Draugr from a full lane: its place is free, so the Skeleton stays in that lane and the replay follows.
        private static void BetrayFullLane(GameConfiguration config, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard draugr = f.CreateIn(Draugr, me, GameZoneName.CreatureBoard, lane);
                for (int n = 0; n < 3; n++) f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, lane);
                ServerCard spell = f.Create(Sacrament, me, GameZoneName.Hand);
                for (int n = 0; n < 32; n++) LifecycleRestoration.FixedUpdate(s);
                f.Mana(me, 12); f.Refresh(me);
                f.Play(spell, null, me);
                f.Betray(spell, draugr, me);
                for (int n = 0; n < 200; n++) LifecycleRestoration.FixedUpdate(s);
                string state = "Draugr in " + draugr.CurrentGameZoneName + ", lanes " + Count(s, me, lane) + "/" + Count(s, me, 1 - lane) + ", ready " + OriginalTargetedSummonTests.Ready(s);
                UnityEngine.Debug.Log("OFFLINE LAST GASP ORDER: betray: " + state);
                Require(draugr.CurrentGameZoneName != GameZoneName.CreatureBoard && Count(s, me, lane) == 4 && Count(s, me, 1 - lane) == 0, state);
            }
        }

        // The played creature has a Summon of its own, and another creature reacts to the sacrifice: each happens once.
        private static void WaitingTriggers(GameConfiguration config, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard torturer = f.CreateIn(EagerTorturer, me, GameZoneName.CreatureBoard, 1 - lane);
                ServerCard replaced = f.CreateIn(Draugr, me, GameZoneName.CreatureBoard, lane);
                for (int n = 0; n < 3; n++) f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, lane);
                ServerCard played = f.Create(Captain, me, GameZoneName.Hand);
                for (int n = 0; n < 32; n++) LifecycleRestoration.FixedUpdate(s);
                f.Mana(me, 12); f.Refresh(me);
                int before = torturer.QueryAttribute(AttributeType.Attack).Value;
                Play(f, me, played, replaced, lane);
                int skeleton = OriginalBoardTokenRules.TokenId(config, Draugr), herald = OriginalBoardTokenRules.TokenId(config, Captain);
                string state = "Captain in " + played.CurrentGameZoneName + " lane " + played.CurrentLaneIndex + ", Torturer " + before + " -> " + torturer.QueryAttribute(AttributeType.Attack).Value
                    + ", Skeletons " + Tokens(s, me, skeleton, lane) + "/" + Tokens(s, me, skeleton, 1 - lane) + ", Heralds " + Tokens(s, me, herald, lane) + "/" + Tokens(s, me, herald, 1 - lane)
                    + ", lanes " + Count(s, me, lane) + "/" + Count(s, me, 1 - lane);
                UnityEngine.Debug.Log("OFFLINE LAST GASP ORDER: waiting triggers: " + state);
                // Our Herald rule has no other lane, so the Captain's full lane leaves it no room.
                Require(played.CurrentGameZoneName == GameZoneName.CreatureBoard && played.CurrentLaneIndex == lane && torturer.QueryAttribute(AttributeType.Attack).Value == before + 2
                    && Tokens(s, me, skeleton, 1 - lane) == 1 && Tokens(s, me, skeleton, lane) == 0 && Count(s, me, lane) == 4 && OriginalTargetedSummonTests.Ready(s), state);
            }
        }

        // Both lanes full: no room for the Skeleton anywhere, and the played creature still arrives.
        private static void BothLanesFull(GameConfiguration config, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard replaced = f.CreateIn(Draugr, me, GameZoneName.CreatureBoard, lane);
                for (int n = 0; n < 3; n++) f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, lane);
                for (int n = 0; n < 4; n++) f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 1 - lane);
                ServerCard played = f.Create(Mudcrab, me, GameZoneName.Hand);
                for (int n = 0; n < 32; n++) LifecycleRestoration.FixedUpdate(s);
                f.Mana(me, 12); f.Refresh(me);
                Play(f, me, played, replaced, lane);
                Require(played.CurrentGameZoneName == GameZoneName.CreatureBoard && played.CurrentLaneIndex == lane && Count(s, me, lane) == 4 && Count(s, me, 1 - lane) == 4
                    && OriginalTargetedSummonTests.Ready(s), "Played in " + played.CurrentGameZoneName + ", lanes " + Count(s, me, lane) + "/" + Count(s, me, 1 - lane));
            }
        }

        private static void Play(OriginalTargetedSummonTests.LifecycleFixture f, int me, ServerCard played, ServerCard replaced, int lane)
        {
            Simulation s = f.Sim;
            CcgRpc.CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
            CcgRpc.Decision d = new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = played.NetUid.Id, LaneIndex = lane };
            d.DiscardCardNetUids.Add(replaced.NetUid.Id);
            Require(CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[me]), "Fixture: the replacement is not a valid play.");
            s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
            for (int n = 0; n < 200; n++) LifecycleRestoration.FixedUpdate(s);
        }

        private static int Tokens(Simulation s, int player, int id, int lane)
        { return s.CardCatalog.GatherDynamicCardList().FindAll(delegate(ServerCard c) { return c.CardId == id && c.OwnerNetId == s.Players[player].NetId && c.CurrentGameZoneName == GameZoneName.CreatureBoard && c.CurrentLaneIndex == lane; }).Count; }

        private static List<Card> Summoners(GameConfiguration config)
        {
            List<Card> cards = new List<Card>();
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                {
                    if (card == null || !card.Production || !card.HasSubtype(CardSubtype.Creature) || cards.Contains(card)) continue;
                    foreach (TriggeredEffect t in card.TriggeredEffects)
                        if (t.TriggerType == EffectTriggerType.LastGaspTrigger && Creates(t)) { cards.Add(card); break; }
                }
            return cards;
        }

        private static bool Creates(TriggeredEffect t)
        {
            bool creates = false;
            foreach (Effect e in t.EffectGroup.Effects)
            {   // a random trap (Trip Wire, Pressure Plate) may kill the played creature after it arrived
                foreach (CardEffectAction a in e.CardActions) if (a.Action is CardActions.Damage || a.Action is CardActions.Destroy) return false;
                foreach (PlayerEffectAction a in e.PlayerActions)
                {
                    PlayerActions.CreateToken c = a.Action as PlayerActions.CreateToken;
                    if (c != null && c.CreateInZoneType == GameZoneType.Board) creates = true;
                }
            }
            return creates;
        }

        private static void Replace(GameConfiguration config, int id, string name, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard replaced = f.CreateIn(id, me, GameZoneName.CreatureBoard, lane);
                for (int n = 0; n < 3; n++) f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, lane);
                ServerCard played = f.Create(Mudcrab, me, GameZoneName.Hand);
                for (int n = 0; n < 32; n++) LifecycleRestoration.FixedUpdate(s);
                f.Mana(me, 12); f.Refresh(me);
                int cost = played.QueryAttribute(AttributeType.ManaCost).Value, mana = s.Players[me].QueryAttribute(AttributeType.Mana).Value;
                CcgRpc.CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                CcgRpc.Decision d = new CcgRpc.Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = played.NetUid.Id, LaneIndex = lane };
                d.DiscardCardNetUids.Add(replaced.NetUid.Id);
                Require(CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[me]), "Fixture: the replacement is not a valid play.");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
                for (int n = 0; n < 200; n++) LifecycleRestoration.FixedUpdate(s);
                int paid = mana - s.Players[me].QueryAttribute(AttributeType.Mana).Value;
                int here = Count(s, me, lane), there = Count(s, me, 1 - lane);
                string state = name + ": " + played.CurrentGameZoneName + " lane " + played.CurrentLaneIndex + ", paid " + paid + " of " + cost + ", lanes " + here + "/" + there
                    + ", sequence " + (s._turnStateStack.Peek().CurrentSequence == null ? "none" : s._turnStateStack.Peek().CurrentSequence.Type.ToString());
                UnityEngine.Debug.Log("OFFLINE LAST GASP ORDER: " + state);
                Require(played.CurrentGameZoneName == GameZoneName.CreatureBoard && played.CurrentLaneIndex == lane, "The played creature did not arrive. " + state);
                Require(paid == cost && here <= 4 && there <= 4, "Wrong magicka or lane size. " + state);
                // the original token goes to the other lane when its own is full (UseOtherLaneIfFull)
                if (OriginalBoardTokenRules.IsOriginalId(id)) Require(there == 1, "The token is not in the other lane. " + state);
                Require(OriginalTargetedSummonTests.Ready(s), "The match is not waiting for the player. " + state);
            }
        }

        private static int Count(Simulation s, int player, int lane)
        { return s.CardCatalog.GatherDynamicCardList().FindAll(delegate(ServerCard c) { return c.OwnerNetId == s.Players[player].NetId && c.CurrentGameZoneName == GameZoneName.CreatureBoard && c.CurrentLaneIndex == lane; }).Count; }

        private static void Census(GameConfiguration config, string path)
        {
            StringBuilder rows = new StringBuilder("id\tname\tproduction\tours\toriginal\tsame\n"); int found = 0;
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                {
                    if (card == null) continue;
                    string ours = Orders(card.TriggeredEffects); if (ours.Length == 0) continue;
                    Card src = OriginalGraphRules.Original(card.ResourceId.Id);
                    string theirs = src == null ? "(no original rule)" : Orders(src.TriggeredEffects); found++;
                    rows.Append(card.ResourceId.Id).Append('\t').Append(card.Name).Append('\t').Append(card.Production).Append('\t').Append(ours).Append('\t').Append(theirs).Append('\t').Append(ours == theirs).Append('\n');
                }
            File.WriteAllText(path, rows.ToString());
            Require(found > 50, "The census found only " + found + " Last Gasp cards.");
        }

        private static string Orders(List<TriggeredEffect> effects)
        {
            List<string> orders = new List<string>();
            if (effects != null) foreach (TriggeredEffect t in effects) if (t.TriggerType == EffectTriggerType.LastGaspTrigger) orders.Add(t.SortOrder.ToString());
            orders.Sort(StringComparer.Ordinal);
            return string.Join(", ", orders.ToArray());
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
