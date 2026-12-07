using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SparkleServices;

namespace OfflineEngine
{
    // ENG-45, repeated cards: the original client fails on a deck that lists one card twice, and then shows no deck at all.
    // The deck's list in memory gets one entry per card, with every regular and premium copy; nothing is written. The next
    // time the player saves that deck, it is written that way. (Putting the list back after each set-up is not possible:
    // the client edits the first entry of a card, so removing a premium copy that is in the second one would save -1.)
    public static class OfflineDeckRepeats
    {
        public static void Install(Harmony harmony)
        {
            harmony.Patch(Target(typeof(Inventory.Deck), "SetupForEdit"),
                new HarmonyMethod(AccessTools.Method(typeof(OfflineDeckRepeats), "Combine")), null, null, null, null);
        }

        // Startup stops with the name of what the client doesn't have.
        internal static MethodInfo Target(Type type, string name)
        {
            MethodInfo method = AccessTools.Method(type, name);
            if (method == null) throw new MissingMethodException(type.Name, name);
            return method;
        }

        private static void Combine(Inventory.Deck __instance) { CombineEntries(__instance.cards); }

        internal static void CombineEntries(List<Inventory.Deck.DeckCard> cards)
        {
            if (cards == null) return;
            Dictionary<int, Inventory.Deck.DeckCard> first = new Dictionary<int, Inventory.Deck.DeckCard>();
            for (int i = 0; i < cards.Count; i++)
            {
                Inventory.Deck.DeckCard kept, c = cards[i];
                if (c == null) continue;   // never dropped here
                if (!first.TryGetValue(c.typeHash, out kept)) { first.Add(c.typeHash, c); continue; }
                kept.numRegular += c.numRegular; kept.numPremium += c.numPremium;
                cards.RemoveAt(i--);
            }
        }
    }
}
