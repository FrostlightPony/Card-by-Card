using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class PotionCapture
{
    internal static void ClearBattle()
    {
        usedPotionSlots.Clear();
        potionInstances.Clear();
    }

    private static readonly Dictionary<PotionModel,int> usedPotionSlots=new();
    private static readonly Dictionary<PotionModel,string> potionInstances=new();

    // Install the existing async model scope before the first use, including potions
    // obtained during combat. OnUse owns the effect; the wrapper also runs other hooks.
    [HarmonyPatch(typeof(PotionModel),nameof(PotionModel.OnUseWrapper))]
    private static class PotionEffectScope
    {
        private static void Prefix(PotionModel __instance)=>Observe(()=>ResourceCapture.WatchModel(__instance));
    }

    private static int? UsedPotionSlot(Player player,PotionModel potion)
    {
        int slot=player.GetPotionSlotIndex(potion);
        return slot>=0?slot:usedPotionSlots.TryGetValue(potion,out slot)?slot:null;
    }

    internal static PotionUseReport PotionUse(PotionModel potion,Creature? target,int round)
    {
        var owner=potion.Owner;
        return new() {PlayerId=PlayerId(owner),PotionId=SourceId(potion),Round=round,
            TargetPlayerId=target?.Player is {} receiver?PlayerId(receiver):null,TargetName=target?.Name??"",
            Potion=PotionFace(potion),SlotIndex=UsedPotionSlot(owner,potion)};
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterPotionUsed))]
    private static class RoomPotionUsed
    {
        private static void Prefix(ICombatState? __1,PotionModel __2,Creature? __3)
        {
            if(__1==null)Observe(()=>RoomCapture.SaveRoomEffect(__2,room=>room.PotionUses.Add(PotionUse(__2,__3,0))));
        }
    }

    [HarmonyPatch(typeof(Player),nameof(Player.RemoveUsedPotionInternal))]
    private static class PotionUsing
    {
        private static void Prefix(Player __instance,PotionModel __0)=>Observe(()=>
        {
            int slot=__instance.GetPotionSlotIndex(__0);
            if(slot>=0)usedPotionSlots[__0]=slot;
        });
    }

    internal static PotionSnapshot PotionFace(PotionModel potion)
    {
        string description="";
        try { description=potion.DynamicDescription.GetFormattedText(); }
        catch(Exception) { }
        string name=SourceId(potion);
        try { name=potion.Title.GetFormattedText(); }
        catch(Exception) { }
        if(!potionInstances.TryGetValue(potion,out var instance))
            potionInstances[potion]=instance=Guid.NewGuid().ToString("N");
        return new(SourceId(potion),name,description) {InstanceId=instance};
    }

    internal static bool CapturePotionInventory()
    {
        if(state==null || Current==null || Current.Report.Completed || Current.CurrentRound is not {} number)return false;
        var round=Current.Report.Rounds?.Find(r=>r.Number==number);
        if(round==null)return false;
        bool changed=false;
        foreach(var player in state.RunState.Players)
        {
            var slots=Enumerable.Range(0,player.MaxPotionCount)
                .Select(i=>i<player.PotionSlots.Count && player.PotionSlots[i] is {} potion?PotionFace(potion):null).ToList();
            string owner=PlayerId(player);
            if(round.Potions.TryGetValue(owner,out var before) && before.SequenceEqual(slots))continue;
            round.Potions[owner]=slots;
            changed=true;
        }
        return changed;
    }

    private static void PotionInventoryChanged(Player player)=>Observe(()=>
    {
        if(state?.RunState.Players.Contains(player)==true && CapturePotionInventory())ModRuntime.Touch();
    });

    [HarmonyPatch(typeof(Player),nameof(Player.AddPotionInternal))]
    private static class PotionAdded
    {
        private static void Postfix(Player __instance,PotionModel __0)=>Observe(()=>
        {
            if(state?.RunState.Players.Contains(__instance)!=true || Current==null || Current.Report.Completed)return;
            var round=Current.Report.Rounds?.Find(r=>r.Number==Current.CurrentRound);
            if(round!=null && __instance.GetPotionSlotIndex(__0)>=0)
            {
                string owner=PlayerId(__instance);
                if(!round.AcquiredPotions.TryGetValue(owner,out var acquired))round.AcquiredPotions[owner]=acquired=[];
                var face=PotionFace(__0);
                if(!acquired.Any(p=>p.InstanceId==face.InstanceId))
                {
                    acquired.Add(face);
                    if(Frame?.Model is {} source && Owner(source) is {} giver)
                        Current.Report.PotionGains.Add(new() {PlayerId=PlayerId(giver),RecipientId=owner,
                            Source=Register(giver,source),Round=round.Number,Potion=face});
                }
            }
            PotionInventoryChanged(__instance);
        });
    }
    [HarmonyPatch(typeof(Player),"RemovePotionInternal")]
    private static class PotionRemoved
    {
        private static void Postfix(Player __instance)=>PotionInventoryChanged(__instance);
    }
    [HarmonyPatch(typeof(Player),"SetMaxPotionCountInternal")]
    private static class PotionCapacityChanged
    {
        private static void Postfix(Player __instance)=>PotionInventoryChanged(__instance);
    }
}
