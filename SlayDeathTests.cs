using System;
using System.Collections.Generic;
using System.Text;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-28 (Nexus, 1.0.6): a slain creature must leave the board before the Slay it caused resolves. Reborn's order (capture
    // 20261105-131721, record 76): damage, the death, its move off the board, then the Slay trigger. In Mulaamnir's chain ("Summon
    // and Slay: Battle an enemy creature") a dead creature left on the board could be chosen again; battling it does nothing.
    public static class SlayDeathTests
    {
        private const int Mudcrab = 620729069, Mulaamnir = -515578648, MulaamnirAlternate = 1753470555, Initiate = 75396029;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("slay-death-mulaamnir-slay-is-reentrant", delegate {
                foreach (int id in new int[] { Mulaamnir, MulaamnirAlternate })
                    Require(config.FindCardById(id).TriggeredEffects.Exists(delegate(TriggeredEffect t) { return t.TriggerType == EffectTriggerType.Slay && t.AllowReentrancy; }),
                        "Mulaamnir " + id + " lost AllowReentrancy on its Slay.");
            });
            foreach (int id in new int[] { Mulaamnir, MulaamnirAlternate })
            {
                int card = id;
                test("slay-death-mulaamnir-chain-removes-each-victim-first-" + card, delegate { Chain(config, card); });
            }
            test("slay-death-initiate-of-hircine-attacks-again", delegate { Again(config); });
            // ENG-28 fix A (eng, 2026-12-06): Jiub "Slay: Change into Saint Jiub". When Jiub dies in the fight he slays in, his
            // Slay runs after he has left the board, so he stays dead. On main the Slay ran first: the dead Jiub changed into a
            // full-health 5/5 Saint Jiub and stayed in play. No original footage either way; this records fix A's behaviour.
            test("slay-death-jiub-dying-while-slaying-stays-dead", delegate { Jiub(config); });
            // Head's question on fix A: an ordinary Slay whose original graph allows a dead slayer (Self on the board, in the
            // discard pile or dying) still fires when slayer and victim kill each other. Morag Tong Nightblade "Slay: Draw a card",
            // Cicero the Betrayer "Slay: Draw two cards".
            foreach (int[] row in new int[][] { new int[] { Nightblade, 1 }, new int[] { Cicero, 2 } })
            {
                int card = row[0], draws = row[1];
                test("slay-death-even-trade-draw-slay-still-fires-" + card, delegate { EvenTradeDraw(config, card, draws); });
            }
        }

        // Mulaamnir played from the hand; every target prompt is answered by the test, so each link of the chain can be checked.
        private static void Chain(GameConfiguration config, int id)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                f.AutoAnswerTargets = false;
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                List<ServerCard> enemies = new List<ServerCard>();
                foreach (int lane in new int[] { 0, 0, 1 }) enemies.Add(f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, lane));
                f.Mana(me, 30);
                ServerCard dragon = f.Create(id, me, GameZoneName.Hand);
                f.Refresh(me);
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = dragon.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 };
                Require(CommandRestoration.ValidateDecision(play, list, s.CardCatalog, s.Players[me]), "Mulaamnir's play is not valid.");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
                StringBuilder seen = new StringBuilder();
                CardCommandList last = list;
                for (int link = 0; link < enemies.Count; link++)
                {
                    CardCommandList previous = last;
                    f.Until(delegate {
                        CardCommandList now = Prompt(s);
                        return now != null && now.ListUid != previous.ListUid
                            || OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid;
                    });
                    CardCommandList prompt = Prompt(s);
                    Require(prompt != null, "The chain stopped after " + link + " battles." + seen);
                    last = prompt;
                    List<int> targets = new List<int>(prompt.ValidCommands[0].PlayTargets);
                    seen.Append(" [prompt ").Append(link + 1).Append(':');
                    for (int i = 0; i < enemies.Count; i++)
                        seen.Append(' ').Append(i).Append('=').Append(enemies[i].CurrentGameZoneName).Append("/health ").Append(enemies[i].CurrentHealth)
                            .Append(targets.Contains(enemies[i].NetUid.Id) ? "/offered" : "");
                    seen.Append(']');
                    for (int i = 0; i < enemies.Count; i++)
                    {
                        Require(i >= link || enemies[i].CurrentGameZoneName != GameZoneName.CreatureBoard, "Slain creature " + i + " is still on the board." + seen);
                        Require(targets.Contains(enemies[i].NetUid.Id) == (i >= link), "Wrong targets." + seen);
                    }
                    Decision pick = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = prompt.ListUid, ActorCardNetUid = prompt.ValidCommands[0].CardNetUid,
                        TargetCardNetUid = enemies[link].NetUid.Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                    s.PlayerServiceClients[s._turnStateStack.Peek().ActivePlayerIndex]._decisionMessages.Enqueue(pick);
                }
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                int slain = s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == Mudcrab; }, s.Players[1 - me].NetId, GameZoneName.Cemetery).Count;
                Require(slain == enemies.Count, "The discard pile holds " + slain + " slain creatures, expected " + enemies.Count + "." + seen);
                Require(dragon.CurrentGameZoneName == GameZoneName.CreatureBoard && f.BoardCount(1 - me) == 0, "The board after the chain is wrong." + seen);
            }
        }

        private static CardCommandList Prompt(Simulation s)
        {
            if (s._turnStateStack.Count < 2) return null;
            TurnState top = s._turnStateStack.Peek();
            if (top.CurrentCommandItem == null || top.CurrentSequence != null) return null;
            CardCommandList l = top.CurrentCommandItem.CommandList;
            return l.ValidCommands.Count == 1 && (l.ValidCommands[0].ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0 ? l : null;
        }

        // "Slay: May attack again this turn." Two real attacks, two kills, and a third attack available.
        private static void Again(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard initiate = f.CreateIn(Initiate, me, GameZoneName.CreatureBoard, 0);
                f.EndTurn(); f.EndTurn();
                List<ServerCard> crabs = new List<ServerCard>();
                for (int i = 0; i < 3; i++) crabs.Add(f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, 0));
                f.Refresh(me);
                for (int i = 0; i < 2; i++)
                {
                    f.Attack(initiate, crabs[i], me);
                    Require(crabs[i].CurrentGameZoneName != GameZoneName.CreatureBoard, "Victim " + i + " was not slain.");
                    Require(initiate.CanCardAttack(false), "Initiate of Hircine cannot attack again after Slay " + (i + 1) + ".");
                }
            }
        }

        private const int JiubId = 564003897, SaintJiub = -2054134287;
        private static void Jiub(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                ServerCard jiub = f.Create(JiubId, me, GameZoneName.CreatureBoard);
                ServerCard victim = f.Create(Mudcrab, enemy, GameZoneName.CreatureBoard);
                f.Event(delegate { jiub.SetAttribute(AttributeType.Attack, 5); victim.SetAttribute(AttributeType.Attack, 20); });
                f.EndTurn(); f.EndTurn();
                f.Attack(jiub, victim, me);
                int saints = 0;
                foreach (PlayerState p in f.Sim.Players)
                    saints += f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == SaintJiub; }, p.NetId, GameZoneName.CreatureBoard).Count;
                Require(victim.CurrentGameZoneName != GameZoneName.CreatureBoard, "Setup: the Mudcrab survived (" + victim.CurrentGameZoneName + ").");
                Require(saints == 0 && f.BoardCount(me) == 0, "A Jiub that died slaying is in play: Saint Jiubs on the board " + saints + ", my creatures " + f.BoardCount(me));
            }
        }

        private const int Nightblade = -1520977423, Cicero = 785327970;
        private static void EvenTradeDraw(GameConfiguration config, int id, int draws)
        {
            Require(RuleImporter.IsSupported(id), "Card " + id + " is not loaded.");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                ServerCard slayer = f.Create(id, me, GameZoneName.CreatureBoard);
                ServerCard victim = f.Create(Mudcrab, enemy, GameZoneName.CreatureBoard);
                for (int i = 0; i < 5; i++) f.Create(Mudcrab, me, GameZoneName.Deck);
                f.Event(delegate { victim.SetAttribute(AttributeType.Attack, 20); });
                f.EndTurn(); f.EndTurn();
                int hand = Count(f, me, GameZoneName.Hand), deck = Count(f, me, GameZoneName.Deck);
                f.Attack(slayer, victim, me);
                int handAfter = Count(f, me, GameZoneName.Hand), deckAfter = Count(f, me, GameZoneName.Deck);
                Require(victim.CurrentGameZoneName != GameZoneName.CreatureBoard && slayer.CurrentGameZoneName != GameZoneName.CreatureBoard,
                    "Setup: not an even trade (slayer " + slayer.CurrentGameZoneName + ", victim " + victim.CurrentGameZoneName + ").");
                Require(handAfter == hand + draws && deckAfter == deck - draws, GameManager.Instance.GetCard(id).Name + "'s Slay didn't draw " + draws + " in an even trade: hand "
                    + hand + " -> " + handAfter + ", deck " + deck + " -> " + deckAfter + ".");
            }
        }
        private static int Count(OriginalTargetedSummonTests.LifecycleFixture f, int who, GameZoneName zone)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, f.Sim.Players[who].NetId, zone).Count; }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
