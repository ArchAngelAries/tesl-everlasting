using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-41 with ENG-76 and ENG-66 (build 1): the five creatures whose Last Gasp summons a creature, replaced in a full lane by
    // an ordinary play and by a forced one (Altar of Spellmaking, Siege of Stros M'Kai), in each lane and for each player.
    // Each test requires the exact board: the played creature, every other creature, and one token with the right card,
    // stats and lane. Also: Reconstruction Engine killing a Draugr, and Betray's second play.
    public static class LastGaspTokenTests
    {
        private const int Altar = -1529000721, Siege = -1921374145, Mudcrab = 620729069, Leviathan = 1427457192, Sword = -1808851552,
            Spoils = 1638037568, Elixir = 539510398, Sacrament = -987206472, Draugr = -481674007;

        private sealed class Creature { public string Name; public int Id, Token, Attack, Health; }

        // the token and its stats from the original card data (data/original-rules)
        private static readonly Creature[] Five = {
            new Creature { Name = "draugr", Id = Draugr, Token = 214815022, Attack = 1, Health = 1 },
            new Creature { Name = "deshaan-avenger", Id = 543164871, Token = 2042637566, Attack = 3, Health = 3 },
            new Creature { Name = "sadras-agent", Id = 184208638, Token = 2044718784, Attack = 2, Health = 1 },
            new Creature { Name = "tazkad", Id = 2115746825, Token = 286214085, Attack = 4, Health = 4 },
            new Creature { Name = "inspiring-stormcloak", Id = 97694117, Token = -220910969, Attack = 2, Health = 2 },
        };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (Creature creature in Five)
                for (int l = 0; l < 2; l++)
                {
                    Creature c = creature; int lane = l;
                    for (int o = 0; o < 2; o++)
                    {
                        int owner = o;
                        string end = c.Name + "-lane-" + lane + "-player-" + owner;
                        test("last-gasp-token-ordinary-" + end, delegate { Ordinary(config, c, lane, owner); });
                        test("last-gasp-token-forced-altar-" + end, delegate { ForcedAltar(config, c, lane, owner); });
                    }
                    test("last-gasp-token-forced-siege-with-plays-waiting-" + c.Name + "-lane-" + lane, delegate { ForcedSiege(config, c, lane); });
                }
            for (int l = 0; l < 2; l++)
            {
                int lane = l;
                foreach (int[] fill in new int[][] { new int[] { 0, 0 }, new int[] { 3, 0 }, new int[] { 3, 4 } })
                {
                    int[] others = fill;
                    test("last-gasp-token-engine-kills-a-draugr-lane-" + lane + "-others-" + others[0] + "-" + others[1], delegate { EngineKillsDraugr(config, lane, others); });
                }
                foreach (Creature creature in Five)
                {
                    Creature c = creature;
                    test("last-gasp-token-betray-copy-required-" + c.Name + "-lane-" + lane, delegate { Betray(config, c, lane); });
                }
            }
        }

        // A full lane of the creature and three Mudcrabs, and the other lane empty. The played creature replaces it, so the
        // token has to go to the other lane (for Inspiring Stormcloak, its own-lane token has no place).
        private static void Ordinary(GameConfiguration config, Creature c, int lane, int owner)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils))
            {
                if (Active(f) != owner) f.EndTurn();
                List<ServerCard> crabs;
                ServerCard replaced = FullLane(f, c, lane, owner, out crabs);
                ServerCard played = f.Create(Leviathan, owner, GameZoneName.Hand);
                f.Mana(owner, 12); f.Refresh(owner);
                int magicka = Magicka(f, owner), cost = played.QueryAttribute(AttributeType.ManaCost).Value, grave = Discarded(f, owner, c.Id);
                CardCommandList list = List(f);
                Decision d = Replacing(list, played, lane, replaced);
                Require(CommandRestoration.ValidateDecision(d, list, f.Sim.CardCatalog, f.Sim.Players[owner]), "Setup: the replacement is refused.");
                f.Sim.PlayerServiceClients[owner]._decisionMessages.Enqueue(d);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim) && List(f).ListUid != list.ListUid; });
                CheckBoard(f, c, lane, owner, played, replaced, crabs, grave);
                Require(Magicka(f, owner) == magicka - cost, "Magicka " + magicka + " -> " + Magicka(f, owner) + ", cost " + cost);
                TwoTurns(f, c, lane, owner, played, crabs);
            }
        }

        private static void ForcedAltar(GameConfiguration config, Creature c, int lane, int owner)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils))
            {
                Simulation s = f.Sim;
                if (Active(f) != owner) f.EndTurn();
                f.Create(Altar, owner, GameZoneName.SupportBoard);
                ServerCard crab = f.Create(Mudcrab, owner, GameZoneName.Hand), sword = f.Create(Sword, owner, GameZoneName.Hand),
                    action = f.Create(Spoils, owner, GameZoneName.Hand), support = f.Create(Elixir, owner, GameZoneName.Hand);
                f.Mana(owner, 40); f.Refresh(owner);
                f.Play(crab, null, owner); f.PlayEquip(sword, crab, owner); f.Play(action, null, owner); f.Play(support, null, owner);
                f.Event(delegate { CardActions.Destroy.StaticExecuteSingleTarget(DecisionRestoration.State(s, s._turnStateStack.Peek()), crab, crab, -1, false); });
                for (int i = 0; i < 20; i++) LifecycleRestoration.FixedUpdate(s);
                Require(f.BoardCount(owner) == 0, "Setup: a creature is still on the board.");
                List<ServerCard> crabs;
                ServerCard replaced = FullLane(f, c, lane, owner, out crabs);
                ServerCard played = OnTop(f, Leviathan, owner);
                f.Refresh(owner);
                int grave = Discarded(f, owner, c.Id);
                s.PlayerServiceClients[owner]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.NoCommand, CommandUid = List(f).ListUid });
                AnswerForced(f, owner, played, lane, replaced);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s) && Active(f) != owner; });
                CheckBoard(f, c, lane, owner, played, replaced, crabs, grave);
                Require(played.QueryGameJournalCount(CardJournal.Played) == 1, "The forced creature wasn't played exactly once.");
                TwoTurns(f, c, lane, owner, played, crabs);
            }
        }

        // Siege's creature replaces it while its item, support and action plays are still waiting.
        private static void ForcedSiege(GameConfiguration config, Creature c, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Spoils))
            {
                Simulation s = f.Sim; int me = Active(f);
                s.Players[me].SetAttribute(AttributeType.SingletonDeck, 1);   // nothing in the game sets it yet (ENG-82)
                List<ServerCard> crabs;
                ServerCard replaced = FullLane(f, c, lane, me, out crabs);
                ServerCard played = OnTop(f, Leviathan, me), item = OnTop(f, Sword, me), support = OnTop(f, Elixir, me);
                ServerCard siege = f.Create(Siege, me, GameZoneName.Hand);
                f.Mana(me, 20); f.Refresh(me);
                int grave = Discarded(f, me, c.Id), spoils = f.DeckCount(me);
                CardCommandList list = List(f);
                Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = siege.NetUid.Id };
                Require(CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[me]), "Setup: Siege can't be played.");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
                AnswerForced(f, me, played, lane, replaced);
                // the later windows: equip a Mudcrab, play the support, play the action
                for (int tick = 0; tick < 1500 && !(OriginalTargetedSummonTests.Ready(s) && List(f).ListUid != list.ListUid); tick++)
                {
                    LifecycleRestoration.FixedUpdate(s);
                    TurnState top = s._turnStateStack.Peek();
                    if (top.Phase != TurnPhase.Interrupt || top.CurrentCommandItem == null || top.CurrentSequence != null || s.PlayerServiceClients[me]._decisionMessages.Count > 0) continue;
                    CardCommandState command = top.CurrentCommandItem.CommandList.ValidCommands[0];
                    Decision next = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = top.CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = command.CardNetUid };
                    if (command.EquipTargets.Count > 0) next.EquipCardNetUid = crabs[0].NetUid.Id;
                    s.PlayerServiceClients[me]._decisionMessages.Enqueue(next);
                }
                Require(OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Count == 1, "The match isn't waiting for the player after Siege.");
                CheckBoard(f, c, lane, me, played, replaced, crabs, grave);
                Require(item.CurrentGameZoneName == GameZoneName.ItemBoard && support.CurrentGameZoneName == GameZoneName.SupportBoard && siege.CurrentGameZoneName == GameZoneName.Cemetery
                    && Discarded(f, me, Spoils) == 1 && f.DeckCount(me) == spoils - 6, "A later play is missing: item in " + item.CurrentGameZoneName + ", support in " + support.CurrentGameZoneName
                    + ", Siege in " + siege.CurrentGameZoneName + ", Spoils of War played " + Discarded(f, me, Spoils) + ", deck " + spoils + " -> " + f.DeckCount(me));
                TwoTurns(f, c, lane, me, played, crabs);
            }
        }

        // ENG-66's patch 1 runs both groups at once: the Spider is placed while the dead Draugr still has its place. Then the
        // Draugr leaves, and its Skeleton takes that place.
        private static void EngineKillsDraugr(GameConfiguration config, int lane, int[] others)
        {
            const int engineId = MultiGroupActivateTests.Engine, spiderId = MultiGroupActivateTests.Spider, skeletonId = 214815022;
            Card card = config.FindCardById(engineId), original = OriginalGraphRules.Original(engineId);
            Require(card != null && original != null && original.ActivatedAbility.AbilityGroups.Count == 2, "The original two-group rule is missing.");
            OriginalGraphRules.Fields saved = OriginalGraphRules.Capture(card);
            OriginalGraphRules.ApplyAll(card, original);
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = Active(f);
                    ServerCard engine = f.Create(engineId, me, GameZoneName.SupportBoard), draugr = f.CreateIn(Draugr, me, GameZoneName.CreatureBoard, lane);
                    List<ServerCard> rest = new List<ServerCard>();
                    for (int n = 0; n < others[0]; n++) rest.Add(f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, lane));
                    for (int n = 0; n < others[1]; n++) rest.Add(f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 1 - lane));
                    f.Refresh(me);
                    f.Activate(engine, draugr, me);
                    int spiderLane = others[0] == 0 ? lane : others[1] == 0 ? 1 - lane : -1;
                    string state = Describe(f, me);
                    Require(draugr.CurrentGameZoneType != GameZoneType.Board && Discarded(f, me, Draugr) == 1 && engine.TotalAbilityUse == 1, "Draugr or Engine: " + state);
                    foreach (ServerCard x in rest) Require(x.CurrentGameZoneName == GameZoneName.CreatureBoard, "A creature is gone: " + state);
                    Require(Count(f, me, skeletonId, lane) == 1 && Count(f, me, skeletonId, 1 - lane) == 0, "The Skeleton isn't in the Draugr's lane: " + state);
                    Require(Count(f, me, spiderId, lane) == (spiderLane == lane ? 1 : 0) && Count(f, me, spiderId, 1 - lane) == (spiderLane == 1 - lane ? 1 : 0), "The Spider's place is wrong: " + state);
                    Require(f.BoardCount(me) == rest.Count + 1 + (spiderLane < 0 ? 0 : 1) && OpenEvents(f) == 0, "The board or history is wrong: " + state);
                    f.EndTurn(); f.EndTurn();
                    Require(Active(f) == me, "The turns didn't go on.");
                }
            }
            finally { OriginalGraphRules.Put(card, saved); }
        }

        // Betray sacrifices the creature from a full lane. Blood Sacrament has to be played twice (2 damage and 2 health each
        // time), and the token takes the sacrificed creature's place. Then two full turns go by.
        private static void Betray(GameConfiguration config, Creature c, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                int me = Active(f), foe = 1 - me;
                List<ServerCard> crabs;
                ServerCard creature = FullLane(f, c, lane, me, out crabs);
                // hurt my avatar first, so that gaining health shows
                f.Event(delegate { PlayerActions.DamageAvatarOfPlayer.StaticExecute(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), null, f.Sim.Players[me], 4, -1); });
                for (int n = 0; n < 20; n++) LifecycleRestoration.FixedUpdate(f.Sim);
                ServerCard spell = f.Create(Sacrament, me, GameZoneName.Hand);
                f.Mana(me, 12); f.Refresh(me);
                int foeHealth = f.Avatar(foe).CurrentHealth, myHealth = f.Avatar(me).CurrentHealth, magicka = Magicka(f, me);
                f.Play(spell, null, me);
                int foeOnce = f.Avatar(foe).CurrentHealth, mineOnce = f.Avatar(me).CurrentHealth;
                Require(foeOnce == foeHealth - 2 && mineOnce == myHealth + 2, "First play: opponent " + foeHealth + " -> " + foeOnce + ", me " + myHealth + " -> " + mineOnce);
                f.Betray(spell, creature, me);
                // the second play waits in its own window
                for (int tick = 0; tick < 600 && !(OriginalTargetedSummonTests.Ready(f.Sim) && f.Avatar(foe).CurrentHealth < foeOnce); tick++)
                {
                    LifecycleRestoration.FixedUpdate(f.Sim);
                    CardCommandState copy = f.Sim._turnStateStack.Peek().CurrentCommandItem == null ? null
                        : OriginalTargetedSummonTests.Command(List(f), spell);
                    if (copy == null || (copy.ValidCardCommandMask & (int)CardCommand.BetrayPlay) == 0 || f.Sim.PlayerServiceClients[me]._decisionMessages.Count > 0) continue;
                    Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = List(f).ListUid, ActorCardNetUid = spell.NetUid.Id };
                    Require(CommandRestoration.ValidateDecision(play, List(f), f.Sim.CardCatalog, f.Sim.Players[me]), "The second play is refused.");
                    f.Sim.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
                }
                string state = "opponent " + foeHealth + " -> " + foeOnce + " -> " + f.Avatar(foe).CurrentHealth + ", me " + myHealth + " -> " + mineOnce + " -> " + f.Avatar(me).CurrentHealth
                    + ", plays " + spell.QueryGameJournalCount(CardJournal.Played) + ", " + spell.CurrentGameZoneName + ", " + Describe(f, me);
                Require(f.Avatar(foe).CurrentHealth == foeOnce - 2 && f.Avatar(me).CurrentHealth == mineOnce + 2 && spell.CurrentGameZoneName == GameZoneName.Cemetery
                    && Magicka(f, me) == magicka - 3 && OriginalTargetedSummonTests.Ready(f.Sim), "The second play: " + state);
                Require(creature.CurrentGameZoneName != GameZoneName.CreatureBoard && Discarded(f, me, c.Id) == 1, "The sacrificed creature: " + state);
                foreach (ServerCard crab in crabs) Require(crab.CurrentGameZoneName == GameZoneName.CreatureBoard && crab.CurrentLaneIndex == lane, "A Mudcrab is gone: " + state);
                // the place is free, so the token stays in that lane; Inspiring Stormcloak also makes one in the other lane
                bool both = c.Name == "inspiring-stormcloak";
                Require(Count(f, me, c.Token, lane) == 1 && Count(f, me, c.Token, 1 - lane) == (both ? 1 : 0) && f.BoardCount(me) == 4 + (both ? 1 : 0) && OpenEvents(f) == 0, "The token: " + state);
                f.EndTurn(); f.EndTurn();
                Require(Active(f) == me && OpenEvents(f) == 0, "Two turns didn't go by normally.");
            }
        }

        private static ServerCard FullLane(OriginalTargetedSummonTests.LifecycleFixture f, Creature c, int lane, int owner, out List<ServerCard> crabs)
        {
            ServerCard creature = f.CreateIn(c.Id, owner, GameZoneName.CreatureBoard, lane);
            crabs = new List<ServerCard>();
            for (int n = 0; n < 3; n++) crabs.Add(f.CreateIn(Mudcrab, owner, GameZoneName.CreatureBoard, lane));
            for (int n = 0; n < 32; n++) LifecycleRestoration.FixedUpdate(f.Sim);
            Require(f.LaneCount(owner, lane) == 4 && f.LaneCount(owner, 1 - lane) == 0 && Discarded(f, owner, c.Id) == 0, "Setup: " + Describe(f, owner));
            return creature;
        }

        // Waits for the forced window of this card, and plays it into the full lane in place of the given creature.
        private static void AnswerForced(OriginalTargetedSummonTests.LifecycleFixture f, int owner, ServerCard played, int lane, ServerCard replaced)
        {
            Simulation s = f.Sim;
            f.Until(delegate { TurnState t = s._turnStateStack.Peek(); return t.Phase == TurnPhase.Interrupt && t.CurrentSequence == null && t.CurrentCommandItem != null
                && OriginalTargetedSummonTests.Command(t.CurrentCommandItem.CommandList, played) != null; });
            CardCommandList list = List(f);
            CardCommandState offer = OriginalTargetedSummonTests.Command(list, played);
            Require((offer.ValidCardCommandMask & ((int)CardCommand.PlayToHand | (int)CardCommand.DeclineToPlay)) == 0 && list.MustSelectCommand, "The window isn't a forced one.");
            Decision d = Replacing(list, played, lane, replaced);
            Require(list.FullLaneCardUids.Contains(replaced.NetUid.Id) && CommandRestoration.ValidateDecision(d, list, s.CardCatalog, s.Players[owner]), "The forced replacement is refused.");
            s.PlayerServiceClients[owner]._decisionMessages.Enqueue(d);
            f.Until(delegate { return s.PlayerServiceClients[owner]._decisionMessages.Count == 0 && played.CurrentGameZoneName != GameZoneName.Prophecy; });
        }

        private static Decision Replacing(CardCommandList list, ServerCard played, int lane, ServerCard replaced)
        {
            Decision d = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = played.NetUid.Id, LaneIndex = lane };
            d.DiscardCardNetUids.Add(replaced.NetUid.Id);
            return d;
        }

        private static void CheckBoard(OriginalTargetedSummonTests.LifecycleFixture f, Creature c, int lane, int owner, ServerCard played, ServerCard replaced, List<ServerCard> crabs, int grave)
        {
            string state = Describe(f, owner);
            Require(played.OwnerNetId == f.Sim.Players[owner].NetId && played.CurrentGameZoneName == GameZoneName.CreatureBoard && played.CurrentLaneIndex == lane, "The played creature didn't arrive: " + state);
            // the replaced creature's own instance is retired, and one copy of it is in its owner's discard pile
            Require(replaced.CurrentGameZoneName != GameZoneName.CreatureBoard && Discarded(f, owner, c.Id) == grave + 1 && Discarded(f, 1 - owner, c.Id) == 0, "The replaced creature: " + state);
            foreach (ServerCard crab in crabs) Require(crab.CurrentGameZoneName == GameZoneName.CreatureBoard && crab.CurrentLaneIndex == lane, "A creature is gone or moved: " + state);
            Require(f.LaneCount(owner, lane) == 4 && f.LaneCount(owner, 1 - lane) == 1 && f.BoardCount(1 - owner) == 0, "The lanes are wrong: " + state);
            List<ServerCard> tokens = Tokens(f, owner, c.Token);
            Require(tokens.Count == 1, tokens.Count + " tokens: " + state);
            Require(tokens[0].CurrentLaneIndex == 1 - lane && tokens[0].QueryAttribute(AttributeType.Attack).Value == c.Attack && tokens[0].CurrentHealth == c.Health
                && tokens[0].OwnerNetId == f.Sim.Players[owner].NetId, "The token is wrong: " + state);
            ICardLane other = f.Sim.CardCatalog.FindGameZone(f.Sim.Players[owner].NetId, GameZoneName.CreatureBoard).LaneList[1 - lane];
            Require(other.FindCardIndex(tokens[0].InstanceId) == 0, "The token isn't in the other lane's first place.");
            Require(OpenEvents(f) == 0, OpenEvents(f) + " history events are open: " + state);
        }

        // Two ordinary turns go by, and the creatures are still there (nothing else acts on the board).
        private static void TwoTurns(OriginalTargetedSummonTests.LifecycleFixture f, Creature c, int lane, int owner, ServerCard played, List<ServerCard> crabs)
        {
            int turn = Active(f);
            f.EndTurn(); f.EndTurn();
            string state = Describe(f, owner);
            Require(Active(f) == turn && OpenEvents(f) == 0, "Two turns didn't go by normally: " + state);
            Require(played.CurrentGameZoneName == GameZoneName.CreatureBoard && played.CurrentLaneIndex == lane && Tokens(f, owner, c.Token).Count == 1
                && crabs.TrueForAll(delegate(ServerCard x) { return x.CurrentGameZoneName == GameZoneName.CreatureBoard; }), "A creature was lost within two turns: " + state);
        }

        private static List<ServerCard> Tokens(OriginalTargetedSummonTests.LifecycleFixture f, int owner, int id)
        { return Zone(f, owner, GameZoneName.CreatureBoard).FindAll(delegate(ServerCard x) { return x.CardId == id; }); }
        private static int Count(OriginalTargetedSummonTests.LifecycleFixture f, int owner, int id, int lane)
        { return Tokens(f, owner, id).FindAll(delegate(ServerCard x) { return x.CurrentLaneIndex == lane; }).Count; }
        private static int Discarded(OriginalTargetedSummonTests.LifecycleFixture f, int owner, int id)
        { return Zone(f, owner, GameZoneName.Cemetery).FindAll(delegate(ServerCard x) { return x.CardId == id; }).Count; }
        private static List<ServerCard> Zone(OriginalTargetedSummonTests.LifecycleFixture f, int owner, GameZoneName zone)
        { return new List<ServerCard>(f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, f.Sim.Players[owner].NetId, zone)); }
        private static string Describe(OriginalTargetedSummonTests.LifecycleFixture f, int owner)
        {
            List<string> cards = new List<string>();
            foreach (ServerCard x in Zone(f, owner, GameZoneName.CreatureBoard))
                cards.Add(x.GetCardName() + " " + x.QueryAttribute(AttributeType.Attack).Value + "/" + x.CurrentHealth + " lane " + x.CurrentLaneIndex);
            return "[" + string.Join(", ", cards.ToArray()) + "], open events " + OpenEvents(f) + ", ready " + OriginalTargetedSummonTests.Ready(f.Sim);
        }

        private static ServerCard OnTop(OriginalTargetedSummonTests.LifecycleFixture f, int id, int owner)
        {
            ServerCard result = null;
            f.Event(delegate { result = ServerCardCatalog.CreateCard(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), id, false, GameZoneName.Deck, 0,
                CardInsertionType.Top, f.Sim.Players[owner].NetId, null, null); });
            Require(result != null && Zone(f, owner, GameZoneName.Deck)[0] == result, "Setup: not on top of the deck: " + id);
            return result;
        }

        private static readonly System.Reflection.FieldInfo open = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_openHeaderCount");
        private static int OpenEvents(OriginalTargetedSummonTests.LifecycleFixture f) { return (int)open.GetValue(f.Sim.HistoryLog); }
        private static int Active(OriginalTargetedSummonTests.LifecycleFixture f) { return f.Sim._turnStateStack.Peek().ActivePlayerIndex; }
        private static int Magicka(OriginalTargetedSummonTests.LifecycleFixture f, int player) { return f.Sim.Players[player].QueryAttribute(AttributeType.Mana).Value; }
        private static CardCommandList List(OriginalTargetedSummonTests.LifecycleFixture f) { return f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList; }
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
