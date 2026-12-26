using System.Collections.Generic;
using HarmonyLib;
using SPTESL;

namespace OfflineEngine
{
    // Reconstructed item ability routing. Installed item text uses creature keywords ("Summon: Give the wielder Cover",
    // "Slay: ...", "Pilfer: ...") that act through the wielder; the shipped client has no server routing for them. Native
    // ServerEffectUtilities.TriggerDirectEffectEventFromCard runs one card's triggers with another card as the acting card,
    // so an item's effects resolve as its wielder ("self"/"the wielder", "this lane").
    //  - Summon: when the item is played and equipped (OfflineItemTriggers.AfterEquipPlay, called from the play sequence).
    //  - Slay / Pilfer / Veteran / Last Gasp: whenever the wielder's own direct trigger of that type fires.
    public static class OfflineItemTriggers
    {
        private static readonly EffectTriggerType[] Forwarded = { EffectTriggerType.Slay, EffectTriggerType.Pilfer, EffectTriggerType.Veteran, EffectTriggerType.LastGaspTrigger };
        [System.ThreadStatic] private static bool forwarding;

        public static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(ServerEffectUtilities), "TriggerDirectEffectEvent"), null,
                new HarmonyMethod(typeof(OfflineItemTriggers).GetMethod("DirectPostfix")), null, null, null);
        }

        public static List<ServerCard> ItemsOf(ServerCardCatalog catalog, ServerCard wielder)
        {
            return catalog.GatherCardList(delegate(ServerCard x) { return x != wielder && x.HasSubtype(CardSubtype.Item) && x.ItemTarget == wielder.InstanceId; });
        }

        public static void DirectPostfix(ServerEffectUtilities.TriggerGameState gameState, ServerEffectUtilities.TriggerEvent triggerEvent, ref bool __result)
        {
            ServerCard wielder = triggerEvent.Inciter;
            if (forwarding || wielder == null || System.Array.IndexOf(Forwarded, triggerEvent.Type) < 0 || !wielder.HasSubtype(CardSubtype.Creature)) return;
            forwarding = true;
            try
            {
                foreach (ServerCard item in ItemsOf(gameState.CardCatalog, wielder))
                {
                    if (item.TriggeredEffects.Count == 0) continue;
                    // ENG-60: a Last Gasp that finds the item's own discard copy (IsDiscardCopy, Self: Heirloom Greatsword and Gateslayer Axe
                    // "return to your hand", Stolen Pants re-equips itself) acts as the item. With the wielder as Self it found the
                    // wielder's discard copy, so the creature came back instead of the weapon.
                    ServerEffectUtilities.TriggerEvent e = triggerEvent.Type == EffectTriggerType.LastGaspTrigger && OwnCopyLastGasp(item.TriggeredEffects)
                        ? new ServerEffectUtilities.TriggerEvent(EffectTriggerType.LastGaspTrigger, item, gameState.Players) : triggerEvent;
                    if (ServerEffectUtilities.TriggerDirectEffectEventFromCard(gameState, e, item)) __result = true;
                }
            }
            finally { forwarding = false; }
        }

        // An item's own Summon ability when it is played onto a creature (equip or Mobilize).
        public static void AfterEquipPlay(ServerEffectUtilities.TriggerGameState gs, ServerCard item, ServerCard wielder, List<PlayerState> players)
        {
            if (item == null || wielder == null || item.TriggeredEffects.Count == 0) return;
            ServerCard self = CopiesWielderKeywords(item) || UsesItemAsSelf(item.TriggeredEffects) ? item : wielder;
            ServerEffectUtilities.TriggerDirectEffectEventFromCard(gs, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.Summon, self, players), item);
        }

        // An item that gives its wielder's keywords to others (Mentor's Ring, ENG-43) copies them from the creature "equipped with
        // Self", so Self must be the item: with the wielder as Self nothing was equipped with it, and nothing was copied.
        private static bool CopiesWielderKeywords(ServerCard item)
        {
            foreach (TriggeredEffect t in item.TriggeredEffects)
                if (t != null && t.TriggerType == EffectTriggerType.Summon && t.EffectGroup != null)
                    foreach (Effect e in t.EffectGroup.Effects)
                        foreach (CardEffectAction a in e.CardActions)
                        {
                            CardActions.CopyAllKeywords copy = a.Action as CardActions.CopyAllKeywords;
                            if (copy != null && copy.CopyFromSelectors.Exists(delegate(ICardConditionalExpression x) {
                                CardConditionals.IsEquippedWith equipped = x as CardConditionals.IsEquippedWith;
                                return equipped != null && equipped.Item == CardRole.Self; })) return true;
                        }
            return false;
        }

        // ENG-26, ENG-27 (the safe rule; no card IDs): a Summon that looks for the creature "equipped with Self" needs the item as Self,
        // because with the wielder as Self nothing is equipped with it, so that part does nothing (Throne Aligned didn't shackle; Bone Bow
        // didn't ask for a target). An item keeps its wielder as Self if:
        //  1. every such check is inside an action that only plays a visual effect (PlayCustomFx; Stendarr's Hammer);
        //  2. (removed by ENG-43: a Summon that uses its wielder as the effect source and also checks "equipped with Self", Sword of the
        //     Inferno, gets the item too; CommandRestoration.ValidCardTarget then keeps the item as Self for its target. A flagged Summon
        //     without that check never reaches this rule, so it keeps the wielder as before);
        //  3. (removed by ENG-60: a Last Gasp that finds the item's own discard copy now acts as the item, so Stolen Pants' Summon gets the item too); or
        //  4. a Summon checks a lane against Self without UseItemOwner (InSameLane): an equipped item is on the item board, so no creature
        //     would be in its lane.
        // Other triggers (Slay, Pilfer, Veteran, Last Gasp) still use the wielder.
        public static bool UsesItemAsSelf(List<TriggeredEffect> triggers)
        {
            if (triggers == null) return false;
            bool needed = false;
            foreach (TriggeredEffect t in triggers)
            {
                if (t == null || t.TriggerType != EffectTriggerType.Summon) continue;
                Found found = Scan(t);
                if (found.SameLane) return false;                                      // 4
                if (found.Checks == 0) continue;                                       // no check outside visual effects in this Summon (1)
                needed = true;
            }
            return needed;
        }

        // ENG-43: true when an item effect's own rule (its target selectors or effects) checks "equipped with Self" outside visual
        // effects, the same check UsesItemAsSelf counts. Rule data is shared and unchanging, so each selector list is walked once.
        private static readonly Dictionary<object, bool> named = new Dictionary<object, bool>(new SameObject<object>());
        public static bool NamesEquippedSelf(List<Effect> effects, List<DecisionConditionalExpression> selectors)
        {
            object key = (object)selectors ?? effects;
            if (key == null) return false;
            bool result;
            lock (named)
            {
                if (named.TryGetValue(key, out result)) return result;
                Found found = new Found();
                Walk(selectors, false, found, new Dictionary<object, bool>(new SameObject<object>()), 0);
                Walk(effects, false, found, new Dictionary<object, bool>(new SameObject<object>()), 0);
                result = found.Checks > 0;
                named[key] = result;
            }
            return result;
        }

        // ENG-60: true when one of the item's Last Gasps looks for the item's own discard copy (IsDiscardCopy, Self).
        public static bool OwnCopyLastGasp(List<TriggeredEffect> triggers)
        {
            if (triggers == null) return false;
            foreach (TriggeredEffect t in triggers)
                if (t != null && t.TriggerType == EffectTriggerType.LastGaspTrigger && Scan(t).OwnCopy) return true;
            return false;
        }

        // ENG-149: true when one of the card's move triggers links the discard copy of the card that moved (IsDiscardCopy, Inciter:
        // Hannibal Traven learns an action from its copy in the discard pile).
        public static bool LinksInciterCopy(List<TriggeredEffect> triggers)
        {
            if (triggers == null) return false;
            foreach (TriggeredEffect t in triggers)
                if (t != null && t.TriggerType == EffectTriggerType.WhenCardMoveComplete && Scan(t).InciterCopy) return true;
            return false;
        }

        private sealed class Found { public int Checks; public bool SameLane, OwnCopy, InciterCopy; }

        // A trigger's rule objects are shared, unchanging data (each card copies the references), so each is walked once.
        private static readonly Dictionary<TriggeredEffect, Found> scans = new Dictionary<TriggeredEffect, Found>(new SameObject<TriggeredEffect>());
        private static Found Scan(TriggeredEffect t)
        {
            Found found;
            lock (scans)
            {
                if (scans.TryGetValue(t, out found)) return found;
                found = new Found();
                Walk(t, false, found, new Dictionary<object, bool>(new SameObject<object>()), 0);
                scans[t] = found;
            }
            return found;
        }

        private sealed class SameObject<T> : IEqualityComparer<T> where T : class
        {
            public bool Equals(T a, T b) { return object.ReferenceEquals(a, b); }
            public int GetHashCode(T o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
        }

        // Every public field of the loaded rule objects, however deep (the rules are plain data; visited objects are skipped).
        private static void Walk(object o, bool fx, Found found, Dictionary<object, bool> seen, int depth)
        {
            if (o == null || depth > 40 || o is string || o.GetType().IsPrimitive || o.GetType().IsEnum) return;
            if (seen.ContainsKey(o)) return;
            seen[o] = true;
            CardConditionals.IsEquippedWith equipped = o as CardConditionals.IsEquippedWith;
            if (equipped != null && equipped.Item == CardRole.Self && !fx) found.Checks++;
            CardConditionals.InSameLane lane = o as CardConditionals.InSameLane;
            if (lane != null && lane.OtherCard == CardRole.Self && !lane.UseItemOwner) found.SameLane = true;
            CardConditionals.IsDiscardCopy copy = o as CardConditionals.IsDiscardCopy;
            if (copy != null && copy.Role == CardRole.Self && copy.Check == CardConditionals.IsDiscardCopy.Requirement.Is) found.OwnCopy = true;
            if (copy != null && copy.Role == CardRole.Inciter && copy.Check == CardConditionals.IsDiscardCopy.Requirement.Is) found.InciterCopy = true;
            CardEffectAction action = o as CardEffectAction;
            if (action != null && action.Action is CardActions.PlayCustomFx) fx = true;
            System.Collections.IEnumerable list = o as System.Collections.IEnumerable;
            if (list != null)
            {
                foreach (object item in list) Walk(item, fx, found, seen, depth + 1);
                return;
            }
            if (o.GetType().Assembly != typeof(TriggeredEffect).Assembly) return;
            foreach (System.Reflection.FieldInfo field in o.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                Walk(field.GetValue(o), fx, found, seen, depth + 1);
        }
    }
}
