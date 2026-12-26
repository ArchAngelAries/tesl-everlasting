using System;
using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-154 step one: story battles whose AI deck has no card list in the installed data get a stand-in made only of cards from
    // sets that existed when the story came out, preferring the creature type the deck's name states. Still a reconstruction.
    public static class StoryDeckTests
    {
        public static void Run(GameConfiguration config, string output, Action<string, Action> test)
        {
            test("eng154-tangled-web-stand-in-deck-is-core-era-and-holds-spiders", delegate {
                Scenario web = config.Scenarios.Find(delegate(Scenario s) { return s != null && s.ResourceId.UniqueName == "TFH_Act2_Chapter12"; });
                Require(web != null, "SETUP: no Tangled Web scenario.");
                List<string> problems = new List<string>(); int spiders = 0, decks = 0;
                Dictionary<int, string> setOf = SetOf(config);
                foreach (KeyValuePair<CustomDeck, PresetDeck> d in AiDecks(config, web))
                {
                    decks++;
                    foreach (DeckCardInfo c in Check(config, web, d.Key, d.Value, setOf, problems))
                    {
                        Card card = config.FindCardById(c.Id);
                        if (card != null && card.HasSubtype(CardSubtype.Spider)) spiders += c.Count;
                    }
                }
                Require(decks == 1, "SETUP: Tangled Web has " + decks + " rebuilt AI decks.");
                Require(problems.Count == 0, string.Join("; ", problems.ToArray()));
                string about = "";
                foreach (KeyValuePair<CustomDeck, PresetDeck> d in AiDecks(config, web))
                    about = d.Key.ResourceId.UniqueName + " colours " + string.Join("+", (d.Key.Colors ?? new List<CardSubtype>()).ConvertAll(delegate(CardSubtype c) { return c.ToString(); }).ToArray())
                        + ", themes " + string.Join("+", OfflineAiDecks.DeckThemes(d.Key.ResourceId.UniqueName).ConvertAll(delegate(CardSubtype c) { return c.ToString(); }).ToArray());
                List<string> pool = new List<string>();
                foreach (CardSet set in config.CardCollection)
                    foreach (Card c in set.Cards)
                        if (c != null && c.HasSubtype(CardSubtype.Spider))
                            pool.Add(set.Name + ":" + c.Name + " prod " + c.Production + " src " + c.Source + " rar " + c.Rarity + " code " + !string.IsNullOrEmpty(c.ExportCode));
                Require(spiders >= 6, "the stand-in holds only " + spiders + " Spiders (" + about + "; spiders: " + string.Join(", ", pool.ToArray()) + ").");
            });
            test("eng154-every-story-ai-stand-in-deck-builds-from-its-own-era", delegate {
                List<string> problems = new List<string>(); int decks = 0;
                Dictionary<int, string> setOf = SetOf(config);
                List<string> seen = new List<string>();
                System.Text.StringBuilder table = new System.Text.StringBuilder("deck\tstory\tsets\tthemes\tcollectible themed in pool\tnon-collectible themed allowed\tthemed cards in deck\tnon-collectible cards in deck\n");
                foreach (Scenario s in config.Scenarios)
                {
                    if (s == null || OfflineAiDecks.StorySets(s.ResourceId.UniqueName) == null) continue;
                    foreach (KeyValuePair<CustomDeck, PresetDeck> d in AiDecks(config, s))
                    {
                        decks++;
                        List<DeckCardInfo> recipe = Check(config, s, d.Key, d.Value, setOf, problems);
                        string key = d.Key.ResourceId.UniqueName + "/" + d.Value.Difficulty;
                        if (seen.Contains(key)) continue;
                        seen.Add(key);
                        List<CardSubtype> themes = OfflineAiDecks.DeckThemes(d.Key.ResourceId.UniqueName);
                        int themed = 0, created = 0;
                        foreach (DeckCardInfo c in recipe)
                        {
                            Card card = config.FindCardById(c.Id);
                            if (card == null) continue;
                            if (themes.Exists(delegate(CardSubtype t) { return card.HasSubtype(t); })) themed += c.Count;
                            if (card.Source != CardSource.Normal) created += c.Count;
                        }
                        string note; OfflineAiDecks.Notes.TryGetValue(key, out note);
                        table.Append(key).Append('\t').Append(s.ResourceId.UniqueName.Substring(0, 3)).Append('\t').Append(note ?? "?\t?\t?\t?")
                            .Append('\t').Append(themed).Append('\t').Append(created).Append('\n');
                    }
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(output, "story-deck-stand-ins.tsv"), table.ToString());
                Require(decks >= 100, "SETUP: only " + decks + " story AI decks were rebuilt.");
                Require(problems.Count == 0, problems.Count + " of " + decks + " decks: " + string.Join("; ", problems.GetRange(0, Math.Min(8, problems.Count)).ToArray()));
            });
        }

        private static List<DeckCardInfo> Check(GameConfiguration config, Scenario s, CustomDeck deck, PresetDeck preset, Dictionary<int, string> setOf, List<string> problems)
        {
            string[] sets = OfflineAiDecks.StorySets(s.ResourceId.UniqueName);
            List<DeckCardInfo> recipe = OfflineAiDecks.Reconstruct(config, deck, preset, s.ResourceId.UniqueName);
            int total = 0, late = 0;
            foreach (DeckCardInfo c in recipe)
            {
                total += c.Count;
                string set; if (!setOf.TryGetValue(c.Id, out set) || Array.IndexOf(sets, set) < 0) late++;
            }
            if (total != 30) problems.Add(s.ResourceId.UniqueName + " " + deck.ResourceId.UniqueName + " has " + total + " cards");
            if (late > 0) problems.Add(s.ResourceId.UniqueName + " " + deck.ResourceId.UniqueName + " has " + late + " cards from a later set");
            return recipe;
        }

        // The scenario's AI deck overrides whose preset has no card list (the ones the match start rebuilds).
        private static List<KeyValuePair<CustomDeck, PresetDeck>> AiDecks(GameConfiguration config, Scenario s)
        {
            List<KeyValuePair<CustomDeck, PresetDeck>> found = new List<KeyValuePair<CustomDeck, PresetDeck>>();
            if (s.DeckOverrides == null) return found;
            foreach (DeckOverride item in s.DeckOverrides)
            {
                CustomDeck deck = config.CustomDecks.Find(delegate(CustomDeck x) { return x != null && x.ResourceId.Id == item.Override.resourceId; });
                if (deck == null || deck.Decks == null || deck.Decks.Count == 0) continue;
                PresetDeck preset = deck.Decks.Find(delegate(PresetDeck x) { return x.Difficulty == item.Difficulty; }) ?? deck.Decks[0];
                if (preset.Cards == null || preset.Cards.Count == 0) found.Add(new KeyValuePair<CustomDeck, PresetDeck>(deck, preset));
            }
            return found;
        }

        private static Dictionary<int, string> SetOf(GameConfiguration config)
        {
            Dictionary<int, string> map = new Dictionary<int, string>();
            foreach (CardSet set in config.CardCollection) foreach (Card c in set.Cards) if (c != null && !map.ContainsKey(c.ResourceId.Id)) map[c.ResourceId.Id] = set.Name;
            return map;
        }

        private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    }
}
