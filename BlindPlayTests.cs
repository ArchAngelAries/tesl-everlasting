using System;
using System.Collections.Generic;
using System.Reflection;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // AGT-10 change 3 (blind plays), head's conditions. The list of actions the AI may play blind is pinned by id over all production
    // actions. Each listed card, played by ChooseDecision on a board with one Mudcrab each, leaves the enemy's cards and health as
    // they were and, where it makes a card, makes it on the AI's side; no prompt or choice window opens. No blind play without room,
    // never into a full lane, never before a play the scorer values, and never a card off the list.
    public static class BlindPlayTests
    {
        private const int Crab = 620729069, Siege = -1921374145, Reinforcements = 398739133, CrassiusFavor = 171446553, CliffRacerOnslaught = -2141751191, FreshStart = 1302969705;
        private static readonly string[] Makes = { "CreateToken", "CreateCardFromTemplate", "Invade", "CustomSummonToBoard", "EquipNewItem" };

        // Every production action BlindKinds accepts (id order). Filled from the engine's own reading of the original rules.
        private static readonly int[] Pinned = {
            -2144786523,   // Raiding Party
            -2022683313,   // Lunar Sway
            -1982709704,   // Daring Heist
            -1978336192,   // Smuggler's Haul
            -1943947693,   // Nest of Vipers
            -1603644698,   // Imperial Reinforcements
            -1594328847,   // Brilliant Experiment
            -1565163939,   // A Land Divided
            -1536671454,   // Vvardvark Experiment
            -1470562179,   // Plunder
            -1346941116,   // Call of Valor
            -1335388742,   // Illusory Defenses
            -1156862687,   // Rising of Bones
            -1061627124,   // Daggers in the Dark
            -1038531871,   // Bedlam
            -1033310392,   // Slaughterfish Spawning
            -587697859,   // Revealing the Unseen
            -587531429,   // Scouting Patrol
            -374586671,   // Strategic Deployment
            -140181666,   // Raiding Party
            -88667885,   // Vision of the Tenth Eye
            -76939763,   // Skeever Infestation
            -30507580,   // Healing Potion
            66375444,   // Madness Beckons
            171446553,   // Crassius' Favor
            195135320,   // Bandit Ambush
            251949038,   // Imposter's Mission
            295816744,   // Skeever Infestation
            398739133,   // Imperial Reinforcements
            864023059,   // Battlemage's Onslaught
            908812419,   // Midnight Sweep
            944213266,   // Spoils of War
            1268231575,   // Revealing the Unseen
            1268972504,   // Blessing of the Grove
            1302969705,   // Fresh Start
            1350408783,   // Sotha Sil's Blessing
            1638037568,   // Spoils of War
            1898861704,   // Apprentice's Potion
            1969717936,   // Oblivion Invasion
            2086484577   // Arise
        };

        // Listed cards the AI still does not play blind on this board, and why (each reason is checked, not assumed).
        private static readonly Dictionary<int, string> NotBlind = new Dictionary<int, string> {
            { -1982709704, "no play command" },   // Daring Heist: no native play command on this board
            { -1156862687, "SafeCard refuses" },  // Rising of Bones (one of the 8 SafeCard refusals; stays refused)
            { -1536671454, "cost 0" },            // Vvardvark Experiment: blind play spends magicka that would go unspent; cost 0 is left out
            { -1061627124, "cost 0" },            // Daggers in the Dark
            { -88667885, "cost 0" },              // Vision of the Tenth Eye
            { 1350408783, "cost 0" },             // Sotha Sil's Blessing
            { 1969717936, "cost 0" },             // Oblivion Invasion
            { 1268972504, "draws and heals only" } // Blessing of the Grove: left to its score (heal at full health scores 0)
        };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            test("agt10-blind-play-list-pinned", delegate { ListPinned(config); });
            foreach (int i in Pinned)
            {
                int id = i;
                test("agt10-blind-play-lands-on-ai-side-" + id, delegate { LandsOnAiSide(config, id); });
            }
            test("agt10-blind-play-not-cast-both-lanes-full", delegate { Room(config, Reinforcements, "Imperial Reinforcements", 2); });
            test("agt10-blind-play-one-lane-full-never-into-it-crassius-favor", delegate { Room(config, CrassiusFavor, "Crassius' Favor", 1); });
            test("agt10-blind-play-one-lane-full-never-into-it-imperial-reinforcements", delegate { Room(config, Reinforcements, "Imperial Reinforcements", 1); });
            test("agt10-blind-play-stays-last", delegate { StaysLast(config); });
            test("agt10-blind-play-not-cast-off-list-cliff-racer-onslaught", delegate { NotPlayed(config, CliffRacerOnslaught, "Cliff Racer Onslaught"); });
            test("agt10-blind-play-not-cast-siege-of-stros-mkai", delegate { NotPlayed(config, 0, "Siege of Stros M'Kai"); });
            test("agt10-blind-play-not-cast-draw-from-an-empty-deck-fresh-start", delegate { EmptyDeckDraw(config); });
        }

        private static List<string> Kinds(Card card)
        {
            MethodInfo m = typeof(StrategicDecisionRestoration).GetMethod("BlindKinds", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            Require(m != null, "StrategicDecisionRestoration has no blind-play list (BlindKinds).");
            return (List<string>)m.Invoke(null, new object[] { card });
        }

        private static void ListPinned(GameConfiguration config)
        {
            SortedDictionary<int, string> found = new SortedDictionary<int, string>();
            foreach (CardSet set in config.CardCollection)
                foreach (Card card in set.Cards)
                    if (card != null && card.Production && card.Definition == "Action" && !found.ContainsKey(card.ResourceId.Id))
                    {
                        List<string> kinds = Kinds(card);
                        if (kinds != null) found[card.ResourceId.Id] = card.Name + " [" + string.Join(" ", kinds.ToArray()) + "]";
                    }
            List<int> pinned = new List<int>(Pinned);
            List<string> extra = new List<string>(), missing = new List<string>(), all = new List<string>();
            foreach (KeyValuePair<int, string> pair in found)
            {
                all.Add(pair.Key + " " + pair.Value);
                if (!pinned.Contains(pair.Key)) extra.Add(pair.Key + " " + pair.Value);
            }
            foreach (int id in pinned) if (!found.ContainsKey(id)) missing.Add(id.ToString());
            UnityEngine.Debug.Log("AGT-10 BLIND-PLAY LIST (" + found.Count + "): " + string.Join("; ", all.ToArray()));
            Require(extra.Count == 0 && missing.Count == 0, "Blind-play list differs from the pinned ids. Not pinned: " + string.Join("; ", extra.ToArray())
                + ". Pinned but not on the list: " + string.Join(", ", missing.ToArray()) + ".");
        }

        private static void LandsOnAiSide(GameConfiguration config, int id)
        {
            Card card = config.FindCardById(id);
            Require(card != null, "Setup: no card " + id + ".");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                f.CreateIn(Crab, me, GameZoneName.CreatureBoard, 0);
                f.CreateIn(Crab, 1 - me, GameZoneName.CreatureBoard, 1);
                ServerCard held = f.Create(id, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, list);
                bool played = d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == held.NetUid.Id;
                string expected;
                if (NotBlind.TryGetValue(id, out expected))
                {
                    string why = WhyNot(s, list, held, me);
                    UnityEngine.Debug.Log("AGT-10 BLIND-PLAY: " + card.Name + " not played: " + why);
                    Require(!played && why == expected, card.Name + ": expected not played (" + expected + "), got " + (played ? "played" : why) + ".");
                    return;
                }
                Require(played, card.Name + ": not played (" + d.Type + ", " + WhyNot(s, list, held, me) + ").");
                string enemyBefore = Side(f, 1 - me);
                int mineBefore = Total(f, me);
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(d);
                f.Until(delegate { return s._turnStateStack.Count >= 2 || OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                Require(s._turnStateStack.Count < 2, card.Name + ": a prompt or choice window opened.");
                Require(held.CurrentGameZoneName != GameZoneName.Hand && s._turnStateStack.Peek().ActivePlayerIndex == me, card.Name + ": not cast, or the turn ended.");
                string enemyAfter = Side(f, 1 - me);
                Require(enemyAfter == enemyBefore, card.Name + ": the enemy's side changed (" + enemyBefore + " -> " + enemyAfter + ").");
                List<string> kinds = Kinds(card);
                bool makes = kinds != null && kinds.Exists(delegate(string k) { return Array.IndexOf(Makes, k) >= 0; });
                int mineAfter = Total(f, me);
                UnityEngine.Debug.Log("AGT-10 BLIND-PLAY: " + card.Name + " [" + (kinds == null ? "" : string.Join(" ", kinds.ToArray())) + "] AI cards " + mineBefore + " -> " + mineAfter
                    + ", lane " + d.LaneTarget + ", target " + d.TargetCardNetUid + ", enemy unchanged");
                if (makes) Require(mineAfter > mineBefore, card.Name + ": made nothing on the AI's side (" + mineBefore + " -> " + mineAfter + ").");
            }
        }

        // lanesFull 2: both AI lanes full, never played. 1: the left lane full, played only into the right lane, or not at all.
        private static void Room(GameConfiguration config, int id, string name, int lanesFull)
        {
            Card card = config.FindCardById(id);
            Require(card != null && card.Name == name, "Setup: " + id + " is not " + name + ".");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                GameZone board = s.CardCatalog.FindGameZone(s.Players[me].NetId, GameZoneName.CreatureBoard);
                for (int lane = 0; lane < lanesFull; lane++)
                {
                    for (int n = 0; n < 12 && !board.LaneList[lane].IsLaneFull(); n++) f.CreateIn(Crab, me, GameZoneName.CreatureBoard, lane);
                    Require(board.LaneList[lane].IsLaneFull(), "Fixture: lane " + lane + " is not full.");
                }
                ServerCard held = f.Create(id, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                bool played = d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == held.NetUid.Id;
                string said = played ? "played, lane " + d.LaneTarget : "not played (" + d.Type + ")";
                UnityEngine.Debug.Log("AGT-10 BLIND-PLAY ROOM: " + name + " with " + lanesFull + " full lane(s): " + said);
                if (lanesFull == 2) Require(!played, name + " played blind with both lanes full: " + said);
                else Require(!played || d.LaneTarget == BoardLaneTarget.MyRightLane, name + " played blind without the room it needs: " + said);
            }
        }

        // A creature the scorer values comes first; the blind action follows on the next decision.
        private static void StaysLast(GameConfiguration config)
        {
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                ServerCard blind = f.Create(Reinforcements, me, GameZoneName.Hand), crab = f.Create(Crab, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                CardCommandList list = s._turnStateStack.Peek().CurrentCommandItem.CommandList;
                Decision first = StrategicDecisionRestoration.ChooseDecision(s, list);
                Require(first.Type == CcgRpc.DecisionType.Play && first.ActorCardNetUid == crab.NetUid.Id, "The valued creature is not played first (" + first.Type + " " + first.ActorCardNetUid + ").");
                s.PlayerServiceClients[me]._decisionMessages.Enqueue(first);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s) && s._turnStateStack.Peek().CurrentCommandItem.CommandList.ListUid != list.ListUid; });
                Require(crab.CurrentGameZoneName == GameZoneName.CreatureBoard, "Fixture: the Mudcrab did not land.");
                Decision next = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                Require(next.Type == CcgRpc.DecisionType.Play && next.ActorCardNetUid == blind.NetUid.Id, "The blind action is not played after it (" + next.Type + ").");
            }
        }

        // id 0: only the fixture's own hand (Siege of Stros M'Kai).
        private static void NotPlayed(GameConfiguration config, int id, string name)
        {
            if (id != 0) { Card card = config.FindCardById(id); Require(card != null && card.Name == name, "Setup: " + id + " is not " + name + "."); }
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                if (id != 0) f.Create(id, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                ServerCard actor = d.ActorCardNetUid == 0 ? null : s.CardCatalog.FindDynamicCard(new CardNetUid(d.ActorCardNetUid));
                Require(d.Type == CcgRpc.DecisionType.NoCommand, name + " played blind: " + d.Type + " " + (actor == null ? "" : actor.GetCardName()));
            }
        }

        private static string WhyNot(Simulation s, CardCommandList list, ServerCard held, int me)
        {
            if (held.QueryAttribute(AttributeType.ManaCost).Value <= 0) return "cost 0";
            Type t = typeof(StrategicDecisionRestoration);
            BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
            int playMask = (int)t.GetField("PlayMask", hidden).GetValue(null);
            bool command = false;
            foreach (CardCommandState c in list.ValidCommands) if (c.CardNetUid == held.NetUid.Id && (c.ValidCardCommandMask & playMask) != 0) command = true;
            if (!command) return "no play command";
            if (!(bool)t.GetMethod("SafeCard", hidden).Invoke(null, new object[] { held, s.Players[me] })) return "SafeCard refuses";
            List<string> kinds = Kinds(GameManager.Instance.GetCard(held.CardId));
            if (kinds != null && kinds.TrueForAll(delegate(string k) { return k == "DrawCards" || k == "Heal"; })) return "draws and heals only";
            return "other";
        }

        // A card the scorer reads (draws) and finds harmful is never played blind: Fresh Start with the AI's deck empty.
        private static void EmptyDeckDraw(GameConfiguration config)
        {
            Card card = config.FindCardById(FreshStart);
            Require(card != null && card.Name == "Fresh Start", "Setup: " + FreshStart + " is not Fresh Start.");
            using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Siege))
            {
                Simulation s = f.Sim;
                int me = s._turnStateStack.Peek().ActivePlayerIndex;
                foreach (ServerCard c in s.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, s.Players[me].NetId, GameZoneName.Deck))
                {
                    ServerCard moved = c;
                    f.Event(delegate { ServerCardCatalog.MoveCard(DecisionRestoration.State(s, s._turnStateStack.Peek()), new GameZoneId(moved.OwnerNetId, GameZoneType.Deck),
                        new GameZoneId(moved.OwnerNetId, GameZoneType.Cemetery), moved.InstanceId, 0, CardInsertionType.Bottom, ServerCardCatalog.MoveOperationType.Untyped); });
                }
                f.DrainEffects();
                Require(f.DeckCount(me) == 0, "Fixture: the AI's deck still has " + f.DeckCount(me) + " cards.");
                ServerCard held = f.Create(FreshStart, me, GameZoneName.Hand);
                f.Mana(me, 30); f.Refresh(me);
                f.Until(delegate { return OriginalTargetedSummonTests.Ready(s); });
                Decision d = StrategicDecisionRestoration.ChooseDecision(s, s._turnStateStack.Peek().CurrentCommandItem.CommandList);
                bool played = d.Type == CcgRpc.DecisionType.Play && d.ActorCardNetUid == held.NetUid.Id;
                UnityEngine.Debug.Log("AGT-10 BLIND-PLAY: Fresh Start with an empty deck: " + (played ? "played" : "not played (" + d.Type + ")"));
                Require(!played, "Fresh Start played with the AI's deck empty (each draw costs it a rune or health).");
            }
        }

        // Cards per zone, avatar health and each creature's power/health.
        private static string Side(OriginalTargetedSummonTests.LifecycleFixture f, int owner)
        {
            PlayerUniqueId id = f.Sim.Players[owner].NetId;
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            foreach (GameZoneName zone in Enum.GetValues(typeof(GameZoneName)))
            {
                int n = Count(f, owner, zone);
                if (n > 0) b.Append(zone).Append('=').Append(n).Append(' ');
            }
            b.Append("deck=").Append(f.DeckCount(owner)).Append(" hp=").Append(f.Avatar(owner).CurrentHealth);
            foreach (ServerCard c in f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, id, GameZoneName.CreatureBoard))
                b.Append(' ').Append(c.CardId).Append(':').Append(c.QueryAttribute(AttributeType.Attack).Value).Append('/').Append(c.CurrentHealth);
            return b.ToString();
        }

        private static int Total(OriginalTargetedSummonTests.LifecycleFixture f, int owner)
        {
            int total = f.DeckCount(owner);
            foreach (GameZoneName zone in Enum.GetValues(typeof(GameZoneName))) total += Count(f, owner, zone);
            return total;
        }

        private static int Count(OriginalTargetedSummonTests.LifecycleFixture f, int owner, GameZoneName zone)
        {
            try { return f.Sim.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, f.Sim.Players[owner].NetId, zone).Count; }
            catch (Exception) { return 0; }
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
