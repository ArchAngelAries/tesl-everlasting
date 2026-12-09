using System;
using System.Collections.Generic;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // ENG-129 (Nexus bug 1188507: the Oblivion Gate has no shackled look and can attack when it holds an item). The Gate's card
    // text says "Immune to Silence. Permanently Shackled." Its original graph does that with an aura named "shackle": while the
    // Gate is on the Board it sets Freeze 1 and PermFreeze 1 on itself unless it has ImmuneToFreeze. Our reconstructed Gate
    // (OriginalOblivionGateRules) left that aura out, so a Gate had PermFreeze 0: no shackled look (the client draws it from
    // PermFreeze) and an item made it able to attack. The aura is now part of the reconstruction.
    public static class ShackleTests
    {
        private const int Crab = 620729069, Vanguard = 1759297880, Greatsword = -1969527019;
        // Census (data/original-rules): the production cards whose original graph has an aura that sets (Set or, for Porcia, Add) PermFreeze on Self. All
        // seven also say "permanently Shackled" in their own text. Oblivion Gate; Ordinator of the Almsivi (unless you have an
        // Exalted creature); Craven Conscript (unless equipped); Captive Swims-at-Night; Porcia, Imprisoned Blademaster (two ids;
        // until her lane has no other friendly creature); Vigilant Ancestor.
        private static readonly int[] SelfShackled = { OriginalOblivionGateRules.Gate, -872676268, 1366329424, -1744369801, 1514162262, 193048141, -1173040636 };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("eng129-gate-shackle-aura-matches-the-original-graph", delegate { MatchesOriginal(config); });
            test("eng129-self-shackled-census", delegate { Census(config); });
            for (int s = 0; s < 2; s++)
            {
                int seat = s;
                test("eng129-invaded-gate-is-permanently-shackled-seat" + seat, delegate { InvadedGate(config, seat); });
            }
        }

        private static bool SetsPermFreezeOnSelf(AuraEnchantment e)
        {
            bool sets = false, self = false;
            foreach (EnchantmentAttributeModification m in e.Enchantment.AttributeModifications)
                if (m.AttributeName == AttributeType.PermFreeze && (m.ModificationType == EnchantmentAttributeModificationType.Set || m.ModificationType == EnchantmentAttributeModificationType.Add) && m.Value > 0) sets = true;
            foreach (ICardConditionalExpression c in e.Selectors)
            {
                CardConditionals.CardRoleType role = c as CardConditionals.CardRoleType;
                if (role != null && role.Check == CardConditionals.CardRoleType.Requirement.Is && role.Role == CardRole.Self) self = true;
            }
            return sets && self;
        }

        private static void MatchesOriginal(GameConfiguration config)
        {
            Card original = OriginalGraphRules.Original(OriginalOblivionGateRules.Gate);
            Require(original != null && original.Auras != null, "Fixture: the Gate's original graph is absent.");
            Aura shackle = original.Auras.Find(delegate(Aura a) { return a.NameForEditor == "shackle"; });
            Require(shackle != null, "Fixture: the Gate's original graph has no shackle aura.");
            string want = OriginalGraphDescriber.Auras(new List<Aura> { shackle }), built = OriginalGraphDescriber.Auras(new List<Aura> { OriginalOblivionGateRules.ShackleAura() });
            CardRequirements.ZoneRequirement zone = shackle.CardRequirements.Count == 1 ? shackle.CardRequirements[0] as CardRequirements.ZoneRequirement : null;
            Require(zone != null && zone.LhsCard == CardRole.Self && zone.Conditional.Check == CardConditionals.Zone.Requirement.IsIn && zone.Conditional.ZoneTypeMask.Bits == GameZoneType.Board,
                "The original shackle aura's requirement is not 'Self is on the Board'.");
            Card installed = config.FindCardById(OriginalOblivionGateRules.Gate);
            bool present = installed.Auras.Exists(delegate(Aura a) { return OriginalGraphDescriber.Auras(new List<Aura> { a }) == want; });
            UnityEngine.Debug.Log("ENG-129 SHACKLE AURA: original " + want + " | built " + built + " | on the installed Gate " + present);
            Require(built == want, "The built shackle aura differs from the original: " + built + " vs " + want);
            Require(present, "The installed Oblivion Gate does not carry the shackle aura.");
        }

        private static void Census(GameConfiguration config)
        {
            List<int> found = new List<int>();
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                {
                    if (card == null || !card.Production) continue;
                    Card original = OriginalGraphRules.Original(card.ResourceId.Id);
                    if (original == null || original.Auras == null) continue;
                    foreach (Aura a in original.Auras)
                        foreach (AuraEnchantment e in a.EnchantmentsToApply)
                            if (SetsPermFreezeOnSelf(e) && !found.Contains(card.ResourceId.Id)) found.Add(card.ResourceId.Id);
                }
            StringBuilder log = new StringBuilder("ENG-129 CENSUS: production cards whose original graph sets PermFreeze on Self: " + found.Count);
            List<string> wrong = new List<string>();
            foreach (int id in found) if (Array.IndexOf(SelfShackled, id) < 0) wrong.Add("unexpected " + id);
            foreach (int id in SelfShackled) if (!found.Contains(id)) wrong.Add("missing " + id);
            // Each on my board in the left lane beside a Mudcrab (Porcia stays shackled while another friendly creature shares her lane).
            for (int s = 0; s < 2; s++)
                foreach (int id in SelfShackled)
                    using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
                    {
                        if (s == 1) f.EndTurn();
                        int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                        f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                        ServerCard c = f.CreateIn(id, me, GameZoneName.CreatureBoard, 0);
                        Settle(f);
                        log.Append("\n  seat ").Append(s).Append(' ').Append(c.GetCardName()).Append(" (").Append(id).Append("): ").Append(State(c));
                        if (c.QueryAttribute(AttributeType.PermFreeze).Value <= 0 || c.QueryAttribute(AttributeType.Freeze).Value <= 0) wrong.Add(c.GetCardName() + " (" + id + ") seat " + s + " not shackled: " + State(c));
                    }
            UnityEngine.Debug.Log(log.ToString());
            Require(wrong.Count == 0, string.Join("; ", wrong.ToArray()));
        }

        private static void InvadedGate(GameConfiguration config, int seat)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Crab))
            {
                if (seat == 1) f.EndTurn();
                int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex, enemy = 1 - me;
                PlayerState player = f.Sim.Players[me], opponent = f.Sim.Players[enemy];
                PlayFromHand(f, Vanguard, me, null);
                List<ServerCard> gates = f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.OblivionGate); }, player.NetId, GameZoneName.CreatureBoard);
                Require(gates.Count == 1, "Fixture: Invade made " + gates.Count + " Gates.");
                ServerCard gate = gates[0];
                StringBuilder log = new StringBuilder("ENG-129 GATE seat " + seat + ": made by Invade: " + State(gate));
                Require(Shackled(gate), "A Gate made by Invade is not permanently Shackled: " + State(gate));
                f.EndTurn(); f.EndTurn();
                bool bare = CommandRestoration.CanAttack(f.Sim.CardCatalog, player, opponent, gate);
                log.Append("; my next turn, power 0: ").Append(State(gate)).Append(", can attack ").Append(bare);
                Require(!bare && Shackled(gate), "Gate at power 0 on my next turn: " + State(gate) + ", can attack " + bare);
                PlayFromHand(f, Greatsword, me, gate);
                bool armed = CommandRestoration.CanAttack(f.Sim.CardCatalog, player, opponent, gate);
                log.Append("; with Heirloom Greatsword: ").Append(State(gate)).Append(", can attack ").Append(armed);
                Require(gate.QueryAttribute(AttributeType.Attack).Value > 0, "Fixture: the Greatsword did not reach the Gate: " + State(gate));
                Require(!armed && Shackled(gate), "Gate with Heirloom Greatsword: " + State(gate) + ", can attack " + armed);
                PlayFromHand(f, Vanguard, me, null);
                gates = f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.OblivionGate); }, player.NetId, GameZoneName.CreatureBoard);
                log.Append("; second Invade: ").Append(gates.Count).Append(" Gate(s), ").Append(State(gate));
                Require(gates.Count == 1 && gates[0] == gate && gate.QueryAttribute(AttributeType.OblivionGateLevel).Value == 2, "A second Invade did not level the same Gate to 2: " + gates.Count + " Gates, " + State(gate));
                Require(Shackled(gate), "The levelled Gate is not Shackled: " + State(gate));
                f.Event(delegate { CardActions.Silence.StaticExecuteSingleTarget(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), null, gate, player, -1); });
                Settle(f);
                log.Append("; after Silence: ").Append(State(gate)).Append(", ImmuneToSilence ").Append(gate.QueryAttribute(AttributeType.ImmuneToSilence).Value);
                Require(Shackled(gate) && gate.QueryAttribute(AttributeType.ImmuneToSilence).Value > 0, "Silence took the Gate's shackle: " + State(gate));
                Require(!CommandRestoration.CanAttack(f.Sim.CardCatalog, player, opponent, gate), "The Gate can attack after Silence.");
                UnityEngine.Debug.Log(log.ToString());
            }
        }

        private static void PlayFromHand(OriginalTargetedSummonTests.LifecycleFixture f, int id, int me, ServerCard wielder)
        {
            ServerCard card = f.Create(id, me, GameZoneName.Hand);
            f.Mana(me, 30); f.Refresh(me);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            if (wielder == null) f.PlayCreatureLane(card, 0, me); else f.PlayEquip(card, wielder, me);
            Settle(f);
        }

        private static bool Shackled(ServerCard c) { return c.QueryAttribute(AttributeType.PermFreeze).Value > 0 && c.QueryAttribute(AttributeType.Freeze).Value > 0; }
        private static string State(ServerCard c)
        {
            return "power " + c.QueryAttribute(AttributeType.Attack).Value + ", Freeze " + c.QueryAttribute(AttributeType.Freeze).Value + ", PermFreeze " + c.QueryAttribute(AttributeType.PermFreeze).Value
                + ", level " + c.QueryAttribute(AttributeType.OblivionGateLevel).Value + ", lane " + c.CurrentLaneIndex;
        }
        private static void Settle(OriginalTargetedSummonTests.LifecycleFixture f)
        {
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
            for (int tick = 0; tick < 8; tick++) LifecycleRestoration.FixedUpdate(f.Sim);
            f.Until(delegate { return OriginalTargetedSummonTests.Ready(f.Sim); });
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
