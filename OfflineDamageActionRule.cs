using HarmonyLib;
using SPTESL;

namespace OfflineEngine
{
    // ENG-126 (player report: "The Ice Spike action does not have any discount while Destruction Tutor is in play."). The game's
    // CardConditionals.IsDamageAction ("is this a damage action": a CardActions.Damage with DamageSource Self in the card's first
    // play group) reads the card's installed rule. For an action whose installed rule is ours (staged or reconstructed), the answer
    // depended on how we built it, so Destruction Tutor (-2), Ancano (Breakthrough) and every other user of the check missed some
    // damage actions. The answer now comes from the card's original graph whenever one exists (OriginalGraphRules.HasRules); only a
    // card without an original graph falls back to the installed rule. Same test as the game's own, on the original data.
    // It is the only card conditional in the game's code that reads a card's first play group.
    public static class OfflineDamageActionRule
    {
        private static bool installed;

        public static void Install(Harmony harmony)
        {
            if (installed) return;
            installed = true;
            harmony.Patch(AccessTools.Method(typeof(CardConditionals.IsDamageAction), "StaticExecute"),
                new HarmonyMethod(typeof(OfflineDamageActionRule).GetMethod("StaticExecutePrefix")), null, null, null, null);
        }

        public static bool StaticExecutePrefix(Card baseCard, CardConditionals.IsDamageAction.Requirement check, ref bool __result)
        {
            Card original = baseCard == null ? null : OriginalGraphRules.Original(baseCard.ResourceId.Id);
            if (original == null || !OriginalGraphRules.HasRules(original)) return true;
            bool damage = IsDamage(original);
            __result = check == CardConditionals.IsDamageAction.Requirement.Is ? damage : !damage;
            return false;
        }

        public static bool IsDamage(Card card)
        {
            if (card == null || card.ActionPlayInformation == null || card.ActionPlayInformation.Count == 0
                || card.ActionPlayInformation[0] == null || card.ActionPlayInformation[0].EffectGroup == null) return false;
            foreach (Effect effect in card.ActionPlayInformation[0].EffectGroup.Effects)
                if (effect != null && effect.CardActions != null)
                    foreach (CardEffectAction action in effect.CardActions)
                    {
                        CardActions.Damage damage = action == null ? null : action.Action as CardActions.Damage;
                        if (damage != null && damage.DamageSource == CardRole.Self) return true;
                    }
            return false;
        }
    }
}
