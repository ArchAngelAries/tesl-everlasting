using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-120: the strategic AI's answer to Cursed Spectre's "Summon: Silence another creature" (the prompt may be passed).
    // An enemy's +1/+1 buff with no keyword is worth removing; a vanilla enemy and the AI's own buffed creature are passed over.
    public static class SilenceScoreTests
    {
        private const int Crab = 620729069, Spectre = 767299130, Xavara = 1026867930;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("eng120-ai-silences-enemy-buffed-without-keyword", delegate { Case(config, true, false, false, true); });
            test("eng120-ai-silences-enemy-guard", delegate { Case(config, false, true, false, true); });
            test("eng120-ai-passes-over-vanilla-enemy", delegate { Case(config, false, false, false, false); });
            test("eng120-ai-passes-over-own-buffed-creature", delegate { Case(config, true, false, true, false); });
        }

        private static void Case(GameConfiguration config, bool buff, bool guard, bool mine, bool expectSilence)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
            {
                Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard xavara = f.CreateIn(Xavara, mine ? me : 1 - me, GameZoneName.CreatureBoard, 0);
                f.Event(delegate {
                    ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(s, s._turnStateStack.Peek());
                    if (buff)
                    {
                        SPTESL.Enchantment plus = new SPTESL.Enchantment();
                        plus.AttributeModifications.Add(new EnchantmentAttributeModification(EnchantmentAttributeModificationType.Add, AttributeType.Attack, 1));
                        plus.AttributeModifications.Add(new EnchantmentAttributeModification(EnchantmentAttributeModificationType.Add, AttributeType.MaxHealth, 1));
                        xavara.AddEnchantment(gs, new EnchantmentInstance(plus, 1, 0, xavara), xavara);
                    }
                    if (guard) xavara.AddEnchantment(gs, new EnchantmentInstance(EnchantmentUtilities.CreateKeywordEnchantment(AttributeType.Taunt), 1, 0, xavara), xavara);
                    xavara.RecalculateEnchantmentsWithTriggers(gs, xavara);
                });
                for (int i = 0; i < 16; i++) LifecycleRestoration.FixedUpdate(s);
                string board = (mine ? "own " : "enemy ") + "Xavara " + xavara.QueryAttribute(AttributeType.Attack).Value + "/" + xavara.CurrentHealth + (guard ? " Guard" : "");
                ServerCard spectre = f.Create(Spectre, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me); f.AutoAnswerTargets = false;
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid,
                    ActorCardNetUid = spectre.NetUid.Id, TargetCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 });
                CardCommandList prompt = null;
                f.Until(delegate { prompt = Prompt(s); return prompt != null || OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                Require(prompt != null, board + ": no Silence prompt opened.");
                bool cancelAllowed = CommandRestoration.ValidateDecision(new Decision { CommandUid = prompt.ListUid, Type = CcgRpc.DecisionType.NoCommand }, prompt, s.CardCatalog, s.Players[me]);
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, prompt);
                string got = board + ": targets " + prompt.ValidCommands[0].PlayTargets.Count + ", cancel allowed " + cancelAllowed + ", AI answered " + d.Type
                    + (d.TargetCardNetUid == xavara.NetUid.Id ? " (Xavara)" : "");
                bool silenced = d.Type == CcgRpc.DecisionType.Play && d.TargetCardNetUid == xavara.NetUid.Id;
                Require(silenced == expectSilence, got);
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

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
