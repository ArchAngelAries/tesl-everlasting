using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-47: Telvanni Initiation starts with 7 of 7 magicka on the player's first turn (videos of the original game show it).
    // The messages never show a setup value. Version 3 has its own start: StartSummonTests' start lets the AI play the human's
    // seat until the first turn is seen, and this puzzle was already over by then. Here nobody makes a decision at all.
    public static class TelvanniMagickaTests
    {
        public static void Run(GameConfiguration config, string output, Action<string, Action> test)
        {
            test("eng153-every-puzzle-the-client-can-start-finds-its-setup", delegate {
                FieldInfo field = typeof(OfflinePuzzleSetups).GetField("setups", BindingFlags.Static | BindingFlags.NonPublic);
                object old = field.GetValue(null);
                try
                {
                    OfflinePuzzleSetups.Load(OfflinePaths.DataNear(output, "puzzle-setups.tsv"));
                    List<string> missing = new List<string>(); int count = 0;
                    foreach (Scenario s in config.Scenarios)
                    {
                        string n = s == null ? "" : s.ResourceId.UniqueName;
                        if (!n.StartsWith("PUZ_", StringComparison.Ordinal)) continue;
                        count++;
                        if (OfflinePuzzleSetups.Find(n) == null) missing.Add(n);
                    }
                    Require(count >= 51, "SETUP: only " + count + " puzzle scenarios in the configuration.");
                    Require(missing.Count == 0, missing.Count + " of " + count + " puzzles find no setup: " + string.Join(", ", missing.ToArray()));
                }
                finally { field.SetValue(null, old); }
            });
            // Bug report 1194685: every puzzle starts with its row's magicka, health (both sides) and runes, as the match really applies
            // them; failures name the puzzle and which value differs, not the values.
            test("eng153-every-puzzle-starts-with-its-rows-magicka-health-and-runes", delegate {
                FieldInfo field = typeof(OfflinePuzzleSetups).GetField("setups", BindingFlags.Static | BindingFlags.NonPublic);
                object old = field.GetValue(null);
                try
                {
                    OfflinePuzzleSetups.Load(OfflinePaths.DataNear(output, "puzzle-setups.tsv"));
                    List<string> wrong = new List<string>(); int count = 0;
                    foreach (Scenario sc in config.Scenarios)
                    {
                        string n = sc == null ? "" : sc.ResourceId.UniqueName;
                        if (!n.StartsWith("PUZ_", StringComparison.Ordinal)) continue;
                        OfflinePuzzleSetups.Setup setup = OfflinePuzzleSetups.Find(n);
                        if (setup == null) { wrong.Add(n + " (no row)"); continue; }
                        count++;
                        string bad = "";
                        try
                        {
                            FirstTurn(config, sc.ResourceId.Id, setup, delegate(Simulation s, PlayerState me) {
                                PlayerState foe = s.Players[1 - s.Players.IndexOf(me)];
                                ServerCard mine = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, me.NetId, GameZoneName.AvatarBoard);
                                ServerCard theirs = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, foe.NetId, GameZoneName.AvatarBoard);
                                if (mine == null || theirs == null) { bad = " avatar"; return; }
                                if (me.QueryAttribute(AttributeType.Mana).Value != setup.Magicka || mine.QueryAttribute(AttributeType.MaxMana).Value != setup.Magicka) bad += " magicka";
                                if (mine.CurrentHealth != setup.PlayerHealth) bad += " health";
                                // The opponent's starting health is the row's; a puzzle's own opening effects may change it before the first move
                                // (Sun-in-Shadow: 1 damage), so either the current or the starting value must be the row's.
                                if (theirs.CurrentHealth != setup.OpponentHealth && theirs.QueryAttribute(AttributeType.StartingHealth).Value != setup.OpponentHealth) bad += " opponent-health";
                                if (me.QueryAttribute(AttributeType.NumRunes).Value != setup.PlayerRunes) bad += " runes";
                                if (foe.QueryAttribute(AttributeType.NumRunes).Value != setup.OpponentRunes) bad += " opponent-runes"; });
                        }
                        catch (Exception e) { bad = " start failed: " + e.GetType().Name; }
                        if (bad != "") wrong.Add(n + ":" + bad);
                    }
                    Require(count >= 51, "SETUP: only " + count + " puzzles have rows.");
                    Require(wrong.Count == 0, wrong.Count + " of " + count + " puzzles start with other values: " + string.Join("; ", wrong.ToArray()));
                }
                finally { field.SetValue(null, old); }
            });
            test("eng153-seeking-trouble-starts-with-3-player-runes", delegate {
                Scenario st = config.Scenarios.Find(delegate(Scenario s) { return s != null && s.ResourceId.UniqueName.StartsWith("PUZ_") && s.ResourceId.UniqueName.Contains("SeekingTrouble"); });
                Require(st != null, "SETUP: no Seeking Trouble puzzle.");
                FieldInfo field = typeof(OfflinePuzzleSetups).GetField("setups", BindingFlags.Static | BindingFlags.NonPublic);
                object old = field.GetValue(null);
                try
                {
                    OfflinePuzzleSetups.Load(OfflinePaths.DataNear(output, "puzzle-setups.tsv"));
                    OfflinePuzzleSetups.Setup setup = OfflinePuzzleSetups.Find(st.ResourceId.UniqueName);
                    Require(setup != null, "SETUP: Seeking Trouble has no row.");
                    int runes = -1;
                    FirstTurn(config, st.ResourceId.Id, setup, delegate(Simulation s, PlayerState me) { runes = me.QueryAttribute(AttributeType.NumRunes).Value; });
                    Require(runes == 3, "Seeking Trouble starts with " + runes + " player runes, not 3.");
                }
                finally { field.SetValue(null, old); }
            });
            test("puzzle-telvanni-initiation-first-turn-magicka-is-7-of-7", delegate {
                List<Scenario> found = config.Scenarios.FindAll(delegate(Scenario s) {
                    string n = s == null ? "" : s.ResourceId.UniqueName;
                    return n.StartsWith("PUZ_", StringComparison.Ordinal) && n.IndexOf("Telvanni", StringComparison.OrdinalIgnoreCase) >= 0
                        && n.IndexOf("Initiation", StringComparison.OrdinalIgnoreCase) >= 0; });
                Require(found.Count == 1, "SETUP: expected one Telvanni Initiation puzzle, found " + found.Count + ".");
                FieldInfo field = typeof(OfflinePuzzleSetups).GetField("setups", BindingFlags.Static | BindingFlags.NonPublic);
                object old = field.GetValue(null);
                try
                {
                    OfflinePuzzleSetups.Load(OfflinePaths.DataNear(output, "puzzle-setups.tsv"));
                    OfflinePuzzleSetups.Setup setup = OfflinePuzzleSetups.Find(found[0].ResourceId.UniqueName);
                    Require(setup != null, "SETUP: the puzzle has no setup.");
                    int current = -1, max = -1;
                    FirstTurn(config, found[0].ResourceId.Id, setup, delegate(Simulation s, PlayerState me) {
                        ServerCard avatar = s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, me.NetId, GameZoneName.AvatarBoard);
                        Require(avatar != null, "SETUP: no avatar on the board.");
                        current = me.QueryAttribute(AttributeType.Mana).Value;
                        max = avatar.QueryAttribute(AttributeType.MaxMana).Value; });
                    Require(current == 7 && max == 7, "The first turn doesn't start with 7 of 7 magicka.");
                }
                finally { field.SetValue(null, old); }
            });
        }

        // The scenario's real start with its loaded setup, as the match start applies it, up to the player's first decision.
        internal static void FirstTurn(GameConfiguration config, int scenario, OfflinePuzzleSetups.Setup setup, Action<Simulation, PlayerState> check)
        {
            Simulation sim = new Simulation();
            using (StoryScenarioRules.Prepare(config, scenario))
            {
                try
                {
                    MatchConfiguration.StartInfo info = new MatchConfiguration.StartInfo { ScenarioId = scenario, RandomNumberGenerator = new RandomIntegerGenerator(7) };
                    for (int slot = 0; slot < 2; slot++)
                    {
                        PlayerDescription d = new PlayerDescription { PlayerName = "Puzzle start " + slot, AvatarCardId = OrdinaryMatchRules.BaseAvatarId, AiOpponentId = UniqueResourceId.GetInvalid().Id };
                        for (int n = 0; n < 12; n++) { d.Deck.Add(620729069); d.Premium.Add(false); }   // the scenario's own decks replace these
                        info.Users[slot] = new MatchConfiguration.User { CustomDeck = d, Type = slot == 0 ? PlayerType.Normal : PlayerType.AiOpponent,
                            EncryptionKey = new byte[32], ObserverEncryptionKey = new byte[32], SecretKey = "puzzle-start-" + slot, SpectatorKey = "puzzle-start-observer-" + slot };
                    }
                    LifecycleRestoration.HumanFirst = true;
                    try { LifecycleRestoration.Start(sim, null, info); } finally { LifecycleRestoration.HumanFirst = false; }
                    OfflinePuzzleSetups.Apply(sim, setup);
                    PlayerState me = sim.Players.Find(delegate(PlayerState p) { return p.PlayerType == (int)PlayerType.Normal; });
                    int seat = sim.Players.IndexOf(me);
                    me.IsHuman = false;   // no transport exists here
                    sim._disableAiDecisions = true;
                    sim.PlayerServiceClients[seat].Stop();
                    sim.PlayerServiceClients[seat] = new PlayerServiceClient(false, me.NetId, new byte[32], "puzzle-start-human", "", null, false, false, false);
                    bool ready = false;
                    for (int tick = 0; tick < 1500 && !ready && sim._gameState.GamePhase != GamePhase.Results; tick++)
                    {
                        if (sim._gameState.GamePhase != GamePhase.GatherPlayers) me.IsHuman = true;   // a puzzle's own rules end it for a seat that isn't human
                        LifecycleRestoration.FixedUpdate(sim);
                        TurnState t = sim._turnStateStack.Count == 0 ? null : sim._turnStateStack.Peek();
                        ready = sim._gameState.GamePhase == GamePhase.MainLoop && t != null && t.Phase == TurnPhase.PlayCards && t.CurrentSequence == null && t.CurrentCommandItem != null;
                    }
                    Require(ready, "SETUP: the puzzle didn't reach its first turn (" + sim._gameState.GamePhase + ").");
                    Require(sim.Players[sim._turnStateStack.Peek().ActivePlayerIndex] == me && me.QueryAttribute(AttributeType.TurnCount).Value == 1, "SETUP: it isn't the player's first turn.");
                    check(sim, me);
                }
                finally { RuneProphecyRestoration.Clear(sim); if (sim.PlayerServiceClients != null) foreach (PlayerServiceClient client in sim.PlayerServiceClients) if (client != null) client.Stop(); }
            }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
