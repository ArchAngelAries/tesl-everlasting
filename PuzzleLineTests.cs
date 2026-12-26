using System;
using System.Collections.Generic;
using System.Reflection;
using CcgRpc;
using SPTESL;

namespace OfflineEngine
{
    // ENG-47: puzzles whose starting values were corrected from videos of the original game are played through the video's own
    // winning line, from the puzzle's real start with the shipped setup file. A line written for the old values could not win.
    // Steps use the play-script words: "play ID [lane=N|target=REF|equip=REF]", "attack REF REF", "betray REF" (the sacrifice),
    // "choose REF" (answers the open target prompt). REF is "id:CARD:me|foe[:n]" (n-th copy: board lane 0, lane 1, hand, Betray
    // zone, supports) or "avatar:me|foe".
    public static class PuzzleLineTests
    {
        public static void Run(GameConfiguration config, string output, Action<string, Action> test)
        {
            // video vr3M8Coq0Ng (2021), start 9 / 1 / 7 magicka
            test("eng47-telvanni-initiation-video-line-wins-from-7-magicka", delegate {
                Line(config, output, "PUZ_Caius_TelvanniInitiation", new string[] {
                    "attack id:1226173086:me id:364848964:foe", "play id:6794648:me target=id:1791428459:foe", "betray id:1226173086:me",
                    "play id:6794648:me target=id:1791428459:foe", "attack id:1023321735:me avatar:foe", "play id:-987206472:me",
                    "betray id:1023321735:me", "play id:-987206472:me" }); });
            // video qoLjMioUtQQ (2021), start 19 / 1 / 12 magicka
            test("eng47-morag-tong-aspirant-video-line-wins-from-12-magicka", delegate {
                Line(config, output, "PUZ_Naryu_MoragTongAspirant", new string[] {
                    "play id:-835052994:me lane=1", "play id:-835052994:me:1 lane=1", "play id:-835052994:me:2 lane=1",
                    "attack id:1845448850:me:1 id:2044718784:foe:1", "attack id:1845448850:me:0 id:2044718784:foe:0",
                    "play id:-2085303745:me target=id:1845448850:me:1", "choose id:1845448850:me:0",
                    "play id:2107660239:me equip=id:1845448850:me:0", "choose id:1845448850:me:1", "attack id:468367890:me avatar:foe" }); });
            // ENG-155, video 7QhoVkdn3nU (2021), start 60 / 1 / 40 magicka: Ulfric's Uprising triggers the stolen Doppelganger, which copies
            // Gentleman Jim Stacey, and the copy's Summon takes a second card (Senche-Tiger) that the line needs to reach eight creatures.
            test("eng155-unite-the-houses-video-line-wins-with-the-copied-summon", delegate {
                Line(config, output, "*Unite", new string[] {
                    "play n:Gentleman_Jim_Stacey:me lane=0", "clear-right", "play n:Cast_Out:me target=n:Mountain_Tyrant:foe",
                    "play n:Nix-Ox:me lane=0", "play n:Mecinar's_Will:me target=n:Doppelganger:foe", "play n:Nix-Ox:me:1 lane=1",
                    "play n:Ulfric's_Uprising:me", "choose-first", "choose n:Gentleman_Jim_Stacey:me", "play n:Mountain_Tyrant:me lane=any",
                    "play n:Senche-Tiger:me lane=any", "play n:Unite_the_Houses:me" }); });
            // ENG-157: Abnur Tharn played in A Bard's Tale's own setup, every prompt answered with its first option; records the board
            // before and after (eng157-bards-tale.txt) and passes when the play and its prompts complete.
            test("eng157-abnur-tharn-in-a-bards-tale-plays-and-completes", delegate {
                Line(config, output, "*Bard", new string[] { "note", "play n:Abnur_Tharn:me lane=any", "choose-first", "choose-first", "note", "no-win" }); });
        }

