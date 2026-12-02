using System;
using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-69: two original AI decks have no name of their own (one for Practice, one for Arena). A match against them must
    // start, with the name of the avatar the deck shows. The match start itself is checked in hidden runs, not here.
    public static class OpponentNameTests
    {
        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("eng69-a-deck-without-a-name-uses-its-avatar-s-name", delegate {
                Named(config, "Deck_MoE_ShadowsoftheLattice", "Sage.AI.ShadowsOfTheLattice.Name", "Shadows of the Lattice");
                Named(config, "Deck_AssassinOfTheFuture", "AssassinOfTheFuture-deck_name", "Assassin of the Future");
            });
            test("eng69-every-practice-and-arena-opponent-has-a-name-and-named-decks-keep-theirs", delegate {
                int checkedPairs = 0, kept = 0;
                foreach (CustomDeck deck in config.CustomDecks)
                {
                    if (deck == null || !deck.Production || deck.Decks.Count == 0 || !(deck.AvailableInPractice || deck.AvailableInArena)) continue;
                    List<int> avatars = new List<int>();
                    foreach (UniqueResourceReference v in deck.ValidAvatars) avatars.Add(v.resourceId);
                    if (avatars.Count == 0) avatars.Add(UniqueResourceId.GetInvalid().Id);
                    foreach (int avatar in avatars)
                    {
                        string key = OfflineNativeMatch.AiNameKey(config, deck, avatar);
                        Require(!string.IsNullOrEmpty(key), deck.ResourceId.UniqueName + " has no name with avatar " + avatar);
                        if (!string.IsNullOrEmpty(deck.OpponentName.RawKey))
                        { Require(key == deck.OpponentName.RawKey, deck.ResourceId.UniqueName + " changed its name to " + key); kept++; }
                        checkedPairs++;
                    }
                }
                Require(checkedPairs > 200 && kept > 200, "Too few checked: " + checkedPairs + ", named " + kept);
            });
            test("eng69-no-name-anywhere-is-a-clear-error-that-names-the-deck", delegate {
                CustomDeck deck = new CustomDeck { ResourceId = new UniqueResourceId { Id = 690001, UniqueName = "Deck_Eng69NoName" } };
                foreach (int avatar in new int[] { UniqueResourceId.GetInvalid().Id, 690002 })   // no avatar, and an avatar that isn't installed
                {
                    string error = null;
                    try { error = "no error, name: " + (OfflineNativeMatch.AiNameKey(config, deck, avatar) ?? "(null)"); }
                    catch (InvalidOperationException e) { error = e.Message; }
                    Require(error.Contains("Deck_Eng69NoName") && error.Contains("name"), "The error: " + error);
                }
            });
        }

        private static void Named(GameConfiguration config, string deckName, string key, string text)
        {
            CustomDeck deck = config.CustomDecks.Find(delegate(CustomDeck d) { return d != null && d.ResourceId.UniqueName == deckName; });
            Require(deck != null && deck.ValidAvatars.Count > 0, deckName + " or its avatars are missing");
            Require(string.IsNullOrEmpty(deck.OpponentName.RawKey), deckName + " has a name of its own now: " + deck.OpponentName.RawKey);
            foreach (UniqueResourceReference v in deck.ValidAvatars)
            {
                string got = OfflineNativeMatch.AiNameKey(config, deck, v.resourceId), shown;
                Require(got == key, deckName + ": " + (got ?? "(null)"));
                if (LocalizationManager.Instance != null && LocalizationManager.Instance.TryGetText(got, out shown))
                    Require(shown == text, deckName + " shows " + shown);
            }
        }

        private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
