using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SPTESL;

namespace OfflineEngine
{
    // AI preset decks (CustomDeck.Decks[].Cards) are NonSerialized: the shipped configuration
    // keeps only each deck's identity, colours and Elo, and the recipes lived on the server.
    // When a scenario needs one, this builds a deterministic stand-in from installed data:
    // the CustomDeck's own colours (plus Neutral), collectible Normal-source cards, preferring
    // cards with restored rules, a fixed mana curve, rarity weighted by Elo/difficulty, and
    // native copy limits. Seeded by deck id and difficulty, so a deck is the same every match.
    // Provenance: reconstruction, NOT the original recipe. Each generated deck is logged to
    // exports/offline-ai-deck-reconstructions.tsv. Replace with captured recipes when available.
    public static class OfflineAiDecks
    {
        private static readonly int[] Curve = { 0, 3, 5, 5, 5, 4, 3, 2, 3 }; // cost 0..7, 8+ (30 cards)
        private static readonly Dictionary<long, List<DeckCardInfo>> cache = new Dictionary<long, List<DeckCardInfo>>();
        public static string ReportPath;

        public static List<DeckCardInfo> Reconstruct(GameConfiguration config, CustomDeck deck, PresetDeck preset)
        {
            long key = ((long)deck.ResourceId.Id << 8) | (long)(int)preset.Difficulty;
            List<DeckCardInfo> cached;
            if (cache.TryGetValue(key, out cached)) return cached;
            List<CardSubtype> colors = new List<CardSubtype>(deck.Colors ?? new List<CardSubtype>());
            if (!colors.Contains(CardSubtype.Neutral)) colors.Add(CardSubtype.Neutral);
            CardSubtype[] all = { CardSubtype.Strength, CardSubtype.Intelligence, CardSubtype.Willpower, CardSubtype.Agility, CardSubtype.Endurance, CardSubtype.Neutral };
            System.Random random = new System.Random((int)(key ^ (key >> 32)));
            // Pools by cost bucket: restored-rule cards first, then the rest.
            List<int>[] preferred = new List<int>[Curve.Length], fallback = new List<int>[Curve.Length];
            for (int i = 0; i < Curve.Length; i++) { preferred[i] = new List<int>(); fallback[i] = new List<int>(); }
            Dictionary<int, int> copies = new Dictionary<int, int>();
            int maxRarity = preset.Difficulty == DeckDifficulty.Normal && deck.DeckElo < 1200 ? 2 : 3;
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                {
                    if (card == null || !card.Production || card.Source != CardSource.Normal || string.IsNullOrEmpty(card.ExportCode)) continue;
                    if (card.Definition == "Avatar" || (int)card.Rarity > maxRarity) continue;
                    bool fits = true, any = false;
                    foreach (CardSubtype color in all)
                        if (card.HasSubtype(color)) { any = true; if (!colors.Contains(color)) fits = false; }
                    if (!fits || !any) continue;
                    int cost = Math.Max(0, Math.Min(Curve.Length - 1, card.GetIntegerAttribute(AttributeType.ManaCost)));
                    (RuleImporter.IsSupported(card.ResourceId.Id) ? preferred : fallback)[cost].Add(card.ResourceId.Id);
                    copies[card.ResourceId.Id] = card.Unique ? 1 : Math.Max(1, card.MaxCopies);
                }
            Dictionary<int, int> chosen = new Dictionary<int, int>();
            int total = 0;
            for (int cost = 0; cost < Curve.Length; cost++)
            {
                int need = Curve[cost];
                foreach (List<int> pool in new List<int>[] { preferred[cost], fallback[cost] })
                {
                    List<int> open = new List<int>(pool);
                    while (need > 0 && open.Count > 0)
                    {
                        int id = open[random.Next(open.Count)];
                        int have; chosen.TryGetValue(id, out have);
                        int take = Math.Min(need, Math.Min(copies[id] - have, 1 + random.Next(3)));
                        if (take <= 0) { open.Remove(id); continue; }
                        chosen[id] = have + take; need -= take; total += take;
                        open.Remove(id);
                    }
                }
            }
            // Fill any shortfall (thin colour pools) from every bucket.
            for (int pass = 0; total < 30 && pass < 3; pass++)
                foreach (KeyValuePair<int, int> copy in copies)
                {
                    if (total >= 30) break;
                    int have; chosen.TryGetValue(copy.Key, out have);
                    if (have > 0 && have < copy.Value) { chosen[copy.Key] = have + 1; total++; }
                }
            List<DeckCardInfo> recipe = new List<DeckCardInfo>();
            foreach (KeyValuePair<int, int> entry in chosen) recipe.Add(new DeckCardInfo(entry.Key, entry.Value));
            if (total == 0) throw new InvalidOperationException("No installed cards fit AI deck colours for " + deck.ResourceId.UniqueName);
            cache[key] = recipe;
            if (ReportPath != null)
            {
                StringBuilder row = new StringBuilder();
                if (!File.Exists(ReportPath)) row.Append("deck\tdifficulty\telo\tcolors\tcards\trecipe\n");
                List<string> parts = new List<string>();
                foreach (DeckCardInfo info in recipe) parts.Add(info.Count + "x" + info.Id);
                row.Append(deck.ResourceId.UniqueName).Append('\t').Append(preset.Difficulty).Append('\t').Append(deck.DeckElo).Append('\t')
                    .Append(string.Join(",", colors.ConvertAll(delegate(CardSubtype c) { return c.ToString(); }).ToArray())).Append('\t').Append(total)
                    .Append('\t').Append(string.Join(",", parts.ToArray())).Append('\n');
                try { File.AppendAllText(ReportPath, row.ToString()); } catch (Exception) { }
            }
            return recipe;
        }

