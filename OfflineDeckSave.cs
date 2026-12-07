using System;
using System.Reflection;
using HarmonyLib;
using Pixelplacement;
using SparkleServices;
using SPTESL;

namespace OfflineEngine
{
    // ENG-49: a deck save that fails (the profile file is locked or read-only, the disk is full). The original client then
    // threw its whole inventory away, failed before it showed the deck list again, and lost the player's changes: no decks,
    // no Back button. Now the deck stays open with its changes under the game's own "save failed" message, so Done can be
    // pressed again and Cancel still goes back to the saved deck. A save that works is unchanged.
    public static class OfflineDeckSave
    {
        private static MethodInfo endPointGetter, authTokenGetter;

        public static void Install(Harmony harmony)
        {
            // All four are found before anything is patched; startup stops with the name of the one that is missing.
            MethodInfo save = Target(typeof(Inventory), "SaveDeck"), saved = Target(typeof(DeckEditorState), "HandleOnDeckSaved");
            endPointGetter = Getter(typeof(Inventory), "EndPoint");
            authTokenGetter = Getter(typeof(Inventory), "AuthToken");
            harmony.Patch(save, Own("SaveDeck"), null, null, null, null);
            harmony.Patch(saved, Own("StayOnFailure"), null, null, null, null);
        }

        internal static MethodInfo Target(Type type, string name)
        {
            MethodInfo method = AccessTools.Method(type, name);
            if (method == null) throw new MissingMethodException(type.Name, name);
            return method;
        }

        internal static MethodInfo Getter(Type type, string name)
        {
            MethodInfo getter = AccessTools.PropertyGetter(type, name);
            if (getter == null) throw new MissingMethodException(type.Name, name + " (property)");
            return getter;
        }

        private static HarmonyMethod Own(string name) { return new HarmonyMethod(AccessTools.Method(typeof(OfflineDeckSave), name)); }

        // Inventory.SaveDeck, except that a failure keeps the decks in memory (the deck stays marked as changed).
        private static bool SaveDeck(Inventory __instance, Inventory.Deck deck, Action<bool> callback)
        {
            if (!deck.isDirty) return true;   // nothing to save: the client's own answer
            if (!Singleton<ServicesManager>.Instance.AvailabilityManager.CanCall(AvailabilityManager.ServiceEnum.Inventory, new AvailabilityManager.ServiceEnum[0], false)) { callback(false); return false; }
            string endPoint = (string)endPointGetter.Invoke(__instance, null);
            string token = (string)authTokenGetter.Invoke(__instance, null);
            HTTPUtils.Post<Inventory.Deck, Inventory.SaveResult>(deck, endPoint, "saveDeck_v2", token, delegate(Inventory.SaveResult result) {
                callback(Finish(__instance, deck, result.resultCode)); });
            return false;
        }

        internal static bool Finish(Inventory inventory, Inventory.Deck deck, ResultCode code)
        {
            if (code != ResultCode.Ok) return false;
            deck.isDirty = false;
            if (inventory.InventoryDescription != null)
            {
                inventory.InventoryDescription.decks.Remove(deck);
                inventory.InventoryDescription.decks.Insert(0, deck);
            }
            return true;
        }

        // The client's own message, without its refresh (which would replace the changed deck) and without leaving the editor.
        private static bool StayOnFailure(bool success)
        {
            if (success) return true;
            LocalizationManager text = LocalizationManager.Instance;
            Singleton<TutorialTextBoxManager>.Instance.SetAlpha(0f);
            Singleton<WinManager>.Instance.Popup.Show(text.GetText("deckbuilder.ui.saveFailed.header"), null, text.GetText("deckbuilder.ui.saveFailed.body"), (string)null,
                text.GetText(LocalizationKeys.Common_Dialog_Ok), null, true, true, null, null, delegate { Singleton<TutorialTextBoxManager>.Instance.SetAlpha(1f); });
            return false;
        }
    }
}
