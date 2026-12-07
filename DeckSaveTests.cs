using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-49: the client's own Inventory.SaveDeck when the save fails (its request answers with an error at once here). The
    // fix is looked up by name, so this also builds without it.
    public static class DeckSaveTests
    {
        public static void Run(Action<string, Action> test)
        {
            test("eng49-a-failed-save-keeps-the-decks-and-the-changes", delegate {
                Fixed(delegate {
                    GameObject host = new GameObject("eng49-test"); host.SetActive(false);
                    object http = AccessTools.Field(typeof(HTTPUtils), "_instance").GetValue(null);
                    try
                    {
                        AccessTools.Field(typeof(HTTPUtils), "_instance").SetValue(null, null);   // every request fails at once
                        Inventory inventory = host.AddComponent<Inventory>();
                        Inventory.Deck other = Deck(1, "Other"), edited = Deck(2, "Changed"); edited.isDirty = true;
                        Inventory.InventoryDesc desc = new Inventory.InventoryDesc { decks = new List<Inventory.Deck> { other, edited }, cardTypes = new List<Inventory.CardType>() };
                        AccessTools.Field(typeof(Inventory), "_inventoryDescription").SetValue(inventory, desc);
                        bool? saved = null;
                        inventory.SaveDeck(edited, delegate(bool ok) { saved = ok; });
                        Require(saved == false, "The save reported " + (saved == null ? "nothing" : saved.ToString()));
                        Require(inventory.InventoryDescription == desc && desc.decks.Count == 2 && desc.decks[1] == edited, "The decks were thrown away.");
                        Require(edited.isDirty && edited.cards.Count == 1, "The unsaved change was lost.");
                        // nothing to save is still a success without a request
                        saved = null; other.isDirty = false;
                        inventory.SaveDeck(other, delegate(bool ok) { saved = ok; });
                        Require(saved == true, "An unchanged deck: " + saved);
                    }
                    finally
                    {
                        AccessTools.Field(typeof(HTTPUtils), "_instance").SetValue(null, http);
                        UnityEngine.Object.DestroyImmediate(host);
                    }
                });
            });
            test("eng49-a-working-save-moves-the-deck-to-the-front-as-before", delegate {
                Type fix = typeof(DeckSaveTests).Assembly.GetType("OfflineEngine.OfflineDeckSave");
                Require(fix != null, "No fix.");
                GameObject host = new GameObject("eng49-test"); host.SetActive(false);
                try
                {
                    Inventory inventory = host.AddComponent<Inventory>();
                    Inventory.Deck other = Deck(1, "Other"), edited = Deck(2, "Changed"); edited.isDirty = true;
                    Inventory.InventoryDesc desc = new Inventory.InventoryDesc { decks = new List<Inventory.Deck> { other, edited } };
                    AccessTools.Field(typeof(Inventory), "_inventoryDescription").SetValue(inventory, desc);
                    System.Reflection.MethodInfo finish = AccessTools.Method(fix, "Finish");
                    Require((bool)finish.Invoke(null, new object[] { inventory, edited, ResultCode.Ok }), "A working save reported a failure.");
                    Require(!edited.isDirty && desc.decks.Count == 2 && desc.decks[0] == edited && desc.decks[1] == other, "Order: " + desc.decks[0].id + ", " + desc.decks[1].id);
                }
                finally { UnityEngine.Object.DestroyImmediate(host); }
            });
            test("eng49-a-missing-client-member-is-named-at-startup", delegate {
                Named("Target", typeof(Inventory), "SaveDeck");
                Named("Target", typeof(DeckEditorState), "HandleOnDeckSaved");
                Named("Getter", typeof(Inventory), "EndPoint");
                Named("Getter", typeof(Inventory), "AuthToken");
            });
            test("eng49-a-refused-write-changes-neither-the-file-nor-memory", delegate {
                // what the save service relies on: both the replace and the copy fail while the file is locked
                string dir = Path.Combine(Path.GetTempPath(), "everlasting-test-" + Guid.NewGuid().ToString("N"));
                try
                {
                    string path = Path.Combine(dir, "player-state.json");
                    OfflinePlayerState state = new OfflinePlayerState(path);
                    state.Mutate(delegate(OfflinePlayerStateData d) { d.gold = 1; });
                    string before = File.ReadAllText(path), error = null;
                    using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                        try { state.Mutate(delegate(OfflinePlayerStateData d) { d.gold = 2; }); } catch (Exception e) { error = e.GetType().Name; }
                    Require(error != null, "The locked write was reported as saved.");
                    Require(state.Snapshot().gold == 1 && File.ReadAllText(path) == before, "Memory " + state.Snapshot().gold + ", file changed " + (File.ReadAllText(path) != before));
                    state.Mutate(delegate(OfflinePlayerStateData d) { d.gold = 3; });
                    Require(new OfflinePlayerState(path).Snapshot().gold == 3, "The next save did not work.");
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
        }

        private static void Fixed(Action body)
        {
            Type fix = typeof(DeckSaveTests).Assembly.GetType("OfflineEngine.OfflineDeckSave");
            Harmony harmony = new Harmony("local.tesl.offline.tests.decksave");
            try
            {
                if (fix != null) AccessTools.Method(fix, "Install").Invoke(null, new object[] { harmony });
                body();
            }
            finally { harmony.UnpatchSelf(); }
        }

        private static Inventory.Deck Deck(long id, string name)
        {
            return new Inventory.Deck { id = id, UnlocalizedName = name,
                cards = new List<Inventory.Deck.DeckCard> { new Inventory.Deck.DeckCard { typeHash = 101, numRegular = 3 } } };
        }

        // The real client has each one; a type that doesn't have it stops with that exact name.
        private static void Named(string helper, Type type, string name)
        {
            Type fix = typeof(DeckSaveTests).Assembly.GetType("OfflineEngine.OfflineDeckSave");
            Require(fix != null, "No fix.");
            System.Reflection.MethodInfo find = AccessTools.Method(fix, helper);
            Require(find != null, "No " + helper + " check at startup.");
            Require(find.Invoke(null, new object[] { type, name }) != null, "The client has no " + name + ".");
            string error = "";
            try { find.Invoke(null, new object[] { typeof(object), name }); }
            catch (System.Reflection.TargetInvocationException e) { error = e.InnerException is MissingMethodException ? e.InnerException.Message : e.InnerException.GetType().Name; }
            Require(error.IndexOf(name, StringComparison.Ordinal) >= 0, "A missing " + name + " gives: '" + error + "'");
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
