using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    // Card previews use copies of the variables. Record only writes to the registered
    // instance on a real card, including cards placed in a teammate's combat piles.
    [HarmonyPatch(typeof(DynamicVar),nameof(DynamicVar.BaseValue),MethodType.Setter)]
    private static class BaseStatChanged
    {
        private static void Prefix(DynamicVar __instance,AbstractModel? ____owner,out decimal? __state)
        {
            __state=null;
            if (__instance is not (DamageVar or BlockVar) || ____owner is not CardModel card ||
                !CanRecordCardChange(card)) return;
            if (card.DynamicVars.TryGetValue(__instance.Name,out var registered) && ReferenceEquals(registered,__instance))
                __state=__instance.BaseValue;
        }

        private static void Postfix(DynamicVar __instance,AbstractModel? ____owner,decimal? __state)
        {
            if (__state is not {} before || ____owner is not CardModel card || __instance.BaseValue==before) return;
            string metric=__instance is BlockVar ? "cardBlock" : "cardDamage";
            Observe(()=>RecordCardChange(card,metric+(__instance.BaseValue>before?"Increase":"Decrease"),
                before,__instance.BaseValue));
        }
    }

    [HarmonyPatch]
    private static class ShowOffAimGrowth
    {
        // Show Off is absent in older game versions supported by the mod.
        private static MethodBase? TargetMethod()=>typeof(CardModel).Assembly
            .GetType("MegaCrit.Sts2.Core.Models.Cards.ShowOff")?.GetMethod("IncreaseAim",[typeof(int)]);
        private static bool Prepare()=>TargetMethod()!=null;

        private static void Prefix(CardModel __instance,out (DynamicVar Aim,decimal Before)? __state)
        {
            __state=null;
            // The combat copy calls IncreaseAim on its deck card. Observe that card's
            // value around the outer call so the permanent increase is recorded once.
            if(Current!=null && state!=null && __instance.DeckVersion is {} deck &&
                ReferenceEquals(__instance.Owner.Creature.CombatState,state) &&
                deck.DynamicVars.TryGetValue("AimPower",out var aim))
                __state=(aim,aim.BaseValue);
        }

        private static void Postfix(CardModel __instance,(DynamicVar Aim,decimal Before)? __state)
        {
            if(__state is {} growth && growth.Aim.BaseValue>growth.Before)
                Observe(()=>RecordCardChange(__instance,"cardAimIncrease",growth.Before,growth.Aim.BaseValue,source:__instance));
        }
    }

    // Goopy stores growth on the enchantment and mirrors it to the permanent
    // deck card. Only the combat instance belongs to this play.
    [HarmonyPatch(typeof(EnchantmentModel),nameof(EnchantmentModel.Amount),MethodType.Setter)]
    private static class GoopyBlockGrowth
    {
        private static void Prefix(EnchantmentModel __instance,out decimal? __state)
        {
            __state=__instance is Goopy goopy && ReferenceEquals(Frame?.Model,goopy) && goopy.HasCard &&
                CanRecordCardChange(goopy.Card) && ReferenceEquals(goopy.Card.Enchantment,goopy)
                ? goopy.EnchantBlockAdditive(0m) : null;
        }

        private static void Postfix(EnchantmentModel __instance,decimal? __state)
        {
            if (__state is not {} before || __instance is not Goopy goopy) return;
            Observe(()=>
            {
                decimal after=goopy.EnchantBlockAdditive(0m);
                if(after>before)RecordCardChange(goopy.Card,"enchantmentBlockGrowth",before,after,subject:goopy.Id.ToString());
            });
        }
    }
}
