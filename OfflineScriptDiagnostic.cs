using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CcgRpc;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // Hidden diagnostic "--tesl-offline-diagnostic-script=<file>": at the human seat's first decision, runs the file's steps
    // (one per line, words separated by spaces, # starts a comment). Plays and attacks go through the seat's decision channel
    // and must pass the game's own command validation; a refused one stops the script. Each step logs the whole board and
    // saves a frame (native-boot-script-NN.png); the log is native-boot-script.txt.
    //   play CARD [target=CARD] [equip=CARD] [lane=N|open] [lanetarget=MyRightLane] [discard=CARD, to replace it in a full lane] |
    //   betray CARD|none (the sacrifice, or decline) | choose CARD|lane=MyLeftLane (the answer to a target prompt) | attack CARD CARD |
    //   activate CARD [target=CARD] (a support's or creature's ability) | pick CARDID|#INDEX (a card-choice window) | end (the client's own end-turn input) | ok (a window's OK button) | wait SECONDS | inspect
    // Test setup only, never in a "real play" script:
    //   token me|foe CARDID LANE | item ITEMID CARD | draw CARDID [me|foe] | mana N [me|foe]
    // CARD is uid:N, avatar:me|foe or id:CARDID:me|foe[:INDEX] (cards on the board or in hand).
    public static class OfflineScriptDiagnostic
    {
        public static string ScriptPath;
        public static bool Done;

        public static bool Ready(Simulation sim, PlayerState human)
        {
            if (ScriptPath == null || Done || sim._turnStateStack.Count != 1) return false;
            TurnState t = sim._turnStateStack.Peek();
            return sim.Players[t.ActivePlayerIndex] == human && t.Phase == TurnPhase.PlayCards && t.CurrentSequence == null && t.CurrentCommandItem != null;
        }

        public static IEnumerator Run(Simulation sim, PlayerState human, string prefix)
        {
            Done = true;
            StringBuilder log = new StringBuilder("scenario " + OfflineNativeMatch.CurrentScenarioName + "\n");
            // A puzzle's goal window comes first: press its OK as a player does.
            for (int wait = 0, quiet = 0; wait < 40 && quiet < 6; wait++)
            {
                yield return new WaitForSeconds(1f);
                UnityEngine.UI.Button ok = null;
                foreach (UnityEngine.UI.Button b in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>())
                    if (b.isActiveAndEnabled && b.interactable && OfflineStoryDiagnostic.Label(b) == "OK") ok = b;
                if (ok != null) { ok.onClick.Invoke(); quiet = 0; } else quiet++;
            }
            int step = 0;
            Record(sim, human, log, prefix, step, "start");
            foreach (string raw in File.ReadAllLines(ScriptPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                // "frame=<seconds>" on any line: the frame is taken that long after the command (default 6 s; wait N: N s),
                // e.g. to catch an action's animation in flight. The option is removed before the command runs.
                float seconds = 6f, parsed, frameAfter = -1f;
                List<string> kept = new List<string>();
                foreach (string word in line.Split(' '))
                    if (word.StartsWith("frame=", StringComparison.Ordinal) && float.TryParse(word.Substring(6), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out parsed)) frameAfter = parsed;
                    else kept.Add(word);
                line = string.Join(" ", kept.ToArray());
                string result;
                try { result = Step(sim, human, line.Split(' '), prefix); }
                catch (Exception ex) { result = "FAILED " + ex.Message; }
                string[] words = line.Split(' ');
                if (words[0] == "wait" && words.Length > 1 && float.TryParse(words[1], out parsed)) seconds = parsed;
                if (frameAfter >= 0f) seconds = frameAfter;
                yield return new WaitForSeconds(seconds);
                Record(sim, human, log, prefix, ++step, line + " -> " + result);
                yield return new WaitForSeconds(1f);   // the frame is written at the end of a frame
                if (result.StartsWith("REFUSED", StringComparison.Ordinal) || result.StartsWith("FAILED", StringComparison.Ordinal)) break;
                if (sim._gameState.GamePhase == GamePhase.Results) break;
            }
            Debug.Log("OFFLINE SCRIPT: finished after " + step + " steps, phase " + sim._gameState.GamePhase);
        }

        private static string Step(Simulation sim, PlayerState human, string[] w, string prefix)
        {
            TurnState t = sim._turnStateStack.Peek();
            int seat = sim.Players.IndexOf(human);
            switch (w[0])
            {
                case "inspect":
                    // the scenario's own rules, and every creature's enchantments with the card each came from
                    Scenario scenario = GameManager.Instance.Config.Scenarios.Find(delegate(Scenario x) { return x.ResourceId.UniqueName == OfflineNativeMatch.CurrentScenarioName; });
                    StringBuilder text = new StringBuilder();
                    foreach (PlayerState p in sim.Players)
                        foreach (ServerCard c in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, p.NetId, GameZoneName.CreatureBoard))
                        {
                            text.Append("uid ").Append(c.NetUid.Id).Append(' ').Append(c.GetCardName()).Append(" summoned ").Append(c.QueryGameJournalCount(CardJournal.Summoned)).Append(" permanent ").Append(c.PermanentEnchantments.Count).Append('\n');
                            foreach (EnchantmentInstance e in c.Enchantments)
                            {
                                Card from = GameManager.Instance.GetCard(e.SourceCardId);
                                text.Append("   stacks ").Append(e.Stacks).Append(" from ").Append(from == null ? e.SourceCardId.ToString() : from.Name);
                                foreach (EnchantmentAttributeModification m in e.Enchantment.AttributeModifications) text.Append(' ').Append(m.AttributeName).Append(' ').Append(m.ModificationType).Append(' ').Append(m.Value);
                                text.Append('\n');
                            }
                        }
                    if (scenario != null) text.Append(OfflineObjectDump.Dump(scenario.GameProperties, 7)).Append(OfflineObjectDump.Dump(scenario.TriggeredEffects, 9));
                    File.WriteAllText(prefix + "script-inspect.txt", text.ToString());
                    return "ok";
                case "wait": return "ok";
                case "f10": return OfflineCheatMenu.ScriptCommand(w);   // ENG-143: the F10 window's deck picker, for frames
                case "ok":
                    foreach (UnityEngine.UI.Button b in UnityEngine.Object.FindObjectsOfType<UnityEngine.UI.Button>())
                        if (b.isActiveAndEnabled && b.interactable && OfflineStoryDiagnostic.Label(b) == "OK") { b.onClick.Invoke(); return "pressed"; }
                    return "no OK button";
                case "end":
                    // the on-screen button itself, only while the client would accept it (a dialogue or animation ignores the press)
                    BoardInputController board = UnityEngine.Object.FindObjectOfType<BoardInputController>();
                    MatchUI ui = UnityEngine.Object.FindObjectOfType<MatchUI>();
                    if (board == null || ui == null || ui.EndTurnButton == null) return "FAILED no end-turn button";
                    bool accepts = (bool)HarmonyLib.AccessTools.Method(typeof(BoardInputController), "CanLocalPlayerTakeAction").Invoke(board, null);
                    if (!ui.EndTurnButton.interactable || !accepts) return "REFUSED end turn: button " + ui.EndTurnButton.interactable + ", client accepts input " + accepts;
                    ui.EndTurnButton.onClick.Invoke();
                    return "pressed";
                case "token":
                {
                    PlayerState owner = Side(sim, human, w[1]);
                    GameZone.Position p = sim.CardCatalog.FindInsertionPosition(owner.NetId, GameZoneName.CreatureBoard, int.Parse(w[3]), CardInsertionType.Bottom);
                    List<ServerCard> made = null;
                    Setup(sim, human, delegate(ServerEffectUtilities.TriggerGameState gs) {
                        made = PlayerActions.CreateToken.StaticExecute(gs, null, GameManager.Instance.GetCard(int.Parse(w[2])), false, GameZoneType.Board, p, owner.NetId, 1, -1, null); });
                    return made != null && made.Count == 1 ? "setup uid " + made[0].NetUid.Id : "FAILED no token";
                }
                case "lane":
                {
                    // "lane <index> <CardLaneType>": that lane becomes the type on both sides (the native ChangeLaneType, with its history)
                    int index = int.Parse(w[1]);
                    CardLaneType type = (CardLaneType)Enum.Parse(typeof(CardLaneType), w[2]);
                    Setup(sim, human, delegate(ServerEffectUtilities.TriggerGameState gs) {
                        foreach (PlayerState p in sim.Players)
                            PlayerActions.ChangeLaneType.StaticExecute(gs.Log, sim.CardCatalog, p, sim.CardCatalog.QueryCreatureBoardLaneType(p.NetId, index), type); });
                    return "setup lanes " + sim.CardCatalog.QueryCreatureBoardLaneType(human.NetId, 0) + " " + sim.CardCatalog.QueryCreatureBoardLaneType(human.NetId, 1);
                }
                case "item":
                {
                    ServerCard wielder = Find(sim, human, w[2]), item = null;
                    if (wielder == null) return "FAILED no wielder";
                    Setup(sim, human, delegate(ServerEffectUtilities.TriggerGameState gs) {
                        item = ServerCardCatalog.CreateCard(gs, int.Parse(w[1]), false, GameZoneName.ItemBoard, 0, CardInsertionType.Bottom, wielder.OwnerNetId, null, null);
                        CardActions.Equip.StaticExecute(gs, item, wielder, 0); });
                    return "setup uid " + item.NetUid.Id + " equipped " + (item.ItemTarget == wielder.InstanceId);
                }
                case "draw":
                {
                    PlayerState drawer = w.Length > 2 ? Side(sim, human, w[2]) : human;
                    Setup(sim, human, delegate(ServerEffectUtilities.TriggerGameState gs) {
                        ServerCardCatalog.CreateCard(gs, int.Parse(w[1]), false, GameZoneName.Deck, 0, CardInsertionType.Top, drawer.NetId, null, null);
                        PlayerActions.DrawCards.StaticExecute(gs, drawer, 1, PlayerActions.DrawCards.DrawDeck.Self, ServerCardCatalog.MoveOperationType.DefaultDraw, false, true, -1); });
                    return "setup";
                }
                case "mana":
                {
                    PlayerState payer = w.Length > 2 ? Side(sim, human, w[2]) : human;
                    int amount = int.Parse(w[1]);
                    Setup(sim, human, delegate(ServerEffectUtilities.TriggerGameState gs)
                    {
                        // with an explicit side the maximum rises too, so the amount survives that side's next turn start
                        if (w.Length > 2 && payer.QueryAttribute(AttributeType.MaxMana).Value < amount) payer.SetAttribute(AttributeType.MaxMana, amount);
                        PlayerActions.SetMana.StaticExecute(gs, payer, amount);
                    });
                    return "setup";
                }
                case "betray":
                case "choose":
                {
                    int kind = w[0] == "betray" ? (int)CardCommand.BetrayChoice : (int)CardCommand.ChooseTarget;
                    CardCommandState prompt = null;
                    if (t.CurrentCommandItem != null && sim.Players[t.ActivePlayerIndex] == human)
                        foreach (CardCommandState c in t.CurrentCommandItem.CommandList.ValidCommands) if ((c.ValidCardCommandMask & kind) != 0) prompt = c;
                    if (prompt == null) return "REFUSED no such prompt";
                    bool laneAnswer = w[1].StartsWith("lane=", StringComparison.Ordinal);
                    ServerCard chosen = w[1] == "none" || laneAnswer ? null : Find(sim, human, w[1]);
                    if (chosen == null && w[1] != "none" && !laneAnswer) return "REFUSED no card " + w[1];
                    Decision answer = new Decision { Type = w[0] == "betray" ? CcgRpc.DecisionType.Betray : CcgRpc.DecisionType.Play,
                        CommandUid = t.CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = prompt.CardNetUid };
                    if (laneAnswer)
                    {
                        answer.TargetCardNetUid = CardNetUid.GetInvalid().Id;
                        answer.LaneTarget = (BoardLaneTarget)Enum.Parse(typeof(BoardLaneTarget), w[1].Substring(5));
                        if (!prompt.LaneTargets.Contains(answer.LaneTarget))
                        {
                            StringBuilder lanes = new StringBuilder();
                            foreach (BoardLaneTarget offered in prompt.LaneTargets) lanes.Append(' ').Append(offered);
                            return "REFUSED lane not offered:" + lanes;
                        }
                    }
                    else if (w[0] == "choose") answer.TargetCardNetUid = chosen == null ? CardNetUid.GetInvalid().Id : chosen.NetUid.Id;
                    else if (chosen != null) answer.DiscardCardNetUids.Add(chosen.NetUid.Id);
                    if (!CommandRestoration.ValidateDecision(answer, t.CurrentCommandItem.CommandList, sim.CardCatalog, human)) return "REFUSED by command validation";
                    sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(answer);
                    return "sent " + answer.Type + " " + (laneAnswer ? answer.LaneTarget.ToString() : chosen == null ? "none" : chosen.GetCardName());
                }
                case "pick":
                {
                    // a card-choice window (Excavate and others): by the card shown, or by position from 0
                    if (t.CurrentCommandItem == null || sim.Players[t.ActivePlayerIndex] != human) return "REFUSED not the human's decision";
                    CardCommandState window = null;
                    foreach (CardCommandState c in t.CurrentCommandItem.CommandList.ValidCommands)
                        if (c.CustomCardUiEnum != 0 && (c.ValidCardCommandMask & (int)CardCommand.EffectGroupChoice) != 0) window = c;
                    if (window == null) return "REFUSED no card choice";
                    int pick = -1;
                    StringBuilder shown = new StringBuilder();
                    for (int i = 0; i < window.DisplayCards.Count; i++)
                    {
                        shown.Append(' ').Append(window.DisplayCards[i].CardId);
                        if (w[1] == window.DisplayCards[i].CardId.ToString() && pick < 0) pick = i;
                    }
                    if (w[1][0] == '#') pick = int.Parse(w[1].Substring(1));
                    if (pick < 0) return "REFUSED not offered:" + shown;
                    Decision made = new Decision { Type = CcgRpc.DecisionType.CustomChoice, CommandUid = t.CurrentCommandItem.CommandList.ListUid, CustomChoice = pick };
                    if (!CommandRestoration.ValidateDecision(made, t.CurrentCommandItem.CommandList, sim.CardCatalog, human)) return "REFUSED by command validation";
                    sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(made);
                    return "sent choice " + pick + " of" + shown;
                }
                case "play":
                case "activate":
                case "attack":
                {
                    if (t.CurrentCommandItem == null || sim.Players[t.ActivePlayerIndex] != human) return "REFUSED not the human's decision";
                    ServerCard actor = Find(sim, human, w[1]);
                    if (actor == null) return "REFUSED no card " + w[1];
                    int none = CardNetUid.GetInvalid().Id;
                    Decision d = new Decision { Type = w[0] == "attack" ? CcgRpc.DecisionType.Attack : w[0] == "activate" ? CcgRpc.DecisionType.Activate : CcgRpc.DecisionType.Play,
                        CommandUid = t.CurrentCommandItem.CommandList.ListUid, ActorCardNetUid = actor.NetUid.Id, TargetCardNetUid = none, EquipCardNetUid = none };
                    for (int i = 2; i < w.Length; i++)
                    {
                        string value = w[i].Substring(w[i].IndexOf('=') + 1);
                        if (w[i].StartsWith("lane=", StringComparison.Ordinal)) { d.LaneIndex = value == "open" ? OpenLane(sim, human) : int.Parse(value); continue; }
                        if (w[i].StartsWith("lanetarget=", StringComparison.Ordinal)) { d.LaneTarget = (BoardLaneTarget)Enum.Parse(typeof(BoardLaneTarget), value); continue; }
                        ServerCard other = Find(sim, human, value);
                        if (other == null) return "REFUSED no card " + value;
                        if (w[i].StartsWith("discard=", StringComparison.Ordinal)) d.DiscardCardNetUids.Add(other.NetUid.Id);
                        else if (w[i].StartsWith("equip=", StringComparison.Ordinal)) d.EquipCardNetUid = other.NetUid.Id; else d.TargetCardNetUid = other.NetUid.Id;
                    }
                    if (!CommandRestoration.ValidateDecision(d, t.CurrentCommandItem.CommandList, sim.CardCatalog, human))
                    {
                        StringBuilder offered = new StringBuilder("REFUSED by command validation; offered");
                        foreach (CardCommandState c in t.CurrentCommandItem.CommandList.ValidCommands)
                            if (c.CardNetUid == actor.NetUid.Id)
                            {
                                offered.Append(" mask ").Append(c.ValidCardCommandMask).Append(", ability targets");
                                foreach (int x in c.ActiveAbilityTargets) offered.Append(' ').Append(x);
                                offered.Append(", lanes");
                                foreach (BoardLaneTarget x in c.LaneTargets) offered.Append(' ').Append(x);
                            }
                        return offered.ToString();
                    }
                    sim.PlayerServiceClients[seat]._decisionMessages.Enqueue(d);
                    return "sent " + d.Type + " " + actor.GetCardName();
                }
            }
            return "FAILED unknown step";
        }

        private static void Setup(Simulation sim, PlayerState human, Action<ServerEffectUtilities.TriggerGameState> action)
        {
            TurnState t = sim._turnStateStack.Peek();
            sim.HistoryLog.StartEvent(HistoryType.EventTrigger, human.NetId, CardNetUid.GetInvalid(), CardNetUid.GetInvalid(), -1);
            try { action(DecisionRestoration.State(sim, t)); } finally { sim.HistoryLog.EndEvent(); }
            t.CurrentCommandItem = sim.CardCatalog.GenerateCardCommandItem(human, sim.Players[1 - sim.Players.IndexOf(human)], sim.Players);
            sim.SendSequenceHistoryToClients();
        }

        private static PlayerState Side(Simulation sim, PlayerState human, string who)
        { return who == "me" ? human : sim.Players[1 - sim.Players.IndexOf(human)]; }

        // the left or right lane with fewer of the human's creatures (for plays after a summon to a random lane)
        private static int OpenLane(Simulation sim, PlayerState human)
        {
            int left = sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == 0; }, human.NetId, GameZoneName.CreatureBoard).Count;
            int right = sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CurrentLaneIndex == 1; }, human.NetId, GameZoneName.CreatureBoard).Count;
            return right < left ? 1 : 0;
        }

        private static ServerCard Find(Simulation sim, PlayerState human, string reference)
        {
            string[] r = reference.Split(':');
            if (r[0] == "uid") return sim.CardCatalog.FindDynamicCard(new CardNetUid(int.Parse(r[1])));
            // ENG-137: "prophecy:me" is the card waiting in that side's Prophecy window (a rune break's or a forced play's)
            if (r[0] == "prophecy") return sim.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return true; }, Side(sim, human, r[1]).NetId, GameZoneName.Prophecy);
            PlayerState owner = Side(sim, human, r[0] == "avatar" ? r[1] : r[2]);
            if (r[0] == "avatar") return sim.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, owner.NetId, GameZoneName.AvatarBoard);
            int id = int.Parse(r[1]), index = r.Length > 3 ? int.Parse(r[3]) : 0;
            List<ServerCard> found = sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, owner.NetId, GameZoneName.CreatureBoard);
            found.AddRange(sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, owner.NetId, GameZoneName.Hand));
            found.AddRange(sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, owner.NetId, GameZoneName.Betray));
            found.AddRange(sim.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return c.CardId == id; }, owner.NetId, GameZoneName.SupportBoard));
            return index < found.Count ? found[index] : null;
        }

        private static readonly AttributeType[] Shown = { AttributeType.Taunt, AttributeType.Charge, AttributeType.Breakthrough, AttributeType.Drain,
            AttributeType.Ward, AttributeType.Regenerate, AttributeType.Cover };

        // The client's board state (ENG-114): the hand cards it still tracks and the size of each discard pile list. A card view
        // that floats after the client stopped tracking it is NOT listed here; check the frame for that.
        private static string ClientHandAndDiscard()
        {
            BoardConductor board = UnityEngine.Object.FindObjectOfType<BoardConductor>();
            if (board == null || board.BoardState == null) return "client hand ? discard ?";
            List<string> hand = new List<string>();
            foreach (Card3D view in BoardState.GatherAllCards(board.BoardState))
                if (view != null && view.ClientCard != null && view.ClientCard.GameZoneName == GameZoneName.Hand)
                    hand.Add(view.ClientCard.OwnerNetId.Id + ":" + view.ClientCard.NetUid.Id + (view.gameObject.activeInHierarchy ? "" : "(hidden)"));
            hand.Sort(StringComparer.Ordinal);
            return "client hand " + string.Join(",", hand.ToArray()) + " | discard me " + board.BoardState.PlayerGraveyard.Count + " foe " + board.BoardState.OpponentGraveyard.Count;
        }

        private static void Record(Simulation sim, PlayerState human, StringBuilder log, string prefix, int step, string title)
        {
            TurnState t = sim._turnStateStack.Count == 0 ? null : sim._turnStateStack.Peek();
            log.Append("\n== ").Append(step).Append(' ').Append(title).Append("\nphase ").Append(sim._gameState.GamePhase);
            if (t != null)
                log.Append(", turn of ").Append(sim.Players[t.ActivePlayerIndex] == human ? "me" : "foe").Append(", turn phase ").Append(t.Phase).Append(", stack ").Append(sim._turnStateStack.Count)
                    .Append(", sequence ").Append(t.CurrentSequence == null ? "none" : t.CurrentSequence.Type.ToString()).Append(", commands ")
                    .Append(t.CurrentCommandItem == null ? -1 : t.CurrentCommandItem.CommandList.ValidCommands.Count)
                    .Append(", open history events ").Append(HarmonyLib.AccessTools.Field(typeof(HistoryLog), "_openHeaderCount").GetValue(sim.HistoryLog));
            if (t != null && t.Phase == TurnPhase.Interrupt && t.CurrentCommandItem != null)
                foreach (CardCommandState c in t.CurrentCommandItem.CommandList.ValidCommands)
                {
                    ServerCard asking = sim.CardCatalog.FindDynamicCard(new CardNetUid(c.CardNetUid));
                    log.Append("\nprompt from uid ").Append(c.CardNetUid).Append(' ').Append(asking == null ? "?" : asking.GetCardName()).Append(", targets");
                    foreach (int target in c.PlayTargets) log.Append(' ').Append(target);
                    foreach (BoardLaneTarget lane in c.LaneTargets) log.Append(' ').Append(lane);
                    foreach (HistoryCard shown in c.DisplayCards) log.Append(" card ").Append(shown.CardId);
                }
            log.Append("\nserver ").Append(OfflineStoryDiagnostic.ServerBoard(sim)).Append("\nclient ").Append(OfflineStoryDiagnostic.ClientBoard()).Append('\n').Append(ClientHandAndDiscard()).Append('\n');
            foreach (PlayerState p in sim.Players)
            {
                string who = p == human ? "me" : "foe";
                ServerCard avatar = sim.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, p.NetId, GameZoneName.AvatarBoard);
                log.Append(who).Append(" health ").Append(avatar == null ? -1 : avatar.CurrentHealth).Append(" magicka ").Append(p.QueryAttribute(AttributeType.Mana).Value)
                    .Append(" deck ").Append(sim.CardCatalog.FindCardCountInDeck(p.NetId)).Append('\n');
                foreach (GameZoneName zone in new GameZoneName[] { GameZoneName.CreatureBoard, GameZoneName.SupportBoard, GameZoneName.ItemBoard, GameZoneName.Hand, GameZoneName.Cemetery })
                    foreach (ServerCard c in sim.CardCatalog.GatherCardsInZone(delegate(ServerCard x) { return true; }, p.NetId, zone))
                    {
                        log.Append("  ").Append(who).Append(' ').Append(zone).Append(" lane ").Append(c.CurrentLaneIndex).Append(" uid ").Append(c.NetUid.Id).Append(" id ").Append(c.CardId)
                            .Append(' ').Append(c.GetCardName()).Append(' ').Append(c.QueryAttribute(AttributeType.Attack).Value).Append('/').Append(c.CurrentHealth)
                            .Append(" cost ").Append(c.QueryAttribute(AttributeType.ManaCost).Value);
                        foreach (AttributeType a in Shown) if (c.QueryAttribute(a).Value > 0) log.Append(' ').Append(a);
                        if (c.QueryAttribute(AttributeType.TotalUsesAllowed).Value > 0)   // ENG-79: the server's count beside the frame's uses-left number
                            log.Append(" uses ").Append(c.TotalAbilityUse).Append('/').Append(c.QueryAttribute(AttributeType.TotalUsesAllowed).Value);
                        if (step == 0)
                        {
                            Card def = GameManager.Instance.GetCard(c.CardId);
                            if (def != null && LocalizationManager.Instance != null) log.Append(" | ").Append(LocalizationManager.Instance.GetText(def.DescriptionKey.RawKey));
                        }
                        log.Append('\n');
                    }
            }
            log.Append("texts ").Append(string.Join(" / ", OfflineStoryDiagnostic.VisibleTexts().ToArray())).Append('\n');
            File.WriteAllText(prefix + "script.txt", log.ToString());
            OfflineStoryDiagnostic.Capture(prefix + "script-" + step.ToString("00") + ".png");
        }
    }
}
