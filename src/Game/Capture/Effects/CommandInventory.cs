using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class CommandInventory
{
    private static readonly ConditionalWeakTable<AbstractModel,CommandVisit> Origins=new();
    internal static CommandVisit? Origin(AbstractModel item)=>Origins.TryGetValue(item,out var action)?action:null;
    internal static void Forget(RelicModel relic)=>Origins.Remove(relic);
    internal static void Remember(AbstractModel item,CommandVisit action)=>Origins.AddOrUpdate(item,action);

    // Native checkpoints preserve bottle slots and ordered relics. Never match
    // a name to a different inventory, even if it contains just one such item.
    private static string Bottles(IEnumerable<PotionModel?> slots)=>"p:"+string.Join("|",slots.Select(p=>p?.Id.ToString()??""));
    private static string Relics(IEnumerable<RelicModel> relics)=>"r:"+string.Join("|",relics.Select(r=>$"{r.Id}@{r.FloorAddedToDeck}"));

    internal static List<ConsoleItem>? Save(IRunState run,SerializableRun save)
    {
        List<ConsoleItem>? items=null;
        foreach(var player in run.Players)
        {
            var saved=save.Players.Find(p=>p.NetId==player.NetId);
            if(saved==null)continue;
            var bottles=player.PotionSlots;
            var relics=player.Relics;
            if(!bottles.Any(p=>p!=null && Origin(p)!=null) && !relics.Any(r=>Origin(r)!=null))continue;
            void Capture(IReadOnlyList<AbstractModel?> models,string signature)
            {
                for(int i=0;i<models.Count;i++)
                {
                    if(models[i] is not {} model || Origin(model) is not {ExecutionId:{} id} action)continue;
                    string instance=model is PotionModel bottle?PotionCapture.PotionFace(bottle).InstanceId:id;
                    (items??=[]).Add(new(PlayerId(player),signature,i,instance,action));
                }
            }
            if(bottles.Count==saved.MaxPotionSlotCount && saved.Potions.Count==bottles.Count(p=>p!=null) &&
                saved.Potions.All(p=>p.SlotIndex>=0 && p.SlotIndex<bottles.Count && bottles[p.SlotIndex]?.Id==p.Id))
                Capture(bottles,Bottles(bottles));
            if(relics.Select(r=>(r.Id,r.FloorAddedToDeck)).SequenceEqual(saved.Relics.Select(r=>(r.Id!,r.FloorAddedToDeck??0))))
                Capture(relics,Relics(relics));
        }
        return items;
    }

    internal static void Restore(IRunState run,IReadOnlyList<ConsoleItem> items)
    {
        foreach(var player in run.Players)
        {
            string bottles=Bottles(player.PotionSlots),relics=Relics(player.Relics);
            foreach(var group in items.Where(i=>i.PlayerId==PlayerId(player) && i.Slot>=0).GroupBy(i=>(i.Inventory,i.Slot)))
            {
                if(group.Count()!=1)continue;
                var item=group.First();
                if(item.Inventory==bottles && player.PotionSlots.ElementAtOrDefault(item.Slot) is {} bottle)
                {
                    PotionCapture.RestoreBottle(bottle,item.InstanceId);
                    Remember(bottle,item.Action);
                }
                else if(item.Inventory==relics && player.Relics.ElementAtOrDefault(item.Slot) is {} relic)
                    Remember(relic,item.Action);
            }
        }
    }
}
