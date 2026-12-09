using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // AGT-12 (Nexus bug 1188491: "every single opponent in solo arena has at least 1 copy of Siege Crawler"). The arena opponents'
    // card lists are our rebuild (the game's files hold none). Over every arena deck identity x difficulty, the list the arena match
    // uses must be 30 cards in the deck's colours (+ Neutral), within copy limits, only cards whose rules are restored
    // (RuleImporter.IsSupported), never a held card, the same on every call, and no card may be in more than 15% of the lists.
    // Writes the lists and the card frequency table.
    public static class ArenaDeckListTests
    {
        public const double MaxShare = 0.15;
        private static readonly string[] Held = { "Pure-Blood Elder", "Miraak, Dragonborn" };

        public static void Run(GameConfiguration config, string output, Action<string, Action> test)
        {
            test("agt12-arena-deck-lists", delegate { Lists(config, output); });
        }

        // The arena match's own path: OfflineNativeMatch.AiDeck(..., arena: true) uses OfflineAiDecks.ReconstructArena where it
        // exists; before AGT-12 the arena used OfflineAiDecks.Reconstruct.
        private static List<DeckCardInfo> ArenaList(GameConfiguration config, CustomDeck deck, PresetDeck preset)
        {
            MethodInfo arena = typeof(OfflineAiDecks).GetMethod("ReconstructArena", BindingFlags.Public | BindingFlags.Static);
            if (arena != null) return (List<DeckCardInfo>)arena.Invoke(null, new object[] { config, deck, preset });
            return OfflineAiDecks.Reconstruct(config, deck, preset);
        }

        private static void Lists(GameConfiguration config, string output)
        {
            CardSubtype[] all = { CardSubtype.Strength, CardSubtype.Intelligence, CardSubtype.Willpower, CardSubtype.Agility, CardSubtype.Endurance, CardSubtype.Neutral };
            Dictionary<int, int> lists = new Dictionary<int, int>();
            List<string> errors = new List<string>();
            StringBuilder rows = new StringBuilder("deck\tdifficulty\tcolors\tcards\trecipe\n");
            int count = 0;
            List<CustomDeck> decks = config.CustomDecks.FindAll(delegate(CustomDeck d) { return d != null && d.Production && d.AvailableInArena && d.Decks.Count > 0; });
            decks.Sort(delegate(CustomDeck a, CustomDeck b) { return a.ResourceId.Id.CompareTo(b.ResourceId.Id); });
            foreach (CustomDeck deck in decks)
                foreach (PresetDeck preset in deck.Decks)
                {
                    if (preset == null || (preset.Cards != null && preset.Cards.Count > 0)) continue;
                    string who = deck.ResourceId.UniqueName + "/" + preset.Difficulty;
                    List<DeckCardInfo> recipe = ArenaList(config, deck, preset);
                    List<DeckCardInfo> again = ArenaList(config, deck, preset);
                    count++;
                    List<CardSubtype> colors = new List<CardSubtype>(deck.Colors ?? new List<CardSubtype>());
                    if (!colors.Contains(CardSubtype.Neutral)) colors.Add(CardSubtype.Neutral);
                    int total = 0;
                    List<string> parts = new List<string>();
                    foreach (DeckCardInfo info in recipe)
                    {
                        total += info.Count;
                        parts.Add(info.Count + "x" + info.Id);
                        int n; lists.TryGetValue(info.Id, out n); lists[info.Id] = n + 1;
                        Card card = config.FindCardById(info.Id);
                        if (card == null) { errors.Add(who + ": unknown card " + info.Id); continue; }
                        foreach (CardSubtype color in all) if (card.HasSubtype(color) && !colors.Contains(color)) errors.Add(who + ": " + card.Name + " is " + color);
                        if (info.Count > (card.Unique ? 1 : Math.Max(1, card.MaxCopies))) errors.Add(who + ": " + info.Count + " copies of " + card.Name);
                        if (!RuleImporter.IsSupported(info.Id)) errors.Add(who + ": " + card.Name + " (" + info.Id + ") has no restored rules");
                        if (Array.IndexOf(Held, card.Name) >= 0) errors.Add(who + ": held card " + card.Name);
                    }
                    if (total != 30) errors.Add(who + ": " + total + " cards");
                    if (!Same(recipe, again)) errors.Add(who + ": a second call gave another list");
                    rows.Append(deck.ResourceId.UniqueName).Append('\t').Append(preset.Difficulty).Append('\t')
                        .Append(string.Join(",", colors.ConvertAll(delegate(CardSubtype c) { return c.ToString(); }).ToArray())).Append('\t').Append(total)
                        .Append('\t').Append(string.Join(",", parts.ToArray())).Append('\n');
                }
            Require(count > 0, "Setup: no arena deck identity.");
            List<KeyValuePair<int, int>> freq = new List<KeyValuePair<int, int>>(lists);
            freq.Sort(delegate(KeyValuePair<int, int> a, KeyValuePair<int, int> b) { return b.Value != a.Value ? b.Value.CompareTo(a.Value) : a.Key.CompareTo(b.Key); });
            StringBuilder table = new StringBuilder("card\tname\tcost\tlists\tshare\n");
            foreach (KeyValuePair<int, int> pair in freq)
            {
                Card card = config.FindCardById(pair.Key);
                table.Append(pair.Key).Append('\t').Append(card == null ? "?" : card.Name).Append('\t').Append(card == null ? -1 : card.GetIntegerAttribute(AttributeType.ManaCost))
                    .Append('\t').Append(pair.Value).Append('\t').Append((pair.Value / (double)count).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            }
            File.WriteAllText(Path.Combine(output, "agt12-arena-deck-lists.tsv"), rows.ToString());
            File.WriteAllText(Path.Combine(output, "agt12-arena-card-frequency.tsv"), table.ToString());
            double top = freq.Count == 0 ? 0 : freq[0].Value / (double)count;
            Card first = freq.Count == 0 ? null : config.FindCardById(freq[0].Key);
            UnityEngine.Debug.Log("AGT-12 ARENA LISTS: " + count + " lists, " + freq.Count + " cards, top " + (first == null ? "-" : first.Name) + " in " + (freq.Count == 0 ? 0 : freq[0].Value)
                + " (" + (top * 100).ToString("0.0") + "%), " + errors.Count + " errors");
            if (top > MaxShare) errors.Add((first == null ? "?" : first.Name) + " is in " + freq[0].Value + " of " + count + " lists (" + (top * 100).ToString("0.0") + "%, cap " + (MaxShare * 100) + "%)");
            Require(errors.Count == 0, errors.Count + " problems: " + string.Join("; ", errors.GetRange(0, Math.Min(12, errors.Count)).ToArray()));
        }

        private static bool Same(List<DeckCardInfo> a, List<DeckCardInfo> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i].Id != b[i].Id || a[i].Count != b[i].Count) return false;
            return true;
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
