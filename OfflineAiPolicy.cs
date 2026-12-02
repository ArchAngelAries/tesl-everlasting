using System;
using System.Collections.Generic;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // Which decision-maker plays an AI seat. Every AI seat uses StrategicDecisionRestoration, except in AI strength
    // measurements (OfflineDeckGauntlet, tracker AGT-6), where a seat may play a baseline instead:
    //  - "random": a uniformly random legal move (ending the turn counts as one of them);
    //  - "greedy": the casual-player habit: play the most expensive card it can, attack the enemy avatar when it can, else
    //    the first legal option.
    // Baselines see exactly what the strategic AI sees: the native legal-move list. Fair by construction (no hidden
    // information); they use their own Random, never the match's RNG.
    public static class OfflineAiPolicy
    {
        public const string Strategic = "strategic", RandomPolicy = "random", Greedy = "greedy";
        private static readonly Dictionary<string, string> bySeatName = new Dictionary<string, string>();
        private static Simulation active;
        private static Random random = new Random(1);

        // Seats are named by PlayerState.Name (the PlayerDescription.PlayerName of the match start).
        public static void Set(Simulation sim, string seatA, string policyA, string seatB, string policyB, int seed)
        {
            active = sim; bySeatName.Clear();
            bySeatName[seatA] = Known(policyA); bySeatName[seatB] = Known(policyB);
            random = new Random(seed ^ 0x5eed);
        }

        public static void Clear() { active = null; bySeatName.Clear(); }

        public static string Known(string policy)
        {
            string p = string.IsNullOrEmpty(policy) ? Strategic : policy.Trim().ToLowerInvariant();
            if (p != Strategic && p != RandomPolicy && p != Greedy) throw new ArgumentException("Unknown AI policy: " + policy);
            return p;
        }

        public static Decision Choose(Simulation s, PlayerState p, CardCommandList commands)
        {
            string policy;
            if (active == s && p != null && p.Name != null && bySeatName.TryGetValue(p.Name, out policy) && policy != Strategic)
            {
                Decision d = Baseline(s, p, commands, policy == RandomPolicy);
                if (d != null) return d;
            }
            return StrategicDecisionRestoration.ChooseDecision(s, commands);
        }

        private static Decision Baseline(Simulation s, PlayerState p, CardCommandList commands, bool randomMoves)
        {
            Decision choice = OfflineConsumeChoices.Choose(commands);
            if (choice != null && CommandRestoration.ValidateDecision(choice, commands, s.CardCatalog, p)) return choice;
            List<Decision> plays = new List<Decision>(), attacks = new List<Decision>(), others = new List<Decision>();
            List<int> playCost = new List<int>();
            ServerCard enemyAvatar = null;
            foreach (PlayerState o in s.Players)
                if (o.NetId != p.NetId)
                    enemyAvatar = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, o.NetId, GameZoneName.AvatarBoard);
            foreach (CardCommandState c in commands.ValidCommands)
            {
                int mask = c.ValidCardCommandMask;
                if ((mask & (int)CardCommand.ChooseTarget) != 0)
                {
                    foreach (int t in c.PlayTargets) others.Add(New(commands, c, CcgRpc.DecisionType.Play, t));
                    foreach (BoardLaneTarget lane in c.LaneTargets) { Decision d = New(commands, c, CcgRpc.DecisionType.Play, CardNetUid.GetInvalid().Id); d.LaneTarget = lane; others.Add(d); }
                }
                if ((mask & (int)CardCommand.Attack) != 0)
                    foreach (int t in c.AttackTargets) attacks.Add(New(commands, c, CcgRpc.DecisionType.Attack, t));
                if ((mask & ((int)CardCommand.PlayToPosition | (int)CardCommand.PlayPositionless | (int)CardCommand.PlayToEquip | (int)CardCommand.PlayToLane)) != 0)
                {
                    ServerCard card = s.CardCatalog.FindServerCard(new CardNetUid(c.CardNetUid));
                    int cost = card == null ? 0 : card.QueryAttribute(AttributeType.ManaCost).Value;
                    List<int> lanes = new List<int>();
                    for (int lane = 0; lane < 4; lane++) if ((c.ValidBoardLanes & (1 << lane)) != 0) lanes.Add(lane);
                    if (lanes.Count == 0) lanes.Add(-1);
                    List<int> targets = new List<int>(c.PlayTargets); if (targets.Count == 0) targets.Add(CardNetUid.GetInvalid().Id);
                    List<int> equips = new List<int>(c.EquipTargets); if (equips.Count == 0) equips.Add(CardNetUid.GetInvalid().Id);
                    foreach (int lane in lanes) foreach (int t in targets) foreach (int e in equips)
                    {
                        Decision d = New(commands, c, CcgRpc.DecisionType.Play, t);
                        d.EquipCardNetUid = e;
                        if (lane >= 0) d.LaneIndex = lane;
                        if (c.LaneTargets.Count > 0) d.LaneTarget = c.LaneTargets[randomMoves ? random.Next(c.LaneTargets.Count) : 0];
                        plays.Add(d); playCost.Add(cost);
                        if (!randomMoves) break;   // greedy: the first lane/target is enough
                    }
                }
                if ((mask & (int)CardCommand.ActiveAbility) != 0)
                {
                    List<int> targets = new List<int>(c.ActiveAbilityTargets); if (targets.Count == 0) targets.Add(CardNetUid.GetInvalid().Id);
                    foreach (int t in targets) { Decision d = New(commands, c, CcgRpc.DecisionType.Activate, t); if (c.LaneTargets.Count > 0) d.LaneTarget = c.LaneTargets[0]; others.Add(d); }
                }
                if ((mask & (int)CardCommand.PlayToHand) != 0) others.Add(New(commands, c, CcgRpc.DecisionType.ToHand, CardNetUid.GetInvalid().Id));
            }
            Predicate<Decision> ok = delegate(Decision d) { return CommandRestoration.ValidateDecision(d, commands, s.CardCatalog, p); };
            if (randomMoves)
            {
                List<Decision> all = new List<Decision>();
                all.AddRange(plays); all.AddRange(attacks); all.AddRange(others);
                all = all.FindAll(ok);
                if (!commands.MustSelectCommand) all.Add(null);   // ending the turn / passing is one choice among the rest
                if (all.Count == 0) return null;
                Decision pick = all[random.Next(all.Count)];
                return pick ?? EndTurn(commands);
            }
            // greedy: the most expensive play, then an attack on the avatar, then any attack, then the first other option
            int best = -1;
            for (int i = 0; i < plays.Count; i++) if (ok(plays[i]) && (best < 0 || playCost[i] > playCost[best])) best = i;
            if (best >= 0) return plays[best];
            if (enemyAvatar != null) { Decision face = attacks.Find(delegate(Decision d) { return d.TargetCardNetUid == enemyAvatar.NetUid.Id && ok(d); }); if (face != null) return face; }
            Decision attack = attacks.Find(ok); if (attack != null) return attack;
            Decision other = others.Find(ok); if (other != null) return other;
            return commands.MustSelectCommand ? null : EndTurn(commands);
        }

        private static Decision EndTurn(CardCommandList commands)
        {
            return new Decision { CommandUid = commands.ListUid, Type = CcgRpc.DecisionType.NoCommand, ActorCardNetUid = CardNetUid.GetInvalid().Id,
                TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
        }

        private static Decision New(CardCommandList list, CardCommandState card, CcgRpc.DecisionType type, int target)
        {
            return new Decision { CommandUid = list.ListUid, Type = type, ActorCardNetUid = card.CardNetUid, TargetCardNetUid = target,
                EquipCardNetUid = CardNetUid.GetInvalid().Id };
        }
    }
}
