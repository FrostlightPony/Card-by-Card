using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.TreasureRelicPicking;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class RoomCapture
{
    private static readonly ConditionalWeakTable<MapPointHistoryEntry,Dictionary<int,List<RouteRewardReport>>> SeenTreasure=new();

    private static List<RouteRewardReport> SavedTreasureRewards(MapPointHistoryEntry point,int room) =>
        SeenTreasure.TryGetValue(point,out var rooms) && rooms.TryGetValue(room,out var rewards)?rewards.ToList():new();

    private static Dictionary<int,List<RouteRewardReport>>? TreasureRooms(out int room)
    {
        room=-1;
        if(RunManager.Instance.DebugOnlyGetState() is not {CurrentRoom:TreasureRoom,CurrentMapPointHistoryEntry:{} point})
            return null;
        room=point.Rooms.FindLastIndex(r=>r.RoomType==RoomType.Treasure);
        return room<0?null:SeenTreasure.GetOrCreateValue(point);
    }

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer),nameof(TreasureRoomRelicSynchronizer.BeginRelicPicking))]
    private static class TreasureOffered
    {
        private static void Postfix(TreasureRoomRelicSynchronizer __instance)=>Observe(()=>
        {
            if(TreasureRooms(out int room) is not {} rooms || __instance.CurrentRelics is not {Count:>0} relics)return;
            rooms.TryAdd(room,relics.Select(r=>new RouteRewardReport("RelicReward",new(),1,
                r.Id.ToString(),RouteRewardStatus.Offered,[])).ToList());
            SyncRoute();
        });
    }

    [HarmonyPatch(typeof(TreasureRoomRelicSynchronizer),"AwardRelics")]
    private static class TreasureSettled
    {
        // The newer game adds a boolean to this native event. Both versions carry
        // the same awarded relic and recipient in each result.
        private static readonly EventInfo Awarded=typeof(TreasureRoomRelicSynchronizer)
            .GetEvent(nameof(TreasureRoomRelicSynchronizer.RelicsAwarded))!;

        private static void Prefix(TreasureRoomRelicSynchronizer __instance,out Delegate? __state)
        {
            __state=null;
            if(TreasureRooms(out int room) is not {} rooms)return;
            var offered=__instance.CurrentRelics?.ToArray()??[];
            void Record(List<RelicPickingResult> results)=>Observe(()=>
            {
                var rewards=new List<RouteRewardReport>();
                var pending=results.Where(r=>r.relic!=null).ToList();
                foreach(var relic in offered)
                {
                    int found=pending.FindIndex(r=>ReferenceEquals(r.relic,relic));
                    if(found<0)found=pending.FindIndex(r=>r.relic.Id==relic.Id);
                    if(found<0)rewards.Add(new("RelicReward",new(),1,relic.Id.ToString(),RouteRewardStatus.Skipped,[]));
                    else
                    {
                        rewards.Add(Reward(pending[found]));
                        pending.RemoveAt(found);
                    }
                }
                rewards.AddRange(pending.Select(Reward));
                rooms[room]=rewards;
                SyncRoute();
            });
            __state=Awarded.EventHandlerType==typeof(Action<List<RelicPickingResult>>)
                ? (Action<List<RelicPickingResult>>)Record
                : (Action<List<RelicPickingResult>,bool>)((results,_)=>Record(results));
            Awarded.AddEventHandler(__instance,__state);
        }

        private static RouteRewardReport Reward(RelicPickingResult result)=>new("RelicReward",new(),1,
            result.relic.Id.ToString(),result.player==null?RouteRewardStatus.Skipped:RouteRewardStatus.Claimed,[])
            {RecipientId=result.player==null?"":PlayerId(result.player)};

        private static void Finalizer(TreasureRoomRelicSynchronizer __instance,Delegate? __state)
        {
            if(__state!=null)Awarded.RemoveEventHandler(__instance,__state);
        }
    }
}
