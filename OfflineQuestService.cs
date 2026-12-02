using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using FullSerializer;
using SPTESL;
using SparkleServices;
using UnityEngine;

namespace OfflineEngine
{
    // Daily quests. Quest.Goal is NonSerialized in the shipped configuration, but the native
    // counting survives (ActiveQuestUtilities.ExecuteCardQuestEvent from native actions,
    // WinGame/PlayGame from Simulation.EndGame, plus the play/summon/attack/destroy calls restored
    // in DecisionRestoration). Goals are reconstructed from each quest's localized game text
    // ("Summon 15 Endurance creatures") into native QuestGoal objects; quests whose text is not
    // understood are not offered (listed in exports/native-quest-goals.tsv).
    // Rotation (reconstruction): one new daily quest per day while fewer than 3 are active, one
    // skip per day. Rewards: DQ_<n>_Gold → gold, cardpack_<set>_quest_reward → one pack.
    public static class OfflineQuestService
    {
        public const int MaxActive = 3;
        private static volatile List<Quest> offerable = new List<Quest>();
        private static volatile Dictionary<int, Quest> byId = new Dictionary<int, Quest>();
        private static readonly System.Random random = new System.Random();

        // Main thread, once the configuration and localization have loaded.
        public static void Publish(GameConfiguration config, string reportPath)
        {
            List<Quest> ok = new List<Quest>();
            Dictionary<int, Quest> ids = new Dictionary<int, Quest>();
            StringBuilder report = new StringBuilder("quest\ttext\treward\tsupported\tgoal\n");
            foreach (Quest quest in config.Quests)
            {
                if (quest == null || !quest.Production || quest.QuestType != QuestType.Daily) continue;
                string text = Text(quest.Ui.GameText);
                QuestGoal goal = Parse(text);
                bool rewardKnown = RewardOf(quest.RewardBundle) != null;
                report.Append(quest.ResourceId.UniqueName).Append('\t').Append(text).Append('\t').Append(quest.RewardBundle).Append('\t')
                    .Append(goal != null && rewardKnown).Append('\t').Append(goal == null ? "" : goal.Type + " " + goal.Value).Append('\n');
                if (goal == null || !rewardKnown) continue;
                quest.Goal = goal;
                ok.Add(quest); ids[quest.ResourceId.Id] = quest;
            }
            offerable = ok; byId = ids;
            mainThreadId = Thread.CurrentThread.ManagedThreadId;
            File.WriteAllText(reportPath, report.ToString());
            Debug.Log("OFFLINE QUESTS: " + ok.Count + " daily quests offerable.");
        }

        private static string Text(LocalizedStringKey key)
        {
            string raw = key.RawKey;
            string text = string.IsNullOrEmpty(raw) || LocalizationManager.Instance == null ? null : LocalizationManager.Instance.GetText(raw);
            return (text ?? "").Replace('\t', ' ').Replace('\n', ' ').Trim();
        }

        // ---- goal reconstruction ------------------------------------------------------------
        private static readonly string[] Colors = { "Strength", "Intelligence", "Willpower", "Agility", "Endurance" };

