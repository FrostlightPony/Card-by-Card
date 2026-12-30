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
                ReferenceEquals(rebuilding,card))return;
            // Even a reset outside a source scope must invalidate prior additions.
            bool tracked=CardInstances.TryGetValue(card,out var id) &&
                Growth.ContainsKey((id,__instance.Name));
            if(!tracked && !LiveCard(card))return;
            if (card.DynamicVars.TryGetValue(__instance.Name,out var registered) && ReferenceEquals(registered,__instance))
                __state=__instance.BaseValue;
        }

        private static void Postfix(DynamicVar __instance,AbstractModel? ____owner,decimal? __state)
        {
            if (__state is not {} before || ____owner is not CardModel card || __instance.BaseValue==before) return;
            string metric=__instance is BlockVar ? "cardBlock" : "cardDamage";
            Observe(()=>
            {
                decimal after=__instance.BaseValue;
                var source=EffectSource();
                // A generated card can be configured after insertion. Only that instance
                // belongs to the initial face, never older copies in the same pile.
                if(AddingGenerated.Value?.Created.Contains(card)==true && DeckCapture.Generated(card) is {} creation &&
                    (Owner(source)==null || EnemySource(source)))
                {
                    creation.Card=DeckCapture.SnapshotCard(card);
                    creation.FinalCard=null;
                    ModRuntime.Touch();
                    return;
                }
                // The upgrade receipt already contains this exact before/after pair.
                bool upgrade=ReferenceEquals(upgrading,card) &&
                    (CommandCapture.Provider("cardUpgraded")!=null || MechanismCapture.CardChange(card)!=null);
                string? mod=source==null && !upgrade && Trigger()==null && LiveCard(card) && MechanismCapture.CardChange(card)==null?
                    MechanismCapture.DirectMod(typeof(DynamicVar),"set_BaseValue"):null;
                var change=!upgrade && LiveCard(card)?RecordCardChange(card,metric+(after>before?"Increase":"Decrease"),
                    before,after,subject:__instance.Name,source:source,mechanism:mod):null;
                TrackWrite(card,__instance,before,after,change);
                if(change!=null && change.Origin=="generated")DeckCapture.SnapshotGenerated(card);
            });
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
