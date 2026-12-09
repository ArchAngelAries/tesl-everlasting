using System.Collections.Generic;
using HarmonyLib;
using SPTESL;

namespace OfflineEngine
{
    // ENG-72: WhenCardSlays, the broadcast twin of the direct Slay event. Nothing in the shipped client raises it (the original
    // server did), so Sweet Roll, Test the Poison, Alisanne Dupre, Brotherhood Sanctuary and Weeding the Garden never fired.
    // Their original graphs all read Inciter = the card that killed, EventTarget = the dead card (the roles of Slay).
    // Raised at the game's five kill sites (where it raises Slay), once per death: when a creature goes from alive to dying with
    // a killer that isn't itself. Never keyed on "Slay was raised": Brotherhood Sanctuary raises Slay itself (RunDirectTrigger).
    // Turn rule (head's choice): EveryKill = true raises it on either player's turn (Alisanne, Sanctuary and Weeding check the
    // turn in their own graphs; Sweet Roll and Test the Poison don't); false raises it only where Slay fires.
    public static class OfflineSlayEvents
    {
        public static bool EveryKill = true;
        public static int Raised;   // events raised so far (tests)
        // Tests: when not null, each raised event is added here, with the dead card's zone at that moment.
        public static List<Raise> Record;
        public class Raise { public ServerCard Killer, Dead; public GameZoneName DeadZone; }
        // Deaths already announced; a card leaves the set once it is alive again (a returned or reused card).
        private static readonly HashSet<ServerCard> announced = new HashSet<ServerCard>();
        // Destroy kills and discards in one call and raises Slay between the two, so its deaths are announced at the discard
        // (DecisionRestoration.DiscardCards calls BeforeDiscard): the dead card is still on the board, as it is for Slay.
        private static readonly Dictionary<ServerCard, ServerCard> pendingKiller = new Dictionary<ServerCard, ServerCard>();

        public static void Install(Harmony harmony)
        {
            Patch(harmony, AccessTools.Method(typeof(CardActions.Damage), "StaticExecuteSingleTarget"), "DamagePrefix", "DamagePostfix");
            Patch(harmony, AccessTools.Method(typeof(CardActions.Destroy), "StaticExecuteSingleTarget"), "DestroyOnePrefix", "DestroyOnePostfix");
            Patch(harmony, AccessTools.Method(typeof(CardActions.Destroy), "StaticExecute"), "DestroyManyPrefix", "DestroyManyPostfix");
            Patch(harmony, AccessTools.Method(typeof(ServerCard), "AddEnchantment"), "CardPrefix", "CardPostfix");
            Patch(harmony, AccessTools.Method(typeof(ServerCard), "RecalculateEnchantmentsWithTriggers"), "CardPrefix", "CardPostfix");
        }
        private static void Patch(Harmony harmony, System.Reflection.MethodBase original, string prefix, string postfix)
        {
            if (original == null) throw new System.MissingMethodException("OfflineSlayEvents: kill site missing for " + prefix);
            harmony.Patch(original, new HarmonyMethod(typeof(OfflineSlayEvents).GetMethod(prefix)), new HarmonyMethod(typeof(OfflineSlayEvents).GetMethod(postfix)), null, null, null);
        }

        // Alive (a creature not yet dying) before the kill site ran; forgets an old announcement for a card that is alive again.
        private static bool Alive(ServerCard card)
        {
            if (card == null || card.IsDying()) return false;
            announced.Remove(card);
            return card.HasSubtype(CardSubtype.Creature);
        }
        private static void After(ServerEffectUtilities.TriggerGameState gs, ServerCard killer, ServerCard dead)
        {
            if (killer == null || dead == null || killer == dead || !dead.IsDying() || announced.Contains(dead)) return;
            if (!EveryKill)
            {
                PlayerState owner = gs.Players.Find(delegate(PlayerState p) { return p.NetId == killer.OwnerNetId; });
                if (!((owner != null && owner.IsMyTurn) || killer.QueryAttribute(AttributeType.SlayOnBothTurns).Value > 0)) return;
            }
            if (announced.Count > 4096) announced.Clear();   // dead cards of past matches; a new death is never in it
            announced.Add(dead);
            Raised++;
            if (Record != null) { Raise r = new Raise(); r.Killer = killer; r.Dead = dead; r.DeadZone = dead.CurrentGameZoneName; Record.Add(r); }
            ServerEffectUtilities.TriggerEffectEvent(gs, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.WhenCardSlays, killer, dead, gs.Players));
        }

        public static void BeforeDiscard(ServerEffectUtilities.TriggerGameState gs, List<ServerCard> discards)
        {
            if (pendingKiller.Count == 0 || discards == null) return;
            foreach (ServerCard c in discards.ToArray())
            {
                ServerCard killer;
                if (c != null && pendingKiller.TryGetValue(c, out killer)) { pendingKiller.Remove(c); After(gs, killer, c); }
            }
        }
        // A Destroy that ended without discarding its target (nothing to announce if the target isn't dying).
        private static void Flush(ServerEffectUtilities.TriggerGameState gs, ServerCard dead)
        {
            ServerCard killer;
            if (pendingKiller.TryGetValue(dead, out killer)) { pendingKiller.Remove(dead); After(gs, killer, dead); }
        }

        public static void DamagePrefix(ServerCard target, out bool __state) { __state = Alive(target); }
        public static void DamagePostfix(ServerEffectUtilities.TriggerGameState gameState, ServerCard actingCard, ServerCard target, bool __state)
        { if (__state) After(gameState, actingCard, target); }

        // Destroy's Slay also requires the target on the board.
        public static void DestroyOnePrefix(ServerCard targetCard, ServerCard actingCard, out bool __state)
        {
            __state = targetCard != null && targetCard.CurrentGameZoneType == GameZoneType.Board && Alive(targetCard);
            if (__state) pendingKiller[targetCard] = actingCard;
        }
        public static void DestroyOnePostfix(ServerEffectUtilities.TriggerGameState gameState, ServerCard targetCard, bool __state)
        { if (__state) Flush(gameState, targetCard); }

        public static void DestroyManyPrefix(List<ServerCard> targets, ServerCard actingCard, out List<ServerCard> __state)
        {
            __state = new List<ServerCard>();
            if (targets != null) foreach (ServerCard c in targets) if (c != null && c.CurrentGameZoneType == GameZoneType.Board && Alive(c)) { __state.Add(c); pendingKiller[c] = actingCard; }
        }
        public static void DestroyManyPostfix(ServerEffectUtilities.TriggerGameState gameState, List<ServerCard> __state)
        { foreach (ServerCard c in __state) Flush(gameState, c); }

        // AddEnchantment and RecalculateEnchantmentsWithTriggers: the card itself dies (a health-lowering enchantment).
        public static void CardPrefix(ServerCard __instance, out bool __state) { __state = Alive(__instance); }
        public static void CardPostfix(ServerCard __instance, ServerEffectUtilities.TriggerGameState gameState, ServerCard actingCard, bool __state)
        { if (__state) After(gameState, actingCard, __instance); }
    }
}
