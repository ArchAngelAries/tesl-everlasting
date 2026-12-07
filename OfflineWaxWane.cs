using System.Collections.Generic;
using SPTESL;

namespace OfflineEngine
{
    // ENG-71: Wax and Wane. The cards' own rules hold the effects (triggers of type Wax and Wane that need only their card on the
    // board), and the game counts them for quests once raised (ServerEffectUtilities: WaxWaneTriggerCount), but nothing in the
    // client raises them: the server did. Raised here for a creature the play sequence has just put on the board, using the
    // game's own PlayerConditionals.WaxWaneCheck for the card's controller: TurnCount (+1 on the opponent's turn) odd is Wax,
    // even is Wane, and WaxWaneOverride above 0 (Moon Gate) makes both true. Only the played card's own triggers run (a direct
    // event, as Summon is), so creatures summoned by effects get no Wax or Wane, and nothing else on the board reacts to it.
    // Lunar Sway and Frazzled Alfiq's reactions check WaxWaneCheck themselves on WhenCardIsPlayed and are not raised again.
    public static class OfflineWaxWane
    {
        public static void AfterPlay(ServerEffectUtilities.TriggerGameState gs, ServerCard card, List<PlayerState> players)
        {
            if (card == null || !card.HasSubtype(CardSubtype.Creature) || card.CurrentGameZoneName != GameZoneName.CreatureBoard || card.TriggeredEffects == null) return;
            bool wax = false, wane = false;
            foreach (TriggeredEffect t in card.TriggeredEffects)
            {
                if (t == null) continue;
                if (t.TriggerType == EffectTriggerType.Wax) wax = true;
                if (t.TriggerType == EffectTriggerType.Wane) wane = true;
            }
            if (!wax && !wane) return;
            PlayerState controller = players.Find(delegate(PlayerState p) { return p.NetId == card.OwnerNetId; });
            if (controller == null) return;
            if (wax && Is(controller, PlayerConditionals.WaxWaneCheck.Requirement.Wax))
                ServerEffectUtilities.TriggerDirectEffectEvent(gs, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.Wax, card, players));
            if (wane && Is(controller, PlayerConditionals.WaxWaneCheck.Requirement.Wane))
                ServerEffectUtilities.TriggerDirectEffectEvent(gs, new ServerEffectUtilities.TriggerEvent(EffectTriggerType.Wane, card, players));
        }

        public static bool Is(PlayerState player, PlayerConditionals.WaxWaneCheck.Requirement which)
        { return new PlayerConditionals.WaxWaneCheck { Is = which }.Evaluate(player, default(PlayerConditionalArguments), default(CardConditionalArguments), default(TriggerConditionalArguments), default(PlayerConditionalLog)); }
    }
}
