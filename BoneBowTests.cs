using System;
using System.Collections.Generic;
using System.Text;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-27 (Nexus, 1.0.6): Bone Bow, "+1/+0. Summon: Silence another creature." Its original rule lets the player choose any creature
    // on the board that isn't immune to Silence and "is not equipped with Self" (Self is the item). Real paid equips from the hand.
    public static class BoneBowTests
    {
        private const int Mudcrab = 620729069, GreenheartKnight = 1150554134, GrimChampion = 1329094148, BoneBow = 266932556, IronSword = -1808851552,
            Javelin = -751645406;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (int lane in new int[] { 0, 1 })
                foreach (string choice in new string[] { "enemy", "friend", "enemy in the other lane", "nothing" })
                {
                    int where = lane; string pick = choice;
                    test("bone-bow-silences-" + pick.Replace(' ', '-') + "-lane" + where, delegate { Equip(config, where, pick); });
                }
            test("bone-bow-alone-equips-without-a-target", delegate { Alone(config); });
            test("bone-bow-ai-chooses-the-enemy", delegate { Ai(config); });
        }

        private static void Equip(GameConfiguration config, int lane, string pick)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard wielder = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, lane);
                // Charge and "when a creature dies" show what Silence takes away
                ServerCard friend = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, lane), enemy = f.CreateIn(GrimChampion, 1 - me, GameZoneName.CreatureBoard, lane),
                    far = f.CreateIn(GreenheartKnight, 1 - me, GameZoneName.CreatureBoard, 1 - lane), immune = f.CreateIn(Mudcrab, 1 - me, GameZoneName.CreatureBoard, lane);
                immune.SetAttribute(AttributeType.ImmuneToSilence, 1);
                List<ServerCard> legal = new List<ServerCard> { friend, enemy, far };
                f.Mana(me, 30);
                // a creature that carries another item is still a legal target
                ServerCard sword = f.Create(IronSword, me, GameZoneName.Hand);
                f.Refresh(me); f.PlayEquip(sword, friend, me);
                int power = wielder.QueryAttribute(AttributeType.Attack).Value, health = wielder.CurrentHealth;
                ServerCard bow = f.Create(BoneBow, me, GameZoneName.Hand);
                f.Refresh(me);
                f.AutoAnswerTargets = false;
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = bow.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = wielder.NetUid.Id };
                Require(CommandRestoration.ValidateDecision(play, list, s.CardCatalog, s.Players[me]), "The equip is not valid.");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
                f.Until(delegate { return Prompt(s) != null || Settled(s, list); });
                Require(bow.ItemTarget == wielder.InstanceId && wielder.QueryAttribute(AttributeType.Attack).Value == power + 1 && wielder.CurrentHealth == health,
                    "Bone Bow is not equipped with +1/+0.");
                CardCommandList prompt = Prompt(s);
                Require(prompt != null, "Bone Bow is equipped (+1/+0), but no creature is offered to Silence.");
                List<int> offered = new List<int>(prompt.ValidCommands[0].PlayTargets);
                StringBuilder names = new StringBuilder();
                foreach (int uid in offered) names.Append(' ').Append(s.CardCatalog.FindDynamicCard(new CardNetUid(uid)).GetCardName()).Append('#').Append(uid);
                Require(!offered.Contains(wielder.NetUid.Id), "The wielder is offered:" + names);
                Require(!offered.Contains(immune.NetUid.Id), "A creature immune to Silence is offered:" + names);
                foreach (ServerCard c in legal) Require(offered.Contains(c.NetUid.Id), c.GetCardName() + "#" + c.NetUid.Id + " is not offered:" + names);
                Require(offered.Count == legal.Count, "Expected " + legal.Count + " targets, offered:" + names);
                ServerCard chosen = pick == "enemy" ? enemy : pick == "friend" ? friend : pick == "nothing" ? null : far;
                Decision answer = new Decision { Type = chosen == null ? CcgRpc.DecisionType.NoCommand : CcgRpc.DecisionType.Play, CommandUid = prompt.ListUid,
                    ActorCardNetUid = chosen == null ? CardNetUid.GetInvalid().Id : prompt.ValidCommands[0].CardNetUid,
                    TargetCardNetUid = chosen == null ? CardNetUid.GetInvalid().Id : chosen.NetUid.Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                Require(CommandRestoration.ValidateDecision(answer, prompt, s.CardCatalog, s.Players[me]), "The answer (" + pick + ") is not valid.");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(answer);
                f.Until(delegate { return Settled(s, list); });
                foreach (ServerCard c in new ServerCard[] { wielder, friend, enemy, far, immune })
                    Require(c.Silenced == (c == chosen), c.GetCardName() + "#" + c.NetUid.Id + (c.Silenced ? " was silenced." : " was not silenced."));
                if (chosen == enemy)
                {
                    // a silenced creature keeps the shared creature rules and loses its own: no bonus from a real death in its lane
                    List<TriggeredEffect> own = config.FindCardById(GrimChampion).TriggeredEffects;
                    Require(own.Count > 0 && !enemy.TriggeredEffects.Exists(delegate(TriggeredEffect t) { return own.Contains(t); }), "The silenced creature kept its own ability.");
                    int attack = enemy.QueryAttribute(AttributeType.Attack).Value;
                    ServerCard javelin = f.Create(Javelin, me, GameZoneName.Hand);
                    f.Mana(me, 12); f.Refresh(me); f.Play(javelin, immune, me);
                    Require(immune.CurrentGameZoneName != GameZoneName.CreatureBoard, "Fixture: the creature did not die.");
                    Require(enemy.QueryAttribute(AttributeType.Attack).Value == attack, "The silenced Grim Champion still gained power.");
                }
                if (chosen == friend || chosen == far) Require(chosen.QueryAttribute(AttributeType.Charge).Value == 0, "The silenced creature kept Charge.");
                Require(bow.ItemTarget == wielder.InstanceId && bow.CurrentGameZoneName == GameZoneName.ItemBoard && wielder.QueryAttribute(AttributeType.Attack).Value == power + 1
                    && wielder.QueryAttribute(AttributeType.Charge).Value > 0, "The wielder lost its item, +1 or Charge.");
                // a silenced creature loses its equipped item; nobody else does
                Require((sword.CurrentGameZoneName == GameZoneName.ItemBoard) == (chosen != friend), "The friend's Iron Sword is in " + sword.CurrentGameZoneName + ".");
            }
        }

        // No other creature: the bow is still equipped, nothing is silenced and the turn goes on.
        private static void Alone(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard wielder = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, 0);
                f.Mana(me, 30);
                ServerCard bow = f.Create(BoneBow, me, GameZoneName.Hand);
                f.Refresh(me); f.PlayEquip(bow, wielder, me);
                Require(bow.ItemTarget == wielder.InstanceId && !wielder.Silenced && OriginalTargetedSummonTests.Ready(f.Sim), "Bone Bow without another creature did not settle.");
            }
        }

        // The equip is a given decision; the AI then answers the prompt itself. Its wielder keeps the bow, the +1 and its keyword.
        private static void Ai(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard wielder = f.CreateIn(GreenheartKnight, me, GameZoneName.CreatureBoard, 0), friend = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0),
                    enemy = f.CreateIn(GreenheartKnight, 1 - me, GameZoneName.CreatureBoard, 0);
                // the AI values taking away Guard (it does not value Charge, and may decline)
                f.Event(delegate {
                    ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(s, s._turnStateStack.Peek());
                    enemy.AddEnchantment(gs, new EnchantmentInstance(EnchantmentUtilities.CreateKeywordEnchantment(AttributeType.Taunt), 1, 0, enemy), enemy);
                    enemy.RecalculateEnchantmentsWithTriggers(gs, enemy);
                });
                for (int i = 0; i < 16; i++) LifecycleRestoration.FixedUpdate(s);
                ServerCard bow = f.Create(BoneBow, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                int power = wielder.QueryAttribute(AttributeType.Attack).Value;
                f.AutoAnswerTargets = false;
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = bow.NetUid.Id,
                    TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = wielder.NetUid.Id };
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
                f.Until(delegate { return Prompt(s) != null || Settled(s, list); });
                Require(Prompt(s) != null, "Bone Bow is equipped, but no creature is offered to Silence.");
                s._disableAiDecisions = false;
                f.Until(delegate { return s._turnStateStack.Count == 1; });
                s._disableAiDecisions = true;
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Require(enemy.Silenced && enemy.QueryAttribute(AttributeType.Taunt).Value == 0 && !friend.Silenced,
                    "The AI's choice: enemy " + enemy.Silenced + ", friend " + friend.Silenced + ", wielder " + wielder.Silenced + ".");
                Require(!wielder.Silenced && bow.ItemTarget == wielder.InstanceId && wielder.QueryAttribute(AttributeType.Attack).Value == power + 1
                    && wielder.QueryAttribute(AttributeType.Charge).Value > 0, "The AI's wielder was silenced, or lost its bow, +1 or Charge.");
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