        // AGT-12 option 1 (Nexus bug 1188491: Siege Crawler in most Solo Arena opponents). The arena's lists only; every other mode keeps
        // Reconstruct. All arena lists (every CustomDeck with AvailableInArena x each preset without cards, in id order) are built
        // together, so:
        //  - the 8+ slot takes 1 card and the 2 freed slots go to cost 4 and 5;
        //  - no card is in more than 15% of the arena lists (a card at the cap is not picked again);
        //  - only cards whose rules are restored (RuleImporter.IsSupported) are used; there is no unchecked fallback;
        //  - rarity, colours, copy limits and the seed (deck id and difficulty) are as in Reconstruct, so the result is
        //    deterministic: one list per deck identity and difficulty, in every run.
        private static readonly int[] ArenaCurve = { 0, 3, 5, 5, 6, 5, 3, 2, 1 }; // cost 0..7, 8+ (30 cards)
        public const double ArenaMaxShare = 0.15;
        // Kept out of arena lists, as in the AI deck library: Pure-Blood Elder, Miraak, Dragonborn.
        private static readonly int[] ArenaHeld = { -794652648, -1874170560 };
        private static Dictionary<long, List<DeckCardInfo>> arenaLists;

        public static List<DeckCardInfo> ReconstructArena(GameConfiguration config, CustomDeck deck, PresetDeck preset)
        {
            if (arenaLists == null) arenaLists = BuildArena(config);
            List<DeckCardInfo> list;
            if (arenaLists.TryGetValue(Key(deck, preset), out list)) return list;
            return Reconstruct(config, deck, preset);   // not an arena identity (should not happen): today's rebuild
        }

        private static long Key(CustomDeck deck, PresetDeck preset) { return ((long)deck.ResourceId.Id << 8) | (long)(int)preset.Difficulty; }