        public static QuestGoal Parse(string text)
        {
            string t = text.Trim().TrimEnd('.');
            List<CardSubtype> colors = new List<CardSubtype>();
            foreach (Match m in Regex.Matches(t, @"<sprite name=icon(\w+)>"))
            { CardSubtype c; if (TrySubtype(m.Groups[1].Value, out c)) colors.Add(c); }
            t = Regex.Replace(t, @"<[^>]+>", "").Trim().TrimEnd(':').Trim();
            string l = t.ToLowerInvariant();
            Match x;
            if ((x = Regex.Match(l, @"^win (\d+) games? with three-attribute decks$")).Success) { QuestGoal g = Goal(QuestGoalType.WinGame, x); g.WithThreeAttributes = true; return g; }
            if ((x = Regex.Match(l, @"^win (\d+) games?(?: with)?:?$")).Success && colors.Count > 0) { QuestGoal g = Goal(QuestGoalType.WinGame, x); g.DeckAttributes.AddRange(colors); return g; }
            if ((x = Regex.Match(l, @"^win (\d+) games?$")).Success) return Goal(QuestGoalType.WinGame, x);
            if ((x = Regex.Match(l, @"^play (\d+) games?$")).Success) return Goal(QuestGoalType.PlayGame, x);
            if ((x = Regex.Match(l, @"^summon (\d+) creatures to the shadow lane$")).Success) return Goal(QuestGoalType.CoverCount, x); // Shadow lane grants Cover (native AddCover counts)
            if ((x = Regex.Match(l, @"^summon (\d+) creatures waxed or waned$")).Success) return Goal(QuestGoalType.WaxWaneTriggerCount, x);
            if ((x = Regex.Match(l, @"^play (\d+) cards as prophecies$")).Success) return Goal(QuestGoalType.ProphecySummonCount, x);
            if ((x = Regex.Match(l, @"^exalt (\d+) cards$")).Success) return Goal(QuestGoalType.ExaltCount, x);
            if ((x = Regex.Match(l, @"^betray (\d+) creatures$")).Success) return Goal(QuestGoalType.BetrayCount, x);
            if ((x = Regex.Match(l, @"^use (\d+) plot abilities$")).Success) return Goal(QuestGoalType.PlotCount, x);
            if ((x = Regex.Match(l, @"^activate expertise (\d+) times$")).Success) return Goal(QuestGoalType.ExpertiseCount, x);
            if ((x = Regex.Match(l, @"^draw (\d+) extra cards$")).Success) return Goal(QuestGoalType.DrawExtraCard, x);
            if (l == "summon a god") { QuestGoal g = new QuestGoal { Type = QuestGoalType.SummonCount, Value = 1 }; g.CardRequirements.Add(Is(CardRole.Self, CardSubtype.God)); return g; }
            if ((x = Regex.Match(l, @"^play (\d+) items with mobilize$")).Success)
            { QuestGoal g = Goal(QuestGoalType.PlayCount, x); g.CardRequirements.Add(Is(CardRole.Self, CardSubtype.Item)); g.CardRequirements.Add(Attr(CardRole.Self, AttributeType.Mobilize, CardConditionals.AttributeValue.ComparisonType.GreaterThanOrEqualTo, 1)); return g; }
            if ((x = Regex.Match(l, @"^play (\d+) actions with empower$")).Success)
            { QuestGoal g = Goal(QuestGoalType.PlayCount, x); g.CardRequirements.Add(Is(CardRole.Self, CardSubtype.Spell)); g.CardRequirements.Add(Attr(CardRole.Self, AttributeType.HasEmpower, CardConditionals.AttributeValue.ComparisonType.GreaterThanOrEqualTo, 1)); return g; }
            if ((x = Regex.Match(l, @"^destroy (\d+) enemy supports$")).Success)
            { QuestGoal g = Goal(QuestGoalType.DestroyCount, x); g.CardRequirements.Add(Is(CardRole.EventTarget, CardSubtype.Support)); g.CardRequirements.Add(Enemy()); return g; }
            if ((x = Regex.Match(l, @"^destroy (\d+) enemy creatures with cover$")).Success)
            { QuestGoal g = Goal(QuestGoalType.DestroyCount, x); g.CardRequirements.Add(Attr(CardRole.EventTarget, AttributeType.Cover, CardConditionals.AttributeValue.ComparisonType.GreaterThanOrEqualTo, 1)); g.CardRequirements.Add(Enemy()); return g; }
            if ((x = Regex.Match(l, @"^summon (\d+) (.+)$")).Success) return Summon(x);
            if ((x = Regex.Match(l, @"^use (\d+) (summon|slay|last gasp|pilfer) abilities$")).Success)
                return Goal(x.Groups[2].Value == "summon" ? QuestGoalType.SummonTriggerCount : x.Groups[2].Value == "slay" ? QuestGoalType.SlayCount
                    : x.Groups[2].Value == "pilfer" ? QuestGoalType.PilferCount : QuestGoalType.LastGaspCount, x);
            if ((x = Regex.Match(l, @"^play (\d+) (actions|shouts|support cards|items)$")).Success)
            {
                QuestGoal g = Goal(QuestGoalType.PlayCount, x);
                string kind = x.Groups[2].Value;
                g.CardRequirements.Add(Is(CardRole.Self, kind == "actions" ? CardSubtype.Spell : kind == "shouts" ? CardSubtype.Shout : kind == "items" ? CardSubtype.Item : CardSubtype.Support));
                return g;
            }
            if ((x = Regex.Match(l, @"^play (\d+) cards that cost (\d+) or more$")).Success)
            { QuestGoal g = Goal(QuestGoalType.PlayCount, x); g.CardRequirements.Add(Attr(CardRole.Self, AttributeType.ManaCost, CardConditionals.AttributeValue.ComparisonType.GreaterThanOrEqualTo, int.Parse(x.Groups[2].Value))); return g; }
            if ((x = Regex.Match(l, @"^play (\d+) (\d+)-cost cards$")).Success)
            { QuestGoal g = Goal(QuestGoalType.PlayCount, x); g.CardRequirements.Add(Attr(CardRole.Self, AttributeType.ManaCost, CardConditionals.AttributeValue.ComparisonType.EqualTo, int.Parse(x.Groups[2].Value))); return g; }
            if ((x = Regex.Match(l, @"^attack your opponent (\d+) times$")).Success)
            { QuestGoal g = Goal(QuestGoalType.AttackCount, x); g.CardRequirements.Add(Is(CardRole.EventTarget, CardSubtype.Avatar)); return g; }
            if ((x = Regex.Match(l, @"^attack and destroy (\d+) creatures(?: with (\w+))?$")).Success)
            {
                QuestGoal g = Goal(QuestGoalType.AttackAndKilledCount, x);
                if (x.Groups[2].Success) { CardSubtype s; if (!TrySubtype(Singular(x.Groups[2].Value), out s)) return null; g.CardRequirements.Add(Is(CardRole.Self, s)); }
                return g;
            }
            if ((x = Regex.Match(l, @"^silence (\d+) creatures$")).Success) return Goal(QuestGoalType.SilenceCount, x);
            if ((x = Regex.Match(l, @"^shackle (\d+) enemy creatures$")).Success) { QuestGoal g = Goal(QuestGoalType.FreezeCount, x); g.CardRequirements.Add(Enemy()); return g; }
            if ((x = Regex.Match(l, @"^heal (\d+) creatures$")).Success) { QuestGoal g = Goal(QuestGoalType.HealCount, x); g.CardRequirements.Add(Is(CardRole.EventTarget, CardSubtype.Creature)); return g; }
            if ((x = Regex.Match(l, @"^gain (\d+) health using drain creatures$")).Success) return Goal(QuestGoalType.HealFromDrainValue, x);
            if ((x = Regex.Match(l, @"^gain (\d+) health$")).Success) { QuestGoal g = Goal(QuestGoalType.HealValue, x); g.CardRequirements.Add(Is(CardRole.EventTarget, CardSubtype.Avatar)); return g; }
            if ((x = Regex.Match(l, @"^equip (\d+) items$")).Success) return Goal(QuestGoalType.EquipCount, x);
            if ((x = Regex.Match(l, @"^boost your max magicka (\d+) times$")).Success) return Goal(QuestGoalType.MaxMagickaBuffCount, x);
            if ((x = Regex.Match(l, @"^reduce the cost of (\d+) cards$")).Success) return Goal(QuestGoalType.ReduceMagickaCostCount, x);
            if ((x = Regex.Match(l, @"^rally (\d+) creatures$")).Success) return Goal(QuestGoalType.RallyCount, x);
            if ((x = Regex.Match(l, @"^prevent damage with ward (\d+) times$")).Success) return Goal(QuestGoalType.WardDamagePreventCount, x);
            if ((x = Regex.Match(l, @"^pilfer (\d+) times$")).Success) return Goal(QuestGoalType.PilferCount, x);
            if ((x = Regex.Match(l, @"^pilfer with khajiit (\d+) times$")).Success) { QuestGoal g = Goal(QuestGoalType.PilferCount, x); g.CardRequirements.Add(Is(CardRole.Self, CardSubtype.Khajiit)); return g; }
            if ((x = Regex.Match(l, @"^unsummon (\d+) creatures$")).Success) return Goal(QuestGoalType.UnsummonCount, x);
            if ((x = Regex.Match(l, @"^move (\d+) creatures$")).Success) return Goal(QuestGoalType.ChangeLaneCount, x);
            if ((x = Regex.Match(l, @"^invade (\d+) times$")).Success) return Goal(QuestGoalType.InvadeCount, x);
            if ((x = Regex.Match(l, @"^give creatures (\d+) random keywords$")).Success) return Goal(QuestGoalType.RandomKeywordCount, x);
            if ((x = Regex.Match(l, @"^give (\d+) creatures cover$")).Success) return Goal(QuestGoalType.CoverCount, x);
            if ((x = Regex.Match(l, @"^consume (\d+) creatures$")).Success) return Goal(QuestGoalType.ConsumeCount, x);
            if ((x = Regex.Match(l, @"^change (\d+) creatures with beast form$")).Success) return Goal(QuestGoalType.BeastFormChangeCount, x);
            if ((x = Regex.Match(l, @"^destroy (\d+) enemy creatures with actions$")).Success)
            { QuestGoal g = Goal(QuestGoalType.DestroyCount, x); g.CardRequirements.Add(Is(CardRole.Self, CardSubtype.Spell)); g.CardRequirements.Add(Enemy()); return g; }
            if ((x = Regex.Match(l, @"^deal (\d+) damage with actions$")).Success)
            { QuestGoal g = Goal(QuestGoalType.DamageValue, x); g.CardRequirements.Add(Is(CardRole.Self, CardSubtype.Spell)); return g; }
            return null;
        }

