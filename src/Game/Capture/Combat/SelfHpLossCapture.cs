using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class SelfHpLossCapture
{
    // LoseMaxHp pays the excess current HP through the same Damage command as a played card.
    internal sealed record MaxHpChangeScope(Creature Target, DamageCapture.DamagePass? Parent);
    internal static readonly AsyncLocal<MaxHpChangeScope?> MaxHpChange = new();

    [HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.LoseMaxHp))]
    private static class LosingMaxHp
    {
        private static void Prefix(Creature __1,out MaxHpChangeScope? __state)
        {
            __state = MaxHpChange.Value;
            MaxHpChange.Value = new(__1,DamageCapture.Pass.Value);
        }
        private static void Finalizer(MaxHpChangeScope? __state) => MaxHpChange.Value=__state;
    }

    private static bool IsHarmfulCard(AbstractModel? model) =>
        model is CardModel {Type:CardType.Status or CardType.Curse};

    internal static void RecordHarmfulCardDamage(DamageResult result,CardModel? nativeCard,DamageCapture.DamagePass? pass)
    {
        var card=IsHarmfulCard(nativeCard)?nativeCard:pass?.SelfDamageSource as CardModel;
        decimal total=result.BlockedDamage+result.UnblockedDamage;
        if(result.Receiver.Player is not {} player || !IsHarmfulCard(card) ||
            !ReferenceEquals(card!.Owner,player) || total<=0 ||
            pass!=null && (ReferenceEquals(pass.MaxHpClampTarget,result.Receiver) ||
                !(pass.ObservedHarmfulCards??=new(ReferenceEqualityComparer.Instance)).Add(result)))return;

        string owner=PlayerId(player);
        string source=Register(player,card);
        var trigger=pass?.Trigger;
        string triggerOwner=trigger==null?"":PlayerId(trigger.Owner);
        string triggerId=trigger==null?"":Register(trigger.Owner,trigger);
        string triggerPlay=PlayId(trigger,pass?.Play);
        string sourcePlay=ReferenceEquals(card,trigger)?triggerPlay:"";
        string instance=Instance(card);
        RecordEffect(owner,source,triggerId,CardEffect.SelfDamage.Metric,total,
            triggerOwner,sourcePlay,triggerPlay,sourceInstanceId:instance);
        if(result.UnblockedDamage>0)
            RecordEffect(owner,source,triggerId,CardEffect.SelfDamageUnblocked.Metric,result.UnblockedDamage,
                triggerOwner,sourcePlay,triggerPlay,sourceInstanceId:instance);
        ModRuntime.Touch();
    }

    [HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
    private static class PaidOwnHp
    {
        private static readonly FieldInfo? HpLostField = typeof(Creature).Assembly
            .GetType("MegaCrit.Sts2.Core.Entities.Creatures.HpLossResult")?
            .GetField("hpLost");

        private static void Prefix(Creature __instance,out int __state)=>__state=__instance.CurrentHp;

        private static void Postfix(Creature __instance,object __1,object __result,int __state)
        {
            if (__1 is true || __instance.Player is not {} player) return;
            if(state==null)
            {
                int loss=__state-__instance.CurrentHp;
                if(loss>0 && !ReferenceEquals(MaxHpChange.Value?.Target,__instance))
                    Observe(()=>
                    {
                        if(RoomCapture.RoomSource(player.RunState) is {} source && ReferenceEquals(Owner(source),player))
                            RuleContributionCapture.RoomMetric(source,player,"selfHpLoss",loss);
                    });
                return;
            }
            if (Current == null ||
                !ReferenceEquals(__instance.CombatState,state) || DamageCapture.Pass.Value is not {} pass) return;
            if(pass.Targets.TryGetValue(__instance,out var calc) && (calc.HarmfulModifiers is {Count:>0} || pass.ReactionHit!=null))
            {
                if(calc.HpBefore==__state && !calc.SettledHpLoss.HasValue)
                    calc.SettledHpLoss=__state-__instance.CurrentHp;
                else calc.HpLossChanged=true;
            }
            if (ReferenceEquals(pass.MaxHpClampTarget,__instance) ||
                pass.Dealer != null && !ReferenceEquals(pass.Dealer,__instance) ||
                pass.SelfDamageSource is not {} source || IsHarmfulCard(source)) return;

            Observe(() =>
            {
                decimal hpLost = __result is DamageResult legacy
                    ? legacy.UnblockedDamage
                    : HpLostField?.GetValue(__result) is int amount ? amount : 0;
                if (hpLost <= 0 || !ReferenceEquals(Owner(source),player)) return;
                string owner = PlayerId(player);
                // A harmful power on the hero can be owned by its victim while its applier is an enemy.
                if (source is PowerModel power && (power.Applier != null
                    ? !ReferenceEquals(PlayerOf(power.Applier),player)
                    : !Current.SourceParts(StatusTracking.ActorId(power.Owner),StatusTracking.StatusKey(power)).Any(p=>p.PlayerId==owner))) return;
                var trigger = pass.Trigger ?? source as CardModel;
                string play = PlayId(trigger,pass.Play);
                RecordEffect(owner,Register(player,source),trigger==null?"":Register(trigger.Owner,trigger),
                    "selfHpLoss",hpLost,trigger==null?"":PlayerId(trigger.Owner),
                    ReferenceEquals(source,trigger)?play:"",play);
                ModRuntime.Touch();
            });
        }
    }
}
