using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using SPTESL;
using SparkleServices;
using UnityEngine;
using UnityEngine.UI;

namespace OfflineEngine
{
    // ENG-20 native UI kit N6 (NATIVE-UI-EXTENSIONS.md §5b): a choice among 1-3 options in the game's own quest choice window
    // (QuestChooseWin): its QuestEntry cards, intro animation, Or divider, gamepad navigation and sounds. Each option is a
    // temporary client Quest resource (texts and portrait only, no goal; never offered or counted as a daily), added while the
    // window shows and removed after the pick. Reward badges stay hidden (no gold, gems or packs). The pick is reported once;
    // a window closed without a pick is shown again the next time the main menu opens (in this session; across restarts the
    // extension calls Choose again for a choice it has not been told about). Choices are shown one at a time, in order.
    public static class OfflineNativeKitChoice
    {
        public sealed class ChoiceItem
        {
            public string Name, Description, GameText;   // loc keys or plain text; GameText is the small line above the name
            public string Image;                         // portrait: a game asset path (as Quest.Ui.GiverPortraitImage)
            public string ImageFile;                     // or a PNG file (mod art, absolute path); wins over Image
        }
        private sealed class Pending
        {
            public string Id, Owner, Title;
            public List<ChoiceItem> Items;
            public Action<int> OnPick;
            public List<int> Hashes = new List<int>();
            public bool Done;
        }
        public const int MaxChoices = 3;
        private static readonly List<Pending> queue = new List<Pending>();
        private static Pending showing;
        private static readonly List<Quest> added = new List<Quest>();
        public static int Shown, Picked;