        private static QuestGoal Summon(Match x)
        {
            QuestGoal g = Goal(QuestGoalType.SummonCount, x);
            string what = x.Groups[2].Value.Trim();
            Match m;
            if (what == "creatures") return g;
            if ((m = Regex.Match(what, @"^creatures that cost (\d+) or (more|less)$")).Success)
            {
                g.CardRequirements.Add(Attr(CardRole.Self, AttributeType.ManaCost, m.Groups[2].Value == "more" ? CardConditionals.AttributeValue.ComparisonType.GreaterThanOrEqualTo
                    : CardConditionals.AttributeValue.ComparisonType.LessThanOrEqualTo, int.Parse(m.Groups[1].Value)));
                return g;
            }
            if ((m = Regex.Match(what, @"^creatures with (\d+) health or more$")).Success)
            { g.CardRequirements.Add(Attr(CardRole.Self, AttributeType.MaxHealth, CardConditionals.AttributeValue.ComparisonType.GreaterThanOrEqualTo, int.Parse(m.Groups[1].Value))); return g; }
            if ((m = Regex.Match(what, @"^creatures with (guard|charge|breakthrough|lethal|ward|drain|regenerate)$")).Success || (m = Regex.Match(what, @"^(guard|charge|breakthrough|lethal|drain|regenerate) creatures$")).Success)
            { g.CardRequirements.Add(Attr(CardRole.Self, Keyword(m.Groups[1].Value), CardConditionals.AttributeValue.ComparisonType.GreaterThanOrEqualTo, 1)); return g; }
            if ((m = Regex.Match(what, @"^(strength|intelligence|willpower|agility|endurance) creatures$")).Success)
            { CardSubtype c; TrySubtype(m.Groups[1].Value, out c); g.CardRequirements.Add(Is(CardRole.Self, c)); g.CardRequirements.Add(Is(CardRole.Self, CardSubtype.Creature)); return g; }
            if (what.Contains(" ")) return null; // lanes, waxed/waned, "while ..." are not reconstructed yet
            CardSubtype tribe;
            if (!TrySubtype(Singular(what), out tribe)) return null;
            g.CardRequirements.Add(Is(CardRole.Self, tribe));
            return g;
        }

        private static AttributeType Keyword(string word)
        {
            switch (word)
            {
                case "guard": return AttributeType.Taunt;
                case "lethal": return AttributeType.Deathtouch;
                default: return (AttributeType)Enum.Parse(typeof(AttributeType), char.ToUpperInvariant(word[0]) + word.Substring(1));
            }
        }

        private static string Singular(string word)
        {
            if (word == "dwemer" || word == "daedra" || word == "undead" || word == "khajiit") return word;
            if (word.EndsWith("s")) return word.Substring(0, word.Length - 1);
            return word;
        }

        private static bool TrySubtype(string name, out CardSubtype subtype)
        {
            subtype = CardSubtype.None;
            foreach (string n in Enum.GetNames(typeof(CardSubtype)))
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) { subtype = (CardSubtype)Enum.Parse(typeof(CardSubtype), n); return true; }
            return false;
        }

        private static QuestGoal Goal(QuestGoalType type, Match x)
        { return new QuestGoal { Type = type, Value = int.Parse(x.Groups[1].Value) }; }

        private static ICardRequirement Is(CardRole role, CardSubtype subtype)
        {
            CardRequirements.SubtypeRequirement r = new CardRequirements.SubtypeRequirement();
            r.LhsCard = role; r.Conditional = new CardConditionals.Subtype { Check = CardConditionals.Subtype.Requirement.Is, SubtypeName = subtype };
            return r;
        }

        private static ICardRequirement Attr(CardRole role, AttributeType attribute, CardConditionals.AttributeValue.ComparisonType compare, int value)
        {
            CardRequirements.AttributeValue r = new CardRequirements.AttributeValue();
            r.LhsCard = role; r.Conditional = new CardConditionals.AttributeValue { AttributeName = attribute, Is = compare, Value = new ConditionalValueData(value) };
            return r;
        }

