using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CcgRpc;
using SPTESL;
namespace OfflineEngine
{
    // ENG-66: an activated ability with several groups. Only one original card has one, Reconstruction Engine: -1/-1 to a
    // friendly creature, then a 1/1 Reconstructed Spider in that creature's lane (the other lane if it is full). With the
    // rule used in a player's install, building the move list threw, so no move was ever offered. These tests put the
    // original rule on the card while they run, so they are the same with and without compiled-card-specs.json.
    public static class MultiGroupActivateTests
    {
        internal const int Engine = 1693378422, Spider = -858028003, Leviathan = 1427457192, Mudcrab = 620729069, Elixir = 539510398;

        public static void Run(GameConfiguration config, string output, Action<string, Action> test)
        {
            test("multi-group-ability-is-offered-to-both-players-at-turn-start", delegate {
                Original(config, delegate {
                    for (int owner = 0; owner < 2; owner++)
                        using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                        {
                            Simulation s = f.Sim;
                            // it is the other player's turn while the cards are put down, so the list is built by the turn's start
                            if (Active(f) == owner) f.EndTurn();
                            ServerCard engine = f.Create(Engine, owner, GameZoneName.SupportBoard);
                            ServerCard mine = f.CreateIn(Leviathan, owner, GameZoneName.CreatureBoard, 1), theirs = f.CreateIn(Leviathan, 1 - owner, GameZoneName.CreatureBoard, 1);
                            f.EndTurn();
                            CardCommandState c = Offer(f, engine);
                            Require(Active(f) == owner && c != null && (c.ValidCardCommandMask & (int)CardCommand.ActiveAbility) != 0, "Player " + owner + " is not offered the ability.");
                            Require(c.ActiveAbilityTargets.Contains(mine.NetUid.Id) && !c.ActiveAbilityTargets.Contains(theirs.NetUid.Id)
                                && !c.ActiveAbilityTargets.Contains(f.Avatar(owner).NetUid.Id) && c.ActiveAbilityTargets.Count == 1, "Targets differ: " + c.ActiveAbilityTargets.Count);
                        }
                });
            });
            test("multi-group-ability-after-a-paid-play", delegate {
                Original(config, delegate {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        int me = Active(f);
                        ServerCard mine = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0), engine = f.Create(Engine, me, GameZoneName.Hand);
                        f.Mana(me, 12); f.Refresh(me);
                        f.Play(engine, null, me);
                        Require(Mana(f, me) == 12 - 3 && engine.CurrentGameZoneName == GameZoneName.SupportBoard, "Play: magicka " + Mana(f, me) + ", zone " + engine.CurrentGameZoneName);
                        CardCommandState c = Offer(f, engine);
                        Require(c != null && c.ActiveAbilityTargets.Contains(mine.NetUid.Id), "The ability is not offered after the play.");
                    }
                });
            });
            test("multi-group-ability-without-a-target-keeps-the-other-moves", delegate {
                Original(config, delegate {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        int me = Active(f);
                        ServerCard engine = f.Create(Engine, me, GameZoneName.SupportBoard), crab = f.Create(Mudcrab, me, GameZoneName.Hand);
                        f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 0);
                        f.Mana(me, 12); f.Refresh(me);
                        Require(Offer(f, engine) == null, "The ability is offered without a friendly creature.");
                        Require(Offer(f, crab) != null, "A playable card is not offered.");
                        f.EndTurn();   // ending the turn works too
                        Require(Active(f) == 1 - me, "The turn did not end.");
                    }
                });
            });
            test("multi-group-ability-runs-both-groups-once-in-order", delegate {
                Original(config, delegate {
                    for (int lane = 0; lane < 2; lane++)
                        using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                        {
                            Simulation s = f.Sim; int me = Active(f);
                            ServerCard engine = f.Create(Engine, me, GameZoneName.SupportBoard);
                            ServerCard target = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, lane), other = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 1 - lane);
                            f.Mana(me, 7); f.Refresh(me);
                            int from = Log(s).Count;
                            f.Activate(engine, target, me);
                            Require(Stats(target) == "7/7" && Stats(other) == "8/8", "Target " + Stats(target) + ", other creature " + Stats(other));
                            List<ServerCard> spiders = Spiders(f, me);
                            Require(spiders.Count == 1 && spiders[0].CurrentLaneIndex == lane && Stats(spiders[0]) == "1/1" && Spiders(f, 1 - me).Count == 0,
                                spiders.Count + " Spiders" + (spiders.Count == 0 ? "" : " in lane " + spiders[0].CurrentLaneIndex + ", " + Stats(spiders[0])) + "; the target was in lane " + lane);
                            Require(Mana(f, me) == 7 && engine.TotalAbilityUse == 1 && engine.CurrentGameZoneName == GameZoneName.SupportBoard,
                                "Magicka " + Mana(f, me) + ", uses " + engine.TotalAbilityUse + ", zone " + engine.CurrentGameZoneName);
                            Require(Offer(f, engine) == null, "It can be used twice in one turn.");
                            CheckHistory(s, from);
                            f.EndTurn(); f.EndTurn();
                            Require(Offer(f, engine) != null, "It is not offered on its owner's next turn.");
                        }
                });
            });
            test("multi-group-ability-last-use-full-lanes-and-removal", delegate {
                Original(config, delegate {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        int me = Active(f);
                        ServerCard engine = f.Create(Engine, me, GameZoneName.SupportBoard), target = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0);
                        f.Refresh(me);
                        for (int use = 1; use <= 5; use++)
                        {
                            f.Activate(engine, target, me);
                            int lane0 = f.LaneCount(me, 0), lane1 = f.LaneCount(me, 1);
                            // the target and three Spiders fill lane 0, so the fourth and fifth go to the other lane
                            Require(Stats(target) == (8 - use) + "/" + (8 - use) && lane0 == Math.Min(4, 1 + use) && lane1 == Math.Max(0, use - 3),
                                "Use " + use + ": target " + Stats(target) + ", lanes " + lane0 + "/" + lane1);
                            Require((engine.CurrentGameZoneName == GameZoneName.SupportBoard) == (use < 5), "Use " + use + ": the support is in " + engine.CurrentGameZoneName);
                            if (use < 5) { f.EndTurn(); f.EndTurn(); }
                        }
                        f.EndTurn(); f.EndTurn();
                    }
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        int me = Active(f);
                        ServerCard engine = f.Create(Engine, me, GameZoneName.SupportBoard), target = f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0);
                        for (int n = 0; n < 7; n++) f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, n < 3 ? 0 : 1);
                        f.Refresh(me); f.Activate(engine, target, me);
                        Require(Stats(target) == "7/7" && Spiders(f, me).Count == 0 && f.BoardCount(me) == 8 && engine.TotalAbilityUse == 1,
                            "Both lanes full: target " + Stats(target) + ", " + Spiders(f, me).Count + " Spiders, board " + f.BoardCount(me) + ", uses " + engine.TotalAbilityUse);
                        f.EndTurn();
                    }
                });
            });
            // The text and the surviving client code don't say when a killed target leaves, so only what is certain is
            // required here: one use, the target dies, at most one Spider, and the match goes on. Where the Spider goes is reported.
            test("multi-group-ability-when-the-first-group-kills-its-target", delegate {
                StringBuilder tsv = new StringBuilder("lane_of_target\tothers_in_lane\tothers_in_other_lane\tspiders\tspider_lane\n");
                try
                {
                    Original(config, delegate {
                        for (int lane = 0; lane < 2; lane++)
                            foreach (int[] others in new int[][] { new int[] { 0, 0 }, new int[] { 3, 0 }, new int[] { 3, 4 } })
                                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                                {
                                    int me = Active(f);
                                    ServerCard engine = f.Create(Engine, me, GameZoneName.SupportBoard), target = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, lane);
                                    for (int n = 0; n < others[0]; n++) f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, lane);
                                    for (int n = 0; n < others[1]; n++) f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 1 - lane);
                                    f.Refresh(me); f.Activate(engine, target, me);
                                    List<ServerCard> spiders = Spiders(f, me);
                                    tsv.Append(lane).Append('\t').Append(others[0]).Append('\t').Append(others[1]).Append('\t').Append(spiders.Count).Append('\t')
                                        .Append(spiders.Count == 0 ? "-" : spiders[0].CurrentLaneIndex == lane ? "same" : "other").Append('\n');
                                    Require(target.CurrentGameZoneType != GameZoneType.Board && f.CemeteryHas(me, Mudcrab), "The target did not die.");
                                    Require(engine.TotalAbilityUse == 1 && spiders.Count <= 1, "Uses " + engine.TotalAbilityUse + ", Spiders " + spiders.Count);
                                    Require(others[0] != 0 || (spiders.Count == 1 && spiders[0].CurrentLaneIndex == lane), "With room in the lane, the Spider is not there.");
                                    Require(OpenEvents(f.Sim) == 0, "A history event is still open.");
                                    f.EndTurn();
                                }
                    });
                }
                finally { File.WriteAllText(Path.Combine(output, "multi-group-killed-target.tsv"), tsv.ToString()); }
            });
            // The AI: every group counts, a group with its own choice window still isn't chosen, one group scores as before.
            test("multi-group-ability-the-ai-considers-every-group", delegate {
                string one = AiChoice(config, new AbilityGroup[] { Draw(2) }), two = AiChoice(config, new AbilityGroup[] { Draw(1), Draw(1) });
                Require(one == "Activate, drew 2", "One group: " + one);
                Require(two == "Activate, drew 2", "Two groups: " + two);
                string second = AiChoice(config, new AbilityGroup[] { new AbilityGroup { EffectGroup = Harmless() }, Draw(1) });
                Require(second == "Activate, drew 1", "Only the second group is worth something: " + second);
                AbilityGroup window = Draw(1); window.CustomUiType = CustomCardUiType.DrawOne;
                Require(AiChoice(config, new AbilityGroup[] { Draw(1), window }) == "NoCommand", "A group with a choice window was chosen.");
                Original(config, delegate {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        int me = Active(f);
                        f.Create(Engine, me, GameZoneName.SupportBoard); f.CreateIn(Leviathan, me, GameZoneName.CreatureBoard, 0);
                        f.Mana(me, 0); f.Refresh(me);
                        CardCommandList list = f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList;
                        Decision d = StrategicDecisionRestoration.ChooseDecision(f.Sim, list);
                        UnityEngine.Debug.Log("ENG-66: with Reconstruction Engine and a Leviathan, the AI chose " + d.Type);
                        Require(CommandRestoration.ValidateDecision(d, list, f.Sim.CardCatalog, f.Sim.Players[me]), "The AI chose an illegal move: " + d.Type);
                    }
                });
            });
        }

        // A support whose ability is these groups (no target); the AI's choice, and what it drew when that choice is played.
        private static string AiChoice(GameConfiguration config, AbilityGroup[] groups)
        {
            Card card = config.FindCardById(Elixir);
            OriginalGraphRules.Fields saved = OriginalGraphRules.Capture(card);
            try
            {
                ActivatedAbility ability = new ActivatedAbility { TargetingType = PlayTargetingType.NoTarget };
                ability.AbilityGroups.AddRange(groups);
                card.ActivatedAbility = ability;
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = Active(f);
                    ServerCard support = f.Create(Elixir, me, GameZoneName.SupportBoard);
                    f.Mana(me, 0); f.Refresh(me);
                    Decision d = StrategicDecisionRestoration.ChooseDecision(f.Sim, f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList);
                    if (d.Type != CcgRpc.DecisionType.Activate || d.ActorCardNetUid != support.NetUid.Id) return d.Type.ToString();
                    int hand = f.HandCount(me);
                    f.Activate(support, null, me);
                    return "Activate, drew " + (f.HandCount(me) - hand);
                }
            }
            finally { OriginalGraphRules.Put(card, saved); }
        }

        private static AbilityGroup Draw(int count)
        {
            PlayerEffectAction draw = new PlayerEffectAction { Action = new PlayerActions.DrawCards {
                NumCards = new ActionValueData(count), DrawFrom = PlayerActions.DrawCards.DrawDeck.Self,
                OperationType = ServerCardCatalog.MoveOperationType.DefaultDraw, StopAtHandLimit = false, IgnoreDeckingRule = false } };
            draw.Selectors.Add(new PlayerConditionals.PlayerRoleType { Check = PlayerConditionals.PlayerRoleType.Requirement.Is, Role = PlayerRole.Self });
            Effect effect = new Effect(); effect.PlayerActions.Add(draw);
            EffectGroup group = new EffectGroup(); group.Effects.Add(effect);
            return new AbilityGroup { EffectGroup = group };
        }
        private static EffectGroup Harmless() { EffectGroup g = new EffectGroup(); g.Effects.Add(new Effect()); return g; }

        private static void Original(GameConfiguration config, Action body)
        {
            Card card = config.FindCardById(Engine), original = OriginalGraphRules.Original(Engine);
            Require(card != null && original != null && original.ActivatedAbility.AbilityGroups.Count == 2, "The original two-group rule is missing.");
            OriginalGraphRules.Fields saved = OriginalGraphRules.Capture(card);
            OriginalGraphRules.ApplyAll(card, original);
            try { body(); } finally { OriginalGraphRules.Put(card, saved); }
        }

        // One ability event with one debuff, then one created card; every event is closed afterwards.
        private static void CheckHistory(Simulation s, int from)
        {
            int events = 0, debuffs = 0, tokens = 0, debuffAt = -1, tokenAt = -1;
            StringBuilder seen = new StringBuilder();
            System.Collections.IList log = Log(s);
            for (int i = from; i < log.Count; i++)
            {
                HistoryType type = ((HistoryItem)log[i]).Type;
                seen.Append(' ').Append(type);
                if (type == HistoryType.EventActivatedAbility) events++;
                if (type == HistoryType.ActionBuff) { debuffs++; debuffAt = i; }   // the game records this stat change as ActionBuff
                if (type == HistoryType.ActionCreateToken) { tokens++; tokenAt = i; }
            }
            Require(events == 1 && debuffs == 1 && tokens == 1 && debuffAt < tokenAt && OpenEvents(s) == 0, "History (" + OpenEvents(s) + " open):" + seen);
        }

        private static readonly System.Reflection.FieldInfo messages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");
        private static readonly System.Reflection.FieldInfo open = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_openHeaderCount");
        private static System.Collections.IList Log(Simulation s) { return (System.Collections.IList)messages.GetValue(s.HistoryLog); }
        private static int OpenEvents(Simulation s) { return (int)open.GetValue(s.HistoryLog); }
        private static int Active(OriginalTargetedSummonTests.LifecycleFixture f) { return f.Sim._turnStateStack.Peek().ActivePlayerIndex; }
        private static int Mana(OriginalTargetedSummonTests.LifecycleFixture f, int player) { return f.Sim.Players[player].QueryAttribute(AttributeType.Mana).Value; }
        private static string Stats(ServerCard c) { return c.QueryAttribute(AttributeType.Attack).Value + "/" + c.CurrentHealth; }
        private static CardCommandState Offer(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard card)
        { return OriginalTargetedSummonTests.Command(f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList, card); }
        private static List<ServerCard> Spiders(OriginalTargetedSummonTests.LifecycleFixture f, int player)
        { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == Spider; }, f.Sim.Players[player].NetId, GameZoneName.CreatureBoard); }
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
