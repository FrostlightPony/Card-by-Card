using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal static class PotionProjection
{
    internal sealed record Slot(PotionSnapshot? Potion,bool Acquired=false,bool Used=false,int Count=1,
        int[]? UsedRounds=null);
    internal sealed record RoundView(List<PotionSnapshot?>? Inventory,List<Slot> Slots,bool Partial);

    // A moved bottle is not new. Across a reload instance IDs can change, so only
    // mark an unmatched bottle if its model is also absent from the unmatched old stock.
    internal static RoundView InventoryView(List<PotionSnapshot?>? inventory,List<PotionSnapshot?>? previous=null)
    {
        var slots=inventory?.Select(p=>new Slot(p)).ToList()??[];
        if(previous!=null && inventory!=null)
        {
            var before=previous.OfType<PotionSnapshot>().ToList();
            var kept=inventory.OfType<PotionSnapshot>().Select(p=>p.InstanceId).Where(id=>id.Length>0).ToHashSet();
            var known=before.Select(p=>p.InstanceId).Where(id=>id.Length>0).ToHashSet();
            var unmatched=before.Where(p=>!kept.Contains(p.InstanceId)).Select(p=>p.Id).ToHashSet();
            for(int i=0;i<slots.Count;i++)
                if(slots[i].Potion is {} p && !known.Contains(p.InstanceId) && !unmatched.Contains(p.Id))
                    slots[i]=slots[i] with {Acquired=true};
        }
        return new(inventory,slots,false);
    }

    internal static RoundView? ReadRoom(RouteRoomReport? room,string owner,BattleReport? battle=null,
        List<PotionSnapshot?>? previous=null)
    {
        if(room==null)return null;
        var inventory=room.PlayerPotions.GetValueOrDefault(owner);
        if(battle!=null)
        {
            // Only the last visit to the encounter can own its post-combat inventory.
            if(!battle.Completed || room.BattleIds.LastOrDefault()!=battle.Id || inventory==null)return null;
            int number=RoundStateProjection.Number(battle,-1);
            var last=battle.Rounds?.Find(r=>r.Number==number);
            previous=last?.Potions.GetValueOrDefault(owner);
            if(previous!=null && previous.SequenceEqual(inventory))return null;
        }
        return InventoryView(inventory,previous);
    }

    internal static RoundView ReadRound(BattleReport battle,string owner,int selection)
    {
        int number=RoundStateProjection.Number(battle,selection);
        var round=battle.Rounds?.Find(r=>r.Number==number);
        var inventory=(selection>0?round?.StartingPotions:round?.Potions)?.GetValueOrDefault(owner);
        bool final=selection==-1;
        var acquired=final?[]:round?.AcquiredPotions.GetValueOrDefault(owner)??[];
        var acquiredIds=acquired.Select(p=>p.InstanceId).Where(id=>id.Length>0).ToHashSet();
        bool New(PotionSnapshot? p)=>p!=null && acquiredIds.Contains(p.InstanceId);
        var slots=(inventory??[]).Select(p=>new Slot(p,New(p))).ToList();
        var uses=battle.PotionUses.Where(u=>u.PlayerId==owner && (final || u.Round==number)).ToList();
        // A start view retains the initial inventory and includes later acquisitions.
        // Match instances, never names: two identical bottles can have different origins.
        if(selection>0)
        {
            var usedIds=uses.Select(u=>u.Potion?.InstanceId??"").Where(id=>id.Length>0).ToHashSet();
            var shown=slots.Where(s=>s.Potion!=null).Select(s=>s.Potion!.InstanceId).ToHashSet();
            foreach(var group in acquired.Where(p=>!shown.Contains(p.InstanceId) && !usedIds.Contains(p.InstanceId)).GroupBy(p=>p.Id))
                slots.Add(new(group.First(),Acquired:true,Count:group.Count()));
        }
        int capacity=slots.Count;
        foreach(var group in uses.GroupBy(u=>(u.PotionId,Acquired:New(u.Potion))))
        {
            int index=-1;
            if(selection>0)
            {
                var ids=group.Select(u=>u.Potion?.InstanceId??"").Where(id=>id.Length>0).ToHashSet();
                for(int i=0;i<slots.Count;i++)
                    if(slots[i].Potion is {} p && ids.Contains(p.InstanceId))
                    {if(index<0)index=i;slots[i]=new(null);}
            }
            // Never replace a surviving bottle, even when it has the same model.
            if(index<0)
                foreach(var use in group)
                    if(use.SlotIndex is {} original && original>=0 && original<capacity && slots[original].Potion==null)
                    {index=original;break;}
            var snapshot=group.Select(u=>u.Potion).FirstOrDefault(p=>p!=null)??new PotionSnapshot(group.Key.PotionId,"","");
            var slot=new Slot(snapshot,group.Key.Acquired,true,group.Count(),
                final?group.Select(u=>u.Round).Distinct().Order().ToArray():null);
            if(index>=0)slots[index]=slot;else slots.Add(slot);
        }
        return new(inventory,slots,round?.Partial==true);
    }

    internal sealed record Use(int Floor,int? Round,string Target,int Count,bool Recovered,
        BattleReport? Battle=null,string InstanceId="",string? FromTeammate=null,string? TargetId=null,string? CommandIssuer=null,string? Command=null);
    internal sealed record Gain(int Floor,int? Round,string Giver,string Receiver,string Source,PotionSnapshot? Potion,decimal Amount=1);
    internal sealed record Row(UtilitySource Source,List<Use> Uses,List<StatEntry> Effects,List<UtilityEffect> Details,
        List<(BattleReport Battle,CardChoiceReport Choice)> Choices,List<Gain> Gains)
    {
        internal string Id=>Source.Id;
        internal int Count=>Uses.Sum(u=>u.Count);
    }

    internal static List<Row> Read(IReadOnlyList<BattleReport> battles,IEnumerable<RouteNodeReport> nodes,string owner,
        IEnumerable<(int Floor,RouteRoomReport Room)>? selectedRooms=null)
    {
        var route=nodes.DistinctBy(n=>n.Id).ToList();
        var rooms=(selectedRooms??route.SelectMany(n=>n.Rooms.Select(r=>(n.Floor,Room:r)))).Distinct().ToList();
        var uses=new List<(string PotionId,Use Use)>();
        void AddUse(PotionUseReport u,int floor,BattleReport? battle)
        {
            string? target=u.TargetPlayerId;
            if(target==null && u.TargetName.Length>0 && battle!=null && !battle.Enemies.Any(e=>e.Name==u.TargetName))
            {
                var candidates=battle.Players.Where(p=>p.Name==u.TargetName).Take(2).ToList();
                if(candidates.Count==1)target=candidates[0].Id;
            }
            if(u.PlayerId!=owner && target!=owner)return;
            uses.Add((u.PotionId,new Use(floor,u.Round>0?u.Round:null,u.TargetName,1,false,battle,
                u.Potion?.InstanceId??"",u.PlayerId==owner?null:u.PlayerId,target,u.Potion?.CommandIssuer,u.Potion?.CommandAction?.Command)));
        }
        foreach(var b in battles)
            foreach(var use in b.PotionUses)AddUse(use,b.Floor,b);
        foreach(var (floor,room) in rooms)
            foreach(var use in room.PotionUses)AddUse(use,floor,null);
        // Native route counts also cover old archives and out-of-combat use. Subtract
        // detailed combat records so the same drink is never counted twice.
        foreach(var node in route)
        foreach(var group in node.Players.Where(p=>p.PlayerId==owner).SelectMany(p=>p.Results)
            .Where(r=>r.Kind=="PotionUsed" && r.Amount>0).GroupBy(r=>r.ModelId))
        {
            int known=uses.Where(u=>u.PotionId==group.Key && u.Use.Floor==node.Floor && u.Use.FromTeammate==null).Sum(u=>u.Use.Count);
            int missing=group.Sum(r=>r.Amount)-known;
            if(missing>0)uses.Add((group.Key,new Use(node.Floor,null,"",missing,true)));
        }
        bool Visible(string giver,string? recipient)=>giver==owner || recipient==owner;
        var choices=battles.SelectMany(b=>b.CardChoices.Where(c=>Visible(c.PlayerId,c.RecipientId) && c.Source.StartsWith("POTION."))
            .Select(c=>(Battle:b,Choice:c))).ToList();
        var gains=battles.SelectMany(b=>b.PotionGains.Select(g=>new Gain(b.Floor,g.Round,g.PlayerId,g.RecipientId,g.Source,g.Potion)))
            .Concat(rooms.SelectMany(r=>r.Room.PotionEffects.Where(e=>e.Metric=="potionGained" && e.Amount>0 && !string.IsNullOrEmpty(e.RecipientId))
                .Select(e=>new Gain(r.Floor,null,e.PlayerId,e.RecipientId!,e.Source,e.Potion,e.Amount))))
            .Where(g=>(g.Giver==owner || g.Receiver==owner) && g.Source.StartsWith("POTION.")).ToList();
        var roomEffects=rooms.SelectMany(r=>r.Room.PotionEffects).Where(e=>Visible(e.PlayerId,e.RecipientId));
        var receivedChanges=battles.SelectMany(b=>b.CardChanges).Where(c=>c.RecipientId==owner && c.Source.StartsWith("POTION."));
        var receivedCards=battles.SelectMany(b=>b.GeneratedCards).Where(c=>c.RecipientId==owner && c.Source.StartsWith("POTION."));
        var providers=receivedChanges.Select(c=>c.PlayerId).Concat(receivedCards.Select(c=>c.PlayerId)).Append(owner).Distinct();
        var details=providers.SelectMany(p=>UtilityProjection.For(battles,p).Where(e=>e.Source.Id.StartsWith("POTION.") &&
            (p==owner || e.Change?.RecipientId==owner || e.Generated?.RecipientId==owner || e.Delivery?.RecipientId==owner)))
            .ToLookup(e=>new UtilitySource(e.Source.Owner,e.Source.Id));
        var detailsByBattle=details.SelectMany(group=>group).ToLookup(e=>e.Battle);
        var effectsBySource=battles.SelectMany(b=>CombatEffects(b,owner,detailsByBattle[b]))
            .Concat(roomEffects).ToLookup(e=>new UtilitySource(e.PlayerId,e.Source));
        var usesBySource=uses.ToLookup(u=>new UtilitySource(u.Use.FromTeammate??owner,u.PotionId),u=>u.Use);
        var choicesBySource=choices.ToLookup(c=>new UtilitySource(c.Choice.PlayerId,c.Choice.Source));
        var gainsBySource=gains.ToLookup(g=>new UtilitySource(g.Giver,g.Source));
        return usesBySource.Select(g=>g.Key).Concat(effectsBySource.Select(g=>g.Key))
            .Concat(details.Select(g=>g.Key)).Concat(choicesBySource.Select(g=>g.Key)).Concat(gainsBySource.Select(g=>g.Key)).Distinct().Select(source=>
            {
                var effects=effectsBySource[source].GroupBy(e=>e.Metric).Select(g=>new StatEntry
                    {PlayerId=source.Owner,Source=source.Id,Metric=g.Key,Amount=g.Sum(e=>e.Amount)}).ToList();
                return new Row(source,usesBySource[source].ToList(),effects,details[source].ToList(),choicesBySource[source].ToList(),gainsBySource[source].ToList());
            }).ToList();
    }

    private static IEnumerable<StatEntry> CombatEffects(BattleReport battle,string owner,IEnumerable<UtilityEffect> details)
    {
        var evidence=details.ToLookup(e=>e.Source);
        var entries=battle.Entries.Where(e=>!ExtraPlay.IsMetric(e.Metric) && (e.PlayerId==owner || e.RecipientId==owner) && e.Source.StartsWith("POTION."))
            .ToLookup(e=>new UtilitySource(e.PlayerId,e.Source));
        var received=TeamSupportHistory.Read(battle).Where(e=>e.RecipientId==owner && e.GiverId!=owner &&
            e.Source.StartsWith("POTION.") && e.ContributionMetric!=null).ToLookup(e=>new UtilitySource(e.GiverId,e.Source));
        foreach(var source in evidence.Select(g=>g.Key).Union(entries.Select(g=>g.Key)).Union(received.Select(g=>g.Key)))
        {
            var totals=OrbProjection.Totals(evidence[source]);
            foreach(var group in entries[source].GroupBy(e=>e.Metric))
                totals.TryAdd(group.Key,group.Sum(e=>e.Amount));
            // Team records identify the receiver even when the aggregate only names the giver.
            // Both ledgers describe the same contribution within this battle.
            foreach(var group in received[source].GroupBy(e=>e.ContributionMetric!))
            {
                decimal amount=group.Sum(e=>e.Amount);
                if(amount>totals.GetValueOrDefault(group.Key))totals[group.Key]=amount;
            }
            foreach(var (metric,amount) in totals)
                yield return new() {PlayerId=source.Owner,Source=source.Id,Metric=metric,Amount=amount};
        }
    }
}