        private static ICardRequirement Enemy()
        {
            CardRequirements.RelationshipRequirement r = new CardRequirements.RelationshipRequirement();
            r.LhsCard = CardRole.EventTarget; r.Conditional = new CardConditionals.Relationship { OtherCard = CardRole.Self, Are = CardConditionals.Relationship.RelationshipType.Enemies };
            return r;
        }

        // ---- rewards ---------------------------------------------------------------------------
        public static string RewardOf(string bundle)
        {
            Match m;
            if (bundle == null) return null;
            if ((m = Regex.Match(bundle, @"^DQ_(\d+)_Gold$")).Success) return "gold:" + m.Groups[1].Value;
            if ((m = Regex.Match(bundle, @"^cardpack_(\w+?)_quest_reward$", RegexOptions.IgnoreCase)).Success) return "pack:" + m.Groups[1].Value.ToLowerInvariant();
            return null;
        }

        // ---- service -----------------------------------------------------------------------------
        public static void Register(OfflineLocalServices services, OfflinePlayerState state)
        {
            services.Register("quests/fetch", delegate { return FetchJson(state); });
            services.Register("quests/select", delegate(string m, string p, string body) { return SelectJson(state, body); });
            services.Register("quests/setSeen", delegate {
                // Completed quests stay listed until seen, so the client's quest window shows their completion.
                state.Mutate(delegate(OfflinePlayerStateData d) {
                    foreach (Quests.QuestDescription q in d.quests) q.numAchievedSeen = q.numAchieved;
                    d.quests.RemoveAll(delegate(Quests.QuestDescription q) { return q.numRequired > 0 && q.numAchieved >= q.numRequired; }); });
                return JsonUtility.ToJson(new HTTPUtils.BaseResult { resultCode = ResultCode.Ok }); });
            services.Register("quests/skip", delegate(string m, string p, string body) {
                if (EverlastingHost.QuestBoard != null) return SkipJson(state, body);
                Quests.SkipRequest request = JsonUtility.FromJson<Quests.SkipRequest>(body);
                bool ok = false;
                if (request != null) state.Mutate(delegate(OfflinePlayerStateData d) {
                    string today = DateTime.UtcNow.ToString("yyyy-MM-dd");
                    if (d.questSkipDay == today) return;
                    int index = d.quests.FindIndex(delegate(Quests.QuestDescription q) { return q.typeNameHash == request.questTypeHash; });
                    if (index < 0) return;
                    Quests.QuestDescription replacement = NewQuest(d);
                    if (replacement == null) return;
                    d.quests[index] = replacement; d.questSkipDay = today; ok = true; });
                return JsonUtility.ToJson(new HTTPUtils.BaseResult { resultCode = ok ? ResultCode.Ok : ResultCode.ClientHttpErrorBadRequest }); });
        }

        // One new daily quest per UTC day while fewer than MaxActive are active.
        private static void Rotate(OfflinePlayerStateData d)
        {
            string today = DateTime.UtcNow.ToString("yyyy-MM-dd");
            // A quest saved by name only (hand-made fixtures) gets its installed id.
            foreach (Quests.QuestDescription q in d.quests)
                if (q.typeNameHash == 0)
                {
                    Quest named = offerable.Find(delegate(Quest x) { return x.ResourceId.UniqueName == q.typeName; });
                    if (named != null) q.typeNameHash = named.ResourceId.Id;
                }
            if (d.questDay == today || d.quests.Count >= MaxActive || offerable.Count == 0) return;
            Quests.QuestDescription quest = NewQuest(d);
            if (quest != null) d.quests.Add(quest);
            d.questDay = today;
        }

        // listed: also leave out these quests (RerollAll: the ones listed when it started).
        private static Quests.QuestDescription NewQuest(OfflinePlayerStateData d, List<Quests.QuestDescription> listed = null)
        {
            List<Quest> pool = offerable.FindAll(delegate(Quest q) {
                Predicate<Quests.QuestDescription> same = delegate(Quests.QuestDescription a) { return a.typeNameHash == q.ResourceId.Id; };
                return !d.quests.Exists(same) && (listed == null || !listed.Exists(same)); });
            if (pool.Count == 0) return null;
            Quest quest = pool[random.Next(pool.Count)];
            string reward = RewardOf(quest.RewardBundle);
            Quests.QuestDescription desc = new Quests.QuestDescription();
            desc.typeName = quest.ResourceId.UniqueName; desc.typeNameHash = quest.ResourceId.Id; desc.questType = "Daily";
            desc.mechanicType = quest.Goal.Type.ToString(); desc.numRequired = quest.Goal.Value; desc.isSkippable = true;
            if (reward.StartsWith("gold:")) desc.numGold = int.Parse(reward.Substring(5));
            else { desc.numCardPacks = 1; desc.cardPackType = "cardpack_" + reward.Substring(5); }
            return desc;
        }

        // Match start (main thread): the human's active quests as native ActiveQuests.
        public static void AddActiveQuests(Simulation sim, OfflinePlayerStateData d)
        {
            PlayerState human = sim.Players.Find(delegate(PlayerState p) { return p.PlayerType == (int)PlayerType.Normal; });
            if (human == null) return;
            foreach (Quests.QuestDescription q in d.quests)
            {
                Quest quest = Lookup(q.typeNameHash);
                if (quest != null) sim.ActiveQuests.Add(new ActiveQuest { Owner = human.NetId, Quest = quest });
            }
            OfflineTitles.AddActiveQuests(sim, d, human);
        }

        // Match end: add native progress; completed quests grant their reward (Quest source).
        public static void RecordProgress(Simulation sim, OfflinePlayerStateData d)
        {
            foreach (ActiveQuest active in sim.ActiveQuests)
            {
                if (active.Quest.QuestType == QuestType.Title) continue; // title trackers (OfflineTitles)
                Quests.QuestDescription q = d.quests.Find(delegate(Quests.QuestDescription x) { return x.typeNameHash == active.Quest.ResourceId.Id; });
                // Rewarded exactly once per quest instance: a completed quest stays listed until setSeen, so one that was
                // already complete before this match is skipped (a day-keyed marker double-granted or never granted).
                if (q == null || q.numAchieved >= q.numRequired) continue;
                q.numAchieved = Math.Min(q.numRequired, q.numAchieved + active.GetValueAddedDuringMatch());
                if (q.numAchieved < q.numRequired) continue;
                GrantReward(d, q, active.Quest.QuestGiverType);
            }
            OfflineTitles.RecordProgress(sim, d);
        }

