using System;
using System.Collections.Generic;
using System.IO;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // Puzzle starting conditions. The installed puzzle scenarios keep their boards, hands and
    // decks, but the per-puzzle player overrides (magicka, avatar health) are NonSerialized. Values
    // come from UESP per-puzzle pages (data/puzzle-setups.tsv, compiled 2026-10-21 into
    // (research notes: puzzle-setups.tsv). Applied right after native registration:
    // both avatars' health, and the player's max magicka as a native max-magicka buff of
    // magicka - 1 (the first turn start adds the last point). Runes are not published; puzzles run
    // with none (see Apply). Reconstruction from fan data, not server data.
    public static class OfflinePuzzleSetups
    {
        public sealed class Setup { public string Name; public int ScenarioId, Magicka, PlayerHealth, OpponentHealth, PlayerRunes, OpponentRunes, OpponentMagicka; }
        private static Dictionary<string, Setup> setups;
        // Story battles whose starting values were lost the same way (ENG-34), by exact scenario name: data/story-setups.tsv.
        // Every row gives a source for its values; an incomplete row or one without sources is refused, and so is one whose
        // health is not above its runes (they would break at the start). The opponent_magicka_not_applied column is only a
        // record. The optional last column is applied (ENG-40): the opponent's max magicka during the player's first turn,
        // before its own first turn adds 1. Almalexia's creatures depend on it.
        private static Dictionary<string, Setup> storySetups;
        public static int StoryCount { get { return storySetups == null ? 0 : storySetups.Count; } }

        public static void LoadStory(string path)
        {
            Dictionary<string, Setup> loaded = new Dictionary<string, Setup>();
            if (File.Exists(path))
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] f = line.Split('\t');
                    int id, magicka, player, opponent, playerRunes = -1, opponentRunes = -1, opponentMagicka = 0;
                    if (f.Length == 0 || f[0].Length == 0 || f[0] == "scenario") continue;
                    if (f.Length < 11 || !int.TryParse(f[1], out id) || !int.TryParse(f[3], out magicka) || !int.TryParse(f[5], out player) || !int.TryParse(f[6], out opponent)
                        || !int.TryParse(f[7], out playerRunes) || !int.TryParse(f[8], out opponentRunes)
                        || magicka < 1 || player < 1 || opponent < 1 || playerRunes < 0 || playerRunes > 5 || opponentRunes < 0 || opponentRunes > 5
                        || player <= 5 * playerRunes || opponent <= 5 * opponentRunes
                        || (f.Length > 12 && f[12].Trim().Length > 0 && (!int.TryParse(f[12], out opponentMagicka) || opponentMagicka < 1))
                        || f[9].Trim().Length == 0 || f[10].Trim().Length == 0)
                    { Debug.LogWarning("OFFLINE PUZZLES: story setup refused (incomplete, unsourced or with impossible values): " + f[0]); continue; }
                    loaded[f[0]] = new Setup { Name = f[0], ScenarioId = id, Magicka = magicka, PlayerHealth = player, OpponentHealth = opponent,
                        PlayerRunes = playerRunes, OpponentRunes = opponentRunes, OpponentMagicka = opponentMagicka };
                }
            storySetups = loaded;
            Debug.Log("OFFLINE PUZZLES: loaded " + loaded.Count + " story battle setups from " + path);
        }

        private static string Key(string name)
        {
            System.Text.StringBuilder key = new System.Text.StringBuilder();
            foreach (char c in name ?? "") if (char.IsLetterOrDigit(c)) key.Append(char.ToLowerInvariant(c));
            return key.ToString();
        }

        public static void Load(string path)
        {
            Dictionary<string, Setup> loaded = new Dictionary<string, Setup>();
            if (File.Exists(path))
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] f = line.Split('\t');
                    int magicka, player, opponent;
                    if (f.Length < 6 || f[0] == "set" || !int.TryParse(f[3], out magicka) || !int.TryParse(f[4], out player) || !int.TryParse(f[5], out opponent)) continue;
                    // ENG-47: a row's runes count only when its health sits above every rune it keeps (else they would all break at once).
                    int playerRunes = 0, opponentRunes = 0;
                    if (f.Length > 7 && (!int.TryParse(f[6], out playerRunes) || playerRunes < 0 || playerRunes > 5 || player <= 5 * playerRunes)) playerRunes = 0;
                    if (f.Length > 7 && (!int.TryParse(f[7], out opponentRunes) || opponentRunes < 0 || opponentRunes > 5 || opponent <= 5 * opponentRunes)) opponentRunes = 0;
                    loaded[Key(f[1])] = new Setup { Name = f[1], Magicka = magicka, PlayerHealth = player, OpponentHealth = opponent, PlayerRunes = playerRunes, OpponentRunes = opponentRunes };
                }
            setups = loaded;
            Debug.Log("OFFLINE PUZZLES: loaded " + loaded.Count + " puzzle setups from " + path);
        }

        // A story battle's exact name, or "PUZ_<giver>_<PuzzleName>" -> its setup (null when there is none).
        public static Setup Find(string scenarioName)
        {
            Setup story;
            if (storySetups != null && scenarioName != null && storySetups.TryGetValue(scenarioName, out story)) return story;
            if (setups == null || scenarioName == null || !scenarioName.StartsWith("PUZ_", StringComparison.Ordinal)) return null;
            int split = scenarioName.IndexOf('_', 4);
            string title;
            if (!Titles.TryGetValue(scenarioName, out title)) title = split > 0 ? scenarioName.Substring(split + 1) : "";
            Setup setup;
            return setups.TryGetValue(Key(title), out setup) ? setup : null;
        }

        // ENG-153: puzzles whose scenario name is not their title. Titles from the game's own text (localization-original-en_US):
        // isles.Puzzles.Haskill.TheBiggerTheyAre.title, puzzles.set4.<Guildsworn|Daggerfall|Dominion|Empire|Ebonheart>.title;
        // OrcishLibrarian is named after its card, renamed Arcanaeum Librarian (its PUZOrcishLibrarian dialogue, the card's text).
        private static readonly Dictionary<string, string> Titles = new Dictionary<string, string> {
            { "PUZ_Divayth_OrcishLibrarian", "Arcanaeum Librarian" },
            { "PUZ_Haskill_BiggerTheyAre", "The Bigger They Are" },
            { "PUZ_Bonus_Guildsworn", "Expert Opinion" },
            { "PUZ_Bonus_Daggerfall", "Mobilized for War" },
            { "PUZ_Bonus_Dominion", "Powering Up" },
            { "PUZ_Bonus_Empire", "Empress's New Recruits" },
            { "PUZ_Bonus_Ebonheart", "Battle Hardened" } };

        // The match whose opponent gets its max magicka at the player's first turn. Set at registration, the buff did not reach
        // the AI's avatar in the game modes (OfflineModes.OnTurnStart), so it is added then, the way they do it.
        private static Simulation magickaMatch;
        private static int magickaAmount;

        // Called once the turn's own magicka is set. The player goes first in these battles.
        public static void OnTurnStart(Simulation s, TurnState t, PlayerState p)
        {
            if (magickaMatch != s || p.PlayerType != (int)PlayerType.Normal) return;
            magickaMatch = null;
            PlayerState opponent = s.Players.Find(delegate(PlayerState x) { return x != p; });
            ServerCard avatar = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, opponent.NetId, GameZoneName.AvatarBoard);
            if (avatar == null) { Debug.LogWarning("OFFLINE PUZZLES: no opponent avatar for its starting magicka"); return; }
            ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(s, t);
            avatar.AddMaxManaBuff(gs, magickaAmount);
            avatar.RecalculateEnchantmentsWithTriggers(gs, null);
            HistoryLoggingUtilities.LogFullCardRefresh(s.HistoryLog, s.CardCatalog, new List<ServerCard> { avatar }, false);
            PlayerActions.SetMana.StaticExecute(gs, opponent, magickaAmount);
        }

        public static void Apply(Simulation sim, Setup setup)
        {
            magickaMatch = setup.OpponentMagicka > 0 ? sim : null;
            magickaAmount = setup.OpponentMagicka;
            ServerEffectUtilities.TriggerGameState gs = new ServerEffectUtilities.TriggerGameState(sim.HistoryLog, sim.RandomGenerator, sim.CardCatalog, sim.Players,
                new ServerEffectUtilities.TriggerQueues(), sim.ActiveQuests, new List<CustomDisplayCard>(), sim._scenarioId);
            foreach (PlayerState player in sim.Players)
            {
                // At registration the avatar is still in its AvatarDeck zone (it moves to AvatarBoard at game start).
                ServerCard avatar = sim.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, player.NetId, GameZoneName.AvatarDeck)
                    ?? sim.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, player.NetId, GameZoneName.AvatarBoard);
                if (avatar == null) { List<ServerCard> any = sim.CardCatalog.GatherCardList(delegate(ServerCard c) { return c.OwnerNetId == player.NetId && c.HasSubtype(CardSubtype.Avatar); }); avatar = any.Count > 0 ? any[0] : null; }
                Debug.Log("OFFLINE PUZZLES: " + setup.Name + " player " + player.NetId.Id + " avatar " + (avatar == null ? "absent" : avatar.CurrentGameZoneName.ToString()));
                if (avatar == null) continue;
                bool human = player.PlayerType == (int)PlayerType.Normal;
                // Most puzzles have no runes (health below every threshold; the decks are empty). Rows give each side's (ENG-47).
                int runes = human ? setup.PlayerRunes : setup.OpponentRunes;
                player.SetAttribute(AttributeType.NumRunes, runes); player.SetAttribute(AttributeType.NumStartingRunes, runes);
                int health = human ? setup.PlayerHealth : setup.OpponentHealth;
                // The magicka buff recalculates the avatar's enchantments, which re-derives health from the
                // definition: apply it first, then the puzzle health.
                if (human && setup.Magicka > 1) avatar.AddMaxManaBuff(gs, setup.Magicka - 1);
                if (health > 0) { avatar.SetAttribute(AttributeType.StartingHealth, health); avatar.SetAvatarHealthPreGame(health); }
            }
        }
    }
}
