using HarmonyLib;
using SPTESL;

namespace OfflineEngine
{
    // A creature or support's Summon ability triggers when it enters through an effect, not only when played from hand. Tokens, random
    // summons, Mobilize Recruits and creatures summoned from a deck or discard pile all count. The shipped client fires Summon
    // only from the (stubbed) play sequence and game-start summons; the server-side dispatch for effect summons is absent.
    // Every native effect summon (CreateToken, ReturnToBoard, ReturnToBoardNewOwner) reports through
    // ServerEffectUtilities.TriggerWhenCardEntersBoard, so a postfix there restores the rule. The play sequence fires Summon
    // itself; the card currently being played is excluded so its Summon runs exactly once. Lane moves do not use this path.
    public static class OfflineSummonRestoration
    {
        [System.ThreadStatic] private static ServerCard playing;
        // The pre-placed cards whose Summons the native game-start pass is firing (ENG-35); null outside that pass.
        [System.ThreadStatic] private static System.Collections.Generic.List<ServerCard> starting;

        public static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(ServerEffectUtilities), "TriggerWhenCardEntersBoard"), null,
                new HarmonyMethod(typeof(OfflineSummonRestoration).GetMethod("EntersBoardPostfix")), null, null, null);
            harmony.Patch(AccessTools.Method(typeof(Simulation), "ProcessGameStartSummons"), new HarmonyMethod(typeof(OfflineSummonRestoration).GetMethod("GameStartPrefix")),
                null, null, new HarmonyMethod(typeof(OfflineSummonRestoration).GetMethod("GameStartFinalizer")), null);
        }

        public static ServerCard BeginPlay(ServerCard card) { ServerCard previous = playing; playing = card; return previous; }
        public static void EndPlay(ServerCard previous) { playing = previous; }

        // Native ProcessGameStartSummons fires each board card's Summon and then its enters-the-board event, whose postfix fired it
        // again. Only those cards are excluded: one that an effect summons during the pass still gets its Summon here.
        public static void GameStartPrefix(Simulation __instance)
        { starting = __instance.CardCatalog.GatherCardList(delegate(ServerCard c) { return c.CurrentGameZoneType == GameZoneType.Board; }); }
        public static void GameStartFinalizer() { starting = null; }

        public static void EntersBoardPostfix(ServerEffectUtilities.TriggerGameState gameState, ServerCard movedCard)
        {
            if (movedCard == null || movedCard == playing || (starting != null && starting.Contains(movedCard)) || movedCard.CurrentGameZoneType != GameZoneType.Board
                || (!movedCard.HasSubtype(CardSubtype.Creature) && !movedCard.HasSubtype(CardSubtype.Support)) || movedCard.TriggeredEffects.Count == 0) return;
            ServerEffectUtilities.TriggerDirectEffectEvent(gameState, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.Summon, movedCard, gameState.Players));
        }
    }
}
