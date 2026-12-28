using System;
using System.Collections.Generic;
using SPTESL;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // Local Solo Arena (Arena service, "solo" instances): purchase (150 gold or 1 ticket) →
    // choose one of three installed ArenaClasses → draft 30 cards from three offers each →
    // a ladder of 9 matches; the run ends at 9 wins or 3 losses and grants SoloArena rewards.
    // Installed data used: SoloArenaData.ArenaClasses (colours), PossibleLanes, BossScenarios,
    // AiOpponents (portraits), CustomDecks AvailableInArena (opponents). The original's
    // scenario modifiers, featured matches, slot weights and reward tables were server data
    // (NonSerialized); everything not listed above is a reconstruction:
    //   offers: 3 cards of one rarity (Common 70% / Rare 20% / Epic 7% / Legendary 3%) in the
    //   class colours + Neutral; match 9 is a boss scenario; one lane per match is a random
    //   supported special lane, the other Field; rewards scale with wins (gold, gems, packs).
    // After every win the player adds one of three more cards to the deck (OwesPick).
    public static class OfflineArenaService
    {
        public const int CostGold = 150, CostTickets = 1, Picks = 30, Matches = 9, MaxLosses = 3, VersusMaxWins = 7; // VersusArena.MaxVersusArenaWins_
        public const string Solo = "solo", Versus = "versus";
        private static volatile ArenaContent content;
        // Is this card in the current draft pool (any rarity)? For tests.
        public static bool InDraftPool(int cardId)
        {
            ArenaContent c = content;
            if (c == null) return false;
            foreach (List<int> ids in c.CardsByRarity) if (ids.Contains(cardId)) return true;
            return false;
        }

        private sealed class ArenaContent
        {
            public List<int> Classes = new List<int>();
            public Dictionary<int, List<CardSubtype>> ClassColors = new Dictionary<int, List<CardSubtype>>();
            public List<int>[] CardsByRarity = { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            public Dictionary<int, List<CardSubtype>> CardColors = new Dictionary<int, List<CardSubtype>>();
            public List<int> Opponents = new List<int>(), Avatars = new List<int>(), Bosses = new List<int>();
            public List<CardLaneType> Lanes = new List<CardLaneType>();
            // ENG-121: the portraits a match can show: an opponent deck's ValidAvatars, a boss scenario's AiOpponent.
            public Dictionary<int, List<int>> DeckAvatars = new Dictionary<int, List<int>>();
            public Dictionary<int, int> BossAvatars = new Dictionary<int, int>();
        }

        // Main thread, once the configuration has loaded.
        public static void Publish(GameConfiguration config)
        {
            ArenaContent c = new ArenaContent();
            foreach (ArenaClass arenaClass in config.SoloArenaData.ArenaClasses)
            {
                c.Classes.Add(arenaClass.ResourceId.Id);
                c.ClassColors[arenaClass.ResourceId.Id] = new List<CardSubtype>(arenaClass.Colors);
            }
            CardSubtype[] colors = { CardSubtype.Strength, CardSubtype.Intelligence, CardSubtype.Willpower, CardSubtype.Agility, CardSubtype.Endurance, CardSubtype.Neutral };
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                {
                    if (card == null || !card.Production || card.Source != CardSource.Normal || string.IsNullOrEmpty(card.ExportCode) || card.InvalidArenaPick) continue;
                    if (OfflineMods.OutOfArena(card.ResourceId.Id)) continue;   // the mod keeps its cards out of arena drafts
                    if (card.AlternateOfCard != null && card.AlternateOfCard.resourceId != 0 && card.AlternateOfCard.resourceId != UniqueResourceId.GetInvalid().Id) continue;
                    List<CardSubtype> own = new List<CardSubtype>();
                    foreach (CardSubtype color in colors) if (card.HasSubtype(color)) own.Add(color);
                    if (own.Count == 0) continue;
                    c.CardsByRarity[Mathf.Clamp((int)card.Rarity, 0, 3)].Add(card.ResourceId.Id);
                    c.CardColors[card.ResourceId.Id] = own;
                }
            foreach (CustomDeck deck in config.CustomDecks) if (deck != null && deck.Production && deck.AvailableInArena && deck.Decks.Count > 0) c.Opponents.Add(deck.ResourceId.Id);
            foreach (AiOpponent ai in config.AiOpponents) if (ai != null) c.Avatars.Add(ai.ResourceId.Id);
            foreach (UniqueResourceReference boss in config.SoloArenaData.BossScenarios) if (GameManager.Instance.FindScenario(boss.resourceId) != null) c.Bosses.Add(boss.resourceId);
            foreach (int id in c.Opponents)
            {
                CustomDeck deck = config.CustomDecks.Find(delegate(CustomDeck x) { return x != null && x.ResourceId.Id == id; });
                List<int> valid = new List<int>();   // a missing deck (a mod, a removed deck) gets none
                if (deck != null && deck.ValidAvatars != null)
                    foreach (UniqueResourceReference v in deck.ValidAvatars) if (v != null && c.Avatars.Contains(v.resourceId) && !valid.Contains(v.resourceId)) valid.Add(v.resourceId);
                c.DeckAvatars[id] = valid;
            }
            foreach (int id in c.Bosses)
            {
                Scenario scenario = GameManager.Instance.FindScenario(id);
                if (scenario != null && scenario.AiOpponent != null && c.Avatars.Contains(scenario.AiOpponent.resourceId)) c.BossAvatars[id] = scenario.AiOpponent.resourceId;
            }
            foreach (CardLaneType lane in config.SoloArenaData.PossibleLanes)
                if (lane == CardLaneType.Default || lane == CardLaneType.Stealth || Array.IndexOf(StoryLaneRules.Supported, lane) >= 0) c.Lanes.Add(lane);
            if (c.Lanes.Count == 0) c.Lanes.Add(CardLaneType.Stealth);
            content = c;
        }

        public static void Register(OfflineLocalServices services, OfflinePlayerState state)
        {
            services.Register("arena/fetchActiveArenaInstances", delegate {
                // The first fetch can come before Publish; entering the arena fetches again.
                Arena.ArenaClientInstance solo = Run(state.Snapshot());
                if (content != null && OwesPick(solo) && solo.phase == Arena.ArenaPhase.MatchSelection)
                    state.Mutate(delegate(OfflinePlayerStateData d) { NextLadderPick(Run(d)); });
                Arena.FetchArenaIntancesResult result = new Arena.FetchArenaIntancesResult();
                result.resultCode = ResultCode.Ok; result.clientData = Client(state.Snapshot());
                return JsonUtility.ToJson(result); });
            services.Register("arena/purchaseArena", delegate(string m, string p, string body) {
                Arena.PurchaseArenaRequest request = JsonUtility.FromJson<Arena.PurchaseArenaRequest>(body);
                bool ok = false, shortOfCurrency = false;
                if (request != null && (request.arenaType == Solo || request.arenaType == Versus) && content != null)
                    state.Mutate(delegate(OfflinePlayerStateData d) {
                        Arena.ArenaClientInstance current = Run(d, request.arenaType);
                        if (current != null && !current.isCompleted) return;
                        if (d.freeArena) { }   // F10 free arena entry (offline cheat)
                        else if (request.currencyType == "tickets") { if (d.tickets < CostTickets) { shortOfCurrency = true; return; } d.tickets -= CostTickets; }
                        else { if (d.gold < CostGold) { shortOfCurrency = true; return; } d.gold -= CostGold; }
                        Arena.ArenaClientInstance fresh = NewRun(request.arenaType);
                        if (request.arenaType == Versus) d.versusArena = fresh; else d.arena = fresh;
                        ok = true; });
                Arena.PurchaseArenaResult result = new Arena.PurchaseArenaResult();
                // ENG-96: short of tickets or gold, the original server answered OK with no new run; the client then opens its own
                // ticket store page (SoloArena.HandleArenaPurchaseAttempt). A refusal made the client report a failed connection.
                result.resultCode = ok || (shortOfCurrency && request.arenaType == Solo) ? ResultCode.Ok : ResultCode.ClientHttpErrorBadRequest; result.clientData = Client(state.Snapshot());
                return JsonUtility.ToJson(result); });
            services.Register("arena/selectClassType", delegate(string m, string p, string body) {
                Arena.SelectClassRequest request = JsonUtility.FromJson<Arena.SelectClassRequest>(body);
                bool ok = false;
                if (request != null) state.Mutate(delegate(OfflinePlayerStateData d) {
                    Arena.ArenaClientInstance run = Run(d, request.arenaType);
                    if (run == null || run.phase != Arena.ArenaPhase.ClassSelection || !run.potentialClassTypeHashes.Contains(request.classTypeHash)) return;
                    run.selectedClassTypeHash = request.classTypeHash; run.phase = Arena.ArenaPhase.CardSelection;
                    run.cardSelectionTypeHashes = Offer(run); ok = true; });
                Arena.SelectClassResult result = new Arena.SelectClassResult();
                result.resultCode = ok ? ResultCode.Ok : ResultCode.ClientHttpErrorBadRequest; result.clientData = Client(state.Snapshot());
                return JsonUtility.ToJson(result); });
            services.Register("arena/selectCard", delegate(string m, string p, string body) {
                Arena.SelectCardRequest request = JsonUtility.FromJson<Arena.SelectCardRequest>(body);
                bool ok = false;
                if (request != null) state.Mutate(delegate(OfflinePlayerStateData d) {
                    Arena.ArenaClientInstance run = Run(d, request.arenaType);
                    if (run == null || run.phase != Arena.ArenaPhase.CardSelection || !run.cardSelectionTypeHashes.Contains(request.cardTypeHash)) return;
                    run.cardTypeHashes.Add(request.cardTypeHash); run.premiums.Add(false);
                    if (run.matches != null && run.matches.Count > 0) NextLadderPick(run);   // a pick after a win: the ladder stays
                    else if (run.cardTypeHashes.Count >= Picks) { run.phase = Arena.ArenaPhase.MatchSelection; run.cardSelectionTypeHashes = new List<int>(); run.matches = run.arenaType == Versus ? VersusMatches() : Ladder(); }
                    else run.cardSelectionTypeHashes = Offer(run);
                    ok = true; });
                Arena.SelectCardResult result = new Arena.SelectCardResult();
                result.resultCode = ok ? ResultCode.Ok : ResultCode.ClientHttpErrorBadRequest; result.clientData = Client(state.Snapshot());
                return JsonUtility.ToJson(result); });
            services.Register("arena/resignArena", delegate(string m, string p, string body) {
                Arena.ResignArenaRequest request = JsonUtility.FromJson<Arena.ResignArenaRequest>(body);
                string type = request != null && request.arenaType == Versus ? Versus : Solo;
                state.Mutate(delegate(OfflinePlayerStateData d) { Arena.ArenaClientInstance run = Run(d, type); if (run != null && !run.isCompleted) Finish(d, type); });
                return JsonUtility.ToJson(new Arena.ResignArenaResult { resultCode = ResultCode.Ok }); });
        }

        // JsonUtility cannot store null for a serializable class: an absent run reloads as an empty instance.
        private static Arena.ArenaClientInstance Run(OfflinePlayerStateData d) { return Run(d, Solo); }

        // F10 cheat: a new set of three cards for each draft waiting on a pick (Solo and Versus). Returns how many drafts.
        public static int RerollPicks(OfflinePlayerStateData d)
        {
            int changed = 0;
            foreach (Arena.ArenaClientInstance run in new Arena.ArenaClientInstance[] { d.arena, d.versusArena })
            {
                if (run == null || run.isCompleted || run.phase != Arena.ArenaPhase.CardSelection) continue;
                run.cardSelectionTypeHashes = Offer(run); changed++;
            }
            return changed;
        }

        private static Arena.ArenaClientInstance Run(OfflinePlayerStateData d, string type)
        {
            Arena.ArenaClientInstance run = type == Versus ? d.versusArena : d.arena;
            return run != null && run.arenaType == (type == Versus ? Versus : Solo) ? run : null;
        }

        // Solo Arena: after every win the player adds 1 of 3 cards to the deck, as in the original game. The deck must hold the
        // drafted cards plus one per beaten opponent, so picks a run saved by an older version missed are offered too.
        public static bool OwesPick(Arena.ArenaClientInstance run)
        {
            return run != null && run.arenaType == Solo && !run.isCompleted && run.matches != null && run.matches.Count > 0
                && run.cardTypeHashes.Count < Picks + run.matches.FindAll(delegate(Arena.ArenaClientMatch m) { return m != null && m.wins > 0; }).Count;
        }

        // Offers the next owed card, or goes back to the opponents.
        private static void NextLadderPick(Arena.ArenaClientInstance run)
        {
            bool owes = OwesPick(run);
            run.cardSelectionTypeHashes = owes ? Offer(run) : new List<int>();
            run.phase = owes ? Arena.ArenaPhase.CardSelection : Arena.ArenaPhase.MatchSelection;
        }

        private static Arena.ArenaClientDataStruct Client(OfflinePlayerStateData d)
        {
            Arena.ArenaClientDataStruct data = new Arena.ArenaClientDataStruct();
            data.costGold = CostGold; data.costTickets = CostTickets;
            data.instances = new List<Arena.ArenaClientInstance>();
            foreach (string type in new string[] { Solo, Versus })
            {
                Arena.ArenaClientInstance run = Run(d, type);
                if (run == null || (run.isCompleted && !run.hasRewards)) continue;
                RepairAvatars(run.matches);
                if (type == Solo && !run.isCompleted && run.phase == Arena.ArenaPhase.MatchSelection) OpenLadder(run.matches);
                data.instances.Add(run);
            }
            return data;
        }

        // Used from the services listener thread and the main thread (RecordResult): System.Random is not thread-safe.
        private static readonly System.Random random = new System.Random();
        private static int Rnd(int max) { lock (random) return random.Next(max); }
        private static double RndDouble() { lock (random) return random.NextDouble(); }

        private static Arena.ArenaClientInstance NewRun(string type)
        {
            Arena.ArenaClientInstance run = new Arena.ArenaClientInstance();
            bool versus = type == Versus;
            run.arenaType = versus ? Versus : Solo; run.arenaTypeEnum = versus ? Arena.ArenaType.Versus : Arena.ArenaType.Solo; run.phase = Arena.ArenaPhase.ClassSelection;
            List<int> classes = new List<int>(content.Classes);
            run.potentialClassTypeHashes = new List<int>();
            while (run.potentialClassTypeHashes.Count < 3 && classes.Count > 0)
            { int i = Rnd(classes.Count); run.potentialClassTypeHashes.Add(classes[i]); classes.RemoveAt(i); }
            run.cardSelectionTypeHashes = new List<int>(); run.cardTypeHashes = new List<int>(); run.premiums = new List<bool>();
            run.matches = new List<Arena.ArenaClientMatch>();
            return run;
        }

        private static List<int> Offer(Arena.ArenaClientInstance run)
        {
            List<CardSubtype> colors;
            if (!content.ClassColors.TryGetValue(run.selectedClassTypeHash, out colors)) colors = new List<CardSubtype>();
            double roll = RndDouble();
            int rarity = roll < 0.70 ? 0 : roll < 0.90 ? 1 : roll < 0.97 ? 2 : 3;
            for (; rarity >= 0; rarity--)
            {
                List<int> fit = content.CardsByRarity[rarity].FindAll(delegate(int id) {
                    foreach (CardSubtype c in content.CardColors[id]) if (c != CardSubtype.Neutral && !colors.Contains(c)) return false;
                    return true; });
                if (fit.Count < 3) continue;
                List<int> offer = new List<int>();
                while (offer.Count < 3) { int id = fit[Rnd(fit.Count)]; if (!offer.Contains(id)) offer.Add(id); }
                return offer;
            }
            throw new InvalidOperationException("No arena draft cards for class " + run.selectedClassTypeHash);
        }

        internal static List<Arena.ArenaClientMatch> Ladder()
        {
            List<Arena.ArenaClientMatch> matches = new List<Arena.ArenaClientMatch>();
            for (int i = 0; i < Matches; i++)
            {
                Arena.ArenaClientMatch match = new Arena.ArenaClientMatch();
                match.orderIndex = i;
                match.deckTypeHash = content.Opponents.Count == 0 ? 0 : content.Opponents[Rnd(content.Opponents.Count)];
                match.avatarTypeHash = content.Avatars.Count == 0 ? 0 : content.Avatars[Rnd(content.Avatars.Count)];
                match.scenarioTypeHash = i == Matches - 1 && content.Bosses.Count > 0 ? content.Bosses[Rnd(content.Bosses.Count)] : UniqueResourceId.GetInvalid().Id;
                match.avatarTypeHash = CoinAvatar(content, match, true);
                match.scenarioModifierTypeHash = UniqueResourceId.GetInvalid().Id;
                match.featuredMatchTypeHash = UniqueResourceId.GetInvalid().Id;
                match.laneTypeHash1 = (int)CardLaneType.Default;
                match.laneTypeHash2 = (int)content.Lanes[Rnd(content.Lanes.Count)];
                matches.Add(match);
            }
            OpenLadder(matches);
            return matches;
        }

        // ENG-116: the client lets the player pick any opponent coin whose match has canSelect (SoloArena.UpdateOpponentCoins,
        // HandleOpponentCoinPressed), and keeps the boss coin locked while the boss match has neither canSelect nor completed
        // (IsBossLocked). So every non-boss match not won yet is open, in any order; the boss (the last orderIndex) opens once
        // all the others are won. Worked out from the run's results alone, so runs saved by older versions (one match open at a
        // time) open the same way when they are next served or played.
        public static void OpenLadder(List<Arena.ArenaClientMatch> matches)
        {
            if (matches == null || matches.Count == 0) return;
            int boss = matches.Count - 1;
            bool othersWon = true;
            foreach (Arena.ArenaClientMatch m in matches) if (m != null && m.orderIndex != boss && !m.completed) othersWon = false;
            foreach (Arena.ArenaClientMatch m in matches)
                if (m != null) m.canSelect = !m.completed && (m.orderIndex != boss || othersWon);
        }

        // Versus Arena: one open entry (the client queues matches[0].orderIndex) that accumulates the run's record;
        // every game is against a fresh random AI opponent on Field + Shadow lanes.
        internal static List<Arena.ArenaClientMatch> VersusMatches()
        {
            Arena.ArenaClientMatch match = new Arena.ArenaClientMatch();
            match.orderIndex = 0; match.canSelect = true;
            NextVersusOpponent(match);
            match.scenarioTypeHash = UniqueResourceId.GetInvalid().Id; match.scenarioModifierTypeHash = UniqueResourceId.GetInvalid().Id;
            match.featuredMatchTypeHash = UniqueResourceId.GetInvalid().Id;
            match.laneTypeHash1 = (int)CardLaneType.Default; match.laneTypeHash2 = (int)CardLaneType.Stealth;
            return new List<Arena.ArenaClientMatch> { match };
        }

        internal static void NextVersusOpponent(Arena.ArenaClientMatch match)
        {
            match.deckTypeHash = content.Opponents.Count == 0 ? 0 : content.Opponents[Rnd(content.Opponents.Count)];
            match.avatarTypeHash = content.Avatars.Count == 0 ? 0 : content.Avatars[Rnd(content.Avatars.Count)];
            match.avatarTypeHash = CoinAvatar(content, match, true);
        }

        // ENG-121: the coin shows matches[i].avatarTypeHash (ArenaUtils.GetAvatarImage, for the boss coin too); the match shows
        // one of the deck's ValidAvatars, or a boss scenario's own AiOpponent where it has one (else it too is named by its deck). The coin's avatar is one the match can show:
        // kept when it already is, else one of them (a random one for a new ladder, the first when a saved run is repaired).
        private static int CoinAvatar(ArenaContent c, Arena.ArenaClientMatch m, bool pick)
        {
            int boss;
            if (c.BossAvatars.TryGetValue(m.scenarioTypeHash, out boss)) return boss;   // a boss without its own opponent is named by its deck
            List<int> valid;
            if (!c.DeckAvatars.TryGetValue(m.deckTypeHash, out valid) || valid.Count == 0 || valid.Contains(m.avatarTypeHash)) return m.avatarTypeHash;
            return pick ? valid[Rnd(valid.Count)] : valid[0];
        }

        // Runs saved by 1.0.9 or older drew the coin's avatar apart from its deck: only avatarTypeHash changes, nothing else.
        public static void RepairAvatars(List<Arena.ArenaClientMatch> matches)
        {
            ArenaContent c = content;
            if (c == null || matches == null) return;
            foreach (Arena.ArenaClientMatch m in matches) if (m != null) m.avatarTypeHash = CoinAvatar(c, m, false);
        }

        // The match side: the AI shows the coin's avatar whenever the match may show it (a deck with several ValidAvatars,
        // a boss scenario's own opponent), and a boss is named by its opponent. Returns the avatar applied, else 0.
        public static int ApplyCoinAvatar(GameConfiguration config, CcgRpc.PlayerDescription player, CustomDeck deck, Arena.ArenaClientMatch m, Scenario bossScenario)
        {
            int coin = m.avatarTypeHash;
            if (bossScenario != null && (bossScenario.AiOpponent == null || bossScenario.AiOpponent.resourceId == UniqueResourceId.GetInvalid().Id)) bossScenario = null;   // named by its deck
            bool allowed = bossScenario != null ? bossScenario.AiOpponent.resourceId == coin
                : deck != null && deck.ValidAvatars != null && deck.ValidAvatars.Exists(delegate(UniqueResourceReference v) { return v != null && v.resourceId == coin; });
            AiOpponent ai = allowed ? config.AiOpponents.Find(delegate(AiOpponent x) { return x != null && x.ResourceId.Id == coin; }) : null;
            if (ai == null) return 0;
            player.AiOpponentId = coin;
            int i = player.InventoryTypes.IndexOf("avatar");
            if (i >= 0) player.InventoryValues[i] = ai.ResourceId.UniqueName;
            else { player.InventoryTypes.Add("avatar"); player.InventoryValues.Add(ai.ResourceId.UniqueName); }
            if (bossScenario != null && !string.IsNullOrEmpty(ai.DisplayNameKey.RawKey)) player.PlayerName = ai.DisplayNameKey.RawKey;
            return coin;
        }

        // Arena ranks (profile ArenaRankItem: ratings "soloArena" / "versusArena", 9 Pit Dog .. 1 Grand Champion).
        // UESP Legends:Solo_Arena: rank up by defeating opponents: 7 wins per rank until Hero (3), then 9 per rank up to
        // Grand Champion (1); each promotion pays 50 gold; the first Grand Champion (either arena) grants a premium Adoring Fan.
        // Solo and Versus Arena rank independently with the same progression. Wins count as they happen (reconstruction:
        // UESP does not say whether promotion waits for the run's end).
        public const string SoloRank = "soloArena", VersusRank = "versusArena";
        public const int PromotionGold = 50;

        public static int RankForWins(int wins)
        {
            int rank = 9, needed = 0;
            while (rank > 1)
            {
                int step = rank > 3 ? 7 : 9;
                if (wins < needed + step) break;
                needed += step; rank--;
            }
            return rank;
        }

        public static void ArenaWin(OfflinePlayerStateData d, string type)
        {
            string mode = type == Versus ? VersusRank : SoloRank;
            Profile.ProfileRating r = d.ratings.Find(delegate(Profile.ProfileRating x) { return x.ratingMode == mode; });
            if (r == null) { r = new Profile.ProfileRating(); r.ratingMode = mode; r.rank = 9; r.rankSeen = 9; d.ratings.Add(r); }
            r.wins++;
            int target = RankForWins(r.wins);
            while (r.rank > target)
            {
                r.rank--;
                Rewards.RewardDescription reward = new Rewards.RewardDescription();
                reward.rewardId = ++d.nextRewardId; reward.source = Rewards.RewardSource.Game;
                reward.rewardPasses = new List<Rewards.RewardPassDescription> { new Rewards.RewardPassDescription {
                    rewardPassIndex = 0, bundleKey = "arena_gold_" + PromotionGold, bundleCount = 1, gold = PromotionGold,
                    rarity = Rewards.RewardRarity.Common, rewardContainerType = Rewards.RewardContainer.None } };
                d.rewards.Add(reward);
                if (r.rank == 1 && !d.adoringFanGranted)
                {
                    int fan = OfflineTitles.CardId("Adoring Fan");
                    if (fan != 0) { d.AddCards(fan, 0, 1); d.adoringFanGranted = true; }
                }
            }
            Profile.ProfileRating best = d.maxRatings.Find(delegate(Profile.ProfileRating x) { return x.ratingMode == mode; });
            if (best == null) { best = new Profile.ProfileRating(); best.ratingMode = mode; best.rank = 9; best.rankSeen = 9; d.maxRatings.Add(best); }
            if (r.rank < best.rank) { best.rank = r.rank; best.rankSeen = r.rank; }
            best.wins = Math.Max(best.wins, r.wins);
        }

        public static void RecordResult(OfflinePlayerStateData d, string type, int orderIndex, bool won)
        {
            if (type != Versus) { RecordResult(d, orderIndex, won); return; }
            Arena.ArenaClientInstance run = Run(d, Versus);
            if (run == null || run.isCompleted || run.matches == null || run.matches.Count == 0) return;
            Arena.ArenaClientMatch match = run.matches[0];
            if (won) { match.wins++; ArenaWin(d, Versus); } else match.losses++; // rank counts only validated results (Astra, T4-6)
            if (match.wins >= VersusMaxWins || match.losses >= MaxLosses) { match.completed = true; match.canSelect = false; Finish(d, Versus); }
            else NextVersusOpponent(match);
        }

        // Match result for the run (main thread, from OfflineNativeMatch).
        public static void RecordResult(OfflinePlayerStateData d, int orderIndex, bool won)
        {
            Arena.ArenaClientInstance run = Run(d);
            if (run == null || run.isCompleted || run.matches == null) return;
            Arena.ArenaClientMatch match = run.matches.Find(delegate(Arena.ArenaClientMatch x) { return x.orderIndex == orderIndex; });
            if (match == null || match.completed) return;
            if (won) { match.wins++; match.completed = true; match.canSelect = false; ArenaWin(d, Solo); } // validated result only (T4-6)
            else match.losses++;
            int wins = 0, losses = 0;
            foreach (Arena.ArenaClientMatch m in run.matches) { wins += m.wins; losses += m.losses; }
            OpenLadder(run.matches);
            if (wins >= Matches || losses >= MaxLosses) Finish(d);
        }

        // Once no unclaimed arena reward remains, a finished run stops reporting rewards (and leaves the instance list).
        public static void AfterRewardsClaimed(OfflinePlayerStateData d)
        {
            foreach (string type in new string[] { Solo, Versus })
            {
                Arena.ArenaClientInstance run = Run(d, type);
                if (run == null || !run.isCompleted || !run.hasRewards) continue;
                Rewards.RewardSource source = type == Versus ? Rewards.RewardSource.VersusArena : Rewards.RewardSource.SoloArena;
                if (!d.rewards.Exists(delegate(Rewards.RewardDescription r) { return r.source == source; })) run.hasRewards = false;
            }
        }

        private static void Finish(OfflinePlayerStateData d) { Finish(d, Solo); }

        // Rewards by wins (reconstruction): gold 20/win, soul gems 10/win, a Core pack from 3 wins, a second from 7.
        // Versus Arena (7 wins max) pays more per win: gold 30/win, gems 15/win, packs at 3, 5 and 7 wins.
        private static void Finish(OfflinePlayerStateData d, string type)
        {
            Arena.ArenaClientInstance run = Run(d, type);
            bool versus = type == Versus;
            int wins = 0;
            int losses = 0;
            foreach (Arena.ArenaClientMatch m in run.matches) { wins += m.wins; losses += m.losses; }
            OfflineTitles.ArenaFinished(d, versus, wins, losses); // undefeated-run titles
            // The client enters its arena RewardsState only while the finished run reports hasRewards.
            run.isCompleted = true; run.hasRewards = true;
            Rewards.RewardDescription reward = new Rewards.RewardDescription();
            reward.rewardId = ++d.nextRewardId; reward.source = versus ? Rewards.RewardSource.VersusArena : Rewards.RewardSource.SoloArena;
            int goldPerWin = versus ? 30 : 20, gemsPerWin = versus ? 15 : 10;
            reward.rewardPasses = new List<Rewards.RewardPassDescription>();
            reward.rewardPasses.Add(new Rewards.RewardPassDescription { rewardPassIndex = 0, bundleKey = "arena_gold_" + (goldPerWin * Math.Max(1, wins)), bundleCount = 1, rarity = Rewards.RewardRarity.Common, rewardContainerType = Rewards.RewardContainer.Bag, gold = goldPerWin * Math.Max(1, wins) });
            if (wins > 0) reward.rewardPasses.Add(new Rewards.RewardPassDescription { rewardPassIndex = 1, bundleKey = "arena_gems_" + (gemsPerWin * wins), bundleCount = 1, rarity = Rewards.RewardRarity.Rare, rewardContainerType = Rewards.RewardContainer.Bag, gems = gemsPerWin * wins });
            int packs = versus ? (wins >= 3 ? 1 : 0) + (wins >= 5 ? 1 : 0) + (wins >= 7 ? 1 : 0) : (wins >= 3 ? 1 : 0) + (wins >= 7 ? 1 : 0);
            for (int i = 0; i < packs; i++)
                reward.rewardPasses.Add(new Rewards.RewardPassDescription { rewardPassIndex = reward.rewardPasses.Count, bundleKey = "arena_pack", bundleCount = 1, rarity = Rewards.RewardRarity.Epic, rewardContainerType = Rewards.RewardContainer.Bag });
            d.rewards.Add(reward);
        }

        // The run's drafted deck and the match's opponent/scenario/lanes (main thread).
        public static bool MatchSetup(OfflinePlayerStateData d, int orderIndex, out List<int> deck, out Arena.ArenaClientMatch match)
        { return MatchSetup(d, Solo, orderIndex, out deck, out match); }

        public static bool MatchSetup(OfflinePlayerStateData d, string type, int orderIndex, out List<int> deck, out Arena.ArenaClientMatch match)
        {
            deck = null; match = null;
            Arena.ArenaClientInstance run = Run(d, type);
            if (run == null || run.isCompleted || run.phase != Arena.ArenaPhase.MatchSelection) return false;
            if (type == Solo) OpenLadder(run.matches);
            RepairAvatars(run.matches);
            match = run.matches.Find(delegate(Arena.ArenaClientMatch x) { return x.orderIndex == orderIndex; });
            deck = new List<int>(run.cardTypeHashes);
            return match != null && !match.completed && (type != Solo || match.canSelect);   // a locked boss can't be started
        }
    }
}
