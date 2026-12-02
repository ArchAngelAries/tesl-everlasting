using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SparkleServices;
using SPTESL;

namespace OfflineEngine
{
    // ENG-45: a deck can hold cards the game doesn't have at the moment (their mod is off or was removed). The original
    // client never meets that case. Nothing here changes a deck, its count (TotalCardsWithGhosted) or what is saved.
    //  - The client deletes a deck that counts 0 cards: on Cancel, when quitting, and (after asking) on Done. Missing cards
    //    don't count, so a deck of only missing cards looked empty. Those three checks, and nothing else, now also look at
    //    the deck's own entries. A deck without entries is still empty.
    //  - The card list failed on a missing card after it had already shown the clicked deck's name, so the previous deck's
    //    cards stayed there. Missing cards are left out only while the list is drawn.
    public static class OfflineDeckGuards
    {
        public static void Install(Harmony harmony)
        {
            foreach (MethodBase check in EmptyChecks())
                harmony.Patch(check, null, null, Own("UseCardsForEmptyCheck"), null, null);
            MethodInfo draw = AccessTools.Method(typeof(DeckCardsOverview), "SetData");
            if (draw == null) throw new MissingMethodException("DeckCardsOverview", "SetData");
            harmony.Patch(draw, Own("HideMissing"), null, null, Own("ShowMissing"), null);
        }

        // The client's only "this deck is empty" checks; each reads the count once.
        internal static List<MethodBase> EmptyChecks()
        {
            List<MethodBase> checks = new List<MethodBase>();
            checks.Add(AccessTools.Method(typeof(SettingsManager), "ShowQuitConfirmationPopup"));
            checks.Add(AccessTools.Method(typeof(CollectionDeckBuilderWindow), "OnDeckBuilderDoneClicked"));
            foreach (Type closure in typeof(DeckEditorState).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))   // Cancel: after its refresh
                if (closure.Name.StartsWith("<HandleOnDeckEditCanceled>", StringComparison.Ordinal)) checks.Add(AccessTools.Method(closure, "<>m__0"));
            if (checks.Count != 3 || checks.Contains(null)) throw new InvalidOperationException("The client's empty deck checks differ: " + checks.Count + " found.");
            return checks;
        }

        private static HarmonyMethod Own(string name) { return new HarmonyMethod(AccessTools.Method(typeof(OfflineDeckGuards), name)); }

        private static IEnumerable<CodeInstruction> UseCardsForEmptyCheck(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo count = AccessTools.PropertyGetter(typeof(Inventory.Deck), "TotalCardsWithGhosted");
            MethodInfo own = AccessTools.Method(typeof(OfflineDeckGuards), "CardsForEmptyCheck");
            int found = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                MethodInfo called = instruction.operand as MethodInfo;
                bool mine = called == own;   // HarmonyX may run a transpiler more than once
                if (mine || called == count) found++;
                if (called != count) { yield return instruction; continue; }
                CodeInstruction replacement = new CodeInstruction(OpCodes.Call, own);   // never mutate the original instruction
                replacement.labels.AddRange(instruction.labels); replacement.blocks.AddRange(instruction.blocks);
                yield return replacement;
            }
            if (found != 1) throw new InvalidOperationException("An empty deck check reads the card count " + found + " times, expected once.");
        }

        // What the empty checks ask: the client's count, or the copies in the deck's own entries when it counts none.
        public static int CardsForEmptyCheck(Inventory.Deck deck)
        {
            int count = deck.TotalCardsWithGhosted;
            if (count != 0 || deck.cards == null) return count;
            foreach (Inventory.Deck.DeckCard c in deck.cards) if (c != null) count += c.numRegular + c.numPremium;
            return count;
        }

        private static void HideMissing(Inventory.Deck deck, ref List<Inventory.Deck.DeckCard> __state)
        {
            __state = null;
            if (deck == null || deck.cards == null || !deck.cards.Exists(Missing)) return;
            __state = deck.cards;
            deck.cards = deck.cards.FindAll(delegate(Inventory.Deck.DeckCard c) { return !Missing(c); });
        }

        // A finalizer: the deck gets its own list back even if drawing fails.
        private static void ShowMissing(Inventory.Deck deck, List<Inventory.Deck.DeckCard> __state)
        { if (__state != null) deck.cards = __state; }

        private static bool Missing(Inventory.Deck.DeckCard c) { return c == null || GameManager.Instance.GetCard(c.typeHash) == null; }
    }
}
