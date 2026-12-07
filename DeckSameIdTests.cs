using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using HarmonyLib;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // Optional: two saved decks with one id. The client finds decks by id, so it always means the first one.
    public static class DeckSameIdTests
    {
        public static void Run(Action<string, Action> test)
        {
            test("sameid-a-delete-removes-the-first-deck-only", delegate {
                string dir = Path.Combine(Path.GetTempPath(), "everlasting-test-" + Guid.NewGuid().ToString("N"));
                try
                {
                    OfflinePlayerState state = new OfflinePlayerState(Path.Combine(dir, "player-state.json"));
                    state.Mutate(delegate(OfflinePlayerStateData d) { d.decks.Add(Deck(3, 1)); d.decks.Add(Deck(5, 2)); d.decks.Add(Deck(3, 3)); });
                    OfflineLocalServices services = (OfflineLocalServices)FormatterServices.GetUninitializedObject(typeof(OfflineLocalServices));
                    Dictionary<string, OfflineLocalServices.Handler> routes = new Dictionary<string, OfflineLocalServices.Handler>(StringComparer.OrdinalIgnoreCase);
                    AccessTools.Field(typeof(OfflineLocalServices), "routes").SetValue(services, routes);
                    OfflineInventoryService.Register(services, state);
                    routes["inventory/deleteDeck"]("POST", "inventory/deleteDeck", JsonUtility.ToJson(new Inventory.InventoryDeleteDeckRequest { deckId = 3 }));
                    List<Inventory.Deck> left = state.Snapshot().decks;
                    if (left.Count != 2 || left[0].id != 5 || left[1].id != 3 || left[1].cards[0].numRegular != 3)
                        throw new InvalidOperationException("Left after one delete: " + left.Count + " decks.");
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
        }

        private static Inventory.Deck Deck(long id, int copies)
        {
            return new Inventory.Deck { id = id, UnlocalizedName = "Deck",
                cards = new List<Inventory.Deck.DeckCard> { new Inventory.Deck.DeckCard { typeHash = 101, numRegular = copies } } };
        }
    }
}
