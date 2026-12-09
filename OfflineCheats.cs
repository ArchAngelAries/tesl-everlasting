using System;
using System.Collections.Generic;
using CcgRpc;
using SparkleServices;
using SPTESL;
using UnityEngine;

namespace OfflineEngine
{
    // Offline-only cheats (user request 2026-11-03): currency, unlock all cards and decks, and in-match cheats.
    // Meta cheats change the local player state and refresh the client's own Profile/Inventory fetches.
    // Match cheats run only while the human is being asked for a main-phase decision with no effect pending; they use
    // native actions inside a history event, then regenerate the human's command list and send both through the native
    // Simulation.SendSequenceHistoryToClients, so the client board, hand and playable highlights follow the change.
    public static class OfflineCheats
    {
        // ---- meta ------------------------------------------------------------------------------------
        public static void AddCurrency(OfflinePlayerStateData d, int gold, int gems, int tickets)
        {
            d.gold = Math.Max(0, d.gold + gold); d.gems = Math.Max(0, d.gems + gems); d.tickets = Math.Max(0, d.tickets + tickets);
        }

        // Every collectible card type up to its playset (installed MaxCopies, 1 for a unique card). Returns copies added.
        public static int UnlockAllCards(OfflinePlayerStateData d)
        {
            int added = 0;
            foreach (Inventory.CardTypeLoadable type in OfflineInventoryService.CatalogTypes)
            {
                int missing = type.maxCopies - d.TotalCopies(type.typeHash);
                if (missing <= 0) continue;
                d.AddCards(type.typeHash, missing); added += missing;
            }
            return added;
        }

        // Every installed premade deck not owned yet (its cards join the collection). Returns decks granted.
        public static int UnlockAllDecks(OfflinePlayerStateData d)
        {
            int granted = 0;
            foreach (DeckInfo info in OfflineInventoryService.AllDecks)
            {
                if (info == null || info.Cards == null || info.Cards.Count == 0) continue;
                if (d.decks.Exists(delegate(Inventory.Deck x) { return x.deckTypeHash == info.TypeNameHash; })) continue;
                if (OfflineInventoryService.GrantDeck(d, info)) granted++;
            }
            return granted;
        }

        // Levels: the XP to reach (current level + n), credited as earned so each level's reward is queued. Returns levels gained.
        public static int AddLevels(OfflinePlayerStateData d, int n)
        {
            int level = OfflineLevelService.Level(d.xp), target = Math.Min(OfflineLevelService.MaxLevel, level + n);
            if (target <= level) return 0;
            int needed = 0;
            for (int l = 1; l < target; l++) needed += OfflineLevelService.XpNeeded(l);
            OfflineLevelService.Credit(d, needed - d.xp);
            return OfflineLevelService.Level(d.xp) - level;
        }

        // Every owned regular copy becomes a premium copy (the collection keeps the same number of copies). Returns copies.
        // Saved decks follow (ENG-113): the client counts a deck's regular entries only against owned regular copies, so
        // decks left asking for regular copies showed 0/50 and could not be played. Pressing again repairs decks a
        // 1.0.7/1.0.8 conversion left behind.
        public static int MakeAllPremium(OfflinePlayerStateData d)
        {
            int changed = 0;
            for (int i = 0; i < d.cardIds.Count; i++)
            {
                if (d.cardCounts[i] <= 0) continue;
                changed += d.cardCounts[i]; d.cardPremiumCounts[i] += d.cardCounts[i]; d.cardCounts[i] = 0;
            }
            if (d.decks != null)
                foreach (SparkleServices.Inventory.Deck deck in d.decks)
                    if (deck != null && deck.cards != null)
                        foreach (SparkleServices.Inventory.Deck.DeckCard card in deck.cards)
                            if (card != null && card.numRegular > 0) { card.numPremium += card.numRegular; card.numRegular = 0; }
            return changed;
        }

        // Packs of one store set, added to the player's unopened packs.
        public static void AddPacks(OfflinePlayerStateData d, int offer, int count)
        { OfflinePackService.AddPackages(d, OfflinePackService.StoreOffers[offer].Bundle, count); }

        public static void RefreshClient()
        {
            ServicesManager services = Pixelplacement.Singleton<ServicesManager>.Instance;
            if (services == null) return;
            if (services.Profile != null) services.Profile.Refresh();
            if (services.Inventory != null) services.Inventory.Refresh();
            if (services.Packages != null) services.Packages.Refresh();
            if (services.Quests != null) services.Quests.Refresh();
            if (services.Rewards != null) services.Rewards.Refresh();
            if (services.Campaign != null) services.Campaign.Refresh();
            if (services.Arena != null) services.Arena.Refresh();
            if (services.GenericInventory != null) services.GenericInventory.Refresh();
        }

