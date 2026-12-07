using System;
using System.Collections.Generic;
using System.Reflection;
using CcgRpc;
using HarmonyLib;
using SPTESL;

namespace OfflineEngine
{
    // ENG-80: Assemble on the four Factotums (OfflineAssemble). Real paid plays in an ordinary match: the Assemble window, each
    // option on the played Factotum and on the other Factotums in hand and deck, Titan's two picks with its damage and healing,
    // the AI's answer, Yagrum's Workshop's second Assemble, the Engineer title, and nothing new for cards without Assemble.
    public static class AssembleTests
    {
        private const int Mudcrab = 620729069, Conduit = -1211373635, Sanitizer = 377267614, Sentry = 2005831531, Titan = -362735124, Workshop = 490566947;

        // card, option, power, health, keyword (None: none), damage to the opponent, health gained
        private static readonly object[][] Options = {
            new object[] { "conduit", Conduit, 0, 1, 0, AttributeType.Breakthrough, 0, 0 },
            new object[] { "conduit", Conduit, 1, 0, 1, AttributeType.Regenerate, 0, 0 },
            new object[] { "sanitizer", Sanitizer, 0, 2, 0, AttributeType.None, 0, 0 },
            new object[] { "sanitizer", Sanitizer, 1, 0, 0, AttributeType.Deathtouch, 0, 0 },
            new object[] { "sentry", Sentry, 0, 0, 2, AttributeType.None, 0, 0 },
            new object[] { "sentry", Sentry, 1, 0, 0, AttributeType.Taunt, 0, 0 },
            new object[] { "titan", Titan, 0, 2, 2, AttributeType.None, 0, 0 },
            new object[] { "titan", Titan, 1, 2, 0, AttributeType.None, 2, 0 },
            new object[] { "titan", Titan, 2, 0, 2, AttributeType.None, 2, 0 },
            new object[] { "titan", Titan, 3, 2, 0, AttributeType.None, 0, 2 },
            new object[] { "titan", Titan, 4, 0, 2, AttributeType.None, 0, 2 },
            new object[] { "titan", Titan, 5, 0, 0, AttributeType.None, 2, 2 },
        };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (object[] row in Options)
            {
                object[] o = row;
                test("assemble-" + (string)o[0] + "-option-" + (int)o[2], delegate {
                    Option(config, (int)o[1], (int)o[2], (int)o[3], (int)o[4], (AttributeType)o[5], (int)o[6], (int)o[7]);
                });
            }
            test("assemble-the-ai-answers-the-window", delegate { Ai(config); });
            test("assemble-yagrums-workshop-assembles-twice", delegate { WorkshopTwice(config); });
            test("assemble-raised-only-for-cards-with-assemble", delegate { OnlyAssemble(config); });
            test("assemble-counts-for-the-engineer-title", delegate { Engineer(config); });
        }

