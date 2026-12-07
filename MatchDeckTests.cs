using System;
using System.Collections.Generic;
using SparkleServices;
using SPTESL;

namespace OfflineEngine
{
    // ENG-50: a saved deck with a card the game doesn't have now (its mod is off or removed) starts a match with the cards
    // it really has, and only when they are enough. Through EventDeck; the player's deck uses the same code.
    public static class MatchDeckTests
    {
        private const int Absent = 987654321;

        public static void Run(Action<string, Action> test)
        {
            test("eng50-fifty-known-cards-and-a-missing-one-start-without-it", delegate {
                Build(50, 1, delegate(Func<global::Deck> build, Func<int> savedEntries) {
                    int before = savedEntries();
                    global::Deck d = build();
                    Require(d.Size == 50 && d.GetCardCount(Absent) == 0, "The match deck has " + d.Size + " cards, " + d.GetCardCount(Absent) + " of them unknown (SeedCard refuses the match).");
                    Require(savedEntries() == before, "The saved deck changed.");
                });
            });
            test("eng50-forty-nine-known-cards-and-a-missing-one-do-not-start", delegate {
                Build(49, 1, delegate(Func<global::Deck> build, Func<int> savedEntries) {
                    string refused = null;
                    try { build(); } catch (Exception e) { refused = e.GetType().Name; }
                    Require(refused == "InvalidDeckException", "49 real cards: " + (refused ?? "the match started"));
                });
            });
            test("eng50-a-deck-of-only-missing-cards-does-not-start", delegate {
                Build(0, 60, delegate(Func<global::Deck> build, Func<int> savedEntries) {
                    string refused = null;
                    try { build(); } catch (Exception e) { refused = e.GetType().Name; }
                    Require(refused == "InvalidDeckException", "Only missing cards: " + (refused ?? "the match started"));
                });
            });
            test("eng50-decks-with-nothing-missing-are-untouched", delegate {
                // a short deck without missing cards is the client's to judge, exactly as before
                foreach (int n in new int[] { 3, 49, 50 })
                    Build(n, 0, delegate(Func<global::Deck> build, Func<int> savedEntries) { Require(build().Size == n, "Size " + build().Size + " of " + n); });
            });
            test("eng50-the-minimum-is-the-mode-s-own", delegate {
                System.Reflection.MethodInfo enough = HarmonyLib.AccessTools.Method(typeof(OfflineNativeMatch), "EnoughCards");
                Require(enough != null, "No size check.");
                Func<int, int, int, int, bool> ok = delegate(int cards, int attributes, int min, int tri) { return (bool)enough.Invoke(null, new object[] { cards, attributes, min, tri }); };
                Require(ok(50, 2, 0, 0) && !ok(49, 2, 0, 0) && ok(75, 3, 0, 0) && !ok(74, 3, 0, 0), "The usual minimum is 50, or 75 with three attributes.");
                Require(ok(30, 2, 30, 0) && !ok(29, 2, 30, 0) && ok(40, 3, 30, 40) && !ok(39, 3, 30, 40) && !ok(74, 3, 30, 0), "An event's own minimum.");
            });
        }

        private static void Build(int known, int missing, Action<Func<global::Deck>, Func<int>> body)
        {
            using (EverlastingHost.UseTestProfile())
            {
                long id = 0;
                EverlastingHost.Mutate(delegate(OfflinePlayerStateData s) {
                    Inventory.Deck deck = new Inventory.Deck { id = id = ++s.nextDeckId, UnlocalizedName = "ENG-50", cards = new List<Inventory.Deck.DeckCard>() };
                    int left = known;
                    foreach (Inventory.CardTypeLoadable t in OfflineInventoryService.CatalogTypes)
                    {
                        if (left <= 0) break;
                        if (t.maxCopies != 3 || t.colorSubTypes.Count != 1 || t.colorSubTypes[0] != "Strength" || t.alternateOfCardTypeHash != 0) continue;
                        int n = Math.Min(3, left); left -= n;
                        deck.cards.Add(new Inventory.Deck.DeckCard { typeHash = t.typeHash, numRegular = n });
                    }
                    Require(left <= 0, "Too few known cards for the test.");
                    if (missing > 0) deck.cards.Add(new Inventory.Deck.DeckCard { typeHash = Absent, numRegular = missing });
                    s.decks.Add(deck); });
                body(delegate { return OfflineNativeMatch.EventDeck(GameManager.Instance.Config, new EverlastingHost.EventMatchPlan { PlayerDeckId = id }, 0); },
                    delegate { return EverlastingHost.Snapshot().decks.Find(delegate(Inventory.Deck x) { return x.id == id; }).cards.Count; });
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