        // ---- match -----------------------------------------------------------------------------------
        public enum MatchCheat { Magicka, MaxMagicka, Draw, Heal, Win, ReturnFromDiscard, BeastForm, HealOpponent, RestoreRune, RestoreOpponentRune, TakeFromDeck }

        // The human is being asked for an ordinary main-phase decision and nothing is resolving.
        public static string Unavailable(Simulation s)
        {
            if (s == null || s._gameState == null || s._turnStateStack == null || s._turnStateStack.Count == 0) return "no offline match running";
            if (s._gameState.GamePhase != GamePhase.MainLoop) return "the match is not in progress";
            TurnState t = s._turnStateStack.Peek();
            PlayerState active = s.Players[t.ActivePlayerIndex];
            if (active.PlayerType != (int)PlayerType.Normal) return "wait for your turn";
            if (t.Phase != TurnPhase.PlayCards) return "wait until you can play cards";
            ServerEffectUtilities.TriggerQueues q = t.EffectTriggerQueues;
            if (q.Active.Count > 0 || q.Pending.Count > 0 || q.After.Count > 0 || q.CardDrawInterrupt.Count > 0) return "wait for effects to finish";
            if (t.CurrentCommandItem == null) return "wait for your decision prompt";
            return null;
        }

        public static string Apply(Simulation s, MatchCheat cheat) { return Apply(s, cheat, -1); }

        // The human's discard pile, oldest first (the menu's picker for ReturnFromDiscard).
        public static List<ServerCard> DiscardPile(Simulation s)
        {
            if (s == null || s._turnStateStack == null || s._turnStateStack.Count == 0) return new List<ServerCard>();
            PlayerState me = s.Players[s._turnStateStack.Peek().ActivePlayerIndex];
            return s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, me.NetId, GameZoneName.Cemetery);
        }