        // A completed daily quest's reward (Quest source, claimed on the next reward screen), times the F10 multiplier.
        private static void GrantReward(OfflinePlayerStateData d, Quests.QuestDescription q, QuestGiverType giver)
        {
            if (IsExtension(q.typeNameHash)) { GrantExtensionReward(d, q, giver); return; }
            int times = d.RewardMultiplier();
            Rewards.RewardDescription reward = new Rewards.RewardDescription();
            reward.rewardId = ++d.nextRewardId; reward.source = Rewards.RewardSource.Quest;
            reward.rewardPasses = new List<Rewards.RewardPassDescription>();
            if (q.numGold > 0)
                reward.rewardPasses.Add(new Rewards.RewardPassDescription { rewardPassIndex = 0, bundleKey = "arena_gold_" + (q.numGold * times), bundleCount = 1,
                    gold = q.numGold * times, rarity = Rewards.RewardRarity.Common, rewardContainerType = Rewards.RewardContainer.None });
            else
                for (int i = 0; i < times; i++)
                    reward.rewardPasses.Add(new Rewards.RewardPassDescription { rewardPassIndex = i, bundleKey = "quest_pack_" + OfflinePackService.RewardBundle(q.cardPackType),
                        bundleCount = 1, rarity = Rewards.RewardRarity.Common, rewardContainerType = Rewards.RewardContainer.None });
            d.rewards.Add(reward);
            d.completedQuests.Add(q.typeName + "@" + d.questDay);
            OfflineTitles.DailyCompleted(d, giver);
        }

        // ---- everlasting.quests@1 (EverlastingHost.EnsureQuest / QuestBoard; such as lore dailies) ----------------
        public const string ExtensionBundlePrefix = "quest_ext_";
        public static readonly string[] RequirementKeys = { "cardType", "attribute", "race", "subtype", "keyword", "minCost", "maxCost" };
        private static readonly Dictionary<int, Quest> extension = new Dictionary<int, Quest>();
        private static int mainThreadId = -1;
        // The goal types the native counting really reports (exports/native-quest-goals.tsv; PlayGame from Simulation.EndGame).
        private static readonly QuestGoalType[] Counted = {
            QuestGoalType.AttackAndKilledCount, QuestGoalType.AttackCount, QuestGoalType.BeastFormChangeCount, QuestGoalType.BetrayCount,
            QuestGoalType.ChangeLaneCount, QuestGoalType.ConsumeCount, QuestGoalType.CoverCount, QuestGoalType.DamageValue, QuestGoalType.DestroyCount,
            QuestGoalType.DrawExtraCard, QuestGoalType.EquipCount, QuestGoalType.ExaltCount, QuestGoalType.ExpertiseCount, QuestGoalType.FreezeCount,
            QuestGoalType.HealCount, QuestGoalType.HealFromDrainValue, QuestGoalType.HealValue, QuestGoalType.InvadeCount, QuestGoalType.LastGaspCount,
            QuestGoalType.MaxMagickaBuffCount, QuestGoalType.PilferCount, QuestGoalType.PlayCount, QuestGoalType.PlotCount, QuestGoalType.ProphecySummonCount,
            QuestGoalType.RallyCount, QuestGoalType.RandomKeywordCount, QuestGoalType.ReduceMagickaCostCount, QuestGoalType.SilenceCount, QuestGoalType.SlayCount,
            QuestGoalType.SummonCount, QuestGoalType.SummonTriggerCount, QuestGoalType.UnsummonCount, QuestGoalType.WardDamagePreventCount,
            QuestGoalType.WaxWaneTriggerCount, QuestGoalType.WinGame, QuestGoalType.PlayGame };
        // Goal types whose card requirements describe the affected card (the event target), as the native dailies do
        // ("destroy 3 enemy supports"); for the others they describe the acting card ("summon 4 Nord creatures").
        private static readonly QuestGoalType[] TargetSubject = {
            QuestGoalType.DestroyCount, QuestGoalType.HealCount, QuestGoalType.FreezeCount, QuestGoalType.SilenceCount, QuestGoalType.UnsummonCount,
            QuestGoalType.ChangeLaneCount, QuestGoalType.CoverCount, QuestGoalType.RandomKeywordCount, QuestGoalType.WardDamagePreventCount };

        public static string[] CountedGoals() { return Array.ConvertAll(Counted, delegate(QuestGoalType t) { return t.ToString(); }); }
        public static bool IsExtension(int hash) { lock (extension) return extension.ContainsKey(hash); }
        // Tests: drop the extension quests they made (configuration and lookup).
        // Only the ones a test made (by hash), so an installed extension's own quests stay registered.
        internal static void ForgetExtensionQuests(Predicate<int> made)
        {
            lock (extension)
            {
                GameConfiguration config = GameManager.Instance == null ? null : GameManager.Instance.Config;
                if (config != null) config.Quests.RemoveAll(delegate(Quest q) { return q != null && extension.ContainsKey(q.ResourceId.Id) && made(q.ResourceId.Id); });
                foreach (int hash in new List<int>(extension.Keys)) if (made(hash)) extension.Remove(hash);
            }
        }
        private static Quest Lookup(int hash)
        {
            Quest q;
            if (byId.TryGetValue(hash, out q)) return q;
            lock (extension) return extension.TryGetValue(hash, out q) ? q : null;
        }

