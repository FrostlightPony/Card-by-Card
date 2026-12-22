using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class StatusTracking
{
    [HarmonyPatch(typeof(Creature), "StunInternal")]
    private static class StunCapture
    {
        private static void Prefix(Creature __instance,out bool __state) => __state=__instance.IsStunned;

        private static void Postfix(Creature __instance,bool __state)
        {
            if(__state || !__instance.IsStunned || state==null || Current==null ||
                __instance.Side!=CombatSide.Enemy || !ReferenceEquals(__instance.CombatState,state))return;
            Observe(()=>
            {
                var trigger=Trigger();
                var source=Frame?.Model??trigger;
                var owner=Owner(source);
                if(source==null || owner==null)return;
                string triggerId=trigger==null?"":Register(trigger.Owner,trigger);
                string triggerOwner=trigger==null?"":PlayerId(trigger.Owner);
                RecordEffect(PlayerId(owner),Register(owner,source),triggerId,CardEffect.Stun.Metric,1,
                    triggerOwner,source is CardModel card?PlayId(card):"",PlayId(trigger));
                ModRuntime.Touch();
            });
        }
    }
}
