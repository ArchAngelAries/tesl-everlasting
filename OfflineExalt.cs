using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-70: Exalt. The original server's offer step isn't in the client; the cards' own data does the rest
    // (PrepareExalt / PrepareExaltWithRing open the Exalt window; Confirm runs PayExaltCost and sets ShouldExalt;
    // the Exalt trigger's effects need ShouldExalt > 0 and set Exalted). What this file adds:
    // - the offer, on a play from the hand only: PrepareExalt when the magicka left pays ExaltCost, PrepareExaltWithRing
    //   when it is exactly 1 short and the Ring can be used (native UseRing would otherwise fail and still set ShouldExalt);
    // - the order: the choice runs first (front of the queue), then Exalt (only if confirmed) and the card's Summon are
    //   raised together, so the cards' sort orders decide between them (ai's ENG-70 study, section 2.6).
    // Not offered (not confirmed for the original, the narrowest choice): Prophecy and Betray plays, effect summons,
    // copies, starting boards. Temple Patriarch's free Exalts don't come through here and are unchanged.
    public static class OfflineExalt
    {
        private static readonly List<ServerCard> held = new List<ServerCard>();

        public static EffectTriggerType? Offer(PlayerState player, ServerCard card)
        {
            if (player == null || card == null || card.TriggeredEffects == null) return null;
            int cost = card.QueryAttribute(AttributeType.ExaltCost).Value;
            if (cost <= 0) return null;
            int mana = player.QueryAttribute(AttributeType.Mana).Value;
            EffectTriggerType type;
            if (mana >= cost) type = EffectTriggerType.PrepareExalt;
            else if (mana + 1 == cost && player.QueryAttribute(AttributeType.CanUseRing).Value > 0
                && player.QueryAttribute(AttributeType.RingUsesLeft).Value > 0) type = EffectTriggerType.PrepareExaltWithRing;
            else return null;
            foreach (TriggeredEffect t in card.TriggeredEffects) if (t != null && t.TriggerType == type) return type;
            return null;
        }

        // Called by the play step in place of raising Summon. True: the choice is queued and Summon waits for it.
        public static bool BeginPlay(ServerEffectUtilities.TriggerGameState gs, PlayerState player, ServerCard card)
        {
            EffectTriggerType? type = Offer(player, card);
            if (type == null) return false;
            ServerEffectUtilities.TriggerQueues queues = gs.TriggerQueues;
            int before = queues.Pending.Count, active = queues.Active.Count;
            if (!ServerEffectUtilities.TriggerDirectEffectEvent(gs, new ServerEffectUtilities.TriggerEvent(type.Value, card, gs.Players))) return false;
            // Front of the queue: plays start with an empty queue, so the choice runs before anything else waiting.
            List<ServerEffectUtilities.TriggerContext> prepared = new List<ServerEffectUtilities.TriggerContext>();
            for (int i = queues.Pending.Count - 1; i >= before; i--)
                if (queues.Pending[i].EffectOwner == card && queues.Pending[i].TriggeredEffect.TriggerType == type.Value)
                { prepared.Insert(0, queues.Pending[i]); queues.Pending.RemoveAt(i); }
            if (prepared.Count > 0 || queues.Active.Count > active)
            {
                List<ServerEffectUtilities.TriggerContext> rest = new List<ServerEffectUtilities.TriggerContext>(queues.Active);
                queues.Active.Clear();
                foreach (ServerEffectUtilities.TriggerContext c in prepared) queues.Active.Enqueue(c);
                foreach (ServerEffectUtilities.TriggerContext c in rest) queues.Active.Enqueue(c);
            }
            held.Add(card);
            return true;
        }

        public static bool IsHeld(ServerCard card) { return card != null && held.Contains(card); }

        // Called by the effect pump whenever a queued context is finished or dropped; does nothing for other triggers.
        public static void AfterChoice(ServerEffectUtilities.TriggerGameState gs, ServerEffectUtilities.TriggerContext context)
        {
            if (context.TriggeredEffect == null || (context.TriggeredEffect.TriggerType != EffectTriggerType.PrepareExalt
                && context.TriggeredEffect.TriggerType != EffectTriggerType.PrepareExaltWithRing)) return;
            ServerCard card = context.EffectOwner;
            if (!held.Remove(card)) return;
            if (card.QueryAttribute(RareAttributeType.ShouldExalt).Value > 0)
                ServerEffectUtilities.TriggerDirectEffectEvent(gs, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.Exalt, card, gs.Players));
            if (card.HasSubtype(CardSubtype.Creature) || card.HasSubtype(CardSubtype.Support))
                ServerEffectUtilities.TriggerDirectEffectEvent(gs, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.Summon, card, gs.Players));
        }

        public static void Reset() { held.Clear(); }
    }
}