        public static List<EverlastingHost.NativeQuestInfo> NativeDailies()
        {
            List<EverlastingHost.NativeQuestInfo> list = new List<EverlastingHost.NativeQuestInfo>();
            foreach (Quest q in offerable)
                list.Add(new EverlastingHost.NativeQuestInfo { TypeHash = q.ResourceId.Id, TypeName = q.ResourceId.UniqueName, Giver = q.QuestGiverType.ToString(),
                    GoalType = q.Goal.Type.ToString(), GoalValue = q.Goal.Value, Reward = RewardOf(q.RewardBundle) });
            return list;
        }

        public static string Ensure(EverlastingHost.QuestDef def)
        {
            if (def == null || def.TypeHash == 0 || string.IsNullOrEmpty(def.TypeName)) return "a quest needs TypeHash and TypeName";
            lock (extension)
            {
                Quest have;
                if (extension.TryGetValue(def.TypeHash, out have))
                    return have.ResourceId.UniqueName == def.TypeName ? null : "TypeHash " + def.TypeHash + " is already " + have.ResourceId.UniqueName;
            }
            if (byId.ContainsKey(def.TypeHash)) return "TypeHash " + def.TypeHash + " is an installed quest";
            QuestGoal goal;
            string why = BuildGoal(def, out goal);
            if (why != null) return why;
            QuestGiverType giver = QuestGiverType.Neutral;
            try { if (!string.IsNullOrEmpty(def.Giver)) giver = (QuestGiverType)Enum.Parse(typeof(QuestGiverType), def.Giver, true); }
            catch (ArgumentException) { return "unknown giver " + def.Giver; }
            string key = "everlasting.quest." + def.TypeName;
            Quest quest = new Quest { Production = true, QuestType = QuestType.Daily, QuestGiverType = giver, QuestRank = Math.Max(1, def.Rank),
                RewardBundle = "everlasting.quests", Goal = goal };
            quest.ResourceId = new UniqueResourceId { Id = def.TypeHash, UniqueName = def.TypeName, CompletionType = ResourceCompletionType.Complete };
            quest.Ui.TitleText = new LocalizedStringKey { RawKey = key + ".title" };
            quest.Ui.GameText = new LocalizedStringKey { RawKey = key + ".gametext" };
            quest.Ui.Description = new LocalizedStringKey { RawKey = key + ".desc" };
            quest.Ui.PostCompletion = new LocalizedStringKey { RawKey = key + ".done" };   // a finished quest's text (QuestEntry shows it)
            string title = def.Title ?? def.TypeName, text = def.GameText ?? "", desc = def.Description ?? "", done = def.PostCompletion ?? desc;
            // The client reads the configuration and the texts on the main thread: change them there.
            RunOnMain(delegate {
                OfflineMods.SetText(key + ".title", title); OfflineMods.SetText(key + ".gametext", text); OfflineMods.SetText(key + ".desc", desc); OfflineMods.SetText(key + ".done", done);
                GameConfiguration config = GameManager.Instance == null ? null : GameManager.Instance.Config;
                if (config != null && !config.Quests.Exists(delegate(Quest q) { return q != null && q.ResourceId.Id == def.TypeHash; })) config.Quests.Add(quest);
            });
            lock (extension) extension[def.TypeHash] = quest;
            return null;
        }

        private static void RunOnMain(Action action)
        {
            if (mainThreadId < 0 || Thread.CurrentThread.ManagedThreadId == mainThreadId) { action(); return; }
            ManualResetEvent done = new ManualResetEvent(false);
            OfflineGoldStore.OnMainThread(delegate { try { action(); } finally { done.Set(); } });
            if (!done.WaitOne(5000)) Debug.LogWarning("OFFLINE QUESTS: the main thread did not register an extension quest within 5 s.");
        }

        private static string BuildGoal(EverlastingHost.QuestDef def, out QuestGoal goal)
        {
            goal = null;
            string typeName = def.GoalType; int value = def.GoalValue;
            Dictionary<string, fsData> o = null;
            if (!string.IsNullOrEmpty(def.GoalJson))
            {
                fsData g;
                try { g = fsJsonParser.Parse(def.GoalJson); } catch (Exception e) { return "goal JSON: " + e.Message; }
                if (g == null || !g.IsDictionary) return "goal JSON is not an object";
                o = g.AsDictionary;
                if (o.ContainsKey("type") && o["type"].IsString) typeName = o["type"].AsString;
                if (o.ContainsKey("value") && o["value"].IsInt64) value = (int)o["value"].AsInt64;
            }
            QuestGoalType type;
            try { type = (QuestGoalType)Enum.Parse(typeof(QuestGoalType), typeName ?? "", false); }
            catch (ArgumentException) { return "goal " + typeName + " is not a goal type"; }
            if (Array.IndexOf(Counted, type) < 0) return "goal " + typeName + " is not counted by the engine";
            if (value < 1) return "goal value must be 1 or more";
            goal = new QuestGoal { Type = type, Value = value };
            if (o == null) return null;
            CardRole role = Array.IndexOf(TargetSubject, type) >= 0 ? CardRole.EventTarget : CardRole.Self;
            foreach (KeyValuePair<string, fsData> kv in o)
            {
                switch (kv.Key)
                {
                    case "type": case "value": break;
                    case "withThreeAttributes": goal.WithThreeAttributes = kv.Value.IsBool && kv.Value.AsBool; break;
                    case "deckAttributes":
                        if (!kv.Value.IsList) return "deckAttributes is not a list";
                        foreach (fsData a in kv.Value.AsList)
                        {
                            CardSubtype c;
                            if (!a.IsString || !TrySubtype(a.AsString, out c)) return "deck attribute " + a + " unknown";
                            goal.DeckAttributes.Add(c);
                        }
                        break;
                    case "cardRequirements":
                        if (!kv.Value.IsList) return "cardRequirements is not a list";
                        foreach (fsData r in kv.Value.AsList)
                        {
                            if (!r.IsDictionary) return "a card requirement is not an object";
                            foreach (KeyValuePair<string, fsData> q in r.AsDictionary)
                            {
                                string why = Requirement(goal, role, q.Key, q.Value);
                                if (why != null) { goal = null; return why; }
                            }
                        }
                        break;
                    default: goal = null; return "goal key " + kv.Key + " is not supported";
                }
            }
            return null;
        }

