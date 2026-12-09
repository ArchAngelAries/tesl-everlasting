using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPTESL;

namespace OfflineEngine
{
    // ENG-26, ENG-27: which card an item's Summon gets as Self (OfflineItemTriggers.AfterEquipPlay), for the 17 released items with an
    // "equipped with Self" check. The 14 that need it get the item (Stolen Pants since ENG-60: its Last Gasp now acts as the item, so its
    // Summon no longer has to keep the wielder). Stendarr's Hammer keeps the wielder, as before; Sword of the Inferno gets the item since ENG-43 (SwordOfTheInfernoTests). Mentor's Ring keeps its own fix. Only the choice is recorded: the Summon's effects don't run here (ThroneAlignedTests and
    // BoneBowTests play two of them for real).
    public static class ItemSummonSafeRuleTests
    {
        private const int Mudcrab = 620729069;
        private static ServerCard heard;
        private static int calls;

        private static readonly object[][] Items = {
            new object[] { 1120164086, "Assassin's Bow", true }, new object[] { 266932556, "Bone Bow", true },
            new object[] { 566291003, "Dragon Priest Mask", true }, new object[] { 904674213, "Ebonthread Cloak", true },
            new object[] { -2080011094, "Embassy Disguise", true }, new object[] { 1563575948, "Enchanted Ring", true },
            new object[] { -30508510, "Gavel of the Ordinator", true }, new object[] { 1377641776, "Horse Armor", true },
            new object[] { -1787424156, "Ring of Imaginary Might", true }, new object[] { -342045322, "Sixth House Amulet", true },
            new object[] { 1619453542, "Throne Aligned", true }, new object[] { -1007280623, "Treasure Map", true },
            new object[] { 1192359657, "Treasure Map", true },
            new object[] { -1588632902, "Stendarr's Hammer", false }, new object[] { 1678386054, "Sword of the Inferno", true },
            new object[] { 125253507, "Stolen Pants", true },
            new object[] { -325303670, "Mentor's Ring", true }
        };

        public static void Run(GameConfiguration config, Action<string, Action> test)
        {
            foreach (object[] row in Items)
            {
                int id = (int)row[0]; string name = (string)row[1]; bool item = (bool)row[2];
                string slug = name.ToLowerInvariant().Replace("'", "").Replace(' ', '-') + (name == "Treasure Map" ? "-" + id : "");
                test("item-summon-safe-rule-" + slug + (item ? "-uses-the-item" : "-keeps-the-wielder"), delegate { Check(config, id, name, item); });
            }
        }

        private static void Check(GameConfiguration config, int id, string name, bool wantItem)
        {
            Card card = config.FindCardById(id);
            Require(card != null && card.Name == name && card.HasSubtype(CardSubtype.Item), "Setup: card " + id + " isn't the item " + name + ".");
            Harmony probe = new Harmony("local.tesl.offline.tests.itemsummonself");
            MethodInfo run = AccessTools.Method(typeof(ServerEffectUtilities), "TriggerDirectEffectEventFromCard");
            probe.Patch(run, new HarmonyMethod(typeof(ItemSummonSafeRuleTests).GetMethod("RecordPrefix", BindingFlags.Static | BindingFlags.Public)), null, null, null, null);
            try
            {
                using (OriginalTargetedSummonTests.LifecycleFixture f = new OriginalTargetedSummonTests.LifecycleFixture(config, Mudcrab))
                {
                    int me = f.Sim._turnStateStack.Peek().ActivePlayerIndex;
                    ServerCard wielder = f.CreateIn(Mudcrab, me, GameZoneName.CreatureBoard, 0);
                    ServerCard equipped = f.Create(id, me, GameZoneName.Hand);
                    Require(equipped.TriggeredEffects.Count > 0, "Setup: " + name + " has no triggered effects.");
                    heard = null; calls = 0;
                    f.Event(delegate { OfflineItemTriggers.AfterEquipPlay(DecisionRestoration.State(f.Sim, f.Sim._turnStateStack.Peek()), equipped, wielder, f.Sim.Players); });
                    Require(calls == 1 && heard != null, "Setup: the Summon was run " + calls + " times.");
                    string got = heard == equipped ? "the item" : heard == wielder ? "the wielder" : "another card";
                    Require(heard == (wantItem ? equipped : wielder), name + "'s Summon gets " + got + " as Self; it needs " + (wantItem ? "the item" : "the wielder") + ".");
                }
            }
            finally
            {
                heard = null; calls = 0;
                probe.Unpatch(run, HarmonyPatchType.Prefix, probe.Id);
            }
        }

        // Records the Summon's Self (the event's inciter) and skips the item's effects.
        public static bool RecordPrefix(ServerEffectUtilities.TriggerEvent triggerEvent, ref bool __result)
        {
            calls++;
            heard = triggerEvent.Inciter;
            __result = false;
            return false;
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
