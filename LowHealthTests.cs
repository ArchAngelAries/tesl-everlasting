using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AGT-10 change 5 (low health). When the enemy's creatures together have at least the AI's health in power, the AI is one
    // enemy turn from dying: a Guard in the lane of the threat, removal of a threatening creature, and an attack that trades with it
    // come before a bigger creature or an attack on the enemy's face. Each case is tested both ways: at 4 health, and at full
    // health on the same board (unchanged choice).
    public static class LowHealthTests
    {
        private const int Siege = -1921374145, Ravager = -33546008, Tiger = 134431766, Leviathan = 1427457192, Firebolt = -1865755971,
            Minotaur = -1951249314, FlameAtronach = 2111793965,
            Writ = -1665155366;   // Graystone Ravager 4/1; Senche-Tiger 4/7 Guard; Minotaur 3/2 Charge

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("agt10-low-health-guard-before-a-bigger-creature", delegate { Guard(config, true); });
            test("agt10-low-health-full-health-bigger-creature-first", delegate { Guard(config, false); });
            test("agt10-low-health-removal-before-a-bigger-creature", delegate { Removal(config, true); });
            test("agt10-low-health-full-health-creature-before-removal", delegate { Removal(config, false); });
            test("agt10-low-health-trade-with-the-threat-not-face", delegate { Trade(config, true); });
            test("agt10-low-health-full-health-attacks-face", delegate { Trade(config, false); });
            test("agt10-low-health-guard-not-writ", delegate { GuardNotWrit(config); });
            test("agt10-low-health-later-triggers-no-bonus", delegate { LaterTriggers(config); });
        }

        // Enemy Graystone Ravager 4/1 in the left lane; the AI holds Senche-Tiger (Guard) and Swamp Leviathan.
        private static void Guard(GameConfiguration config, bool low)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                f.CreateIn(Ravager, 1 - me, GameZoneName.CreatureBoard, 0);
                ServerCard tiger = f.Create(Tiger, me, GameZoneName.Hand), leviathan = f.Create(Leviathan, me, GameZoneName.Hand);
                Decision d = Decide(f, me, low);
                string said = Said(s, d);
                UnityEngine.Debug.Log("AGT-10 LOW-HEALTH guard (" + (low ? "4 health" : "full health") + "): " + said);
                if (low) Require(d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == tiger.NetUid.Id && d.LaneIndex == 0, "At 4 health the Guard does not go into the threatened lane first: " + said);
                else Require(d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == leviathan.NetUid.Id, "At full health the bigger creature is not played first: " + said);
            }
        }

        // Enemy Graystone Ravager 4/1; the AI holds Firebolt (2 damage) and Swamp Leviathan.
        private static void Removal(GameConfiguration config, bool low)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard ravager = f.CreateIn(Ravager, 1 - me, GameZoneName.CreatureBoard, 0);
                ServerCard bolt = f.Create(Firebolt, me, GameZoneName.Hand), leviathan = f.Create(Leviathan, me, GameZoneName.Hand);
                Decision d = Decide(f, me, low);
                string said = Said(s, d);
                UnityEngine.Debug.Log("AGT-10 LOW-HEALTH removal (" + (low ? "4 health" : "full health") + "): " + said);
                if (low) Require(d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == bolt.NetUid.Id && d.TargetCardNetUid == ravager.NetUid.Id, "At 4 health Firebolt is not cast at the Ravager first: " + said);
                else Require(d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == leviathan.NetUid.Id, "At full health the creature is not played first: " + said);
            }
        }

        // The AI's Minotaur (Charge) and an enemy Flame Atronach 5/3 in the left lane; nothing in the AI's hand but the fixture's own.
        private static void Trade(GameConfiguration config, bool low)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard minotaur = f.CreateIn(Minotaur, me, GameZoneName.CreatureBoard, 0);
                ServerCard atronach = f.CreateIn(FlameAtronach, 1 - me, GameZoneName.CreatureBoard, 0);
                Decision d = Decide(f, me, low);
                string said = Said(s, d);
                UnityEngine.Debug.Log("AGT-10 LOW-HEALTH trade (" + (low ? "4 health" : "full health") + "): " + said);
                Require(d.Type == CcgRpc.DecisionType.Attack && d.ActorCardNetUid == minotaur.NetUid.Id, "The Minotaur does not attack: " + said);
                if (low) Require(d.TargetCardNetUid == atronach.NetUid.Id, "At 4 health the Minotaur does not attack the Flame Atronach: " + said);
                else Require(d.TargetCardNetUid == f.Avatar(1 - me).NetUid.Id, "At full health the Minotaur does not attack the face: " + said);
            }
        }

        // Writ of Execution destroys at the start of the caster's NEXT turn, so it does not stop the enemy's attack in between. At 4
        // health against the Ravager the AI holds Writ and Senche-Tiger (Guard): the Guard goes into the threatened lane, and
        // Writ's score is the same with the low-health rule on and off on this board.
        private static void GuardNotWrit(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                f.CreateIn(Ravager, 1 - me, GameZoneName.CreatureBoard, 0);
                ServerCard tiger = f.Create(Tiger, me, GameZoneName.Hand), writ = f.Create(Writ, me, GameZoneName.Hand);
                Decision d = Decide(f, me, true);
                string said = Said(s, d);
                double low = WritScore(s, writ, me, true), full = WritScore(s, writ, me, false);
                UnityEngine.Debug.Log("AGT-10 LOW-HEALTH guard not Writ: " + said + "; Writ score low " + low + ", full " + full);
                Require(!double.IsNegativeInfinity(low), "Fixture: Writ of Execution has no candidate.");
                Require(low == full, "Writ of Execution scores " + low + " with the low-health rule on and " + full + " with it off.");
                Require(d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == tiger.NetUid.Id && d.LaneIndex == 0, "At 4 health the Guard does not go into the threatened lane first: " + said);
            }
        }

        // Writ's best candidate score from GatherPlays (as the decision census reads it), with the low-health flag set as given.
        private static double WritScore(Simulation sim, ServerCard card, int seat, bool lowHealth)
        {
            const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
            Type t = typeof(StrategicDecisionRestoration);
            TurnState turn = sim._turnStateStack.Peek();
            CardCommandList list = turn.CurrentCommandItem.CommandList;
            int playMask = (int)t.GetField("PlayMask", Hidden).GetValue(null);
            CardCommandState command = null;
            foreach (CardCommandState c in list.ValidCommands) if (c.CardNetUid == card.NetUid.Id && (c.ValidCardCommandMask & playMask) != 0) command = c;
            Require(command != null, "Fixture: no play command for Writ of Execution.");
            FieldInfo flag = t.GetField("lowHealth", Hidden);
            Type candidate = t.GetNestedType("Candidate", BindingFlags.NonPublic);
            IList candidates = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(candidate));
            flag.SetValue(null, lowHealth);
            try { t.GetMethod("GatherPlays", Hidden).Invoke(null, new object[] { candidates, sim, turn, list, command, card, sim.Players[seat], sim.Players[1 - seat] }); }
            finally { flag.SetValue(null, false); }
            double best = double.NegativeInfinity;
            foreach (object c in candidates) best = Math.Max(best, (double)candidate.GetField("Score").GetValue(c));
            return best;
        }

        // A creature's Pilfer, Slay, Veteran and Last Gasp (scored at half when it is played) act later, on an attack or a death, not
        // before the enemy's next attack, so the low-health bonus must not reach them. Every production creature with one of these
        // (no target, no choice window), without a Summon and without Guard, is scored as a play with the rule on and off on a board
        // of two enemy Graystone Ravagers 4/1: the score must be the same.
        private static void LaterTriggers(GameConfiguration config)
        {
            SortedDictionary<int, Card> cards = new SortedDictionary<int, Card>();
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                {
                    if (card == null || !card.Production || card.Definition != "Creature" || card.TriggeredEffects == null || cards.ContainsKey(card.ResourceId.Id)) continue;
                    bool later = false, summon = false;
                    foreach (TriggeredEffect t in card.TriggeredEffects)
                    {
                        if (t == null) continue;
                        if (t.TriggerType == EffectTriggerType.Summon) summon = true;
                        if ((t.TriggerType == EffectTriggerType.Pilfer || t.TriggerType == EffectTriggerType.Slay || t.TriggerType == EffectTriggerType.Veteran
                            || t.TriggerType == EffectTriggerType.LastGaspTrigger) && t.CustomUiType == CustomCardUiType.None && t.ClientTargetingType == PlayTargetingType.NoTarget) later = true;
                    }
                    if (later && !summon) cards[card.ResourceId.Id] = card;
                }
            Require(cards.Count > 0, "Setup: no creature with a later trigger.");
            List<string> moved = new List<string>();
            int scored = 0;
            foreach (KeyValuePair<int, Card> pair in cards)
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
                {
                    Simulation s = f.Sim;
                    int me = s._turnStateStack.Peek().ActivePlayerIndex;
                    f.CreateIn(Ravager, 1 - me, GameZoneName.CreatureBoard, 0); f.CreateIn(Ravager, 1 - me, GameZoneName.CreatureBoard, 1);
                    ServerCard card = f.Create(pair.Key, me, GameZoneName.Hand);
                    if (card.QueryAttribute(AttributeType.Taunt).Value > 0) continue;
                    f.Mana(me, 30); f.Refresh(me);
                    f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                    double low = PlayScore(s, card, me, true), full = PlayScore(s, card, me, false);
                    if (double.IsNegativeInfinity(low) && double.IsNegativeInfinity(full)) continue;
                    scored++;
                    if (low != full) moved.Add(pair.Value.Name + " (" + pair.Key + ") " + full + " -> " + low);
                }
            UnityEngine.Debug.Log("AGT-10 LOW-HEALTH later triggers: " + cards.Count + " creatures, " + scored + " scored, " + moved.Count + " moved: " + string.Join("; ", moved.ToArray()));
            Require(scored > 0, "Setup: no creature was scored.");
            Require(moved.Count == 0, moved.Count + " of " + scored + " creatures score their later triggers with the low-health bonus: " + string.Join("; ", moved.ToArray()));
        }

        private static double PlayScore(Simulation sim, ServerCard card, int seat, bool lowHealth)
        {
            const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
            Type t = typeof(StrategicDecisionRestoration);
            TurnState turn = sim._turnStateStack.Peek();
            CardCommandList list = turn.CurrentCommandItem.CommandList;
            int playMask = (int)t.GetField("PlayMask", Hidden).GetValue(null);
            CardCommandState command = null;
            foreach (CardCommandState c in list.ValidCommands) if (c.CardNetUid == card.NetUid.Id && (c.ValidCardCommandMask & playMask) != 0) command = c;
            if (command == null) return double.NegativeInfinity;
            FieldInfo flag = t.GetField("lowHealth", Hidden);
            Type candidate = t.GetNestedType("Candidate", BindingFlags.NonPublic);
            IList candidates = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(candidate));
            flag.SetValue(null, lowHealth);
            try { t.GetMethod("GatherPlays", Hidden).Invoke(null, new object[] { candidates, sim, turn, list, command, card, sim.Players[seat], sim.Players[1 - seat] }); }
            finally { flag.SetValue(null, false); }
            double best = double.NegativeInfinity;
            foreach (object c in candidates) best = Math.Max(best, (double)candidate.GetField("Score").GetValue(c));
            return best;
        }

        private static Decision Decide(OriginalTargetedSummonTests.LifecycleFixture f, int me, bool low)
        {
            Simulation s = f.Sim;
            if (low)
            {
                int down = f.Avatar(me).CurrentHealth - 4;
                f.Event(delegate { f.Avatar(me).ModifyCurrentHealth(-down, null, DecisionRestoration.State(s, s._turnStateStack.Peek()), true); });
                Require(f.Avatar(me).CurrentHealth == 4, "Fixture: the AI's health is " + f.Avatar(me).CurrentHealth + ", not 4.");
            }
            f.Mana(me, 30); f.Refresh(me);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
            return StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
        }

        private static string Said(Simulation s, Decision d)
        {
            ServerCard actor = d.ActorCardNetUid == 0 ? null : s.CardCatalog.FindDynamicCard(new CardNetUid(d.ActorCardNetUid));
            ServerCard target = d.TargetCardNetUid == 0 ? null : s.CardCatalog.FindDynamicCard(new CardNetUid(d.TargetCardNetUid));
            return d.Type + " " + (actor == null ? "-" : actor.GetCardName()) + (target == null ? "" : " at " + target.GetCardName()) + " lane " + d.LaneIndex;
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