        public static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(MainMenu), "OnEnable"), null, new HarmonyMethod(typeof(OfflineNativeKitChoice).GetMethod("MainMenuEnabledPostfix")), null, null, null);
            h.Patch(AccessTools.Method(typeof(QuestChooseWin), "UpdateUi"), new HarmonyMethod(typeof(OfflineNativeKitChoice).GetMethod("UpdateUiPrefix")), null, null, null, null);
        }

        // Returns null, or why the choice cannot be shown. onPick gets the index of the chosen item, once.
        public static string Choose(string owner, string id, string title, List<ChoiceItem> items, Action<int> onPick)
        {
            string why = Validate(owner, id, items);
            if (why != null) return why;
            Pending p = new Pending { Id = owner + "/" + id, Owner = owner, Title = title, Items = new List<ChoiceItem>(items), OnPick = onPick };
            for (int i = 0; i < items.Count; i++) p.Hashes.Add(HashFor(owner, id, i));
            lock (queue)
            {
                if (showing != null && showing.Id == p.Id) return "the choice " + p.Id + " is on screen";
                queue.RemoveAll(delegate(Pending x) { return x.Id == p.Id; });
                queue.Add(p);
            }
            OfflineGoldStore.OnMainThread(TryShow);
            return null;
        }

        public static string Validate(string owner, string id, List<ChoiceItem> items)
        {
            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(id)) return "a choice needs an owner and an id";
            if (items == null || items.Count < 1 || items.Count > MaxChoices) return "a choice has 1 to " + MaxChoices + " items";
            foreach (ChoiceItem it in items) if (it == null || string.IsNullOrEmpty(it.Name)) return "every choice item needs a name";
            return null;
        }
        public static int HashFor(string owner, string id, int index) { return OfflineMods.StableId("choice|" + owner + "/" + id + "|" + index); }

        public static void RemoveOwner(string owner) { lock (queue) queue.RemoveAll(delegate(Pending x) { return x.Owner == owner && x != showing; }); }
        public static int PendingCount { get { lock (queue) return queue.Count; } }

        public static void MainMenuEnabledPostfix()
        {
            try
            {
                WinManager wm = Pixelplacement.Singleton<WinManager>.Instance;
                lock (queue) if (showing != null && !showing.Done && (wm == null || !wm.IsWindowActive("QuestChooseWin"))) showing = null;   // closed without a pick: show it again
                TryShow();
            }
            catch (Exception e) { Debug.LogWarning("OFFLINE KIT: choice re-show: " + e); }
        }

        private static void TryShow()
        {
            Pending p;
            WinManager wm = Pixelplacement.Singleton<WinManager>.Instance;
            GameConfiguration config = GameManager.Instance == null ? null : GameManager.Instance.Config;
            if (wm == null || config == null) return;
            lock (queue)
            {
                if (showing != null || queue.Count == 0) return;
                if (wm.IsWindowActive("QuestChooseWin")) return;   // the game's own daily choice is up; ours follows on the next menu
                p = queue[0];
                showing = p;
            }
            RemoveResources(config);
            // the default portrait and banner: a native daily's (a Neutral giver's when there is one)
            Quest look = config.Quests.Find(delegate(Quest q) { return q != null && q.Production && q.QuestType == QuestType.Daily && q.QuestGiverType == QuestGiverType.Neutral && q.Ui != null && !string.IsNullOrEmpty(q.Ui.GiverPortraitImage); })
                ?? config.Quests.Find(delegate(Quest q) { return q != null && q.Production && q.QuestType == QuestType.Daily && q.Ui != null && !string.IsNullOrEmpty(q.Ui.GiverPortraitImage); });
            List<Quests.QuestChoiceStruct> choices = new List<Quests.QuestChoiceStruct>();
            for (int i = 0; i < p.Items.Count; i++)
            {
                ChoiceItem it = p.Items[i];
                string key = "everlasting.choice." + p.Hashes[i];
                OfflineMods.SetText(key + ".title", Loc(it.Name));
                OfflineMods.SetText(key + ".gametext", Loc(it.GameText ?? ""));
                OfflineMods.SetText(key + ".desc", Loc(it.Description ?? ""));
                Quest q = new Quest { Production = false, QuestType = QuestType.Daily, QuestGiverType = QuestGiverType.Neutral, QuestRank = 1 };
                q.ResourceId = new UniqueResourceId { Id = p.Hashes[i], UniqueName = "everlasting.choice." + p.Id + "." + i, CompletionType = ResourceCompletionType.Complete };
                q.Ui.TitleText = new LocalizedStringKey { RawKey = key + ".title" };
                q.Ui.GameText = new LocalizedStringKey { RawKey = key + ".gametext" };   // always a key: an empty one shows nothing
                q.Ui.Description = new LocalizedStringKey { RawKey = key + ".desc" };
                q.Ui.GiverPortraitImage = string.IsNullOrEmpty(it.ImageFile) ? (it.Image ?? (look == null ? null : look.Ui.GiverPortraitImage)) : null;
                q.Ui.BannerImage = look == null ? null : look.Ui.BannerImage;
                config.Quests.Add(q);
                added.Add(q);
                choices.Add(new Quests.QuestChoiceStruct { questType = q.ResourceId.UniqueName, questTypeHash = p.Hashes[i] });
            }
            Debug.Log("OFFLINE KIT: N6 choice " + p.Id + " shows " + p.Items.Count + " items");
            wm.ShowWindow("QuestChooseWin", delegate(GameObject go)
            {
                try
                {
                    QuestChooseWin win = go.GetComponent<QuestChooseWin>();
                    QuestEntry[] entries = AccessTools.Field(typeof(QuestChooseWin), "_questEntries").GetValue(win) as QuestEntry[];
                    int max = Math.Min(p.Items.Count, entries == null ? 2 : entries.Length);
                    if (max < p.Items.Count) Debug.LogWarning("OFFLINE KIT: N6 the choice window has " + max + " slots; " + p.Id + " shows its first " + max);
                    AccessTools.Field(typeof(QuestChooseWin), "MaxChoiceCount_").SetValue(win, Math.Max(2, max));
                    win.OnQuestChoiceClicked = delegate(int hash) { OnClicked(p, hash); };
                    win.UpdateUi(choices.GetRange(0, max));
                    for (int i = 0; i < max; i++) RewardCaption(entries[i], false);   // no reward: no "Reward" caption or divider
                    // a controller starts on the first card (the window selects it only through its countdown helper, absent here)
                    if (UnityEngine.EventSystems.EventSystem.current != null && entries != null && entries.Length > 0 && entries[0].GetSelectable() != null)
                        UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(entries[0].GetSelectable().gameObject);
                    GameObject title = AccessTools.Field(typeof(QuestChooseWin), "_title").GetValue(win) as GameObject;
                    if (title != null && !string.IsNullOrEmpty(p.Title))
                        foreach (LocalizeTextMeshProUGUI t in title.GetComponentsInChildren<LocalizeTextMeshProUGUI>(true)) t.SetLocalizedText(Loc(p.Title));
                    for (int i = 0; i < max; i++)
                    {
                        string file = p.Items[i].ImageFile;
                        if (string.IsNullOrEmpty(file)) continue;
                        Image portrait = AccessTools.Field(typeof(QuestEntry), "_questImage").GetValue(entries[i]) as Image;
                        if (portrait != null && File.Exists(file)) portrait.sprite = OfflineMods.SpriteFor("choice|" + file, file);
                    }
                    Shown++;
                }
                catch (Exception e) { Debug.LogWarning("OFFLINE KIT: N6 choice window: " + e); }
            }, false, true);
        }

        private static void OnClicked(Pending p, int hash)
        {
            int index = p.Hashes.IndexOf(hash);
            if (p.Done || index < 0) { Debug.LogWarning("OFFLINE KIT: N6 ignored a click (hash " + hash + ", done=" + p.Done + ")"); return; }
            p.Done = true;
            WinManager wm = Pixelplacement.Singleton<WinManager>.Instance;
            if (wm != null) wm.HideWindow("QuestChooseWin");
            if (GameManager.Instance != null && GameManager.Instance.Config != null) RemoveResources(GameManager.Instance.Config);
            lock (queue) { queue.Remove(p); if (showing == p) showing = null; }
            Picked++;
            Debug.Log("OFFLINE KIT: N6 choice " + p.Id + " picked " + index);
            if (p.OnPick != null) try { p.OnPick(index); } catch (Exception e) { Debug.LogWarning("OFFLINE KIT: N6 choice callback: " + e); }
            if (wm != null) wm.StartCoroutine(ShowNextWhenClosed()); else TryShow();
        }

        // the window hides with an animation: the next choice opens once it is gone
        private static System.Collections.IEnumerator ShowNextWhenClosed()
        {
            WinManager wm = Pixelplacement.Singleton<WinManager>.Instance;
            for (float t = 0f; t < 5f && wm != null && wm.IsWindowActive("QuestChooseWin"); t += 0.1f) yield return new WaitForSeconds(0.1f);
            yield return new WaitForSeconds(0.2f);
            TryShow();
        }

        // The game's own daily choice shows its reward; ours hide the caption and divider. Every UpdateUi restores them first.
        public static void UpdateUiPrefix(QuestChooseWin __instance)
        {
            QuestEntry[] entries = AccessTools.Field(typeof(QuestChooseWin), "_questEntries").GetValue(__instance) as QuestEntry[];
            if (entries != null) foreach (QuestEntry e in entries) RewardCaption(e, true);
        }
        private static void RewardCaption(QuestEntry entry, bool on)
        {
            if (entry == null) return;
            Transform section = entry.transform.Find("Content/Section_Reward");
            if (section == null) return;
            Transform label = section.Find("Lbl_Reward"), div = section.Find("Icon_Div");
            if (label != null) label.gameObject.SetActive(on);
            Image line = div == null ? null : div.GetComponent<Image>();
            if (line != null) line.enabled = on;
        }

        private static void RemoveResources(GameConfiguration config)
        {
            foreach (Quest q in added) config.Quests.Remove(q);
            added.Clear();
        }

        private static string Loc(string keyOrText)
        {
            if (string.IsNullOrEmpty(keyOrText) || LocalizationManager.Instance == null) return keyOrText;
            string t = OfflineMods.Text(keyOrText);
            if (t != null) return t;
            string g = LocalizationManager.Instance.GetText(keyOrText);
            return string.IsNullOrEmpty(g) || g == keyOrText ? keyOrText : g;
        }

        // ---- gamepad simulation for diagnostics: the EventSystem's own move and submit events, as a controller sends them --------
        public static string Selected()
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            GameObject g = es == null ? null : es.currentSelectedGameObject;
            return g == null ? "(nothing)" : (g.transform.parent != null ? g.transform.parent.name + "/" : "") + g.name;
        }
        public static void Gamepad(UnityEngine.EventSystems.MoveDirection dir)
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return;
            UnityEngine.EventSystems.AxisEventData ad = new UnityEngine.EventSystems.AxisEventData(es) { moveDir = dir, moveVector = dir == UnityEngine.EventSystems.MoveDirection.Right ? Vector2.right
                : dir == UnityEngine.EventSystems.MoveDirection.Left ? Vector2.left : dir == UnityEngine.EventSystems.MoveDirection.Up ? Vector2.up : Vector2.down };
            UnityEngine.EventSystems.ExecuteEvents.Execute(es.currentSelectedGameObject, ad, UnityEngine.EventSystems.ExecuteEvents.moveHandler);
        }
        public static void GamepadSubmit()
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return;
            UnityEngine.EventSystems.ExecuteEvents.Execute(es.currentSelectedGameObject, new UnityEngine.EventSystems.BaseEventData(es), UnityEngine.EventSystems.ExecuteEvents.submitHandler);
        }

        // ---- diagnostics (-Menu kitchoice): a two-item choice, then a single-item one, in the game's quest choice window ----
        public static System.Collections.IEnumerator ChoiceDiagnostic(string artFile)
        {
            string dir = OfflinePaths.Exports();
            int first = -1, second = -1;
            yield return new WaitForSeconds(8f);
            string why = Choose("everlasting-diagnostic", "path", "Choose your path", new List<ChoiceItem> {
                new ChoiceItem { GameText = "The Blades", Name = "Path of the Blade", Description = "Start each run with a Blades Defender in play." },
                new ChoiceItem { GameText = "The Greybeards", Name = "Path of the Voice", Description = "Your first Shout each run costs 2 less.", ImageFile = artFile } },
                delegate(int i) { first = i; });
            Debug.Log("OFFLINE KIT: N6 two-item choice " + (why ?? "queued"));
            Choose("everlasting-diagnostic", "boon", "A boon", new List<ChoiceItem> { new ChoiceItem { Name = "Blessing of Akatosh", Description = "+5 health in your next match." } }, delegate(int i) { second = i; });
            yield return new WaitForSeconds(4f);
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-choice.png"));
            QuestChooseWin win = UnityEngine.Object.FindObjectOfType<QuestChooseWin>();
            Debug.Log("OFFLINE KIT: N6 window " + (win != null && win.isActiveAndEnabled ? "shown, " + win.GetDisplayedChoiceCount() + " entries" : "missing"));
            if (win != null) OfflineNativeUi.DumpHierarchy(win.gameObject, Path.Combine(dir, "native-kit-choice-hierarchy.tsv"));
            QuestEntry[] entries = win == null ? null : AccessTools.Field(typeof(QuestChooseWin), "_questEntries").GetValue(win) as QuestEntry[];
            // gamepad: the window selects the first card; right moves to the second; submit picks it (as a controller does)
            string before = Selected();
            // in mouse mode the game clears the selection; a controller's first press selects the first card again
            if (UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject == null && entries != null && entries.Length > 0)
                UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(entries[0].GetSelectable().gameObject);
            string firstPress = Selected();
            Gamepad(UnityEngine.EventSystems.MoveDirection.Right);
            string moved = Selected();
            bool onSecond = entries != null && entries.Length > 1 && UnityEngine.EventSystems.EventSystem.current != null
                && UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject == entries[1].GetSelectable().gameObject;
            Debug.Log("OFFLINE KIT: N6 gamepad selected " + before + ", first press " + firstPress + ", after right " + moved + " (second card=" + onSecond + ")");
            if (onSecond) GamepadSubmit();
            else if (entries != null && entries.Length > 1) entries[1].GetSelectable().GetComponent<Button>().onClick.Invoke();   // the player picks the second
            yield return new WaitForSeconds(6f);
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-choice-single.png"));
            win = UnityEngine.Object.FindObjectOfType<QuestChooseWin>();
            Button back = win == null ? null : AccessTools.Field(typeof(QuestChooseWin), "_bkdButton").GetValue(win) as Button;
            if (back != null && back.isActiveAndEnabled) back.onClick.Invoke();   // a single choice: its own back/close button takes it
            else if (entries != null) entries[0].GetSelectable().GetComponent<Button>().onClick.Invoke();
            yield return new WaitForSeconds(3f);
            OfflineStoryDiagnostic.Capture(Path.Combine(dir, "native-kit-choice-after.png"));
            Debug.Log("OFFLINE KIT: N6 picks first=" + first + " second=" + second + " shown=" + Shown + " picked=" + Picked + " pending=" + PendingCount
                + " leftover resources=" + (GameManager.Instance.Config.Quests.Exists(delegate(Quest q) { return q != null && q.ResourceId.UniqueName != null && q.ResourceId.UniqueName.StartsWith("everlasting.choice.", StringComparison.Ordinal); })));
        }
    }
}
