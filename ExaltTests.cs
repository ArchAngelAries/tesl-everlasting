using System;
using System.Collections.Generic;
using System.Reflection;
using CcgRpc;
using HarmonyLib;
using SPTESL;

namespace OfflineEngine
{
    // ENG-70: Exalt is offered on a play from the hand: the normal offer when the magicka left pays ExaltCost, the Ring
    // offer when it is exactly 1 short and the Ring can be used, none otherwise. Confirm pays and Exalts, Cancel pays nothing;
    // the choice comes before the card's Summon; Temple Patriarch's free Exalts are unchanged; the AI plays and Exalts.
    public static class ExaltTests
    {
        private const int Crab = 620729069, Patriarch = -1569471105, MournholdPilgrim = 1985160129, Inquisitor = 229783029,
            Saryoni = 15128444, Conjurer = 1786518176, ClockworkPilgrim = 1079261321;
        private static readonly int[] Cards = { 526209055, -1726498558, 340699056, 15128444, 1079261321, -1172995706, 1746150989, 229783029,
            151598074, -182270348, 1985160129, -872676268, -1001722202, -1305204584, -196004047, 1786518176, -1597653207, 703037489 };
        private const int Confirm = 0, Cancel = 1;

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("exalt-every-card-offered-only-when-it-can-be-paid", delegate {
                List<string> checkedCards = new List<string>(), skipped = new List<string>();
                foreach (int id in Cards)
                {
                    if (!RuleImporter.IsSupported(id) || GameManager.Instance.GetCard(id) == null) { skipped.Add(id.ToString()); continue; }
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex; PlayerState p = s.Players[me];
                        string name = GameManager.Instance.GetCard(id).Name;
                        // 1 short, no Ring: no offer
                        ServerCard a = f.Create(id, me, GameZoneName.Hand);
                        int cost = Cost(a), exalt = a.QueryAttribute(AttributeType.ExaltCost).Value;
                        Require(exalt > 0, name + ": ExaltCost " + exalt);
                        Ring(f, me, 0, 3); f.Mana(me, cost + exalt - 1);
                        Outcome o = PlayAndAnswer(f, a, 0, me, Confirm);
                        Require(o.Windows == 0 && !Exalted(a) && Mana(p) == exalt - 1, name + " 1 short without the Ring: windows " + o.Windows + ", exalted " + Exalted(a) + ", magicka " + Mana(p));
                        // 2 short, Ring usable: no offer (an Exalt 1 card can't be 2 short and still be played)
                        if (exalt >= 2)
                        {
                            ServerCard b = f.Create(id, me, GameZoneName.Hand);
                            Ring(f, me, 1, 3); f.Mana(me, cost + exalt - 2);
                            o = PlayAndAnswer(f, b, 1, me, Confirm);
                            Require(o.Windows == 0 && !Exalted(b) && Ring(p) == "1/3", name + " 2 short with the Ring: windows " + o.Windows + ", exalted " + Exalted(b) + ", ring " + Ring(p));
                        }
                        // 1 short, Ring usable: the Ring offer; Confirm uses the Ring once and pays the rest
                        ServerCard c = f.Create(id, me, GameZoneName.Hand);
                        Ring(f, me, 1, 3); f.Mana(me, cost + exalt - 1);
                        o = PlayAndAnswer(f, c, 0, me, Confirm);
                        Require(o.Windows == 1 && Exalted(c) && Mana(p) == 0 && Ring(p) == "0/2", name + " Ring offer: windows " + o.Windows + ", exalted " + Exalted(c) + ", magicka " + Mana(p) + ", ring " + Ring(p));
                        // enough magicka: the normal offer; Confirm pays exactly ExaltCost, the Ring untouched
                        ServerCard d = f.Create(id, me, GameZoneName.Hand);
                        Ring(f, me, 1, 3); f.Mana(me, cost + exalt + 1);
                        o = PlayAndAnswer(f, d, 1, me, Confirm);
                        Require(o.Windows == 1 && Exalted(d) && Mana(p) == 1 && Ring(p) == "1/3", name + " normal offer: windows " + o.Windows + ", exalted " + Exalted(d) + ", magicka " + Mana(p) + ", ring " + Ring(p));
                        checkedCards.Add(name);
                    }
                }
                Require(checkedCards.Count >= 17, "only " + checkedCards.Count + " Exalt cards checked (" + string.Join(", ", checkedCards.ToArray()) + "); skipped " + string.Join(", ", skipped.ToArray()));
            });
            test("exalt-cancel-pays-nothing-and-confirm-gives-the-effect", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex; PlayerState p = s.Players[me];
                    ServerCard no = f.Create(MournholdPilgrim, me, GameZoneName.Hand);
                    int cost = Cost(no), power = Attack(no), health = no.CurrentHealth;
                    Ring(f, me, 1, 3); f.Mana(me, cost + 3);
                    Outcome o = PlayAndAnswer(f, no, 0, me, Cancel);
                    Require(o.Windows == 1 && !Exalted(no) && Mana(p) == 3 && Attack(no) == power && no.CurrentHealth == health && Ring(p) == "1/3",
                        "Cancel: windows " + o.Windows + ", exalted " + Exalted(no) + ", magicka " + Mana(p) + ", " + Attack(no) + "/" + no.CurrentHealth);
                    ServerCard yes = f.Create(MournholdPilgrim, me, GameZoneName.Hand);
                    f.Mana(me, cost + 3);
                    o = PlayAndAnswer(f, yes, 1, me, Confirm);
                    Require(o.Windows == 1 && Exalted(yes) && Mana(p) == 0 && Attack(yes) == power + 2 && yes.CurrentHealth == health + 2,
                        "Confirm: windows " + o.Windows + ", exalted " + Exalted(yes) + ", magicka " + Mana(p) + ", " + Attack(yes) + "/" + yes.CurrentHealth);
                }
            });
            test("exalt-choice-comes-before-summon-inquisitor-and-saryoni", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    // Grand Inquisitor: Exalt's +3/+3 comes first, so its Summon can destroy a creature with more power than its own base
                    ServerCard inquisitor = f.Create(Inquisitor, me, GameZoneName.Hand);
                    int basePower = Attack(inquisitor);
                    ServerCard big = f.CreateIn(Crab, 1 - me, GameZoneName.CreatureBoard, 0);
                    f.Event(delegate { big.SetAttribute(AttributeType.Attack, basePower + 1); });
                    f.Mana(me, Cost(inquisitor) + 4);
                    Outcome o = PlayAndAnswer(f, inquisitor, 0, me, Confirm);
                    Require(o.Windows == 1 && Exalted(inquisitor) && Attack(inquisitor) == basePower + 3, "Inquisitor Exalt: windows " + o.Windows + ", power " + Attack(inquisitor));
                    Require(big.CurrentGameZoneName != GameZoneName.CreatureBoard, "Inquisitor's Summon didn't destroy a " + (basePower + 1) + "-power creature after Exalt (it is in " + big.CurrentGameZoneName + ")");
                    // Saryoni: Exalted gains all three blessings instead of the Summon choice; not Exalted gets the Summon choice
                    ServerCard exalted = f.Create(Saryoni, me, GameZoneName.Hand);
                    f.Mana(me, Cost(exalted) + 3);
                    o = PlayAndAnswer(f, exalted, 1, me, Confirm);
                    Require(o.Windows == 1 && o.OtherWindows == 0 && Exalted(exalted), "Saryoni Exalted: Exalt windows " + o.Windows + ", other windows " + o.OtherWindows);
                    ServerCard plain = f.Create(Saryoni, me, GameZoneName.Hand);
                    f.Mana(me, Cost(plain) + 3);
                    o = PlayAndAnswer(f, plain, 1, me, Cancel);
                    Require(o.Windows == 1 && o.OtherWindows == 1 && !Exalted(plain), "Saryoni declined: Exalt windows " + o.Windows + ", other windows " + o.OtherWindows);
                }
            });
            test("exalt-temple-conjurer-needs-an-open-spot", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    for (int n = 0; n < 4; n++) f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                    for (int n = 0; n < 3; n++) f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 1);
                    ServerCard full = f.Create(Conjurer, me, GameZoneName.Hand);
                    f.Mana(me, Cost(full) + 3);
                    Outcome o = PlayAndAnswer(f, full, 1, me, Confirm);
                    Require(o.Windows == 0 && !Exalted(full) && Mana(s.Players[me]) == 3, "Conjurer filling the last spot: windows " + o.Windows + ", magicka " + Mana(s.Players[me]));
                }
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard open = f.Create(Conjurer, me, GameZoneName.Hand);
                    f.Mana(me, Cost(open) + 3);
                    int before = f.BoardCount(me);
                    Outcome o = PlayAndAnswer(f, open, 0, me, Confirm);
                    Require(o.Windows == 1 && Exalted(open) && f.BoardCount(me) == before + 2, "Conjurer with room: windows " + o.Windows + ", board " + before + " -> " + f.BoardCount(me));
                }
            });
            test("exalt-temple-patriarch-free-exalts-unchanged", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard pilgrim = f.CreateIn(MournholdPilgrim, me, GameZoneName.CreatureBoard, 0);
                    ServerCard clockwork = f.CreateIn(ClockworkPilgrim, me, GameZoneName.CreatureBoard, 1);
                    int p1 = Attack(pilgrim), p2 = Attack(clockwork);
                    ServerCard patriarch = f.Create(Patriarch, me, GameZoneName.Hand);
                    f.Mana(me, Cost(patriarch) + 3);
                    Outcome o = PlayAndAnswer(f, patriarch, 0, me, Cancel);
                    Require(o.Windows == 0, "Temple Patriarch's free Exalts opened " + o.Windows + " Exalt windows");
                    Require(Exalted(pilgrim) && Exalted(clockwork) && Attack(pilgrim) == p1 + 2 && Attack(clockwork) == p2 + 2,
                        "free Exalts: Mournhold " + Exalted(pilgrim) + " " + p1 + "->" + Attack(pilgrim) + ", Clockwork " + Exalted(clockwork) + " " + p2 + "->" + Attack(clockwork));
                    Require(Mana(s.Players[me]) == 3, "free Exalts cost magicka: " + Mana(s.Players[me]) + " left of 3");
                }
            });
            test("exalt-quest-counts-each-paid-exalt-once", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ActiveQuest quest = new ActiveQuest { Owner = s.Players[me].NetId, Quest = new Quest() };
                    quest.Quest.Goal.Type = QuestGoalType.ExaltCount; quest.Quest.Goal.Value = 99;
                    s.ActiveQuests.Add(quest);
                    ServerCard paid = f.Create(MournholdPilgrim, me, GameZoneName.Hand);
                    f.Mana(me, Cost(paid) + 3);
                    PlayAndAnswer(f, paid, 0, me, Confirm);
                    Require(Exalted(paid) && quest.GetValueAddedDuringMatch() == 1, "a paid Exalt counted " + quest.GetValueAddedDuringMatch());
                    ServerCard declined = f.Create(MournholdPilgrim, me, GameZoneName.Hand);
                    f.Mana(me, Cost(declined) + 3);
                    PlayAndAnswer(f, declined, 1, me, Cancel);
                    Require(quest.GetValueAddedDuringMatch() == 1, "a declined Exalt counted: total " + quest.GetValueAddedDuringMatch());
                    ServerCard patriarch = f.Create(Patriarch, me, GameZoneName.Hand);
                    f.Mana(me, Cost(patriarch));
                    PlayAndAnswer(f, patriarch, 1, me, Cancel);
                    Require(Exalted(declined) && quest.GetValueAddedDuringMatch() == 3,
                        "Temple Patriarch Exalts both Pilgrims for free (1 paid + 2 free): total " + quest.GetValueAddedDuringMatch() + ", expected 3");
                }
            });
            // Head note on ENG-70 + ENG-80: the held-back Summon of an Exalt card and the Assemble raise of a Factotum never
            // both fire for one play nor swallow each other, in either order (each card on the board when the other is played).
            test("exalt-and-assemble-next-to-each-other-both-orders", delegate {
                const int Conduit = -1211373635;
                Harmony probe = new Harmony("local.tesl.offline.tests.exalt-assemble");
                MethodInfo direct = AccessTools.Method(typeof(ServerEffectUtilities), "TriggerDirectEffectEvent");
                probe.Patch(direct, new HarmonyMethod(typeof(ExaltTests).GetMethod("RecordRaise", BindingFlags.Static | BindingFlags.Public)), null, null, null, null);
                try
                {
                    // Factotum on the board first, then the Exalt card, confirmed.
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                        ServerCard factotum = f.Create(Conduit, me, GameZoneName.CreatureBoard);
                        ServerCard pilgrim = f.Create(MournholdPilgrim, me, GameZoneName.Hand);
                        int fPower = Attack(factotum);
                        Ring(f, me, 0, 3); f.Mana(me, 30);
                        raisedTypes.Clear();
                        Outcome o = PlayAndAnswer(f, pilgrim, 1, me, Confirm);
                        int summons = Count(EffectTriggerType.Summon, pilgrim), assembles = Count(EffectTriggerType.Assemble, null);
                        Require(o.Windows == 1 && o.OtherWindows == 0 && Exalted(pilgrim) && pilgrim.CurrentGameZoneName == GameZoneName.CreatureBoard
                            && summons == 1 && assembles == 0 && Attack(factotum) == fPower,
                            "Exalt card next to a Factotum: Exalt windows " + o.Windows + ", other windows " + o.OtherWindows + ", exalted " + Exalted(pilgrim)
                            + ", zone " + pilgrim.CurrentGameZoneName + ", its Summon raised " + summons + ", Assemble raised " + assembles + ", Factotum power " + fPower + " -> " + Attack(factotum));
                        // Then a Factotum next to the Exalted card: one Assemble window (first option, +1 power), no Exalt window. The Factotum
                        // already on the board keeps its power: the original Assemble graphs name only the hand and the deck.
                        ServerCard second = f.Create(Conduit, me, GameZoneName.Hand);
                        int sPower = Attack(second), pPower = Attack(pilgrim);
                        f.Mana(me, 30);
                        raisedTypes.Clear();
                        o = PlayAndAnswer(f, second, 0, me, Confirm);
                        summons = Count(EffectTriggerType.Summon, second); assembles = Count(EffectTriggerType.Assemble, second);
                        Require(o.Windows == 0 && o.OtherWindows == 1 && summons == 1 && assembles == 1 && Attack(second) == sPower + 1
                            && Attack(factotum) == fPower && Attack(pilgrim) == pPower,
                            "Factotum next to an Exalted card: Exalt windows " + o.Windows + ", Assemble windows " + o.OtherWindows + ", Summon raised " + summons
                            + ", Assemble raised " + assembles + ", played Factotum " + sPower + " -> " + Attack(second) + ", other Factotum " + fPower + " -> " + Attack(factotum)
                            + ", Exalt card " + pPower + " -> " + Attack(pilgrim));
                    }
                    // Exalt card (an unplayed one in hand too, magicka to pay it) while a Factotum is played: no Exalt window appears.
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                    {
                        Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                        f.Create(MournholdPilgrim, me, GameZoneName.Hand);
                        ServerCard factotum = f.Create(Conduit, me, GameZoneName.Hand);
                        Ring(f, me, 1, 3); f.Mana(me, 30);
                        raisedTypes.Clear();
                        Outcome o = PlayAndAnswer(f, factotum, 0, me, Confirm);
                        int summons = Count(EffectTriggerType.Summon, factotum), assembles = Count(EffectTriggerType.Assemble, factotum);
                        Require(o.Windows == 0 && o.OtherWindows == 1 && summons == 1 && assembles == 1 && Ring(s.Players[me]) == "1/3",
                            "Factotum with an Exalt card in hand: Exalt windows " + o.Windows + ", Assemble windows " + o.OtherWindows + ", Summon raised " + summons
                            + ", Assemble raised " + assembles + ", ring " + Ring(s.Players[me]));
                    }
                }
                finally { raisedTypes.Clear(); probe.Unpatch(direct, HarmonyPatchType.Prefix, probe.Id); }
            });
            test("exalt-ai-plays-the-card-and-exalts", delegate {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                {
                    Simulation s = f.Sim; int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard card = f.Create(ClockworkPilgrim, me, GameZoneName.Hand);
                    f.Mana(me, Cost(card) + 3); f.Refresh(me);
                    Decision play = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                    Require(play.Type == CcgRpc.DecisionType.Play && play.ActorCardNetUid == card.NetUid.Id, "the AI didn't play Clockwork City Pilgrim: " + play.Type);
                    Outcome o = PlayAndAnswer(f, card, play.LaneIndex, me, -1);
                    Require(o.Windows == 1 && Exalted(card) && Mana(s.Players[me]) == 0, "the AI's answer: windows " + o.Windows + ", exalted " + Exalted(card) + ", magicka " + Mana(s.Players[me]));
                }
            });
        }

        private sealed class Outcome { public int Windows, OtherWindows; }

        // A real play through the decision step; Exalt windows are answered with `answer` (-1: the AI's own answer),
        // other card-choice windows with their first choice, target prompts with the first target.
        private static Outcome PlayAndAnswer(OriginalTargetedSummonTests.LifecycleFixture f, ServerCard card, int lane, int me, int answer)
        {
            Simulation s = f.Sim;
            f.Refresh(me);
            CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
            Decision decision = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = list.ListUid,
                ActorCardNetUid = card.NetUid.Id, TargetCardNetUid = CardNetUid.GetInvalid().Id, LaneIndex = lane };
            Require(CommandRestoration.ValidateDecision(decision, list, s.CardCatalog, s.Players[me]), "play is invalid: " + card.GetCardName() + " lane " + lane);
            s.PlayerServiceClients[me]._decisionMessages.Enqueue(decision);
            Outcome o = new Outcome();
            int lastList = -1;
            f.AutoAnswerTargets = false;
            try
            {
                f.Until(delegate {
                    if (s._turnStateStack.Count >= 2)
                    {
                        TurnState top = s._turnStateStack.Peek();
                        PlayerServiceClient client = s.PlayerServiceClients[top.ActivePlayerIndex];
                        if (top.CurrentCommandItem != null && top.CurrentSequence == null && client._decisionMessages.Count == 0
                            && top.CurrentCommandItem.CommandList.ListUid != lastList)
                        {
                            CardCommandList prompt = top.CurrentCommandItem.CommandList;
                            CardCommandState window = null;
                            foreach (CardCommandState c in prompt.ValidCommands)
                                if (c.CustomCardUiEnum != 0 && (c.ValidCardCommandMask & (int)CardCommand.EffectGroupChoice) != 0) window = c;
                            if (window != null)
                            {
                                lastList = prompt.ListUid;
                                Decision made;
                                if (window.CustomCardUiEnum == (int)CustomCardUiType.Exalt)
                                {
                                    o.Windows++;
                                    made = answer < 0 ? StrategicDecisionRestoration.ChooseDecision(s, prompt)
                                        : new Decision { Type = CcgRpc.DecisionType.CustomChoice, CommandUid = prompt.ListUid, CustomChoice = answer };
                                }
                                else { o.OtherWindows++; made = new Decision { Type = CcgRpc.DecisionType.CustomChoice, CommandUid = prompt.ListUid, CustomChoice = 0 }; }
                                Require(CommandRestoration.ValidateDecision(made, prompt, s.CardCatalog, s.Players[top.ActivePlayerIndex]), "the card-choice answer is invalid");
                                client._decisionMessages.Enqueue(made);
                            }
                            else { f.AutoAnswerTargets = true; f.AnswerTargetPrompt(); f.AutoAnswerTargets = false; }
                        }
                    }
                    return OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid;
                });
            }
            finally { f.AutoAnswerTargets = true; }
            return o;
        }

        private static readonly List<KeyValuePair<EffectTriggerType, ServerCard>> raisedTypes = new List<KeyValuePair<EffectTriggerType, ServerCard>>();
        public static void RecordRaise(ServerEffectUtilities.TriggerEvent triggerEvent)
        { raisedTypes.Add(new KeyValuePair<EffectTriggerType, ServerCard>(triggerEvent.Type, triggerEvent.Inciter)); }
        private static int Count(EffectTriggerType type, ServerCard by)
        { int n = 0; foreach (KeyValuePair<EffectTriggerType, ServerCard> r in raisedTypes) if (r.Key == type && (by == null || r.Value == by)) n++; return n; }
        private static void Ring(OriginalTargetedSummonTests.LifecycleFixture f, int me, int canUse, int left)
        { f.Event(delegate { f.Sim.Players[me].SetAttribute(AttributeType.CanUseRing, canUse); f.Sim.Players[me].SetAttribute(AttributeType.RingUsesLeft, left); }); }
        private static string Ring(PlayerState p) { return p.QueryAttribute(AttributeType.CanUseRing).Value + "/" + p.QueryAttribute(AttributeType.RingUsesLeft).Value; }
        private static int Mana(PlayerState p) { return p.QueryAttribute(AttributeType.Mana).Value; }
        private static int Cost(ServerCard c) { return c.QueryAttribute(AttributeType.ManaCost).Value; }
        private static int Attack(ServerCard c) { return c.QueryAttribute(AttributeType.Attack).Value; }
        private static bool Exalted(ServerCard c) { return c.QueryAttribute(AttributeType.Exalted).Value > 0; }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
