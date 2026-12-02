using System;
using System.Collections.Generic;
using SparkleServices;

namespace OfflineEngine
{
    // Profile > Collection (PlayerProfileCollectionWin) shows Profile.ProfileDescription.collectionStats: one entry per card
    // set (CardSet.Name: "0_Core", "Dark_Brotherhood", ...) and rarity, with the number of card types in it and how many the
    // player owns. The online server sent these; offline they were missing, so every set showed 0% (GitHub issue #3).
    // Counted: collectible base cards (Production, an export code, not an alternate art), as the collection lists them.
    public static class OfflineCollectionStats
    {
        private struct Entry { public string Set; public string Rarity; public int Card; }

        // Main-thread snapshot (config loads after the first fetch); the services thread only reads it.
        private static volatile Entry[] catalog = new Entry[0];

        public static int Count { get { return catalog.Length; } }

        public static void Publish(SPTESL.GameConfiguration config)
        {
            List<Entry> list = new List<Entry>();
            HashSet<int> seen = new HashSet<int>();
            if (config != null && config.CardCollection != null)
                foreach (SPTESL.CardSet set in config.CardCollection)
                {
                    if (set == null || set.Cards == null || string.IsNullOrEmpty(set.Name)) continue;
                    foreach (SPTESL.Card card in set.Cards)
                    {
                        if (card == null || !card.Production || string.IsNullOrEmpty(card.ExportCode) || card.Definition == "Avatar") continue;
                        int alternate = card.AlternateOfCard == null ? 0 : card.AlternateOfCard.resourceId;
                        if (alternate != 0 && alternate != SPTESL.UniqueResourceId.GetInvalid().Id) continue;
                        if (!seen.Add(card.ResourceId.Id)) continue;
                        list.Add(new Entry { Set = set.Name, Rarity = ((SPTESL.CardRarity)Math.Max(0, Math.Min(3, (int)card.Rarity))).ToString(), Card = card.ResourceId.Id });
                    }
                }
            catalog = list.ToArray();
        }

        public static List<Profile.CollectionStat> Build(OfflinePlayerStateData d)
        {
            HashSet<int> owned = new HashSet<int>();
            if (d != null && d.cardIds != null)
                for (int i = 0; i < d.cardIds.Count; i++)
                {
                    int regular = d.cardCounts != null && i < d.cardCounts.Count ? d.cardCounts[i] : 0;
                    int premium = d.cardPremiumCounts != null && i < d.cardPremiumCounts.Count ? d.cardPremiumCounts[i] : 0;
                    if (regular + premium > 0) owned.Add(d.cardIds[i]);
                }
            Dictionary<string, Profile.CollectionStat> stats = new Dictionary<string, Profile.CollectionStat>();
            List<Profile.CollectionStat> result = new List<Profile.CollectionStat>();
            foreach (Entry e in catalog)
            {
                string key = e.Set + "\n" + e.Rarity;
                Profile.CollectionStat stat;
                if (!stats.TryGetValue(key, out stat))
                {
                    stat = new Profile.CollectionStat { collectionTypeName = e.Set, rarity = e.Rarity };
                    stats[key] = stat; result.Add(stat);
                }
                stat.numTypes++;
                if (owned.Contains(e.Card)) stat.numTypesOwned++;
            }
            return result;
        }
    }
}