        // One live-content card requirement key (all keys and all requirement objects must hold).
        private static string Requirement(QuestGoal goal, CardRole role, string key, fsData v)
        {
            CardSubtype s;
            switch (key)
            {
                case "cardType":
                    string t = v.IsString ? v.AsString : "";
                    s = t == "Creature" ? CardSubtype.Creature : t == "Action" ? CardSubtype.Spell : t == "Item" ? CardSubtype.Item : t == "Support" ? CardSubtype.Support : CardSubtype.None;
                    if (s == CardSubtype.None) return "card type " + t + " unknown";
                    goal.CardRequirements.Add(Is(role, s)); return null;
                case "attribute": case "race": case "subtype":
                    // the client's subtype names use underscores (Dark_Elf, Wood_Elf, High_Elf)
                    if (!v.IsString || (!TrySubtype(v.AsString.Replace(' ', '_').Replace('-', '_'), out s) && !TrySubtype(v.AsString.Replace(" ", "").Replace("-", ""), out s)))
                        return key + " " + v + " unknown";
                    goal.CardRequirements.Add(Is(role, s)); return null;
                case "keyword":
                    AttributeType a;
                    try { a = Keyword(v.AsString.ToLowerInvariant()); } catch (Exception) { return "keyword " + v + " unknown"; }
                    goal.CardRequirements.Add(Attr(role, a, CardConditionals.AttributeValue.ComparisonType.GreaterThanOrEqualTo, 1)); return null;
                case "minCost": case "maxCost":
                    if (!v.IsInt64) return key + " is not a number";
                    goal.CardRequirements.Add(Attr(role, AttributeType.ManaCost, key == "minCost" ? CardConditionals.AttributeValue.ComparisonType.GreaterThanOrEqualTo
                        : CardConditionals.AttributeValue.ComparisonType.LessThanOrEqualTo, (int)v.AsInt64));
                    return null;
                default: return "requirement " + key + " is not supported";
            }
        }

        // ---- the quest window's calls ----------------------------------------------------------------------------
        public static string FetchJson(OfflinePlayerState state)
        {
            List<Quests.QuestChoiceStruct> choice = new List<Quests.QuestChoiceStruct>();
            EverlastingHost.QuestBoardProvider board = EverlastingHost.QuestBoard;
            if (board == null || board.Fetch == null) state.Mutate(Rotate);
            else
            {
                List<EverlastingHost.QuestOffer> offers = null;
                try { offers = board.Fetch(); } catch (Exception e) { Debug.LogError("OFFLINE QUESTS: quest board " + board.ExtensionId + " Fetch failed: " + e); }
                List<EverlastingHost.QuestOffer> usable = new List<EverlastingHost.QuestOffer>();
                if (offers != null) foreach (EverlastingHost.QuestOffer offer in offers) if (Prepare(offer)) usable.Add(offer);
                state.Mutate(delegate(OfflinePlayerStateData d) { SyncHeld(d, usable); });
                foreach (EverlastingHost.QuestOffer offer in usable)
                    if (!offer.Held && !choice.Exists(delegate(Quests.QuestChoiceStruct c) { return c.questTypeHash == offer.TypeHash; }))
                        choice.Add(new Quests.QuestChoiceStruct { questType = "Daily", questTypeHash = offer.TypeHash, numGold = offer.Gold, numGems = offer.Gems,
                            numCardPacks = offer.Packs, cardPackType = offer.PackType });
            }
            Quests.QuestFetchResponse response = new Quests.QuestFetchResponse();
            response.resultCode = ResultCode.Ok; response.quests = state.Snapshot().quests; response.choice = choice;
            return JsonUtility.ToJson(response);
        }

        public static string SelectJson(OfflinePlayerState state, string body)
        {
            EverlastingHost.QuestBoardProvider board = EverlastingHost.QuestBoard;
            Quests.SelectRequest request = string.IsNullOrEmpty(body) ? null : JsonUtility.FromJson<Quests.SelectRequest>(body);
            bool ok = false;
            if (board != null && board.Select != null && request != null)
            {
                try { ok = board.Select(request.questTypeHash); } catch (Exception e) { Debug.LogError("OFFLINE QUESTS: quest board Select failed: " + e); }
                if (ok) FetchJson(state);   // the taken quest joins the held list now
            }
            return JsonUtility.ToJson(new HTTPUtils.BaseResult { resultCode = ok ? ResultCode.Ok : ResultCode.ClientHttpErrorBadRequest });
        }

        public static string SkipJson(OfflinePlayerState state, string body)
        {
            EverlastingHost.QuestBoardProvider board = EverlastingHost.QuestBoard;
            Quests.SkipRequest request = string.IsNullOrEmpty(body) ? null : JsonUtility.FromJson<Quests.SkipRequest>(body);
            bool ok = false;
            if (board != null && board.Skip != null && request != null)
            {
                EverlastingHost.QuestOffer replacement = null;
                try { replacement = board.Skip(request.questTypeHash); } catch (Exception e) { Debug.LogError("OFFLINE QUESTS: quest board Skip failed: " + e); }
                if (replacement != null && Prepare(replacement))
                    state.Mutate(delegate(OfflinePlayerStateData d) {
                        int i = d.quests.FindIndex(delegate(Quests.QuestDescription q) { return q.typeNameHash == request.questTypeHash; });
                        if (i < 0) return;
                        d.quests[i] = Describe(replacement); ok = true; });
            }
            return JsonUtility.ToJson(new HTTPUtils.BaseResult { resultCode = ok ? ResultCode.Ok : ResultCode.ClientHttpErrorBadRequest });
        }