        private static Dictionary<long, List<DeckCardInfo>> BuildArena(GameConfiguration config)
        {
            List<KeyValuePair<CustomDeck, PresetDeck>> identities = new List<KeyValuePair<CustomDeck, PresetDeck>>();
            List<CustomDeck> decks = config.CustomDecks.FindAll(delegate(CustomDeck d) { return d != null && d.Production && d.AvailableInArena && d.Decks.Count > 0; });
            decks.Sort(delegate(CustomDeck a, CustomDeck b) { return a.ResourceId.Id.CompareTo(b.ResourceId.Id); });
            foreach (CustomDeck deck in decks)
                foreach (PresetDeck preset in deck.Decks)
                    if (preset != null && (preset.Cards == null || preset.Cards.Count == 0)) identities.Add(new KeyValuePair<CustomDeck, PresetDeck>(deck, preset));
            int cap = Math.Max(1, (int)Math.Floor(identities.Count * ArenaMaxShare));
            Dictionary<int, int> used = new Dictionary<int, int>();
            Dictionary<long, List<DeckCardInfo>> result = new Dictionary<long, List<DeckCardInfo>>();
            foreach (KeyValuePair<CustomDeck, PresetDeck> identity in identities)
            {
                CustomDeck deck = identity.Key; PresetDeck preset = identity.Value;
                long key = Key(deck, preset);
                List<CardSubtype> colors = new List<CardSubtype>(deck.Colors ?? new List<CardSubtype>());
                if (!colors.Contains(CardSubtype.Neutral)) colors.Add(CardSubtype.Neutral);
                CardSubtype[] all = { CardSubtype.Strength, CardSubtype.Intelligence, CardSubtype.Willpower, CardSubtype.Agility, CardSubtype.Endurance, CardSubtype.Neutral };
                System.Random random = new System.Random((int)(key ^ (key >> 32)));
                List<int>[] pools = new List<int>[ArenaCurve.Length];
                for (int i = 0; i < ArenaCurve.Length; i++) pools[i] = new List<int>();
                Dictionary<int, int> copies = new Dictionary<int, int>();
                int maxRarity = preset.Difficulty == DeckDifficulty.Normal && deck.DeckElo < 1200 ? 2 : 3;
                foreach (CardSet set in config.CardCollection)
                    foreach (Card card in set.Cards)
                    {
                        if (card == null || !card.Production || card.Source != CardSource.Normal || string.IsNullOrEmpty(card.ExportCode)) continue;
                        if (card.Definition == "Avatar" || (int)card.Rarity > maxRarity || !RuleImporter.IsSupported(card.ResourceId.Id)
                            || Array.IndexOf(ArenaHeld, card.ResourceId.Id) >= 0) continue;
                        if (copies.ContainsKey(card.ResourceId.Id)) continue;
                        bool fits = true, any = false;
                        foreach (CardSubtype color in all)
                            if (card.HasSubtype(color)) { any = true; if (!colors.Contains(color)) fits = false; }
                        if (!fits || !any) continue;
                        int cost = Math.Max(0, Math.Min(ArenaCurve.Length - 1, card.GetIntegerAttribute(AttributeType.ManaCost)));
                        pools[cost].Add(card.ResourceId.Id);
                        copies[card.ResourceId.Id] = card.Unique ? 1 : Math.Max(1, card.MaxCopies);
                    }
                Dictionary<int, int> chosen = new Dictionary<int, int>();
                List<int> order = new List<int>();
                int total = 0;
                // Each cost slot, then any shortfall from the other slots (nearest cost first), never past the cap.
                for (int cost = 0; cost < ArenaCurve.Length; cost++)
                    total += Pick(pools[cost], ArenaCurve[cost], random, copies, used, cap, chosen, order);
                for (int distance = 1; total < 30 && distance < ArenaCurve.Length; distance++)
                    for (int cost = 0; cost < ArenaCurve.Length && total < 30; cost++)
                        foreach (int other in new int[] { cost - distance, cost + distance })
                            if (other >= 0 && other < ArenaCurve.Length && total < 30 && Shortfall(cost, chosen, pools, ArenaCurve) > 0)
                                total += Pick(pools[other], Math.Min(30 - total, Shortfall(cost, chosen, pools, ArenaCurve)), random, copies, used, cap, chosen, order);
                // Still short (a thin colour pair): more copies of cards already in the list, then any pooled card under the cap.
                for (int pass = 0; total < 30 && pass < 3; pass++)
                    foreach (int id in order)
                    {
                        if (total >= 30) break;
                        if (chosen[id] < copies[id]) { chosen[id]++; total++; }
                    }
                for (int cost = 0; total < 30 && cost < ArenaCurve.Length; cost++)
                    total += Pick(pools[cost], 30 - total, random, copies, used, cap, chosen, order);
                if (total == 0) throw new InvalidOperationException("No installed cards fit AI deck colours for " + deck.ResourceId.UniqueName);
                List<DeckCardInfo> recipe = new List<DeckCardInfo>();
                foreach (int id in order) { recipe.Add(new DeckCardInfo(id, chosen[id])); int n; used.TryGetValue(id, out n); used[id] = n + 1; }
                result[key] = recipe;
                Report(deck, preset, colors, total, recipe, "arena");
            }
            return result;
        }

        // Cards still needed in a cost slot: its curve count minus the cards chosen at that cost.
        private static int Shortfall(int cost, Dictionary<int, int> chosen, List<int>[] pools, int[] curve)
        {
            int have = 0;
            foreach (KeyValuePair<int, int> c in chosen) if (pools[cost].Contains(c.Key)) have += c.Value;
            return Math.Max(0, curve[cost] - have);
        }

        // Takes up to "need" cards from the pool at random (1-3 copies each, as Reconstruct), skipping cards at the cap.
        private static int Pick(List<int> pool, int need, System.Random random, Dictionary<int, int> copies, Dictionary<int, int> used, int cap,
            Dictionary<int, int> chosen, List<int> order)
        {
            int taken = 0;
            List<int> open = new List<int>(pool);
            while (need > 0 && open.Count > 0)
            {
                int id = open[random.Next(open.Count)];
                open.Remove(id);
                int lists; used.TryGetValue(id, out lists);
                int have; chosen.TryGetValue(id, out have);
                if (have == 0 && lists >= cap) continue;
                int take = Math.Min(need, Math.Min(copies[id] - have, 1 + random.Next(3)));
                if (take <= 0) continue;
                if (have == 0) order.Add(id);
                chosen[id] = have + take; need -= take; taken += take;
            }
            return taken;
        }

        private static void Report(CustomDeck deck, PresetDeck preset, List<CardSubtype> colors, int total, List<DeckCardInfo> recipe, string kind)
        {
            if (ReportPath == null) return;
            StringBuilder row = new StringBuilder();
            if (!File.Exists(ReportPath)) row.Append("deck\tdifficulty\telo\tcolors\tcards\trecipe\n");
            List<string> parts = new List<string>();
            foreach (DeckCardInfo info in recipe) parts.Add(info.Count + "x" + info.Id);
            row.Append(deck.ResourceId.UniqueName).Append(kind == null ? "" : " (" + kind + ")").Append('\t').Append(preset.Difficulty).Append('\t').Append(deck.DeckElo).Append('\t')
                .Append(string.Join(",", colors.ConvertAll(delegate(CardSubtype c) { return c.ToString(); }).ToArray())).Append('\t').Append(total)
                .Append('\t').Append(string.Join(",", parts.ToArray())).Append('\n');
            try { File.AppendAllText(ReportPath, row.ToString()); } catch (Exception) { }
        }
    }
}
