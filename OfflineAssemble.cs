using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-80: Assemble. The four Factotums' own rules hold it (triggers of type Assemble: one opens the Assemble choice, whose
    // main group deals the options with PrepareAssemble and whose chosen group buffs the played Factotum and every friendly
    // Factotum in the hand and in the deck (the original graphs name only those zones, not the board); a second, "choose all"
    // one needs FactotumAssembleChooseAll, which no original card sets).
    // Nothing in the client raises Assemble: the server did. Raised here, as a direct event like Summon, for a creature the
    // play sequence has just put on the board, before its Summon: Assembled Titan's options set FactotumDamageOpponent and
    // FactotumHealAvatar, which every Factotum's Summon reads when it runs. The Assemble trigger's sort order runs it before
    // the Summon, and its choice phase comes straight after its main group (LifecycleRestoration.PumpEffects), so the Summon
    // runs after the choice. Only the played card's own triggers run, so creatures summoned by effects get no Assemble from
    // here; Yagrum's Workshop raises its extra Summon and Assemble itself (RunDirectTrigger). The choice uses the general
    // custom-card window (OfflineConsumeChoices.GeneralCommands); the client turns Titan's two picks into one of its six
    // option groups (CustomCardPickController.GetCustomChoiceIndex).
    public static class OfflineAssemble
    {
        public static void BeforeSummon(ServerEffectUtilities.TriggerGameState gs, ServerCard card, List<PlayerState> players)
        {
            if (card == null || !card.HasSubtype(CardSubtype.Creature) || card.CurrentGameZoneName != GameZoneName.CreatureBoard || card.TriggeredEffects == null) return;
            if (!card.TriggeredEffects.Exists(delegate(TriggeredEffect t) { return t != null && t.TriggerType == EffectTriggerType.Assemble; })) return;
            ServerEffectUtilities.TriggerDirectEffectEvent(gs, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.Assemble, card, players));
        }
    }
}