        // ENG-30: the human's deck, sorted by cost and name so the picker never shows the draw order (the menu's picker for TakeFromDeck).
        public static List<ServerCard> DeckCards(Simulation s)
        {
            if (s == null || s._turnStateStack == null || s._turnStateStack.Count == 0) return new List<ServerCard>();
            PlayerState me = s.Players[s._turnStateStack.Peek().ActivePlayerIndex];
            List<ServerCard> deck = s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, me.NetId, GameZoneName.Deck);
            deck.Sort(delegate(ServerCard a, ServerCard b) {
                int c = a.QueryAttribute(AttributeType.ManaCost).Value.CompareTo(b.QueryAttribute(AttributeType.ManaCost).Value);
                if (c == 0) c = string.CompareOrdinal(a.GetCardName(), b.GetCardName());
                if (c == 0) c = a.CardId.CompareTo(b.CardId);   // ENG-143: copies of one card stay together
                return c != 0 ? c : a.NetUid.Id.CompareTo(b.NetUid.Id); });
            return deck;
        }

        // ENG-143: the menu's pickers step over the copies of one card. From index, the nearest entry in direction dir (+1 or -1,
        // wrapping) whose card type differs, returned as the first entry of its run of equal neighbours; index itself (its run's
        // first entry) when every entry is the same card.
        public static int StepPick(IList<int> ids, int index, int dir)
        {
            int n = ids.Count;
            if (n == 0) return -1;
            if (index < 0 || index >= n) index = 0;
            for (int k = 1; k < n; k++)
            {
                int j = ((index + dir * k) % n + n) % n;
                if (ids[j] != ids[index]) return RunStart(ids, j);
            }
            return RunStart(ids, index);
        }

        // The first entry of the run of equal neighbours that index is in.
        public static int RunStart(IList<int> ids, int index)
        {
            while (index > 0 && ids[index - 1] == ids[index]) index--;
            return index;
        }

        // How many neighbouring entries from index on are the same card (the picker's "(x3)").
        public static int Copies(IList<int> ids, int index)
        {
            int n = 0;
            for (int j = index; j < ids.Count && ids[j] == ids[index]; j++) n++;
            return n;
        }

        public static List<int> TypeIds(List<ServerCard> cards)
        {
            List<int> ids = new List<int>();
            foreach (ServerCard c in cards) ids.Add(c.CardId);
            return ids;
        }

        public static string CopiesText(IList<int> ids, int index)
        {
            int n = Copies(ids, index);
            return n > 1 ? "  (x" + n + ")" : "";
        }

        public const int HandLimit = 10;

        // pick: index into DiscardPile for ReturnFromDiscard (-1 = the most recent card).
        public static string Apply(Simulation s, MatchCheat cheat, int pick)
        {
            string why = Unavailable(s);
            if (why != null) return why;
            TurnState t = s._turnStateStack.Peek();
            PlayerState me = s.Players[t.ActivePlayerIndex], foe = s.Players[1 - t.ActivePlayerIndex];
            ServerEffectUtilities.TriggerGameState gs = DecisionRestoration.State(s, t);
            ServerCard avatar = Avatar(s, me), foeAvatar = Avatar(s, foe);
            ServerCard back = null;
            if (cheat == MatchCheat.ReturnFromDiscard)
            {
                List<ServerCard> pile = DiscardPile(s);
                if (pile.Count == 0) return "your discard pile is empty";
                if (s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, me.NetId, GameZoneName.Hand).Count >= HandLimit) return "your hand is full";
                back = pile[pick < 0 || pick >= pile.Count ? pile.Count - 1 : pick];
            }
            if (cheat == MatchCheat.TakeFromDeck)
            {
                List<ServerCard> deck = DeckCards(s);
                if (deck.Count == 0) return "your deck is empty";
                if (s.CardCatalog.GatherCardsInZone(delegate(ServerCard c) { return true; }, me.NetId, GameZoneName.Hand).Count >= HandLimit) return "your hand is full";
                if (pick < 0 || pick >= deck.Count) return "choose a card from your deck";
                back = deck[pick];
            }
            if (cheat == MatchCheat.RestoreRune && me.QueryAttribute(AttributeType.NumRunes).Value >= me.QueryAttribute(AttributeType.NumStartingRunes).Value) return "all your runes are intact";
            if (cheat == MatchCheat.RestoreOpponentRune && foe.QueryAttribute(AttributeType.NumRunes).Value >= foe.QueryAttribute(AttributeType.NumStartingRunes).Value) return "all the opponent's runes are intact";
            s.HistoryLog.StartEvent(HistoryType.EventTrigger, me.NetId, CardNetUid.GetInvalid(), CardNetUid.GetInvalid(), -1);
            try
            {
                switch (cheat)
                {
                    case MatchCheat.Magicka: PlayerActions.SetMana.StaticExecute(gs, me, me.QueryAttribute(AttributeType.Mana).Value + 5); break;
                    case MatchCheat.MaxMagicka:
                        // The native Buff card action (as OriginalMagickaConditionRules' max-magicka cards use): a bare
                        // AddMaxManaBuff attaches the enchantment but the queried MaxMana stays cached.
                        if (avatar != null)
                        {
                            SPTESL.Enchantment e = new SPTESL.Enchantment();
                            e.AttributeModifications.Add(new EnchantmentAttributeModification(EnchantmentAttributeModificationType.Add, AttributeType.MaxMana, 1));
                            new CardActions.Buff { Enchantment = e }.Execute(new CardActionArguments(gs, new List<ServerCard> { avatar },
                                new CardConditionalArguments(s.CardCatalog, avatar, null, null, null, null, LaneIdentifier.GetInvalid()),
                                new PlayerConditionalArguments(s.CardCatalog, me, null, null, null, foe), new TriggerConditionalArguments(0, AttributeType.None), -1, true));
                        }
                        PlayerActions.SetMana.StaticExecute(gs, me, me.QueryAttribute(AttributeType.Mana).Value + 1);
                        break;
                    case MatchCheat.Draw: PlayerActions.DrawCards.StaticExecute(gs, me, 1, PlayerActions.DrawCards.DrawDeck.Self, ServerCardCatalog.MoveOperationType.DefaultDraw, false, true, -1); break;
                    case MatchCheat.Heal: if (avatar != null) CardActions.Heal.StaticExecute(gs, avatar, new List<ServerCard> { avatar }, 10, -1, false, false); break;
                    // Some story battles block the win (DBH Jail Guards' Imprisoned Criminal: "Your opponent can't win"), so the
                    // cheat also forces the loss, as the game's own developer ForceWin cheat ends the match outright.
                    case MatchCheat.Win: if (foeAvatar != null) PlayerActions.DamageAvatarOfPlayer.StaticExecute(gs, null, foe, foeAvatar.CurrentHealth + 1, -1); foe.ForceLoss = true; break;
                    // a native move from the discard pile to the hand (counts as a draw, as the game's own discard-to-hand cards do)
                    case MatchCheat.ReturnFromDiscard: CardActions.ReturnToHand.StaticExecute(gs, avatar, back, me, false, false, false, -1, false, false); break;
                    // the same native move from the deck (its history carries the new deck count; no draw triggers, as with Laaneth-style picks)
                    case MatchCheat.TakeFromDeck: CardActions.ReturnToHand.StaticExecute(gs, avatar, back, me, false, false, false, -1, false, false); break;
                    // the event an enemy rune break raises: your werewolves change form (enemy ones do not)
                    case MatchCheat.BeastForm: if (foeAvatar != null) ServerEffectUtilities.TriggerEffectEvent(gs, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.WhenBeastFormChange, foeAvatar, foeAvatar, s.Players)); break;
                    case MatchCheat.HealOpponent: if (foeAvatar != null) CardActions.Heal.StaticExecute(gs, foeAvatar, new List<ServerCard> { foeAvatar }, 10, -1, false, false); break;
                    case MatchCheat.RestoreRune: RestoreRune(gs, me, avatar); break;
                    case MatchCheat.RestoreOpponentRune: RestoreRune(gs, foe, foeAvatar); break;
                }
            }
            finally { s.HistoryLog.EndEvent(); }
            DecisionRestoration.ProcessDiscards(s);
            if (cheat != MatchCheat.Win)
            {
                OfflineDoubleCards.SplitHands(s, t);
                t.CurrentCommandItem = s.CardCatalog.GenerateCardCommandItem(me, foe, s.Players);
            }
            s.SendSequenceHistoryToClients();
            Debug.Log("OFFLINE CHEATS: " + cheat + " applied.");
            return null;
        }

        // Heal the player just above the last broken rune (at least 5), then restore it with the native HealRunes: a rune
        // restored below its line would break again on the next hit and draw another Prophecy card.
        private static void RestoreRune(ServerEffectUtilities.TriggerGameState gs, PlayerState p, ServerCard avatar)
        {
            if (avatar == null) return;
            int runes = p.QueryAttribute(AttributeType.NumRunes).Value, size = p.QueryAttribute(AttributeType.RuneHealth).Value;
            int heal = Math.Max(5, (runes + 1) * size + 1 - avatar.CurrentHealth);
            CardActions.Heal.StaticExecute(gs, avatar, new List<ServerCard> { avatar }, heal, -1, false, false);
            PlayerActions.HealRunes.StaticExecute(gs, new List<PlayerState> { p }, 1, false);
        }

        // Menu status text.
        public static string Done(MatchCheat cheat)
        {
            switch (cheat)
            {
                case MatchCheat.ReturnFromDiscard: return "Card returned to your hand.";
                case MatchCheat.TakeFromDeck: return "Card taken from your deck.";
                case MatchCheat.BeastForm: return "Beast Form triggered.";
                case MatchCheat.HealOpponent: return "Opponent healed 10.";
                case MatchCheat.RestoreRune: return "Rune restored.";
                case MatchCheat.RestoreOpponentRune: return "Opponent's rune restored.";
                default: return cheat + " applied.";
            }
        }

        private static ServerCard Avatar(Simulation s, PlayerState p)
        {
            return s.CardCatalog.FindCardInDynamicZone(delegate(ServerCard c) { return c.HasSubtype(CardSubtype.Avatar); }, p.NetId, GameZoneName.AvatarBoard);
        }
    }

    // F10 toggles the offline cheat menu (native-offline mode only).
    public sealed class OfflineCheatMenu : MonoBehaviour
    {
        private static OfflinePlayerState state;
        private bool open;
        private string status = "";
        private Rect window = new Rect(40, 40, 560, 600);
        private Vector2 scroll;
        private float contentHeight = -1f;   // measured each repaint; the window is as tall as this until the player resizes it
        private bool userSized, resizing;
        private const float Grip = 16f, Chrome = 70f;   // resize corner; title bar + Close row + padding
        public const float Margin = 8f, MinWidth = 300f, MinHeight = 160f;

        // Keeps the window inside the screen: no wider or taller than the screen minus a margin, never off its edges.
        public static Rect Fit(Rect r, float screenWidth, float screenHeight)
        {
            float w = Mathf.Min(Mathf.Max(r.width, MinWidth), Mathf.Max(screenWidth - 2 * Margin, 50f));
            float h = Mathf.Min(Mathf.Max(r.height, MinHeight), Mathf.Max(screenHeight - 2 * Margin, 50f));
            return new Rect(Mathf.Clamp(r.x, 0f, Mathf.Max(screenWidth - w, 0f)), Mathf.Clamp(r.y, 0f, Mathf.Max(screenHeight - h, 0f)), w, h);
        }
        private int discardPick = -1, deckPick = 0;

        public static void Install(MonoBehaviour host, OfflinePlayerState playerState)
        {
            state = playerState;
            OfflineMenuInputGuard.Install();
            if (host.gameObject.GetComponent<OfflineCheatMenu>() == null) host.gameObject.AddComponent<OfflineCheatMenu>();
        }

        private bool storiesForGold, freeDecks, freeArena;
        private int multiplier = 1, packSet;
        private static readonly int[] Multipliers = { 1, 2, 5, 10 };
        private void Update()
        {
            OfflineMenuInputGuard.Track(open, window);   // clicks on the menu do not reach the board or buttons behind it
            if (!Input.GetKeyDown(KeyCode.F10)) return;
            open = !open;
            if (open && state != null) { OfflinePlayerStateData s = state.Snapshot(); storiesForGold = s.storiesForGold; freeDecks = s.freeDeckBuilding;
                freeArena = s.freeArena; multiplier = s.RewardMultiplier(); }
        }

        private void OnGUI()
        {
            if (!open) return;
            GUI.depth = -20000;
            Event e = Event.current;
            if (resizing)
            {   // the corner follows the mouse until the button is released
                if (e.type == EventType.MouseDrag) { window.width = e.mousePosition.x - window.x; window.height = e.mousePosition.y - window.y; e.Use(); }
                else if (e.rawType == EventType.MouseUp) resizing = false;
            }
            if (!userSized && contentHeight > 0f) window.height = contentHeight + Chrome;
            window = Fit(window, Screen.width, Screen.height);
            window = Fit(GUI.Window(0x7E51, window, Draw, "TESL: Everlasting - offline (F10)"), Screen.width, Screen.height);
        }

        private void Draw(int id)
        {
            bool buttonWrap = GUI.skin.button.wordWrap, labelWrap = GUI.skin.label.wordWrap;
            GUI.skin.button.wordWrap = true; GUI.skin.label.wordWrap = true;   // long labels wrap instead of needing a horizontal scroll bar
            try { DrawBody(); }
            finally { GUI.skin.button.wordWrap = buttonWrap; GUI.skin.label.wordWrap = labelWrap; }
            Rect grip = new Rect(window.width - Grip, window.height - Grip, Grip, Grip);
            GUI.Box(grip, "");
            if (Event.current.type == EventType.MouseDown && grip.Contains(Event.current.mousePosition)) { resizing = true; userSized = true; Event.current.Use(); }
            GUI.DragWindow(new Rect(0, 0, window.width, 20));   // drag by the title bar
        }

        private void DrawBody()
        {
            scroll = GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            GUILayout.BeginVertical();
            GUILayout.Label("Offline only. Changes your local profile.");
            GUILayout.Label("Currency");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+1000 gold")) Meta(delegate(OfflinePlayerStateData d) { OfflineCheats.AddCurrency(d, 1000, 0, 0); return "Added 1000 gold."; });
            if (GUILayout.Button("+500 gems")) Meta(delegate(OfflinePlayerStateData d) { OfflineCheats.AddCurrency(d, 0, 500, 0); return "Added 500 soul gems."; });
            if (GUILayout.Button("+5 tickets")) Meta(delegate(OfflinePlayerStateData d) { OfflineCheats.AddCurrency(d, 0, 0, 5); return "Added 5 arena tickets."; });
            GUILayout.EndHorizontal();
            GUILayout.Label("Collection");
            if (GUILayout.Button("Unlock all cards (full playsets)")) Meta(delegate(OfflinePlayerStateData d) { return "Added " + OfflineCheats.UnlockAllCards(d) + " card copies."; });
            if (GUILayout.Button("Unlock all premade decks")) Meta(delegate(OfflinePlayerStateData d) { return "Granted " + OfflineCheats.UnlockAllDecks(d) + " decks."; });
            if (GUILayout.Button(freeDecks ? "Free deck building: ON (any number of copies; turn off)" : "Free deck building: OFF (allow any number of copies of a card)"))
            {
                bool turnOn = !freeDecks;
                Meta(delegate(OfflinePlayerStateData d) { d.freeDeckBuilding = turnOn;
                    return turnOn ? "Free deck building on: add as many copies as you like (decks up to 100 cards; offline only)."
                                  : "Free deck building off: the usual copy limits apply when you edit a deck."; });
                freeDecks = turnOn;
            }
            if (GUILayout.Button("Make all owned cards premium")) PressMakeAllPremium();
            if (GUILayout.Button("Unlock all titles and card backs")) Meta(delegate(OfflinePlayerStateData d) { return "Unlocked " + OfflineCosmetics.UnlockAll(d) + " titles and card backs (avatars are all unlocked already)."; });
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("<", GUILayout.Width(28))) packSet = (packSet + OfflinePackService.StoreOffers.Length - 1) % OfflinePackService.StoreOffers.Length;
            int set = packSet;
            if (GUILayout.Button("+5 packs: " + OfflinePackService.StoreOffers[set].Title))
                Meta(delegate(OfflinePlayerStateData d) { OfflineCheats.AddPacks(d, set, 5); return "Added 5 " + OfflinePackService.StoreOffers[set].Title + "s (open them in the Store)."; });
            if (GUILayout.Button(">", GUILayout.Width(28))) packSet = (packSet + 1) % OfflinePackService.StoreOffers.Length;
            GUILayout.EndHorizontal();
            GUILayout.Label("Progression");
            if (GUILayout.Button("Rewards x" + multiplier + (multiplier == 1 ? " (as in the original; click for more)" : " (XP and daily quest rewards; click to change)")))
            {
                int next = Multipliers[(Array.IndexOf(Multipliers, multiplier) + 1) % Multipliers.Length];
                Meta(next > 1, delegate(OfflinePlayerStateData d) { d.rewardMultiplier = next;
                    return next == 1 ? "Rewards back to normal." : "XP and daily quest rewards are now x" + next + "."; });
                multiplier = next;
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+1 level")) Meta(delegate(OfflinePlayerStateData d) { int n = OfflineCheats.AddLevels(d, 1); return n > 0 ? "Gained 1 level (its reward is waiting on the next reward screen)." : "Already at the top level."; });
            if (GUILayout.Button("+10 levels")) Meta(delegate(OfflinePlayerStateData d) { int n = OfflineCheats.AddLevels(d, 10); return n > 0 ? "Gained " + n + " levels (their rewards are waiting on the next reward screen)." : "Already at the top level."; });
            GUILayout.EndHorizontal();
            GUILayout.Label("Daily quests");
            if (GUILayout.Button("Complete my daily quests")) Meta(delegate(OfflinePlayerStateData d) { return OfflineQuestService.CompleteAll(d) + " quests completed (rewards on the next reward screen)."; });
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reroll my daily quests")) Meta(delegate(OfflinePlayerStateData d) { return OfflineQuestService.RerollAll(d) + " quests replaced."; });
            if (GUILayout.Button("New daily quest now")) Meta(delegate(OfflinePlayerStateData d) { return OfflineQuestService.AddOne(d) ? "Added a daily quest." : "The quest list is full (3)."; });
            GUILayout.EndHorizontal();
            GUILayout.Label("Arena");
            if (GUILayout.Button(freeArena ? "Free arena entry: ON (turn off)" : "Free arena entry: OFF (enter arenas without gold or tickets)"))
            {
                bool turnOn = !freeArena;
                Meta(turnOn, delegate(OfflinePlayerStateData d) { d.freeArena = turnOn; return turnOn ? "Arena entry is free." : "Arena entry costs gold or a ticket again."; });
                freeArena = turnOn;
            }
            if (GUILayout.Button("Reroll my arena draft pick")) Meta(delegate(OfflinePlayerStateData d) { int n = OfflineArenaService.RerollPicks(d); return n > 0 ? "New cards to pick from (reopen the draft if they don't show)." : "No arena draft is waiting on a pick."; });
            GUILayout.Label("Stories");
            if (GUILayout.Button("Unlock Master mode in every story")) Meta(delegate(OfflinePlayerStateData d) { int n = OfflineCampaignService.UnlockMaster(d); return n > 0 ? "Master mode unlocked in " + n + " stories." : "Master mode is already unlocked everywhere."; });
            if (GUILayout.Button(storiesForGold ? "Stories cost gold: ON (make all free again)" : "Stories are free: make unplayed acts cost gold"))
            {
                bool turnOn = !storiesForGold;
                Meta(false, delegate(OfflinePlayerStateData d) {
                    int n = OfflineGoldStore.SetStoriesForGold(d, turnOn);
                    return turnOn ? n + " unplayed acts now in the store (Stories tab)." : n + " acts owned again."; });
                storiesForGold = turnOn;
                OfflineGoldStore.OnMainThread(OfflineGoldStore.RefreshClient);
            }
            OfflineGraphics.DrawOptions();
            if (OfflineLaunchMode.RebornInstalled()) { if (GUILayout.Button("Switch to online mode (TESL-Reborn; restarts the game)")) OfflineLaunchMode.SwitchTo("online"); }
            else GUILayout.Label("Online play needs TESL-Reborn (not installed); the game starts offline.");
            OfflineGraphicsSettings g = OfflineGraphics.Settings;
            if (OfflineBoards.Boards.Count > 0)
            {
                OfflineBoards.Board current = OfflineBoards.Find(g.board);
                if (GUILayout.Button("Board: " + (current == null ? "game's choice" : current.Name)))
                    OfflineGraphics.Change(delegate(OfflineGraphicsSettings x) {
                        int i = OfflineBoards.Boards.FindIndex(delegate(OfflineBoards.Board b) { return b.Key == x.board; });
                        x.board = i + 1 < OfflineBoards.Boards.Count ? OfflineBoards.Boards[i + 1].Key : ""; });
            }
            if (OfflineModes.Modes.Count > 0)
            {
                OfflineModes.Mode mode = OfflineModes.Find(g.mode);
                if (GUILayout.Button("Practice mode: " + (mode == null ? "ordinary practice" : mode.Name)))
                    OfflineGraphics.Change(delegate(OfflineGraphicsSettings x) {
                        int i = OfflineModes.Modes.FindIndex(delegate(OfflineModes.Mode m) { return m.Key == x.mode; });
                        x.mode = i + 1 < OfflineModes.Modes.Count ? OfflineModes.Modes[i + 1].Key : ""; });
                if (mode != null) GUILayout.Label(mode.Description + "  (Play > Practice to play it)");
            }
            if (OfflineOpponents.All.Count > 0 || OfflineMods.Decks.Count > 0)
            {
                OfflineOpponents.Opponent who = OfflineOpponents.Find(g.opponent);
                if (OfflineOpponents.All.Count > 0 && GUILayout.Button("Practice opponent: " + (who == null ? "the game's choice" : who.Name + (string.IsNullOrEmpty(who.Title) ? "" : ", " + who.Title))))
                    OfflineGraphics.Change(delegate(OfflineGraphicsSettings x) { x.opponent = OfflineOpponents.Next(x.opponent); });
                if (GUILayout.Button("Mod opponents and decks in random Practice: " + (g.modOpponents ? "on" : "off")))
                    OfflineGraphics.Change(delegate(OfflineGraphicsSettings x) { x.modOpponents = !x.modOpponents; });
            }
            GUILayout.Label("Current match (your turn)");
            Simulation s = OfflineNativeMatch.CurrentSimulation;
            string why = OfflineCheats.Unavailable(s);
            GUI.enabled = why == null;
            if (GUILayout.Button("+5 magicka now")) Match(OfflineCheats.MatchCheat.Magicka);
            if (GUILayout.Button("+1 max magicka")) Match(OfflineCheats.MatchCheat.MaxMagicka);
            if (GUILayout.Button("Draw a card")) Match(OfflineCheats.MatchCheat.Draw);
            if (GUILayout.Button("Heal 10")) Match(OfflineCheats.MatchCheat.Heal);
            if (GUILayout.Button("Win the match")) Match(OfflineCheats.MatchCheat.Win);
            if (GUILayout.Button("Trigger Beast Form (your werewolves)")) Match(OfflineCheats.MatchCheat.BeastForm);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Restore a rune")) Match(OfflineCheats.MatchCheat.RestoreRune);
            if (GUILayout.Button("Restore opponent's rune")) Match(OfflineCheats.MatchCheat.RestoreOpponentRune);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Heal opponent 10")) Match(OfflineCheats.MatchCheat.HealOpponent);
            List<ServerCard> pile = why == null ? OfflineCheats.DiscardPile(s) : new List<ServerCard>();
            if (pile.Count > 0)
            {
                List<int> pileIds = OfflineCheats.TypeIds(pile);
                if (discardPick < 0 || discardPick >= pile.Count) discardPick = OfflineCheats.RunStart(pileIds, pile.Count - 1);
                GUILayout.Label("Discard pile (" + pile.Count + "):");
                GUILayout.BeginHorizontal();
                // ENG-143: the arrows step to the next different card; equal neighbours show once, with their count
                if (GUILayout.Button("<", GUILayout.Width(28))) discardPick = OfflineCheats.StepPick(pileIds, discardPick, -1);
                GUILayout.Label(pile[discardPick].GetCardName() + OfflineCheats.CopiesText(pileIds, discardPick));
                if (GUILayout.Button(">", GUILayout.Width(28))) discardPick = OfflineCheats.StepPick(pileIds, discardPick, 1);
                GUILayout.EndHorizontal();
                if (GUILayout.Button("Return it to your hand")) { Match(OfflineCheats.MatchCheat.ReturnFromDiscard, discardPick); discardPick = -1; }
            }
            else if (why == null) GUILayout.Label("Discard pile: empty");
            // ENG-30: take a chosen card from your deck (sorted by cost and name, not in draw order)
            List<ServerCard> deckCards = why == null ? OfflineCheats.DeckCards(s) : new List<ServerCard>();
            if (deckCards.Count > 0)
            {
                List<int> deckIds = OfflineCheats.TypeIds(deckCards);
                if (deckPick < 0 || deckPick >= deckCards.Count) deckPick = 0;
                deckPick = OfflineCheats.RunStart(deckIds, deckPick);
                GUILayout.Label("Deck (" + deckCards.Count + "):");
                GUILayout.BeginHorizontal();
                // ENG-143: the arrows step to the next different card (copies of one card sit together); the label shows the copies
                if (GUILayout.Button("<", GUILayout.Width(28))) PressDeckArrow(-1);
                GUILayout.Label(deckCards[deckPick].QueryAttribute(AttributeType.ManaCost).Value + "  " + deckCards[deckPick].GetCardName() + OfflineCheats.CopiesText(deckIds, deckPick));
                if (GUILayout.Button(">", GUILayout.Width(28))) PressDeckArrow(1);
                GUILayout.EndHorizontal();
                if (GUILayout.Button("Take it into your hand")) Match(OfflineCheats.MatchCheat.TakeFromDeck, deckPick);
            }
            else if (why == null) GUILayout.Label("Deck: empty");
            GUI.enabled = true;
            if (why != null) GUILayout.Label("(" + why + ")");
            // Installed expansions' own sections (EverlastingHost.RegisterMenuPage).
            foreach (EverlastingHost.MenuPage page in EverlastingHost.MenuPages)
            {
                GUILayout.Space(6);
                GUILayout.Label(page.Title);
                try { page.Draw(); }
                catch (Exception e) { GUILayout.Label("(this section failed: " + e.Message + ")"); }
            }
            GUILayout.Space(6);
            GUILayout.Label(status);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Support TESL: Everlasting:");
            if (GUILayout.Button("Ko-fi")) Application.OpenURL("https://ko-fi.com/archangelaries");
            if (GUILayout.Button("Patreon")) Application.OpenURL("https://www.patreon.com/c/ArchAngelAries");
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint) contentHeight = GUILayoutUtility.GetLastRect().height;
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Close")) open = false;
            GUILayout.Space(Grip);
            GUILayout.EndHorizontal();
        }

        private void Meta(Func<OfflinePlayerStateData, string> change) { Meta(true, change); }

        // the deck picker's arrows (also pressed by the hidden script diagnostic's "f10 deck" command)
        internal void PressDeckArrow(int dir)
        {
            List<ServerCard> deckCards = OfflineCheats.DeckCards(OfflineNativeMatch.CurrentSimulation);
            deckPick = OfflineCheats.StepPick(OfflineCheats.TypeIds(deckCards), deckPick, dir);
        }

        // Hidden script diagnostic ("f10 open|close|deck <dir>", ENG-143): the window and its deck picker, for frames.
        internal static string ScriptCommand(string[] w)
        {
            OfflineCheatMenu menu = UnityEngine.Object.FindObjectOfType<OfflineCheatMenu>();
            if (menu == null) return "REFUSED no F10 window";
            if (w.Length > 1 && w[1] == "open") { menu.open = true; return "open"; }
            if (w.Length > 1 && w[1] == "close") { menu.open = false; return "closed"; }
            if (w.Length > 2 && w[1] == "deck")
            {
                menu.PressDeckArrow(int.Parse(w[2]));
                List<ServerCard> deck = OfflineCheats.DeckCards(OfflineNativeMatch.CurrentSimulation);
                if (menu.deckPick < 0 || menu.deckPick >= deck.Count) return "deck empty";
                return "deck " + menu.deckPick + " of " + deck.Count + ": " + deck[menu.deckPick].GetCardName() + OfflineCheats.CopiesText(OfflineCheats.TypeIds(deck), menu.deckPick);
            }
            return "REFUSED f10 open|close|deck <dir>";
        }

        private void PressMakeAllPremium() { Meta(delegate(OfflinePlayerStateData d) { return OfflineCheats.MakeAllPremium(d) + " card copies are premium now."; }); }

        // Hidden diagnostic (--tesl-offline-native-menu=premium, ENG-113): opens this window and runs the "Make all owned cards
        // premium" button's own action twice, with a frame of the open window before and after each press, then calls after.
        internal static System.Collections.IEnumerator DiagnosticPremium(string prefix, Action after)
        {
            OfflineCheatMenu menu = UnityEngine.Object.FindObjectOfType<OfflineCheatMenu>();
            if (menu == null) { Debug.LogError("OFFLINE CHEATS DIAGNOSTIC: no F10 window"); after(); yield break; }
            menu.open = true;
            yield return new WaitForSeconds(2f);
            yield return new WaitForEndOfFrame();
            OfflineStoryDiagnostic.Capture(prefix + "0-open.png");
            for (int press = 1; press <= 2; press++)
            {
                menu.PressMakeAllPremium();
                Debug.Log("OFFLINE CHEATS DIAGNOSTIC: make all owned cards premium, press " + press + ": " + menu.status);
                yield return new WaitForSeconds(2f);
                yield return new WaitForEndOfFrame();
                OfflineStoryDiagnostic.Capture(prefix + press + "-pressed.png");
            }
            menu.open = false;
            after();
        }

        // assist: a cheat (the profile loses the "earned the hard way" standing that expansions can show)
        private void Meta(bool assist, Func<OfflinePlayerStateData, string> change)
        {
            if (state == null) { status = "Local profile unavailable."; return; }
            string result = null;
            try { state.Mutate(delegate(OfflinePlayerStateData d) { result = change(d); if (assist) d.assistUsed = true; }); OfflineCheats.RefreshClient(); status = result;
                if (assist) EverlastingHost.RaiseAssistUsed(); }
            catch (Exception e) { status = "Failed: " + e.Message; Debug.LogError("OFFLINE CHEATS: " + e); }
        }

        private void Match(OfflineCheats.MatchCheat cheat) { Match(cheat, -1); }

        private void Match(OfflineCheats.MatchCheat cheat, int pick)
        {
            try
            {
                string why = OfflineCheats.Apply(OfflineNativeMatch.CurrentSimulation, cheat, pick); status = why ?? OfflineCheats.Done(cheat);
                if (why == null && state != null) { state.Mutate(delegate(OfflinePlayerStateData d) { d.assistUsed = true; }); EverlastingHost.RaiseAssistUsed(); }
            }
            catch (Exception e) { status = "Failed: " + e.Message; Debug.LogError("OFFLINE CHEATS: " + e); }
        }
    }
}