        private static void Option(GameConfiguration config, int id, int option, int power, int health, AttributeType keyword, int damage, int heal)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = Active(s), foe = 1 - me;
                ServerCard inHand = f.Create(id, me, GameZoneName.Hand), inDeck = f.Create(id, me, GameZoneName.Deck), card = f.Create(id, me, GameZoneName.Hand);
                int[] before = { Power(card), card.CurrentHealth, Power(inHand), inHand.CurrentHealth, Power(inDeck), inDeck.CurrentHealth };
                f.Event(delegate { f.Avatar(me).ModifyCurrentHealth(-4, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                int mine = f.Avatar(me).CurrentHealth, theirs = f.Avatar(foe).CurrentHealth;
                f.AutoAnswerTargets = false; f.Mana(me, 30); f.Refresh(me);
                CardCommandList prompt = PlayToWindow(f, card, me);
                CardCommandState window = prompt.ValidCommands[0];
                bool titan = id == Titan;
                Require(window.CardNetUid == card.NetUid.Id && window.NumActionChoices == (titan ? 6 : 2) && window.DisplayCards.Count == (titan ? 4 : 2),
                    "The Assemble window offers " + window.NumActionChoices + " choices and " + window.DisplayCards.Count + " cards.");
                Answer(f, prompt, option);
                Require(Window(s) == null, "A second Assemble window opened for one played Factotum.");
                string got = "played " + Power(card) + "/" + card.CurrentHealth + " (was " + before[0] + "/" + before[1] + "), hand " + Power(inHand) + "/" + inHand.CurrentHealth
                    + ", deck " + Power(inDeck) + "/" + inDeck.CurrentHealth + ", health " + mine + " -> " + f.Avatar(me).CurrentHealth + ", opponent " + theirs + " -> " + f.Avatar(foe).CurrentHealth;
                Require(card.CurrentGameZoneName == GameZoneName.CreatureBoard && Power(card) == before[0] + power && card.CurrentHealth == before[1] + health, "The played Factotum: " + got);
                Require(Power(inHand) == before[2] + power && inHand.CurrentHealth == before[3] + health, "The Factotum in hand: " + got);
                Require(Power(inDeck) == before[4] + power && inDeck.CurrentHealth == before[5] + health, "The Factotum in the deck: " + got);
                if (keyword != AttributeType.None)
                    Require(Has(card, keyword) && Has(inHand, keyword) && Has(inDeck, keyword), "Not every Factotum has " + keyword + ".");
                Require(f.Avatar(foe).CurrentHealth == theirs - damage && f.Avatar(me).CurrentHealth == mine + heal, "Titan's damage or healing: " + got);
            }
        }

        private static void Ai(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = Active(s);
                ServerCard card = f.Create(Conduit, me, GameZoneName.Hand);
                int power = Power(card);
                f.AutoAnswerTargets = false; f.Mana(me, 30); f.Refresh(me);
                PlayToWindow(f, card, me);
                s._disableAiDecisions = false;
                try { f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); }); }
                finally { s._disableAiDecisions = true; }
                Require(Power(card) == power + 1 && Has(card, AttributeType.Breakthrough), "The AI's answer didn't give the first option: " + Power(card) + " power.");
                f.EndTurn();
                Require(Active(s) == 1 - me, "The match didn't go on after the AI's answer.");
            }
        }

        private static void WorkshopTwice(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = Active(s);
                ServerCard workshop = f.Create(Workshop, me, GameZoneName.SupportBoard);
                ServerCard card = f.Create(Conduit, me, GameZoneName.Hand);
                int power = Power(card);
                int granted = f.Avatar(me).TriggeredEffects.Count;
                f.Mana(me, 30); f.Refresh(me); f.Activate(workshop, null, me);
                granted = f.Avatar(me).TriggeredEffects.Count - granted;
                f.AutoAnswerTargets = false; f.Refresh(me);
                Harmony probe = new Harmony("local.tesl.offline.tests.assemble-workshop");
                MethodInfo direct = AccessTools.Method(typeof(ServerEffectUtilities), "TriggerDirectEffectEvent");
                MethodInfo run = AccessTools.Method(typeof(ServerEffectUtilities), "TestAndExecuteTriggeredEffectFromQueue");
                probe.Patch(direct, new HarmonyMethod(typeof(AssembleTests).GetMethod("RecordPrefix", BindingFlags.Static | BindingFlags.Public)),
                    new HarmonyMethod(typeof(AssembleTests).GetMethod("TraceRaise", BindingFlags.Static | BindingFlags.Public)), null, null, null);
                probe.Patch(run, new HarmonyMethod(typeof(AssembleTests).GetMethod("TraceRun", BindingFlags.Static | BindingFlags.Public)), null, null, null, null);
                raised.Clear(); trace.Clear();
                CardCommandList prompt = null;
                int windows = 0;
                try
                {
                    prompt = PlayToWindow(f, card, me);
                    for (int i = 0; i < 4 && prompt != null; i++)
                    {
                        windows++;
                        Answer(f, prompt, 0);
                        prompt = Window(s);
                    }
                }
                finally { probe.UnpatchSelf(); }
                int assembles = raised.FindAll(delegate(EffectTriggerType t) { return t == EffectTriggerType.Assemble; }).Count;
                int summons = raised.FindAll(delegate(EffectTriggerType t) { return t == EffectTriggerType.Summon; }).Count;
                raised.Clear();
                Require(windows == 2 && Power(card) == power + 2 && Has(card, AttributeType.Breakthrough),
                    "With Yagrum's Workshop: " + windows + " Assemble windows, power " + power + " -> " + Power(card) + "; the avatar gained "
                    + granted + " triggers; Assemble raised " + assembles + " and Summon " + summons + " times; " + string.Join(", ", trace.ToArray()) + ".");
            }
        }

        private static readonly List<EffectTriggerType> raised = new List<EffectTriggerType>();
        public static void RecordPrefix(ServerEffectUtilities.TriggerEvent triggerEvent) { raised.Add(triggerEvent.Type); }
        private static readonly List<string> trace = new List<string>();
        public static void TraceRaise(ServerEffectUtilities.TriggerEvent triggerEvent, bool __result)
        { if (triggerEvent.Type == EffectTriggerType.Assemble || triggerEvent.Type == EffectTriggerType.Summon) trace.Add("raise " + triggerEvent.Type + "=" + __result); }
        public static void TraceRun(ServerEffectUtilities.TriggerContext context, Decision playerDecision)
        {
            if (context.TriggeredEffect != null && (context.TriggeredEffect.TriggerType == EffectTriggerType.Assemble || context.TriggeredEffect.TriggerType == EffectTriggerType.Summon))
                trace.Add("run " + context.TriggeredEffect.TriggerType + "/" + context.TriggeredEffect.CustomUiType + " main=" + context.DidMainEffectsRun
                    + " by " + (context.EffectOwner == null ? "?" : context.EffectOwner.CardId.ToString()) + (playerDecision == null ? "" : " " + playerDecision.Type));
        }

        private static void OnlyAssemble(GameConfiguration config)
        {
            Harmony probe = new Harmony("local.tesl.offline.tests.assemble");
            MethodInfo direct = AccessTools.Method(typeof(ServerEffectUtilities), "TriggerDirectEffectEvent");
            probe.Patch(direct, new HarmonyMethod(typeof(AssembleTests).GetMethod("RecordPrefix", BindingFlags.Static | BindingFlags.Public)), null, null, null, null);
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    Simulation s = f.Sim; int me = Active(s);
                    ServerCard crab = f.Create(Mudcrab, me, GameZoneName.Hand), conduit = f.Create(Conduit, me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me);
                    raised.Clear();
                    f.PlayCreatureLane(crab, 0, me);
                    int crabAssembles = raised.FindAll(delegate(EffectTriggerType t) { return t == EffectTriggerType.Assemble; }).Count;
                    raised.Clear();
                    f.Refresh(me); f.PlayCreatureLane(conduit, 1, me);
                    int conduitAssembles = raised.FindAll(delegate(EffectTriggerType t) { return t == EffectTriggerType.Assemble; }).Count;
                    Require(crabAssembles == 0 && conduitAssembles == 1, "Assemble raised " + crabAssembles + " times for a Mudcrab and " + conduitAssembles + " times for Assembled Conduit.");
                }
            }
            finally { raised.Clear(); probe.Unpatch(direct, HarmonyPatchType.Prefix, probe.Id); }
        }

        private static void Engineer(GameConfiguration config)
        {
            OfflineTitles.Publish(config, null);
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
            {
                Simulation s = f.Sim; int me = Active(s);
                OfflinePlayerStateData d = new OfflinePlayerStateData();
                OfflineTitles.AddActiveQuests(s, d, s.Players[me]);
                // The Factotums' chosen groups count it only when the assembled Factotum ends at 10 power and 10 health or more:
                // two Sanitizers (+2/+0) and two Sentries (+0/+2) take the Titan in hand from 4/4 to 8/8, its own Assemble to 10/10.
                // The four smaller ones count nothing. The AI's answer (option 0) is used for every choice.
                ServerCard big = f.Create(Titan, me, GameZoneName.Hand);
                int[] ids = { Sanitizer, Sentry, Sanitizer, Sentry };
                for (int i = 0; i < ids.Length; i++)
                {
                    ServerCard small = f.Create(ids[i], me, GameZoneName.Hand);
                    f.Mana(me, 30); f.Refresh(me); f.PlayCreatureLane(small, i % 2, me);
                }
                f.Mana(me, 30); f.Refresh(me); f.PlayCreatureLane(big, 0, me);
                OfflineTitles.RecordProgress(s, d);
                Require(OfflineTitles.Progress(d, "title_the_engineer") == 1 && d.pendingTitleRewards.Contains("title_the_engineer"),
                    "The Engineer title's progress is " + OfflineTitles.Progress(d, "title_the_engineer") + " after four small Assembles and a 10/10 one ("
                    + Power(big) + "/" + big.CurrentHealth + ").");
            }
        }

        // Plays the card into lane 0 and waits for its Assemble window, which is returned.
        private static CardCommandList PlayToWindow(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard card, int me)
        {
            Simulation s = f.Sim;
            CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
            Decision play = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid, ActorCardNetUid = card.NetUid.Id,
                TargetCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = 0 };
            Require(CommandRestoration.ValidateDecision(play, list, s.CardCatalog, s.Players[me]), "Setup: the Factotum can't be played.");
            s.PlayerServiceClients[me]._decisionMessages.Enqueue(play);
            CardCommandList prompt = null;
            for (int tick = 0; tick < 500 && prompt == null; tick++) { LifecycleRestoration.FixedUpdate(s); prompt = Window(s); }
            Require(prompt != null, "No Assemble window opened; the card is in " + card.CurrentGameZoneName + ".");
            return prompt;
        }

        private static CardCommandList Window(Simulation s)
        {
            for (int tick = 0; tick < 200; tick++)
            {
                TurnState top = s._turnStateStack.Peek();
                if (top.CurrentSequence == null && top.CurrentCommandItem != null)
                {
                    CardCommandList list = top.CurrentCommandItem.CommandList;
                    if (list.ValidCommands.Count == 1 && list.ValidCommands[0].CustomCardUiEnum == (int)CustomCardUiType.Assemble) return list;
                    if (OriginalTargetedSummonTests.Ready(s)) return null;
                }
                LifecycleRestoration.FixedUpdate(s);
            }
            return null;
        }

        private static void Answer(OriginalTargetedSummonTests.LifecycleFixture f, CardCommandList prompt, int option)
        {
            Simulation s = f.Sim; int who = s._turnStateStack.Peek().ActivePlayerIndex;
            s.PlayerServiceClients[who]._decisionMessages.Enqueue(new Decision { Type = CcgRpc.DecisionType.CustomChoice, CommandUid = prompt.ListUid, CustomChoice = option });
            for (int tick = 0; tick < 500; tick++)
            {
                LifecycleRestoration.FixedUpdate(s);
                if (s.PlayerServiceClients[who]._decisionMessages.Count == 0 && s._turnStateStack.Peek().CurrentCommandItem != null
                    && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != prompt.ListUid) return;
            }
            throw new InvalidOperationException("The Assemble answer " + option + " was never taken.");
        }

        private static int Active(Simulation s) { return s._turnStateStack.Peek().ActivePlayerIndex; }
        private static int Power(ServerCard c) { return c.QueryAttribute(AttributeType.Attack).Value; }
        private static bool Has(ServerCard c, AttributeType a) { return c.QueryAttribute(a).Value > 0; }
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
