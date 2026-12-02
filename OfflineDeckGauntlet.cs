using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using CcgRpc;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // Native diagnostic "deckgauntlet:<dir>" (Run-NativeDiagnostic.ps1 -Menu deckgauntlet:<dir>): plays scheduled AI-vs-AI
    // matches between constructed decks, server-side only (no board, no rendering), with ordinary rules and the base avatar,
    // exactly as OriginalRecipeMatchTests plays its full match. Both seats use the offline strategy.
    // <dir>/decks.tsv   : key \t id:count,id:count,...
    // <dir>/matches.tsv : match \t deckA \t deckB \t seed      (deck A takes slot 0)
    // <dir>/results.tsv : appended one row per match (resumable: matches already there are skipped)
    // <dir>/coverage.tsv: per deck, copies whose card rules are restored (RuleImporter) vs metadata-only
    // <dir>/done.txt    : written at the end; then the process exits.
    public static class OfflineDeckGauntlet
    {
        private const int MaxTicks = 60000;
        private const float MaxSeconds = 90f;

        // The diagnostic driver waits for this before it ends the process.
        public static bool Running;
        public static IEnumerator Run(string dir)
        {
            Running = true;
            IEnumerator matches = RunMatches(dir);
            try { while (matches.MoveNext()) yield return matches.Current; }
            finally { Running = false; }
        }

        private static IEnumerator RunMatches(string dir)
        {
            yield return null;
            OfflineNativeMatch.PrepareEngine();
            GameConfiguration config = GameManager.Instance.Config;
            Debugging = File.Exists(Path.Combine(dir, "debug.txt"));
            // Opponent data for deck/opponent matching: every original AiOpponent with its inferred race, and every
            // practice AI deck identity with its colours and valid avatars.
            StringBuilder opp = new StringBuilder("unique_name\tid\tdisplay_name\trace\timage\n");
            foreach (EverlastingHost.OpponentInfo o in EverlastingHost.AiOpponents())
                opp.Append(o.UniqueName).Append('\t').Append(o.Id).Append('\t').Append(Clean(o.DisplayName)).Append('\t').Append(o.Race).Append('\t').Append(o.Image).Append('\n');
            File.WriteAllText(Path.Combine(dir, "opponents.tsv"), opp.ToString());
            StringBuilder aiTable = new StringBuilder("ai_deck\tpractice\tproduction\tcolors\topponent_name\tvalid_avatars\n");
            foreach (CustomDeck cd in config.CustomDecks)
            {
                if (cd == null) continue;
                List<string> av = new List<string>();
                foreach (UniqueResourceReference r in cd.ValidAvatars) { AiOpponent a = config.AiOpponents.Find(delegate(AiOpponent x) { return x != null && x.ResourceId.Id == r.resourceId; }); av.Add(a == null ? r.resourceId.ToString() : a.ResourceId.UniqueName); }
                aiTable.Append(cd.ResourceId.UniqueName).Append('\t').Append(cd.AvailableInPractice).Append('\t').Append(cd.Production).Append('\t')
                    .Append(string.Join(",", (cd.Colors ?? new List<CardSubtype>()).ConvertAll(delegate(CardSubtype c) { return c.ToString(); }).ToArray())).Append('\t')
                    .Append(Clean(cd.OpponentName.RawKey)).Append('\t').Append(string.Join(",", av.ToArray())).Append('\n');
            }
            File.WriteAllText(Path.Combine(dir, "ai-decks.tsv"), aiTable.ToString());
            Dictionary<string, List<int>> decks = new Dictionary<string, List<int>>();
            StringBuilder coverage = new StringBuilder("deck\tcards\trestored\tmetadata_only\tmissing\tmetadata_only_cards\n");
            foreach (string line in File.ReadAllLines(Path.Combine(dir, "decks.tsv")))
            {
                string[] f = line.Split('\t');
                if (f.Length < 2 || f[0] == "deck") continue;
                List<int> ids = new List<int>();
                int restored = 0, meta = 0, missing = 0; List<string> metaNames = new List<string>();
                foreach (string entry in f[1].Split(','))
                {
                    string[] p = entry.Split(':');
                    int id = int.Parse(p[0]), n = int.Parse(p[1]);
                    Card card = config.FindCardById(id);
                    if (card == null) { missing += n; continue; }
                    if (RuleImporter.IsSupported(id)) restored += n; else { meta += n; metaNames.Add(card.Name.Replace(',', ' ')); }
                    for (int i = 0; i < n; i++) ids.Add(id);
                }
                decks[f[0]] = ids;
                coverage.Append(f[0]).Append('\t').Append(ids.Count).Append('\t').Append(restored).Append('\t').Append(meta).Append('\t').Append(missing)
                    .Append('\t').Append(string.Join("|", metaNames.ToArray())).Append('\n');
            }
            File.WriteAllText(Path.Combine(dir, "coverage.tsv"), coverage.ToString());
            string resultsPath = Path.Combine(dir, "results.tsv");
            HashSet<string> done = new HashSet<string>();
            if (File.Exists(resultsPath)) foreach (string line in File.ReadAllLines(resultsPath)) { int tab = line.IndexOf('\t'); if (tab > 0) done.Add(line.Substring(0, tab)); }
            else File.WriteAllText(resultsPath, "match\tdeck_a\tdeck_b\tseed\tresult\tfirst\tturns_a\tturns_b\thealth_a\thealth_b\trunes_lost_a\trunes_lost_b\tticks\tms\terror\tpolicy_a\tpolicy_b\n");
            int played = 0, failed = 0;
            foreach (string line in File.ReadAllLines(Path.Combine(dir, "matches.tsv")))
            {
                string[] f = line.Split('\t');
                if (f.Length < 4 || f[0] == "match" || done.Contains(f[0])) continue;
                string row;
                if (!decks.ContainsKey(f[1]) || !decks.ContainsKey(f[2])) row = "error\t\t\t\t\t\t\t\t0\t0\tunknown deck";
                else
                {
                    // optional columns 5 and 6: each seat's decision-maker (OfflineAiPolicy: strategic, random or greedy;
                    // AI strength measurement, tracker AGT-6)
                    string pa = f.Length > 4 ? OfflineAiPolicy.Known(f[4]) : OfflineAiPolicy.Strategic, pb = f.Length > 5 ? OfflineAiPolicy.Known(f[5]) : OfflineAiPolicy.Strategic;
                    try { row = Play(config, decks[f[1]], decks[f[2]], int.Parse(f[3]), pa, pb) + "\t" + pa + "\t" + pb; played++; }
                    catch (Exception e)
                    {
                        row = "error\t\t\t\t\t\t\t\t0\t0\t" + Clean(e.GetType().Name + ": " + e.Message); failed++;
                        UnityEngine.Debug.LogError("OFFLINE DECK GAUNTLET: " + f[0] + " failed: " + e);   // stack for the log (ENG-15)
                    }
                }
                File.AppendAllText(resultsPath, f[0] + "\t" + f[1] + "\t" + f[2] + "\t" + f[3] + "\t" + row + "\n");
                yield return null;
            }
            File.WriteAllText(Path.Combine(dir, "done.txt"), "played\t" + played + "\nfailed\t" + failed + "\nbetray_events\t" + BetrayEvents + "\nbetray_shown\t" + BetrayShown + "\nbetray_matches\t" + BetrayMatches + "\n");
            StringBuilder plays = new StringBuilder("card_id\tcard\tplays\tmatches\n");
            foreach (KeyValuePair<int, int> e in Plays)
            {
                Card card = config.FindCardById(e.Key);
                plays.Append(e.Key).Append('\t').Append(card == null ? "?" : Clean(card.Name)).Append('\t').Append(e.Value).Append('\t').Append(PlayMatches[e.Key]).Append('\n');
            }
            File.WriteAllText(Path.Combine(dir, "plays.tsv"), plays.ToString());
            UnityEngine.Debug.Log("OFFLINE DECK GAUNTLET: " + played + " played, " + failed + " failed, Betray events " + BetrayEvents + " (shown " + BetrayShown + ") in " + BetrayMatches + " matches -> " + resultsPath);
            yield return new WaitForSeconds(1f);
            Process.GetCurrentProcess().Kill();
        }

        // Diagnostics (<dir>/debug.txt present): seeded deck vs requested deck, and what each side actually played.
        private static bool Debugging, lostReported;
        // ENG-25: Betray sacrifices (EventBetray) and their replays announced to the client (MOVE_CARDS into the Betray zone)
        private static int BetrayEvents, BetrayShown, BetrayMatches;
        // Plays of each card, and the matches with at least one, in completed matches of this process (<dir>/plays.tsv)
        private static readonly Dictionary<int, int> Plays = new Dictionary<int, int>(), PlayMatches = new Dictionary<int, int>();
        private static void CountBetrays(Simulation sim)
        {
            IList log = historyMessages == null ? null : historyMessages.GetValue(sim.HistoryLog) as IList;
            if (log == null) return;
            int events = 0;
            HashSet<int> seen = new HashSet<int>();
            foreach (object o in log)
            {
                HistoryItem h = (HistoryItem)o;
                // Each play writes one ActionPlayToBoard, and its first card is the one played (a Betray replay is a play of its own).
                if (h.Type == HistoryType.ActionPlayToBoard && h.AffectedCardsArray.Count > 0)
                {
                    int id = h.AffectedCardsArray[0].CardId, n;
                    Plays.TryGetValue(id, out n); Plays[id] = n + 1;
                    if (seen.Add(id)) { PlayMatches.TryGetValue(id, out n); PlayMatches[id] = n + 1; }
                }
                if (h.Type == HistoryType.EventBetray) events++;
                if (h.Type == HistoryType.ActionMoveCards && h.AffectedCardsArray.Count > 0 && h.AffectedCardsArray[0].CurrentPosition.GameZoneName == (int)GameZoneName.Betray) BetrayShown++;
            }
            BetrayEvents += events; if (events > 0) BetrayMatches++;
        }
        private static readonly System.Reflection.FieldInfo historyMessages = HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_messageLog");
        // ENG-15: a card that says it is on the board but is in none of its owner's zones (MoveToDeathrattle later throws
        // "is in null zone"). Logs the first one per process with the recent history.
        private static void ReportLostCard(Simulation sim, int tick)
        {
            List<ServerCard> lost = sim.CardCatalog.GatherCardList(delegate(ServerCard c) {
                return c.CurrentGameZoneType == GameZoneType.Board && sim.CardCatalog.FindNameOfZoneThatContainsCardInstance(c) == GameZoneName.None; });
            if (lost.Count == 0) return;
            lostReported = true;
            StringBuilder text = new StringBuilder("OFFLINE DECK GAUNTLET: lost card at tick " + tick + ":");
            foreach (ServerCard c in lost)
                text.Append(" " + c.GetCardName() + " uid " + c.NetUid.Id + " owner " + c.OwnerNetId.Id + " original " + c.OriginalOwnerNetId.Id + " zone " + c.CurrentGameZoneName
                    + " lane " + c.CurrentLaneIndex + " health " + c.CurrentHealth + ";");
            IList log = historyMessages == null ? null : historyMessages.GetValue(sim.HistoryLog) as IList;
            if (log != null)
                for (int i = Math.Max(0, log.Count - 60); i < log.Count; i++)
                {
                    HistoryItem h = (HistoryItem)log[i];
                    text.Append("\n  " + h.Type + " actor " + h.ActorCardNetUid + " target " + h.TargetCardNetUid);
                    for (int k = 0; k < h.AffectedCardsArray.Count; k++) text.Append(" [" + h.AffectedCardsArray[k].CardNetUid + " z" + h.AffectedCardsArray[k].CurrentPosition.GameZoneName + "]");
                }
            UnityEngine.Debug.LogError(text.ToString());
        }
        private static int Matching(PlayerState p, List<int> requested)
        {
            Dictionary<int, int> want = new Dictionary<int, int>();
            foreach (int id in requested) { int n; want.TryGetValue(id, out n); want[id] = n + 1; }
            int matching = 0;
            foreach (int id in p.StartingDeck) { int n; if (want.TryGetValue(id, out n) && n > 0) { want[id] = n - 1; matching++; } }
            return matching;
        }

        private static string Played(Simulation sim, PlayerState p, List<int> requested)
        {
            int played = 0, inDeck = 0, inHand = 0, board = 0, cemetery = 0, matching = 0;
            Dictionary<int, int> want = new Dictionary<int, int>();
            foreach (int id in requested) { int n; want.TryGetValue(id, out n); want[id] = n + 1; }
            foreach (int id in p.StartingDeck) { int n; if (want.TryGetValue(id, out n) && n > 0) { want[id] = n - 1; matching++; } }
            foreach (ServerCard c in sim.CardCatalog.GatherCardList(delegate(ServerCard x) { return x.OriginalOwnerNetId == p.NetId && x.StartedInDeck; }))
            {
                played += c.QueryGameJournalCount(CardJournal.Played);
                if (c.CurrentGameZoneName == GameZoneName.Deck) inDeck++;
                else if (c.CurrentGameZoneName == GameZoneName.Hand) inHand++;
                else if (c.CurrentGameZoneName == GameZoneName.CreatureBoard) board++;
                else if (c.CurrentGameZoneName == GameZoneName.Cemetery) cemetery++;
            }
            return "req=" + requested.Count + " seeded=" + p.StartingDeck.Count + " match=" + matching + " played=" + played + " deck=" + inDeck
                + " hand=" + inHand + " board=" + board + " grave=" + cemetery + " mana=" + p.QueryAttribute(AttributeType.MaxMana).Value;
        }

        private static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }

        private static int Health(Simulation sim, PlayerState p)
        {
            ServerCard avatar = sim.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, p.NetId, GameZoneName.AvatarBoard);
            return avatar == null ? -99 : avatar.CurrentHealth;
        }

        // One full match; returns "result first turns_a turns_b health_a health_b runes_a runes_b ticks ms error".
        private static string Play(GameConfiguration config, List<int> a, List<int> b, int seed, string policyA, string policyB)
        {
            Simulation sim = new Simulation();
            Stopwatch clock = Stopwatch.StartNew();
            using (IDisposable scope = OrdinaryMatchRules.Prepare(config))
            {
                try
                {
                    MatchConfiguration.StartInfo info = new MatchConfiguration.StartInfo { ScenarioId = OrdinaryMatchRules.DefaultScenarioId, RandomNumberGenerator = new RandomIntegerGenerator(seed) };
                    List<int>[] lists = { a, b };
                    for (int slot = 0; slot < 2; slot++)
                    {
                        PlayerDescription d = new PlayerDescription { PlayerName = "Gauntlet " + slot, AvatarCardId = OrdinaryMatchRules.BaseAvatarId, AiOpponentId = UniqueResourceId.GetInvalid().Id };
                        foreach (int id in lists[slot]) { d.Deck.Add(id); d.Premium.Add(false); }
                        info.Users[slot] = new MatchConfiguration.User { CustomDeck = d, Type = PlayerType.AiOpponent, EncryptionKey = new byte[32], ObserverEncryptionKey = new byte[32],
                            SecretKey = "deck-gauntlet-" + slot, SpectatorKey = "deck-gauntlet-observer-" + slot };
                    }
                    OrdinaryMatchRules.ValidateStart(info);
                    OfflineAiPolicy.Set(sim, "Gauntlet 0", policyA, "Gauntlet 1", policyB, seed);
                    LifecycleRestoration.Start(sim, null, info);
                    int ticks = 0, first = -1;
                    string error = "";
                    while (sim._gameState.GamePhase != GamePhase.Results)
                    {
                        if (ticks >= MaxTicks) { error = "tick limit"; break; }
                        if ((ticks & 255) == 0 && clock.ElapsedMilliseconds > MaxSeconds * 1000) { error = "time limit"; break; }
                        LifecycleRestoration.FixedUpdate(sim); ticks++;
                        if (Debugging && !lostReported) ReportLostCard(sim, ticks);
                        if (first < 0 && sim._gameState.GamePhase == GamePhase.MainLoop && sim._turnStateStack.Count > 0) first = sim._turnStateStack.Peek().TurnPlayerIndex;
                    }
                    CountBetrays(sim);
                    // sim.Players is not in StartInfo slot order: find each deck's player by its seeded starting deck.
                    PlayerState p0 = sim.Players[0], p1 = sim.Players[1];
                    if (Matching(p0, b) + Matching(p1, a) > Matching(p0, a) + Matching(p1, b)) { p0 = sim.Players[1]; p1 = sim.Players[0]; }
                    string result;
                    if (sim._gameState.GamePhase != GamePhase.Results) result = "draw";
                    else if (sim.WinnerId == p0.NetId && sim.LoserId == p1.NetId) result = "a";
                    else if (sim.WinnerId == p1.NetId && sim.LoserId == p0.NetId) result = "b";
                    else result = "draw";
                    if (Debugging) error += "|" + Played(sim, p0, a) + "|" + Played(sim, p1, b);
                    PlayerState starter = first >= 0 && first < 2 ? sim.Players[first] : null;
                    return result + "\t" + (starter == null ? "" : starter == p0 ? "a" : "b") + "\t" + p0.QueryAttribute(AttributeType.TurnCount).Value + "\t" + p1.QueryAttribute(AttributeType.TurnCount).Value
                        + "\t" + Health(sim, p0) + "\t" + Health(sim, p1) + "\t" + p0.QueryAttribute(AttributeType.NumRunesLost).Value + "\t" + p1.QueryAttribute(AttributeType.NumRunesLost).Value
                        + "\t" + ticks + "\t" + clock.ElapsedMilliseconds + "\t" + error;
                }
                finally
                {
                    OfflineAiPolicy.Clear();
                    RuneProphecyRestoration.Clear(sim);
                    if (sim.PlayerServiceClients != null) foreach (PlayerServiceClient client in sim.PlayerServiceClients) if (client != null) client.Stop();
                }
            }
        }
    }
}
