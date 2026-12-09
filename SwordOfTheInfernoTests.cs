using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-43 (Nexus bug report, 1.0.10): Sword of the Inferno, "+2/+0. Summon: The wielder deals 2 damage to itself and another
    // creature." Its original Summon has ItemUsesWielderAsEffectSource on. Real paid equips from the hand, both lanes: the player is
    // offered the other creatures (not the wielder), the chosen one takes 2 and the wielder takes 2.
    public static class SwordOfTheInfernoTests
    {
        private const int Mudcrab = 620729069, GreenheartKnight = 1150554134, Leviathan = 1427457192, Sword = 1678386054;

        public static void Run(GameConfiguration config, string output, Action<string, Action> test)
        {
            test("eng43-sword-of-the-inferno-rule", delegate { Rule(config, output); });
            foreach (int lane in new int[] { 0, 1 })
            {
                int where = lane;
                test("eng43-sword-of-the-inferno-damages-wielder-and-another-lane" + where, delegate { Equip(config, where); });
            }
        }

        // The loaded rule, as data (no evidence beyond what the game loads): every trigger, its flags and its graph.
        private static void Rule(GameConfiguration config, string output)
        {
            Card card = config.FindCardById(Sword);
            Require(card != null && card.TriggeredEffects != null, "Sword of the Inferno is not loaded.");
            StringBuilder b = new StringBuilder();
            foreach (TriggeredEffect t in card.TriggeredEffects)
                b.Append(t.TriggerType).Append(" wielderSource=").Append(t.ItemUsesWielderAsEffectSource).Append(" targeting=").Append(t.ClientTargetingType)
                    .Append(" ui=").Append(t.CustomUiType).Append(" usesItemAsSelf=").Append(OfflineItemTriggers.UsesItemAsSelf(card.TriggeredEffects))
                    .Append('\n').Append(OriginalGraphDescriber.Trigger(t)).Append('\n');
            File.WriteAllText(Path.Combine(output, "eng43-sword-of-the-inferno-rule.txt"), b.ToString());
            UnityEngine.Debug.Log("ENG-43 SWORD RULE\n" + b);
        }

        private static void Equip(GameConfiguration config, int lane)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard wielder = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, lane);
                ServerCard friend = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, lane), enemy = f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, lane),
                    far = f.CreateIn(Leviathan, 1 - me, GameZoneName.CreatureBoard, 1 - lane);
                f.Mana(me, 30);
                int power = wielder.QueryAttribute(AttributeType.Attack).Value, health = wielder.CurrentHealth, enemyHealth = enemy.CurrentHealth;
                ServerCard sword = f.Create(Sword, me, GameZoneName.Hand);
                f.Refresh(me);
                f.AutoAnswerTargets = false;
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = sword.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = wielder.NetUid.Id };
                Require(CommandRestoration.ValidateDecision(play, list, s.CardCatalog, s.Players[me]), "The equip is not valid.");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
                f.Until(delegate { return Prompt(s) != null || Settled(s, list); });
                string state = " Wielder " + wielder.QueryAttribute(AttributeType.Attack).Value + "/" + wielder.CurrentHealth + " (was " + power + "/" + health + ").";
                Require(sword.ItemTarget == wielder.InstanceId && wielder.QueryAttribute(AttributeType.Attack).Value == power + 2, "Sword of the Inferno is not equipped with +2/+0." + state);
                CardCommandList prompt = Prompt(s);
                Require(prompt != null, "Sword of the Inferno is equipped, but no creature is offered for the 2 damage." + state);
                List<int> offered = new List<int>(prompt.ValidCommands[0].PlayTargets);
                StringBuilder names = new StringBuilder();
                foreach (int uid in offered) names.Append(' ').Append(s.CardCatalog.FindDynamicCard(new CardNetUid(uid)).GetCardName()).Append('#').Append(uid);
                Require(!offered.Contains(wielder.NetUid.Id), "The wielder is offered:" + names);
                foreach (ServerCard c in new ServerCard[] { friend, enemy, far }) Require(offered.Contains(c.NetUid.Id), c.GetCardName() + "#" + c.NetUid.Id + " is not offered:" + names);
                Decision answer = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = prompt.ListUid, ActorCardNetUid = prompt.ValidCommands[0].CardNetUid,
                    TargetCardNetUid = enemy.NetUid.Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                Require(CommandRestoration.ValidateDecision(answer, prompt, s.CardCatalog, s.Players[me]), "Choosing the enemy is not valid.");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(answer);
                f.Until(delegate { return Settled(s, list); });
                state = " Wielder " + wielder.QueryAttribute(AttributeType.Attack).Value + "/" + wielder.CurrentHealth + ", enemy health " + enemy.CurrentHealth + ".";
                UnityEngine.Debug.Log("ENG-43 SWORD lane " + lane + ":" + state);
                Require(enemy.CurrentHealth == enemyHealth - 2, "The chosen enemy did not take 2 damage." + state);
                Require(wielder.CurrentHealth == health - 2, "The wielder did not take 2 damage." + state);
                Require(friend.CurrentHealth == friend.QueryAttribute(AttributeType.MaxHealth).Value && far.CurrentHealth == 8, "Another creature was damaged." + state);
                Require(sword.ItemTarget == wielder.InstanceId && sword.CurrentGameZoneName == GameZoneName.ItemBoard && wielder.QueryAttribute(AttributeType.Attack).Value == power + 2,
                    "The wielder lost its sword or the +2." + state);
            }
        }

        private static bool Settled(Simulation s, CardCommandList before)
        { return OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != before.ListUid; }

        private static CardCommandList Prompt(Simulation s)
        {
            if (s._turnStateStack.Count < 2) return null;
            TurnState top = s._turnStateStack.Peek();
            if (top.CurrentCommandItem == null || top.CurrentSequence != null) return null;
            CardCommandList l = top.CurrentCommandItem.CommandList;
            return l.ValidCommands.Count == 1 && (l.ValidCommands[0].ValidCardCommandMask & (int)CardCommand.ChooseTarget) != 0 && l.ValidCommands[0].PlayTargets.Count > 0 ? l : null;
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