        private static void Line(GameConfiguration config, string output, string name, string[] steps)
        {
            if (name.StartsWith("*"))
            {
                string part = name.Substring(1);
                Scenario named = config.Scenarios.Find(delegate(Scenario s) { return s != null && s.ResourceId.UniqueName.StartsWith("PUZ_") && s.ResourceId.UniqueName.Contains(part); });
                Require(named != null, "SETUP: no puzzle scenario containing " + part + ".");
                name = named.ResourceId.UniqueName;
            }
            Scenario scenario = config.Scenarios.Find(delegate(Scenario s) { return s != null && s.ResourceId.UniqueName == name; });
            Require(scenario != null, "SETUP: no scenario " + name + ".");
            FieldInfo field = typeof(OfflinePuzzleSetups).GetField("setups", BindingFlags.Static | BindingFlags.NonPublic);
            object old = field.GetValue(null);
            try
            {
                OfflinePuzzleSetups.Load(OfflinePaths.DataNear(output, "puzzle-setups.tsv"));
                OfflinePuzzleSetups.Setup setup = OfflinePuzzleSetups.Find(name);
                Require(setup != null, "SETUP: the puzzle has no setup.");
                TelvanniMagickaTests.FirstTurn(config, scenario.ResourceId.Id, setup, delegate(Simulation sim, PlayerState me) {
                    int seat = sim.Players.IndexOf(me);
                    PlayerState foe = sim.Players[1 - seat];
                    int step = 0; bool win = true;
                    System.Text.StringBuilder notes = new System.Text.StringBuilder();
                    foreach (string line in steps)
                    {
                        step++;
                        if (sim._gameState.GamePhase == GamePhase.Results) throw new Exception("the match ended before step " + step + " (" + line + ").");
                        if (line == "clear-right") { ClearRight(sim, me, foe, seat); continue; }
                        if (line == "no-win") { win = false; continue; }
                        if (line == "note") { notes.Append("step " + step + ":" + State(sim, me, foe)).Append('\n'); continue; }
                        if (line == "choose-first")
                        {
                            TurnState top = sim._turnStateStack.Peek();
                            Decision first = top.CurrentCommandItem == null || sim._turnStateStack.Count < 2 ? null : OfflineConsumeChoices.Choose(top.CurrentCommandItem.CommandList);
                            if (first == null && sim._turnStateStack.Count >= 2 && top.CurrentCommandItem != null && top.CurrentCommandItem.CommandList.ValidCommands.Count > 0)
                            {
                                CardCommandState c = top.CurrentCommandItem.CommandList.ValidCommands[0];
                                first = new Decision { Type = CcgRpc.DecisionType.Play, CommandUid = top.CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = c.CardNetUid,
                                    TargetCardNetUid = c.PlayTargets.Count > 0 ? c.PlayTargets[0] : CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
                            }
                            if (first != null) { notes.Append("step " + step + ": answered a prompt\n"); Send(sim, seat, first); }
                            continue;
                        }
                        Decision d = Decide(sim, me, foe, line);
                        if (d == null && line.Contains("lane=any")) d = Decide(sim, me, foe, line.Replace("lane=any", "lane=0")) ?? Decide(sim, me, foe, line.Replace("lane=any", "lane=1"));
                        Require(d != null, "step " + step + " (" + line + ") has no legal command" + State(sim, me, foe) + ".");
                        Send(sim, seat, d);
                    }
                    for (int tick = 0; tick < 300 && sim._gameState.GamePhase != GamePhase.Results; tick++) LifecycleRestoration.FixedUpdate(sim);
                    if (notes.Length > 0) System.IO.File.WriteAllText(System.IO.Path.Combine(output, name + "-notes.txt"), notes.ToString());
                    if (!win) return;
                    ServerCard mine = Avatar(sim, me), theirs = Avatar(sim, foe);
                    Require(mine != null && theirs != null, "SETUP: an avatar is missing at the end (phase " + sim._gameState.GamePhase + ").");
                    Require(theirs.CurrentHealth <= 0 && mine.CurrentHealth > 0, "the line did not win" + State(sim, me, foe) + ".");
                });
            }
            finally { field.SetValue(null, old); }
        }

        private static void Send(Simulation sim, int seat, Decision d)
        {
            int uid = d.CommandUid;
            sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(d);
            for (int tick = 0; tick < 1500; tick++)
            {
                LifecycleRestoration.FixedUpdate(sim);
                if (sim._gameState.GamePhase == GamePhase.Results) break;
                TurnState t = sim._turnStateStack.Peek();
                if (t.ActivePlayerIndex == seat && t.CurrentSequence == null && t.CurrentCommandItem != null && t.CurrentCommandItem.CommandList != null && t.CurrentCommandItem.CommandList.ListUid != uid
                    && t.EffectTriggerQueues.Active.Count == 0 && t.EffectTriggerQueues.Pending.Count == 0) break;
            }
        }

        // Each of the player's creatures that can attack kills the enemy right-lane creature (not Mountain Tyrant) it can kill, largest first.
        private static void ClearRight(Simulation sim, PlayerState me, PlayerState foe, int seat)
        {
            for (int round = 0; round < 8; round++)
            {
                List<ServerCard> targets = sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == 1 && c.GetCardName() != "Mountain Tyrant"; }, foe.NetId, GameZoneName.CreatureBoard);
                if (targets.Count == 0) return;
                targets.Sort(delegate(ServerCard a, ServerCard b) { return b.QueryAttribute(AttributeType.Attack).Value.CompareTo(a.QueryAttribute(AttributeType.Attack).Value); });
                Decision best = null;
                TurnState top = sim._turnStateStack.Peek();
                CardCommandList list = top.CurrentCommandItem == null ? null : top.CurrentCommandItem.CommandList;
                if (list == null) return;
                foreach (ServerCard target in targets)
                {
                    foreach (ServerCard mine in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, me.NetId, GameZoneName.CreatureBoard))
                    {
                        if (mine.QueryAttribute(AttributeType.Attack).Value < target.CurrentHealth) continue;
                        Decision d = new Decision { CommandUid = list.ListUid, Type = CcgRpc.DecisionType.Attack, ActorCardNetUid = mine.NetUid.Id, TargetCardNetUid = target.NetUid.Id,
                            EquipCardNetUid = CardNetUid.GetInvalid().Id };
                        if (CommandRestoration.ValidateDecision(d, list, sim.CardCatalog, me)) { best = d; break; }
                    }
                    if (best != null) break;
                }
                if (best == null) return;
                Send(sim, seat, best);
            }
        }

        private static Decision Decide(Simulation sim, PlayerState me, PlayerState foe, string line)
        {
            TurnState top = sim._turnStateStack.Count == 0 ? null : sim._turnStateStack.Peek();
            CardCommandList list = top == null || top.CurrentCommandItem == null ? null : top.CurrentCommandItem.CommandList;
            if (list == null) return null;
            string[] w = line.Split(' ');
            ServerCard actor = w[0] == "attack" || w[0] == "betray" || w[0] == "choose" || w[0] == "play" ? Find(sim, me, foe, w[1]) : null;
            if (actor == null) return null;
            Decision d = new Decision { CommandUid = list.ListUid, TargetCardNetUid = CardNetUid.GetInvalid().Id, EquipCardNetUid = CardNetUid.GetInvalid().Id };
            switch (w[0])
            {
                case "attack":
                    ServerCard target = Find(sim, me, foe, w[2]); if (target == null) return null;
                    d.Type = CcgRpc.DecisionType.Attack; d.ActorCardNetUid = actor.NetUid.Id; d.TargetCardNetUid = target.NetUid.Id; break;
                case "betray":
                    CardCommandState offer = null; foreach (CardCommandState c in list.ValidCommands) if ((c.ValidCardCommandMask & (int)CardCommand.BetrayChoice) != 0) offer = c;
                    if (offer == null) return null;
                    d.Type = CcgRpc.DecisionType.Betray; d.ActorCardNetUid = offer.CardNetUid; d.TargetCardNetUid = 0; d.EquipCardNetUid = 0; d.DiscardCardNetUids.Add(actor.NetUid.Id); break;
                case "choose":
                    CardCommandState prompt = null; foreach (CardCommandState c in list.ValidCommands) if (c.PlayTargets.Contains(actor.NetUid.Id)) prompt = c;
                    if (prompt == null) return null;
                    d.Type = CcgRpc.DecisionType.Play; d.ActorCardNetUid = prompt.CardNetUid; d.TargetCardNetUid = actor.NetUid.Id; break;
                default:
                    d.Type = CcgRpc.DecisionType.Play; d.ActorCardNetUid = actor.NetUid.Id;
                    for (int i = 2; i < w.Length; i++)
                    {
                        string[] kv = w[i].Split('=');
                        if (kv[0] == "lane") { if (kv[1] == "any") return null; d.LaneIndex = int.Parse(kv[1]); }
                        else { ServerCard other = Find(sim, me, foe, kv[1]); if (other == null) return null; if (kv[0] == "equip") d.EquipCardNetUid = other.NetUid.Id; else d.TargetCardNetUid = other.NetUid.Id; }
                    }
                    break;
            }
            return CommandRestoration.ValidateDecision(d, list, sim.CardCatalog, me) ? d : null;
        }

        private static ServerCard Find(Simulation sim, PlayerState me, PlayerState foe, string reference)
        {
            string[] p = reference.Split(':');
            if (p[0] == "avatar") return Avatar(sim, p[1] == "me" ? me : foe);
            string wanted = p[0] == "n" ? p[1].Replace('_', ' ') : null;
            int id = p[0] == "n" ? 0 : int.Parse(p[1]), n = p.Length > 3 ? int.Parse(p[3]) : 0;
            PlayerState owner = p[2] == "me" ? me : foe;
            List<ServerCard> order = new List<ServerCard>();
            for (int lane = 0; lane < 2; lane++)
                order.AddRange(sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == lane; }, owner.NetId, GameZoneName.CreatureBoard));
            foreach (GameZoneName zone in new GameZoneName[] { GameZoneName.Hand, GameZoneName.Betray, GameZoneName.SupportBoard })
                order.AddRange(sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, owner.NetId, zone));
            List<ServerCard> copies = order.FindAll(delegate(ServerCard c) { return wanted != null ? c.GetCardName() == wanted : c.CardId == id; });
            return n < copies.Count ? copies[n] : null;
        }

        private static ServerCard Avatar(Simulation sim, PlayerState p)
        {
            List<ServerCard> any = sim.CardCatalog.GatherCardList(delegate(ServerCard c) { return c.OwnerNetId == p.NetId && c.HasSubtype(CardSubtype.Avatar); });
            ServerCard board = any.Find(delegate(ServerCard c) { return c.CurrentGameZoneName == GameZoneName.AvatarBoard; });
            return board ?? (any.Count > 0 ? any[0] : null);
        }

        private static string State(Simulation sim, PlayerState me, PlayerState foe)
        {
            ServerCard a = Avatar(sim, me), b = Avatar(sim, foe);
            return " (health " + (a == null ? "?" : a.CurrentHealth.ToString()) + " / " + (b == null ? "?" : b.CurrentHealth.ToString()) + ", magicka " + me.QueryAttribute(AttributeType.Mana).Value
                + ", phase " + sim._gameState.GamePhase + ", stack " + sim._turnStateStack.Count + Names(sim, me, "mine") + Names(sim, foe, "theirs") + ")";
        }

        private static string Names(Simulation sim, PlayerState p, string who)
        {
            string text = "; " + who + ":";
            foreach (GameZoneName zone in new GameZoneName[] { GameZoneName.CreatureBoard, GameZoneName.Hand })
                foreach (ServerCard c in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, p.NetId, zone))
                    text += " " + (zone == GameZoneName.Hand ? "hand " : "lane" + c.CurrentLaneIndex + " ") + c.GetCardName() + " " + c.QueryAttribute(AttributeType.Attack).Value + "/" + c.CurrentHealth;
            return text;
        }

        private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    }
}
