using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using SparkleServices;

namespace OfflineEngine
{
    // ENG-45, repeated cards (OfflineDeckRepeats, looked up by name so this builds without the fix). Own helpers: this
    // patch doesn't need the ENG-45 main patch.
    public static class DeckRepeatTests
    {
        private const int A = 101, B = 102, Missing = 901;

        public static void Run(Action<string, Action> test)
        {
            test("repeats-a-deck-that-lists-a-card-twice-loads-with-every-copy", delegate {
                Fixed(delegate {
                    Inventory.Deck d = Deck(E(A, 2, 0), E(B, 1, 1), E(A, 0, 1), E(Missing, 1, 1), E(Missing, 2, 0));
                    d.SetupForEdit(Types());
                    Require(Text(d) == "101x2+1,102x1+1,901x3+1", "Entries: " + Text(d));
                    Require(d.TotalCardsWithGhosted == 5, "Known copies " + d.TotalCardsWithGhosted + ", expected 5 (missing cards don't count).");
                    d.SetupForEdit(Types());   // again: nothing is added twice
                    Require(Text(d) == "101x2+1,102x1+1,901x3+1", "Second set-up: " + Text(d));
                });
            });
            test("repeats-a-missing-client-method-is-named-at-startup", delegate { Named("Target", typeof(Inventory.Deck), "SetupForEdit"); });
            test("repeats-over-the-limit-behave-exactly-like-one-entry", delegate {
                Fixed(delegate {
                    Inventory.Deck twice = Deck(E(A, 3, 0), E(B, 1, 0), E(A, 3, 0)), once = Deck(E(A, 6, 0), E(B, 1, 0));
                    List<Inventory.CardType> first = Types(), second = Types();
                    twice.SetupForEdit(first); once.SetupForEdit(second);
                    Require(Text(twice) == Text(once), Text(twice) + " and " + Text(once));   // six copies: never trimmed
                    Require(twice.TotalCardsWithGhosted == once.TotalCardsWithGhosted && twice.TotalCardsOwned == once.TotalCardsOwned && twice.isValid == once.isValid
                        && !twice.IsValidAddition(first[0], false, false, false) && !once.IsValidAddition(second[0], false, false, false),
                        twice.TotalCardsWithGhosted + "/" + twice.TotalCardsOwned + "/" + twice.isValid + " and " + once.TotalCardsWithGhosted + "/" + once.TotalCardsOwned + "/" + once.isValid);
                });
            });
            test("repeats-editing-keeps-regular-and-premium-copies-apart", delegate {
                Fixed(delegate {
                    List<Inventory.CardType> types = Types();
                    Inventory.Deck d = Deck(E(A, 2, 0), E(A, 0, 1));
                    d.SetupForEdit(types);
                    d.RemoveCardType(types[0], true);
                    Require(Text(d) == "101x2+0", "After removing the premium copy: " + Text(d));
                    d.RemoveCardType(types[0], false); d.RemoveCardType(types[0], false);
                    Require(d.cards.Count == 0 && d.TotalCardsWithGhosted == 0, "After removing all: " + Text(d));
                });
            });
            // Why the combined list stays in memory: set-up on a combined copy, then the deck's own list again.
            test("repeats-putting-the-list-back-after-set-up-would-save-a-negative-count", delegate {
                List<Inventory.CardType> types = Types();
                Inventory.Deck d = Deck(E(A, 2, 0), E(A, 0, 1));
                List<Inventory.Deck.DeckCard> own = d.cards;
                d.cards = new List<Inventory.Deck.DeckCard> { E(A, 2, 1) };
                d.SetupForEdit(types);
                d.cards = own;
                d.RemoveCardType(types[0], true);
                Require(Text(d) == "101x2+-1,101x0+1", "The client now edits this safely (" + Text(d) + "): use the version that puts the list back.");
            });
            test("repeats-loading-a-profile-writes-nothing-and-keeps-the-repeat", delegate {
                string dir = Path.Combine(Path.GetTempPath(), "everlasting-test-" + Guid.NewGuid().ToString("N"));
                try
                {
                    string path = Path.Combine(dir, "player-state.json");
                    new OfflinePlayerState(path).Mutate(delegate(OfflinePlayerStateData s) { s.decks.Add(Deck(E(A, 2, 0), E(A, 0, 1))); });
                    byte[] before = File.ReadAllBytes(path);
                    Fixed(delegate {
                        OfflinePlayerState state = new OfflinePlayerState(path);
                        Inventory.Deck client = OfflineInventoryService.List(state.Snapshot()).inventory.decks[0];
                        client.SetupForEdit(Types());
                        Require(Text(client) == "101x2+1", "Client: " + Text(client));
                        Require(Text(state.Snapshot().decks[0]) == "101x2+0,101x0+1", "Saved deck changed: " + Text(state.Snapshot().decks[0]));
                    });
                    Require(Convert.ToBase64String(before) == Convert.ToBase64String(File.ReadAllBytes(path)), "Loading wrote the profile.");
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            });
        }

        private static void Fixed(Action body)
        {
            Type fix = typeof(DeckRepeatTests).Assembly.GetType("OfflineEngine.OfflineDeckRepeats");
            Harmony harmony = new Harmony("local.tesl.offline.tests.deckrepeats");
            try
            {
                if (fix != null) AccessTools.Method(fix, "Install").Invoke(null, new object[] { harmony });
                body();
            }
            finally { harmony.UnpatchSelf(); }
        }

        private static Inventory.Deck.DeckCard E(int card, int regular, int premium)
        { return new Inventory.Deck.DeckCard { typeHash = card, numRegular = regular, numPremium = premium }; }

        private static Inventory.Deck Deck(params Inventory.Deck.DeckCard[] cards)
        { return new Inventory.Deck { id = 3, UnlocalizedName = "Deck", cards = new List<Inventory.Deck.DeckCard>(cards) }; }

        private static string Text(Inventory.Deck d)
        {
            List<string> cards = new List<string>();
            foreach (Inventory.Deck.DeckCard c in d.cards) cards.Add(c == null ? "null" : c.typeHash + "x" + c.numRegular + "+" + c.numPremium);
            return string.Join(",", cards.ToArray());
        }

        private static List<Inventory.CardType> Types()
        {
            List<Inventory.CardType> list = new List<Inventory.CardType>();
            foreach (int id in new int[] { A, B })
                list.Add(new Inventory.CardType(id, "card " + id, "~" + id, 3, 3, true, true, 3, Inventory.CardType.Rarity.Common, 0, 0, 0, 0, 0, true,
                    new List<Inventory.CardType.ColorSubType> { Inventory.CardType.ColorSubType.Strength },
                    new ClientCardData { ManaCost = 1, TrackedSubTypes = new List<ClientCardData.TrackedSubType>() }, null));
            return list;
        }

        // The real client has each one; a type that doesn't have it stops with that exact name.
        private static void Named(string helper, Type type, string name)
        {
            Type fix = typeof(DeckRepeatTests).Assembly.GetType("OfflineEngine.OfflineDeckRepeats");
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
