using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

internal static class MultiplayerRunHistory
{
    // StartTime is local on a new peer, but comes from the host's save on resume.
    internal static string? Family(string key)
    {
        var parts=key.Split('-');
        return parts.Length>=4 && parts.All(p=>ulong.TryParse(p,out _))
            ? parts[0]+"-"+string.Join("-",parts.Skip(2)):null;
    }

    // Only a pending attempt from the same lobby launch can use this shortcut.
    // A later party can deliberately repeat the seed and the same opening moves.
    internal static bool MatchesInterrupted(RunArchiveData archive,RunArchiveData live) =>
        live.PartyCheckpoint is {Length:>0} && archive.PartyCheckpoint==live.PartyCheckpoint &&
        archive.NativeResumeKey.Length==0 && archive.Outcome==RunOutcome.Unknown &&
        archive.Battles.Any(b=>!b.Completed) &&
        long.TryParse(archive.RunKey.Split('-')[1],out var local) && long.TryParse(live.RunKey.Split('-')[1],out var host) &&
        Math.Abs(local-host)<=5;

    internal static bool Matches(RunArchiveData a,RunArchiveData b)
    {
        string? family=Family(a.RunKey);
        if(family==null || family!=Family(b.RunKey) || a.Seed.Length==0 || a.Seed!=b.Seed)return false;
        var left=a.Route.Where(n=>!n.IsFallback).OrderBy(n=>n.Floor).ToList();
        var right=b.Route.Where(n=>!n.IsFallback).OrderBy(n=>n.Floor).ToList();
        int length=Math.Min(left.Count,right.Count), combats=0;
        var roster=a.RunKey.Split('-').Skip(2).Order(StringComparer.Ordinal).ToArray();
        for(int i=0;i<length;i++)
        {
            var x=left[i];
            var y=right[i];
            if(x.Floor!=i+1 || y.Floor!=x.Floor || x.Act!=y.Act || x.MapType!=y.MapType)return false;
            var rooms=x.Rooms.Where(r=>!r.IsFallback).ToArray();
            var other=y.Rooms.Where(r=>!r.IsFallback).ToArray();
            bool settled=i<length-1;
            if(settled && rooms.Length!=other.Length)return false;
            for(int j=0;j<Math.Min(rooms.Length,other.Length);j++)
            {
                var r=rooms[j];
                var s=other[j];
                if(r.ModelId!=s.ModelId || r.RoomType!=s.RoomType || !r.MonsterIds.SequenceEqual(s.MonsterIds))return false;
                if(settled && r.TurnsTaken!=s.TurnsTaken)return false;
                if(settled && RunRoute.CombatRoom(r) && r.TurnsTaken>0 && r.ModelId.Length>0)combats++;
            }
            // The newest floor can still have pre-reward HP, gold or placeholder values.
            if(!settled)continue;
            var players=x.Players.OrderBy(p=>p.PlayerId,StringComparer.Ordinal).ToArray();
            var peers=y.Players.OrderBy(p=>p.PlayerId,StringComparer.Ordinal).ToArray();
            if(!players.Select(p=>p.PlayerId).SequenceEqual(roster) || !peers.Select(p=>p.PlayerId).SequenceEqual(roster))return false;
            for(int j=0;j<players.Length;j++)
                if(!SameOutcome(players[j],peers[j]))return false;
        }
        return combats>=2;
    }

    private static bool SameOutcome(RoutePlayerReport x,RoutePlayerReport y) =>
        (x.CurrentHp,x.MaxHp,x.CurrentGold)==(y.CurrentHp,y.MaxHp,y.CurrentGold) && x.MaxHp>0 &&
        x.Results.Where(r=>r.Kind!="CardsSkipped").Select(r=>(r.Kind,r.ModelId,r.RelatedId,r.Amount,r.UpgradeLevel))
            .SequenceEqual(y.Results.Where(r=>r.Kind!="CardsSkipped").Select(r=>(r.Kind,r.ModelId,r.RelatedId,r.Amount,r.UpgradeLevel))) &&
        x.Choices.Select(c=>(c.Kind,c.Key,c.Chosen)).SequenceEqual(y.Choices.Select(c=>(c.Kind,c.Key,c.Chosen)));

    // The longer route is authoritative. Import only finished, missing encounters
    // in its native rooms. Never resurrect an abandoned attempt or a rewound floor.
    internal static void IncludeBattles(RunArchiveData target,RunArchiveData fragment)
    {
        var occupied=target.Battles.Select(b=>b.Id).Concat(target.SupersededAttempts.Select(b=>b.Id)).ToHashSet();
        var rooms=target.Route.Where(n=>!n.IsFallback).ToDictionary(n=>n.Floor,n=>n.Rooms.Where(r=>!r.IsFallback).ToList());
        foreach(var battle in fragment.Battles.Where(b=>b.Completed))
        {
            if(occupied.Contains(battle.Id) || !rooms.TryGetValue(battle.Floor,out var floor))continue;
            var room=battle.RouteRoomIndex is int index && index>=0 && index<floor.Count?floor[index]:
                floor.Count(r=>RunRoute.Matches(r.ModelId,battle.EncounterId))==1?floor.Find(r=>RunRoute.Matches(r.ModelId,battle.EncounterId)):null;
            if(room==null || room.BattleIds.Count!=0 || !RunRoute.Matches(room.ModelId,battle.EncounterId))continue;
            target.Battles.Add(battle);
            occupied.Add(battle.Id);
            room.BattleIds.Add(battle.Id);
        }
        target.Battles=target.Battles.OrderBy(b=>b.Floor).ThenBy(b=>b.RouteRoomIndex).ToList();
        target.Route=RunRoute.WithBattles(target.Route,target.Battles);
    }
}