        // An extension offer gets its quest resource; a native one must be an offerable native daily.
        private static bool Prepare(EverlastingHost.QuestOffer offer)
        {
            if (offer == null) return false;
            if (offer.Quest != null)
            {
                string why = Ensure(offer.Quest);
                if (why != null) { Debug.LogWarning("OFFLINE QUESTS: extension quest " + offer.Quest.TypeName + " left out: " + why); return false; }
                offer.TypeHash = offer.Quest.TypeHash;
                return true;
            }
            if (byId.ContainsKey(offer.TypeHash)) return true;
            Debug.LogWarning("OFFLINE QUESTS: quest board offered " + offer.TypeHash + ", which is no extension quest and no offerable native daily");
            return false;
        }

        private static Quests.QuestDescription Describe(EverlastingHost.QuestOffer offer)
        {
            Quest quest = Lookup(offer.TypeHash);
            Quests.QuestDescription desc = new Quests.QuestDescription();
            desc.typeName = quest.ResourceId.UniqueName; desc.typeNameHash = offer.TypeHash; desc.questType = "Daily";
            desc.mechanicType = quest.Goal.Type.ToString(); desc.numRequired = quest.Goal.Value; desc.isSkippable = true;
            if (offer.Quest == null && offer.Gold == 0 && offer.Gems == 0 && offer.Packs == 0)
            {   // a native daily with no reward given: its own
                string reward = RewardOf(quest.RewardBundle) ?? "";
                if (reward.StartsWith("gold:")) desc.numGold = int.Parse(reward.Substring(5));
                else if (reward.StartsWith("pack:")) { desc.numCardPacks = 1; desc.cardPackType = "cardpack_" + reward.Substring(5); }
            }
            else { desc.numGold = offer.Gold; desc.numGems = offer.Gems; desc.numCardPacks = offer.Packs; desc.cardPackType = offer.PackType; }
            return desc;
        }

        // The board owns the held list: its held quests are listed (progress kept), extension quests it no longer holds leave,
        // finished ones stay until seen, and native quests from before the board stay until finished.
        private static void SyncHeld(OfflinePlayerStateData d, List<EverlastingHost.QuestOffer> offers)
        {
            List<int> held = new List<int>();
            foreach (EverlastingHost.QuestOffer o in offers) if (o.Held) held.Add(o.TypeHash);
            d.quests.RemoveAll(delegate(Quests.QuestDescription q) {
                bool finished = q.numRequired > 0 && q.numAchieved >= q.numRequired;
                return !finished && !held.Contains(q.typeNameHash) && IsExtension(q.typeNameHash); });
            foreach (EverlastingHost.QuestOffer o in offers)
                if (o.Held && !d.quests.Exists(delegate(Quests.QuestDescription q) { return q.typeNameHash == o.TypeHash; })) d.quests.Add(Describe(o));
        }

        // A finished extension quest pays what its board returns, through the Quest reward window (times the F10 multiplier).
        private static void GrantExtensionReward(OfflinePlayerStateData d, Quests.QuestDescription q, QuestGiverType giver)
        {
            EverlastingHost.QuestBoardProvider board = EverlastingHost.QuestBoard;
            string[] entries = null;
            if (board != null && board.Completed != null)
                try { entries = board.Completed(q.typeNameHash); } catch (Exception e) { Debug.LogError("OFFLINE QUESTS: quest board Completed failed: " + e); }
            if (entries != null && entries.Length > 0)
            {
                List<string> all = new List<string>();
                for (int i = 0, times = d.RewardMultiplier(); i < times; i++) all.AddRange(entries);
                string key = ExtensionBundlePrefix + q.typeNameHash + "_" + (d.nextRewardId + 1);
                d.questBundles.Add(key + "\t" + string.Join("|", all.ToArray()));
                EverlastingHost.QueueReward(d, key, Rewards.RewardSource.Quest);
            }
            else Debug.LogWarning("OFFLINE QUESTS: extension quest " + q.typeName + " finished with no reward from its board");
            d.completedQuests.Add(q.typeName + "@" + DateTime.UtcNow.ToString("yyyy-MM-dd"));
            OfflineTitles.DailyCompleted(d, giver);
        }

        // The stored entries of an extension quest reward (removed: a reward is claimed once).
        public static string[] TakeBundle(OfflinePlayerStateData d, string key)
        {
            int i = d.questBundles.FindIndex(delegate(string b) { return b.StartsWith(key + "\t", StringComparison.Ordinal); });
            if (i < 0) return null;
            string entries = d.questBundles[i].Substring(key.Length + 1);
            d.questBundles.RemoveAt(i);
            return entries.Length == 0 ? new string[0] : entries.Split('|');
        }

        // ---- F10 cheats (offline only) ----
        // Finish every unfinished daily quest now; each gives its reward. Returns how many.
        public static int CompleteAll(OfflinePlayerStateData d)
        {
            int done = 0;
            foreach (Quests.QuestDescription q in d.quests)
            {
                if (q.numRequired <= 0 || q.numAchieved >= q.numRequired) continue;
                q.numAchieved = q.numRequired;
                Quest quest = Lookup(q.typeNameHash);
                GrantReward(d, q, quest != null ? quest.QuestGiverType : default(QuestGiverType));
                done++;
            }
            return done;
        }

        // Replace every unfinished daily quest with one that was not listed before. A quest stays when no other is left. Returns how many.
        public static int RerollAll(OfflinePlayerStateData d)
        {
            int changed = 0;
            List<Quests.QuestDescription> before = new List<Quests.QuestDescription>(d.quests); // a quest removed from one slot must not return in another
            for (int i = 0; i < d.quests.Count; i++)
            {
                if (d.quests[i].numRequired > 0 && d.quests[i].numAchieved >= d.quests[i].numRequired) continue;
                Quests.QuestDescription replacement = NewQuest(d, before);
                if (replacement == null) continue;
                d.quests[i] = replacement; changed++;
            }
            return changed;
        }

        // A new daily quest now, if a slot is free (the quest window holds MaxActive). Returns false when full.
        public static bool AddOne(OfflinePlayerStateData d)
        {
            if (d.quests.Count >= MaxActive || offerable.Count == 0) return false;
            Quests.QuestDescription quest = NewQuest(d);
            if (quest == null) return false;
            d.quests.Add(quest); return true;
        }
    }
}
