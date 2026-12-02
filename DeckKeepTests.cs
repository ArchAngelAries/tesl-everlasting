using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // ENG-45: decks with cards the game doesn't have (their mod is off or removed). The client's own Inventory.Deck and our
    // registered inventory/deleteDeck, on throwaway data. The fix is looked up by name, so this also builds without it.
    public static class DeckKeepTests
    {
        internal const int Known = 101, AlsoKnown = 102, Missing = 901, AlsoMissing = 902;

        public static void Run(Action<string, Action> test)
        {
            test("eng45-only-a-deck-without-cards-is-empty-for-the-automatic-deletes", delegate {
                Guarded("OfflineEngine.OfflineDeckGuards", delegate {
                    Inventory.Deck missing = Setup(Deck(3, E(Missing, 3, 0), E(AlsoMissing, 1, 1)));
                    Require(ForEmptyCheck(missing) == 5, "A deck of only missing cards counts " + ForEmptyCheck(missing) + " for Cancel and quit, not its 5 copies: they delete it.");
                    Inventory.Deck ev = Deck(4, E(Missing, 60, 0)); ev.allowUnownedCards = true; ev.eventId = 7; Setup(ev);
                    Require(ForEmptyCheck(ev) == 60 && !ev.isValid, "An event deck of only missing cards: " + ForEmptyCheck(ev) + ", valid " + ev.isValid);
                    Require(ForEmptyCheck(Setup(Deck(5))) == 0, "A new empty deck must stay empty (Cancel removes it).");
                    Require(ForEmptyCheck(Setup(Deck(6, E(Known, 0, 0), E(Missing, 0, 0)))) == 0, "Entries without copies are not cards.");
                    Inventory.Deck nulls = Setup(Deck(7)); nulls.cards.Add(null);
                    Require(ForEmptyCheck(nulls) == 0, "A null entry is not a card.");
                    // a card added in the editor but not saved yet counts; a deck the player emptied is empty, as now
                    List<Inventory.CardType> types = Types(Known, AlsoKnown);
                    Inventory.Deck edited = Deck(8); edited.SetupForEdit(types);
                    edited.AddCardType(types[0], false, false);
                    Require(ForEmptyCheck(edited) == 1, "An unsaved added card is ignored.");
                    edited.RemoveCardType(types[0], false);
                    Require(ForEmptyCheck(edited) == 0, "A deck the player emptied counts " + ForEmptyCheck(edited));
                });
            });
            // Every other use of the count (deck size, 100-card cap, validity, the finish and full-deck prompts) reads these.
            test("eng45-counts-size-cap-and-validity-are-the-client-s-own", delegate {
                string plain = Numbers(), guarded = null;
                Guarded("OfflineEngine.OfflineDeckGuards", delegate { guarded = Numbers(); });
                Require(plain == guarded, "Changed by the fix: " + plain + " -> " + guarded);
                Require(plain.Contains("only missing: 0/0 False") && plain.Contains("mixed: 3/3 False") && plain.Contains("mixed 50: 50/50 True")
                    && plain.Contains("mixed 49: 49/49 False") && plain.Contains("100 known + missing: 100/100 True add False") && plain.Contains("99 known + missing: 99/99 True add True"), plain);
            });
            test("eng45-the-fix-changes-exactly-the-three-empty-checks", delegate {
                Type guards = typeof(DeckKeepTests).Assembly.GetType("OfflineEngine.OfflineDeckGuards");
                Require(guards != null && AccessTools.Method(guards, "EmptyChecks") != null, "The automatic delete checks are not guarded.");
                Guarded("OfflineEngine.OfflineDeckGuards", delegate {
                    List<MethodBase> checks = (List<MethodBase>)AccessTools.Method(guards, "EmptyChecks").Invoke(null, null);
                    Require(checks.Count == 3, checks.Count + " checks");
                    foreach (MethodBase m in checks)
                    {
                        Patches info = Harmony.GetPatchInfo(m);
                        int mine = 0;
                        if (info != null) foreach (Patch p in info.Transpilers) if (p.owner == TestId) mine++;
                        Require(mine == 1, m.DeclaringType.Name + "." + m.Name + " has " + mine + " of our patches");
                    }
                    foreach (MethodInfo m in new MethodInfo[] { AccessTools.Method(typeof(Inventory.Deck), "SetupForEdit"), AccessTools.Method(typeof(Inventory.Deck), "IsValidAddition"),
                        AccessTools.Method(typeof(Inventory.Deck), "UpdateValidity"), AccessTools.Method(typeof(UIDeckUtils), "GetDeckPlayableCardCount") })
                    {
                        Patches info = Harmony.GetPatchInfo(m);
                        if (info != null) foreach (string owner in info.Owners) Require(owner != TestId, "The fix also patches " + m.Name);
                    }
                });
            });
            // The real transpiler on a check of the client's shape, so the replaced read really runs.
            test("eng45-a-patched-empty-check-uses-the-deck-s-entries", delegate {
                Type guards = Guards();
                Harmony harmony = new Harmony(TestId);
                try
                {
                    Inventory.Deck missing = Setup(Deck(3, E(Missing, 3, 0))), empty = Setup(Deck(4)), known = Setup(Deck(5, E(Known, 2, 0)));
                    Require(CheckOnce(missing) && CheckOnce(empty) && !CheckOnce(known), "The unpatched check differs from the client's rule.");
                    HarmonyMethod transpiler = new HarmonyMethod(AccessTools.Method(guards, "UseCardsForEmptyCheck"));
                    harmony.Patch(AccessTools.Method(typeof(DeckKeepTests), "CheckOnce"), null, null, transpiler, null, null);
                    Require(!CheckOnce(missing), "The patched check still calls a deck of missing cards empty.");
                    Require(CheckOnce(empty) && !CheckOnce(known), "The patched check changed an empty or a known deck.");
                    foreach (string shape in new string[] { "CheckTwice", "CheckNever" })
                    {
                        bool refused = false;
                        try { harmony.Patch(AccessTools.Method(typeof(DeckKeepTests), shape), null, null, transpiler, null, null); } catch (Exception) { refused = true; }
                        Require(refused, shape + " was accepted: the install must refuse a check that doesn't read the count once.");
                    }
                }
                finally { harmony.UnpatchSelf(); }
            });
            // After a refresh the client recounts only one deck; the others count 0 until they are set up.
            test("eng45-a-deck-that-was-never-counted-is-not-empty", delegate {
                Inventory.Deck d = Deck(3, E(Known, 3, 0), E(AlsoKnown, 0, 2));
                Require(d.TotalCardsWithGhosted == 0, "The deck was counted.");
                Require(ForEmptyCheck(d) == 5, "An ordinary deck that was never counted is " + ForEmptyCheck(d) + " for the delete checks.");
            });
            // The deck's own list is swapped while it is drawn: the very same list object must always come back.
            test("eng45-drawing-always-gives-the-deck-its-own-list-back", delegate {
                Type guards = Guards();
                int real = 0;
                foreach (EverlastingHost.CardInfo c in EverlastingHost.Cards()) if (c.Collectible && c.Mod == null) { real = c.Id; break; }
                Require(real != 0 && SPTESL.GameManager.Instance.GetCard(987654321) == null, "The test needs a real and an absent card.");
                Harmony harmony = new Harmony(TestId);
                try
                {
                    harmony.Patch(AccessTools.Method(typeof(DeckKeepTests), "Draw"), new HarmonyMethod(AccessTools.Method(guards, "HideMissing")), null, null,
                        new HarmonyMethod(AccessTools.Method(guards, "ShowMissing")), null);
                    Inventory.Deck d = Deck(3, E(real, 3, 0), E(987654321, 2, 1), null);
                    List<Inventory.Deck.DeckCard> own = d.cards;
                    string before = Json(d), drawn = null, inner = null;
                    Draw(d, delegate { drawn = Json(d); });
                    Require(drawn == real + "x3+0", "Drawn: " + drawn);
                    Require(ReferenceEquals(d.cards, own) && Json(d) == before, "After a normal draw: " + Json(d));
                    bool thrown = false;
                    try { Draw(d, delegate { throw new InvalidOperationException("drawing failed"); }); } catch (InvalidOperationException e) { thrown = e.Message == "drawing failed"; }
                    Require(thrown, "The error was hidden or changed.");
                    Require(ReferenceEquals(d.cards, own) && Json(d) == before, "After an error: " + Json(d));
                    Draw(d, delegate { Draw(d, delegate { inner = Json(d); }); drawn = Json(d); });
                    Require(inner == real + "x3+0" && drawn == inner, "Nested: " + inner + ", then " + drawn);
                    Require(ReferenceEquals(d.cards, own) && Json(d) == before, "After a nested draw: " + Json(d));
                    Inventory.Deck whole = Deck(4, E(real, 1, 1));
                    List<Inventory.Deck.DeckCard> wholeOwn = whole.cards; bool same = false;
                    Draw(whole, delegate { same = ReferenceEquals(whole.cards, wholeOwn); });
                    Require(same && ReferenceEquals(whole.cards, wholeOwn), "A deck with nothing missing got another list.");
                    Inventory.Deck none = Deck(5); none.cards = null;
                    Draw(none, delegate { }); Draw(null, delegate { });
                    Require(none.cards == null, "A deck without a list got one.");
                }
                finally { harmony.UnpatchSelf(); }
            });
            test("eng45-a-chosen-delete-works-with-missing-cards", delegate {
                Served(new Inventory.Deck[] { Deck(1, E(Known, 3, 0)), Deck(3, E(Missing, 3, 0)) }, delegate(OfflinePlayerState state, Func<long, string> delete) {
                    Require(delete(3).Contains("\"resultCode\":" + (int)ResultCode.Ok), "The delete was refused.");
                    List<Inventory.Deck> left = state.Snapshot().decks;
                    Require(left.Count == 1 && left[0].id == 1, "Left: " + left.Count);
                });
            });
        }

        private static Type Guards()
        {
            Type guards = typeof(DeckKeepTests).Assembly.GetType("OfflineEngine.OfflineDeckGuards");
            Require(guards != null, "No fix.");
            return guards;
        }

        // Stand-ins for the client's methods (never inlined, so the patched body runs).
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool CheckOnce(Inventory.Deck deck) { return deck != null && deck.TotalCardsWithGhosted == 0; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool CheckTwice(Inventory.Deck deck) { return deck.TotalCardsWithGhosted == 0 || deck.TotalCardsWithGhosted == 1; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool CheckNever(Inventory.Deck deck) { return deck.isValid; }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Draw(Inventory.Deck deck, Action body) { body(); }

        private static string Numbers()
        {
            List<string> rows = new List<string>();
            int[] hundred = new int[40]; for (int i = 0; i < hundred.Length; i++) hundred[i] = 1000 + i;
            Func<int, Inventory.Deck> known = delegate(int copies) {
                List<Inventory.Deck.DeckCard> cards = new List<Inventory.Deck.DeckCard>();
                for (int i = 0; copies > 0; i++, copies -= 3) cards.Add(E(hundred[i], Math.Min(3, copies), 0));
                return Deck(9, cards.ToArray());
            };
            Action<string, Inventory.Deck, bool> row = delegate(string name, Inventory.Deck d, bool ev) {
                List<Inventory.CardType> types = Types(hundred);
                types.AddRange(Types(Known, AlsoKnown));
                d.allowUnownedCards = ev; string before = Json(d);
                d.SetupForEdit(types);
                string text = name + ": " + d.TotalCardsWithGhosted + "/" + d.TotalCardsOwned + " " + d.isValid + " add " + d.IsValidAddition(types[types.Count - 1], false, false, false)
                    + " size " + UIDeckUtils.GetDeckPlayableCardCount(d, null) + " min " + d.MinimumRequiredCards;
                if (Json(d) != before) text += " ENTRIES CHANGED";
                rows.Add(text);
            };
            foreach (bool ev in new bool[] { false, true })
            {
                string e = ev ? "event " : "";
                row(e + "normal", known(50), ev);
                row(e + "mixed", Deck(1, E(Known, 3, 0), E(Missing, 2, 0)), ev);
                row(e + "only missing", Deck(1, E(Missing, 60, 0)), ev);
                foreach (int n in new int[] { 49, 50, 99, 100 })
                {
                    Inventory.Deck d = known(n); d.cards.Add(E(Missing, 1, 0));
                    row(e + (n < 99 ? "mixed " + n : n + " known + missing"), d, ev);
                }
            }
            return string.Join("; ", rows.ToArray());
        }

        private static int ForEmptyCheck(Inventory.Deck d)
        {
            Type guards = typeof(DeckKeepTests).Assembly.GetType("OfflineEngine.OfflineDeckGuards");
            MethodInfo m = guards == null ? null : AccessTools.Method(guards, "CardsForEmptyCheck");
            return m == null ? d.TotalCardsWithGhosted : (int)m.Invoke(null, new object[] { d });   // without the fix the checks read the count
        }

        internal const string TestId = "local.tesl.offline.tests.deckfix";

        internal static void Guarded(string fix, Action body)
        {
            Type type = typeof(DeckKeepTests).Assembly.GetType(fix);
            Harmony harmony = new Harmony(TestId);
            try
            {
                if (type != null) AccessTools.Method(type, "Install").Invoke(null, new object[] { harmony });
                body();
            }
            finally { harmony.UnpatchSelf(); }
        }

        internal static void Served(Inventory.Deck[] decks, Action<OfflinePlayerState, Func<long, string>> body)
        {
            string dir = Path.Combine(Path.GetTempPath(), "everlasting-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                OfflinePlayerState state = new OfflinePlayerState(Path.Combine(dir, "player-state.json"));
                state.Mutate(delegate(OfflinePlayerStateData d) { d.decks.AddRange(decks); d.nextDeckId = 9; });
                // the router without its listener: only the registered handlers are used
                OfflineLocalServices services = (OfflineLocalServices)FormatterServices.GetUninitializedObject(typeof(OfflineLocalServices));
                Dictionary<string, OfflineLocalServices.Handler> routes = new Dictionary<string, OfflineLocalServices.Handler>(StringComparer.OrdinalIgnoreCase);
                AccessTools.Field(typeof(OfflineLocalServices), "routes").SetValue(services, routes);
                OfflineInventoryService.Register(services, state);
                body(state, delegate(long id) {
                    return routes["inventory/deleteDeck"]("POST", "inventory/deleteDeck", JsonUtility.ToJson(new Inventory.InventoryDeleteDeckRequest { deckId = id })); });
                Require(new OfflinePlayerState(state.StoragePath).Snapshot().decks.Count == state.Snapshot().decks.Count, "The saved file differs from memory.");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        internal static Inventory.Deck.DeckCard E(int card, int regular, int premium)
        { return new Inventory.Deck.DeckCard { typeHash = card, numRegular = regular, numPremium = premium }; }

        internal static Inventory.Deck Deck(long id, params Inventory.Deck.DeckCard[] cards)
        { return new Inventory.Deck { id = id, UnlocalizedName = "Deck " + id, cards = new List<Inventory.Deck.DeckCard>(cards) }; }

        private static Inventory.Deck Setup(Inventory.Deck d) { d.SetupForEdit(Types(Known, AlsoKnown)); return d; }

        internal static string Json(Inventory.Deck d)
        {
            List<string> cards = new List<string>();
            foreach (Inventory.Deck.DeckCard c in d.cards) cards.Add(c == null ? "null" : c.typeHash + "x" + c.numRegular + "+" + c.numPremium);
            return string.Join(",", cards.ToArray());
        }

        internal static List<Inventory.CardType> Types(params int[] ids)
        {
            List<Inventory.CardType> list = new List<Inventory.CardType>();
            foreach (int id in ids)
                list.Add(new Inventory.CardType(id, "card " + id, "~" + id, 3, 3, true, true, 3, Inventory.CardType.Rarity.Common, 0, 0, 0, 0, 0, true,
                    new List<Inventory.CardType.ColorSubType> { Inventory.CardType.ColorSubType.Strength },
                    new ClientCardData { ManaCost = 1, TrackedSubTypes = new List<ClientCardData.TrackedSubType>() }, null));
            return list;
        }

        internal static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
