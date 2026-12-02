using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-66, patch 1: the AI has to ADD the scores of an ability's groups. The older test also passes if only the last
    // group is scored. Here a bad group comes before or after a good one, so scoring only the first, the last or the best
    // group gives a wrong answer. Drawing a card scores about +8, and each damage to the AI's own avatar scores -6.
    // Also: both players have Reconstruction Engine, with its original rule, while the AI plays whole turns.
    public static class MultiGroupAiTests
    {
        private const int Elixir = 539510398, Mudcrab = 620729069, Leviathan = 1427457192;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("multi-group-ability-the-ai-adds-the-scores", delegate {
                List<string> wrong = new List<string>();
                // controls: each kind of group on its own
                Check(wrong, config, "a draw alone", "Activate, drew 1, hurt 0", Draw(1));
                Check(wrong, config, "damage alone", "NoCommand", Hurt(1));
                // the bad group is bigger: the AI shouldn't use it, whichever group comes first
                Check(wrong, config, "big damage, then a draw", "NoCommand", Hurt(5), Draw(1));
                Check(wrong, config, "a draw, then big damage", "NoCommand", Draw(1), Hurt(5));
                // the good group is bigger: the AI should use it, and both groups should happen
                Check(wrong, config, "small damage, then two draws", "Activate, drew 2, hurt 1", Hurt(1), Draw(2));
                Check(wrong, config, "two draws, then small damage", "Activate, drew 2, hurt 1", Draw(2), Hurt(1));
                // two good groups outweigh the bad one only when all three are added (8 + 8 - 12)
                Check(wrong, config, "a draw, damage, a draw", "Activate, drew 2, hurt 2", Draw(1), Hurt(2), Draw(1));
                Require(wrong.Count == 0, string.Join("; ", wrong.ToArray()));
            });

            test("multi-group-ability-the-ai-plays-whole-turns-with-engine", delegate {
                Card card = config.FindCardById(MultiGroupActivateTests.Engine), original = OriginalGraphRules.Original(MultiGroupActivateTests.Engine);
                Require(card != null && original != null && original.ActivatedAbility.AbilityGroups.Count == 2, "The original two-group rule is missing.");
                OriginalGraphRules.Fields saved = OriginalGraphRules.Capture(card);
                OriginalGraphRules.ApplyAll(card, original);
                try
                {
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                    {
                        Simulation s = f.Sim;
                        ServerCard[] engines = new ServerCard[2];
                        for (int player = 0; player < 2; player++)
                        {
                            engines[player] = f.Create(MultiGroupActivateTests.Engine, player, GameZoneName.SupportBoard);
                            f.CreateIn(Leviathan, player, GameZoneName.CreatureBoard, player);
                        }
                        int start = s._turnStateStack.Peek().ActivePlayerIndex, turns = 0, last = start;
                        f.Refresh(start);
                        Require(OriginalTargetedSummonTests.Command(s._turnStateStack.Peek().CurrentCommandItem.CommandList, engines[start]) != null, "Setup: Engine isn't offered.");
                        s._disableAiDecisions = false;
                        try
                        {
                            for (int tick = 0; tick < 6000 && turns < 4 && s._gameState.GamePhase != GamePhase.Results; tick++)
                            {
                                LifecycleRestoration.FixedUpdate(s);
                                if (s._turnStateStack.Count == 0) continue;
                                int now = s._turnStateStack.Peek().TurnPlayerIndex;
                                if (now != last) { last = now; turns++; }
                            }
                        }
                        finally { s._disableAiDecisions = true; }
                        UnityEngine.Debug.Log("ENG-66: the AI played " + turns + " turns with both Engines; uses " + engines[0].TotalAbilityUse + " and " + engines[1].TotalAbilityUse);
                        Require(turns == 4 || s._gameState.GamePhase == GamePhase.Results, "The AI stopped after " + turns + " turns.");
                    }
                }
                finally { OriginalGraphRules.Put(card, saved); }
            });
        }

        private static void Check(List<string> wrong, GameConfiguration config, string what, string wanted, params AbilityGroup[] groups)
        {
            string got = Choice(config, groups);
            if (got != wanted) wrong.Add(what + ": " + got + " instead of " + wanted);
        }

        // The AI's choice for a support with these groups and, if it uses the support, what really happened.
        private static string Choice(GameConfiguration config, AbilityGroup[] groups)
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
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard support = f.Create(Elixir, me, GameZoneName.SupportBoard);
                    f.Mana(me, 0); f.Refresh(me);
                    Decision d = StrategicDecisionRestoration.ChooseDecision(f.Sim, f.Sim._turnStateStack.Peek().CurrentCommandItem.CommandList);
                    if (d.Type != CcgRpc.DecisionType.Activate || d.ActorCardNetUid != support.NetUid.Id) return d.Type.ToString();
                    int hand = f.HandCount(me), health = f.Avatar(me).CurrentHealth;
                    f.Activate(support, null, me);
                    return "Activate, drew " + (f.HandCount(me) - hand) + ", hurt " + (health - f.Avatar(me).CurrentHealth);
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

        // Damage to the owner's own avatar, from the support.
        private static AbilityGroup Hurt(int amount)
        {
            CardEffectAction hurt = new CardEffectAction { HashId = -1, Action = new CardActions.Damage { HealthLoss = new ActionValueData(amount), DamageSource = CardRole.Self } };
            hurt.Selectors.Add(new CardConditionals.Subtype { Check = CardConditionals.Subtype.Requirement.Is, SubtypeName = CardSubtype.Avatar });
            hurt.Selectors.Add(new CardConditionals.Relationship { OtherCard = CardRole.Self, Are = CardConditionals.Relationship.RelationshipType.Friends });
            Effect effect = new Effect(); effect.CardActions.Add(hurt);
            EffectGroup group = new EffectGroup(); group.Effects.Add(effect);
            return new AbilityGroup { EffectGroup = group };
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
