using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class SettledRuleCapture
{
    private static void SettledResource(AbstractModel? source,Player player,string metric,int amount,PotionModel? potion=null,RelicModel? relic=null)
    {
        if(source==null && CommandCapture.Item(player,metric,amount,potion,relic))return;
        if(amount<=0 || source==null || Owner(source)?.RunState!=player.RunState)return;
        if(state!=null && ReferenceEquals(state,player.Creature.CombatState))RuleContributionCapture.RuleAmount(source,metric,amount,Trigger(),player);
        else if(source is CardModel or RelicModel or PotionModel)RuleContributionCapture.RoomMetric(source,player,metric,amount,source is PotionModel?potion:null,relic==null?null:SourceId(relic));
    }

    internal sealed class GoldReceipt(Player player)
    {
        public readonly Player Player=player;
        public readonly List<RuleContributionCapture.Adjustment> Steps=new();
        public int Gained;
        public readonly int Before=player.Gold;
        public readonly BattleLedger? Ledger=state==null?null:Current;
        public readonly AbstractRoom? Room=player.RunState?.CurrentRoom;
        public int Expected;
        private int changes;
        public bool SingleChange;
        public void Changed()
        {
            // A concurrent or nested command on the same player makes the
            // starting balance unsuitable for recovering this receipt.
            SingleChange=++changes==1 && ReferenceEquals(GoldReceiptScope.Value,this);
        }
    }
    internal static readonly AsyncLocal<GoldReceipt?> GoldReceiptScope=new();
    [HarmonyPatch(typeof(PlayerCmd),nameof(PlayerCmd.GainGold))]
    private static class NativeGoldGain
    {
        private static void Prefix(Player __1,out GoldReceipt? __state)
        {
            __state=GoldReceiptScope.Value;
            var receipt=new GoldReceipt(__1);
            GoldReceiptScope.Value=receipt;
            __1.GoldChanged+=receipt.Changed;
        }
        private static void Postfix(ref Task __result)
        {
            if(GoldReceiptScope.Value is {} receipt)__result=Settle(__result,receipt);
        }
        private static async Task Settle(Task native,GoldReceipt receipt)
        {
            try { await native; }
            finally { receipt.Player.GoldChanged-=receipt.Changed; }
            if(receipt.Steps.Count==0 || receipt.Steps[^1].After!=receipt.Gained)return;
            Observe(()=>
            {
                foreach(var step in receipt.Steps)SettledResource(step.Model,receipt.Player,
                    step.After>step.Before?"goldBonus":"goldDenied",Math.Abs(step.After-step.Before));
            });
        }
        private static void Finalizer(GoldReceipt? __state,Exception? __exception)
        {
            if(__exception!=null && GoldReceiptScope.Value is {} receipt && !ReferenceEquals(receipt,__state))
                receipt.Player.GoldChanged-=receipt.Changed;
            GoldReceiptScope.Value=__state;
        }
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterModifyingGoldGained))]
    private static class GoldAmountResolved
    {
        private static void Prefix(Player __3,decimal __4)
        {
            if(GoldReceiptScope.Value is {} receipt && ReferenceEquals(receipt.Player,__3) && __4 is >=1 and <=int.MaxValue)
                receipt.Expected=(int)__4;
        }
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterGoldGained))]
    private static class GoldReceived
    {
        private static void Prefix(Player __1)
        {
            // GoldChanged has no amount. Only recover a single, confirmed write
            // before any post-gain effects can change the balance again.
            if(GoldReceiptScope.Value is not {Gained:0,SingleChange:true,Expected:>0} receipt ||
                !ReferenceEquals(receipt.Ledger,state==null?null:Current) ||
                !ReferenceEquals(receipt.Room,__1.RunState?.CurrentRoom) ||
                !ReferenceEquals(receipt.Player,__1) || __1.Gold-receipt.Before!=receipt.Expected)return;
            receipt.Gained=receipt.Expected;
            Observe(()=>RuleContributionCapture.ChangedResource(__1,receipt.Gained,"goldGained","goldLost"));
        }
    }
    internal static void GoldAdjusted(AbstractModel __instance,Player __0,decimal __1,decimal __result)
    {
        if(GoldReceiptScope.Value is {} receipt && ReferenceEquals(__0,receipt.Player) && (int)__1!=(int)__result)
            receipt.Steps.Add(new(__instance,(int)__1,(int)__result));
    }

    private sealed record Procurement(PotionModel Potion,Player Player)
    {
        internal AbstractModel? Blocker;
    }
    private static readonly AsyncLocal<Procurement?> Procuring=new();
    internal static void RefusedPotion(AbstractModel __instance,PotionModel __0,Player __1,bool __result)
    {
        if(!__result && Procuring.Value is {} p && ReferenceEquals(p.Potion,__0) && ReferenceEquals(p.Player,__1))p.Blocker=__instance;
    }
    [HarmonyPatch(typeof(PotionCmd),nameof(PotionCmd.TryToProcure),[typeof(PotionModel),typeof(Player),typeof(int)])]
    private static class PotionAttempt
    {
        private static void Prefix(PotionModel __0,Player __1,out Procurement? __state)
        {
            __state=Procuring.Value;
            Procuring.Value=new(__0,__1);
        }
        private static void Postfix(ref Task<PotionProcureResult> __result)
        {
            if(Procuring.Value is {} attempt)__result=Finish(__result,attempt);
        }
        private static async Task<PotionProcureResult> Finish(Task<PotionProcureResult> native,Procurement attempt)
        {
            var result=await native;
            if(!result.success && result.failureReason==PotionProcureFailureReason.NotAllowed)
                Observe(()=>SettledResource(attempt.Blocker,attempt.Player,"potionRefused",1));
            return result;
        }
        private static void Finalizer(Procurement? __state)=>Procuring.Value=__state;
    }
    [HarmonyPatch(typeof(Player),"AddPotionInternal")]
    private static class PotionDelivered
    {
        private static void Postfix(Player __instance,PotionModel __0,MegaCrit.Sts2.Core.Entities.Potions.PotionProcureResult __result)
        {
            if(__result.success && __instance.Potions.Contains(__0))
                Observe(()=>SettledResource(Frame?.Model??ResourceCapture.RoomEffectSource.Value,__instance,"potionGained",1,__0));
        }
    }

    [HarmonyPatch(typeof(Player),"AddRelicInternal")]
    private static class RelicDelivered
    {
        private static void Prefix(Player __instance,RelicModel __0,out bool __state)=>__state=__instance.Relics.Contains(__0);
        private static void Postfix(Player __instance,RelicModel __0,bool __state)
        {
            var source=Frame?.Model??ResourceCapture.RoomEffectSource.Value;
            if(!__state && !ReferenceEquals(source,__0) && __instance.Relics.Contains(__0))
                Observe(()=>SettledResource(source,__instance,"relicGained",1,relic:__0));
        }
    }

    [HarmonyPatch(typeof(Player),"RemoveRelicInternal")]
    private static class RelicTaken
    {
        private static void Prefix(Player __instance,RelicModel __0,out bool __state)=>__state=__instance.Relics.Contains(__0);
        private static void Postfix(Player __instance,RelicModel __0,bool __state)
        {
            if(__state && !__instance.Relics.Contains(__0))
                Observe(()=>
                {
                    SettledResource(Frame?.Model??ResourceCapture.RoomEffectSource.Value,__instance,"relicRemoved",1,relic:__0);
                    CommandInventory.Forget(__0);
                });
        }
    }

    [HarmonyPatch(typeof(Player),"MeltRelicInternal")]
    private static class RelicMelted
    {
        private static void Prefix(RelicModel __0,out bool __state)=>__state=__0.IsMelted;
        private static void Postfix(Player __instance,RelicModel __0,bool __state)
        {
            if(!__state && __0.IsMelted)Observe(()=>SettledResource(Frame?.Model??ResourceCapture.RoomEffectSource.Value,__instance,"relicMelted",1));
        }
    }

    internal static readonly ConditionalWeakTable<Creature,AbstractModel> PetSources=new();
    [HarmonyPatch(typeof(PlayerCombatState),"AddPetInternal")]
    private static class PetAdded
    {
        private static void Prefix(PlayerCombatState __instance,Creature __0,out bool __state)=>__state=__instance.Pets.Contains(__0);
        private static void Postfix(PlayerCombatState __instance,Creature __0,bool __state)
        {
            if(!__state && __instance.Pets.Contains(__0) && __0.PetOwner is {} owner &&
                (Frame?.Model??ResourceCapture.RoomEffectSource.Value) is {} source)
                Observe(()=>
                {
                    PetSources.AddOrUpdate(__0,source);
                    SettledResource(source,owner,"petAdded",1);
                });
        }
    }

    [HarmonyPatch(typeof(PlayerCombatState),nameof(PlayerCombatState.LoseEnergy))]
    private static class EnergyLost
    {
        private static void Prefix(PlayerCombatState __instance,out int __state)=>__state=__instance.Energy;
        private static void Postfix(PlayerCombatState __instance,int __state)
        {
            if(RuleContributionCapture.Paying.Value==null && state?.Players.FirstOrDefault(p=>ReferenceEquals(p.PlayerCombatState,__instance)) is {} owner)
                Observe(()=>SettledResource(Frame?.Model??Trigger(),owner,"energyLost",__state-__instance.Energy));
        }
    }

    [HarmonyPatch(typeof(CreatureCmd),nameof(CreatureCmd.SetCurrentHp))]
    private static class HealthSet
    {
        private static void Prefix(Creature __0,out int __state)=>__state=__0.CurrentHp;
        private static void Postfix(Creature __0,int __state)
        {
            var source=Frame?.Model??ResourceCapture.RoomEffectSource.Value;
            int delta=__0.CurrentHp-__state;
            if(delta!=0 && source!=null && Owner(source) is {} provider)
                Observe(()=>SettledResource(source,PlayerOf(__0)??provider,delta>0?"hpSetUp":"hpSetDown",Math.Abs(delta)));
        }
    }

    [HarmonyPatch(typeof(Creature),nameof(Creature.LoseBlockInternal))]
    private static class RemovedBlock
    {
        private static void Prefix(Creature __instance,out int __state)=>__state=__instance.Block;
        private static void Postfix(Creature __instance,int __state)
        {
            if(DamageCapture.Pass.Value==null && (Frame?.Model??Trigger()) is {} source && Owner(source) is {} provider)
                Observe(()=>SettledResource(source,PlayerOf(__instance)??provider,"blockRemoved",__state-__instance.Block));
        }
    }

    // Keep the last writer of each changed map feature until the game confirms the final map.
    internal sealed record MapFeature(MapCoord Point,MapCoord? Destination=null);
    internal sealed record MapEdit(string? Original,string? Value,AbstractModel Source);
    internal sealed class MapEvidence
    {
        public Dictionary<MapFeature,MapEdit> Edits {get;}=new();
        public List<StatEntry> Settled {get;}=new();
    }
    internal static readonly ConditionalWeakTable<IRunState,Dictionary<int,MapEvidence>> MapChanges=new();
    private static Dictionary<MapFeature,string> MapFeatures(ActMap map)
    {
        var features=new Dictionary<MapFeature,string>();
        foreach(var point in map.GetAllMapPoints())
        {
            features[new(point.coord)]=point.PointType.ToString();
            foreach(var child in point.Children)features[new(point.coord,child.coord)]="edge";
        }
        return features;
    }
    internal static void BeforeMapRule(ActMap __1,out Dictionary<MapFeature,string> __state)=>__state=MapFeatures(__1);
    internal static void AfterMapRule(AbstractModel __instance,IRunState __0,int __2,ActMap __result,Dictionary<MapFeature,string> __state)
    {
        if(Owner(__instance)?.RunState!=__0)return;
        var acts=MapChanges.GetOrCreateValue(__0);
        if(!acts.TryGetValue(__2,out var evidence))acts[__2]=evidence=new();
        var after=MapFeatures(__result);
        foreach(var key in __state.Keys.Union(after.Keys))
        {
            var before=__state.GetValueOrDefault(key);
            var value=after.GetValueOrDefault(key);
            if(before==value)continue;
            var original=evidence.Edits.TryGetValue(key,out var previous) && previous.Value==before?previous.Original:before;
            if(original==value)evidence.Edits.Remove(key);
            else evidence.Edits[key]=new(original,value,__instance);
        }
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterMapGenerated))]
    private static class GeneratedMapSettled
    {
        private static void Prefix(IRunState __0,ActMap __1,int __2)=>Observe(()=>
        {
            if(!MapChanges.TryGetValue(__0,out var acts) || !acts.TryGetValue(__2,out var evidence) || evidence.Edits.Count==0)return;
            var final=MapFeatures(__1);
            evidence.Settled.Clear();
            foreach(var group in evidence.Edits.Where(e=>final.GetValueOrDefault(e.Key)==e.Value.Value).GroupBy(e=>
                (e.Value.Source,Metric:e.Key.Destination!=null?(e.Value.Value==null?"mapLinkRemoved":"mapLinkAdded"):
                e.Value.Value==null?"mapRoomRemoved":e.Value.Original==null?"mapRoomAdded":"mapRoomChanged")))
            {
                var (source,metric)=group.Key;
                evidence.Settled.Add(new() {Source=SourceId(source),PlayerId=PlayerId(Owner(source)!),Metric=metric,Amount=group.Count(),
                    SourceInstanceId=source is CardModel card?DeckCapture.Identity(card).Id:null});
            }
            evidence.Edits.Clear();
        });
    }

    [HarmonyPatch(typeof(CardPileCmd),nameof(CardPileCmd.ShuffleIfNecessary))]
    private static class AutomaticShuffle
    {
        internal static readonly System.Threading.AsyncLocal<bool> Active=new();
        private static void Prefix(out bool __state){__state=Active.Value;Active.Value=true;}
        private static void Finalizer(bool __state)=>Active.Value=__state;
    }
    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterShuffle))]
    private static class SettledShuffle
    {
        private static void Prefix(Player __2)
        {
            if(CardCapture.ShufflingPiles.Value is {} positions && __2.PlayerCombatState?.DrawPile.Cards is {} cards)
                foreach(var model in positions.Where(p=>p.Key<cards.Count && ReferenceEquals(p.Value.Final,cards[p.Key]))
                    .Select(p=>p.Value.Source).Distinct())
                    Observe(()=>RuleContributionCapture.RuleAmount(model,"shuffleOrder",1,Trigger(),__2));
            if(!AutomaticShuffle.Active.Value && (Frame?.Model??Trigger()) is {} source)
                Observe(()=>RuleContributionCapture.RuleAmount(source,"shuffle",1,Trigger(),__2));
        }
    }

    private sealed class EventChange
    {
        internal ModelId? Original;
        internal ModelId? Final;
        internal AbstractModel? Source;
    }
    [ThreadStatic] private static EventChange? buildingRoom;
    private static readonly ConditionalWeakTable<AbstractRoom,AbstractModel> ReplacedEvents=new();

    [HarmonyPatch(typeof(RunManager),"CreateRoom")]
    private static class EventRoomCreated
    {
        private static void Prefix(out EventChange? __state){__state=buildingRoom;buildingRoom=new();}
        private static void Postfix(AbstractRoom __result)
        {
            if(__result is EventRoom room && buildingRoom is {Source:{} source,Final:{} final} &&
                room.ModelId==final && buildingRoom.Original!=final)ReplacedEvents.AddOrUpdate(room,source);
        }
        private static void Finalizer(EventChange? __state)=>buildingRoom=__state;
    }
    internal static void EventChanged(AbstractModel __instance,EventModel __0,EventModel __result)
    {
        if(buildingRoom is not {} change || __result.Id==__0.Id)return;
        change.Original??=__0.Id;
        change.Final=__result.Id;
        change.Source=__instance;
    }

    [ThreadStatic] private static Dictionary<Player,AbstractModel>? treasureRound;
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Multiplayer.Game.TreasureRoomRelicSynchronizer),"BeginRelicPicking")]
    private static class TreasureRoundStarted
    {
        private static void Prefix(out Dictionary<Player,AbstractModel>? __state){__state=treasureRound;treasureRound=new();}
        private static void Postfix()
        {
            if(treasureRound==null)return;
            foreach(var (player,source) in treasureRound)
                if(player.RunState.CurrentRoom is TreasureRoom)Observe(()=>RuleContributionCapture.RoomMetric(source,player,"treasureBlocked",1));
        }
        private static void Finalizer(Dictionary<Player,AbstractModel>? __state)=>treasureRound=__state;
    }
    internal static void TreasureRefused(AbstractModel __instance,Player __0,bool __result)
    {
        if(!__result)treasureRound?.TryAdd(__0,__instance);
    }

    private sealed record RoomRoll(IRunState Run)
    {
        internal readonly Dictionary<RoomType,(AbstractModel Source,bool Added)> Changes=new();
        internal RoomType Result;
        internal HashSet<RoomType>? Baseline;
    }
    [ThreadStatic] private static RoomRoll? rollingRoom;
    private static readonly ConditionalWeakTable<IRunState,RoomRoll> RoomRolls=new();
    private static readonly ConditionalWeakTable<MegaCrit.Sts2.Core.Runs.History.MapPointHistoryEntry,object> MarkedVisits=new();

    [HarmonyPatch(typeof(UnknownMapPointOdds),nameof(UnknownMapPointOdds.Roll))]
    private static class NativeRoomRoll
    {
        private static void Prefix(IRunState __1,out RoomRoll? __state){__state=rollingRoom;rollingRoom=new(__1);}
        private static void Postfix(RoomType __result)
        {
            if(rollingRoom is not {} roll)return;
            roll.Result=__result;
            RoomRolls.AddOrUpdate(roll.Run,roll);
        }
        private static void Finalizer(RoomRoll? __state)=>rollingRoom=__state;
    }
    internal static void BeforeRoomPool(IReadOnlySet<RoomType> __0,out HashSet<RoomType>? __state)
        =>__state=rollingRoom==null?null:__0.ToHashSet();
    internal static void AfterRoomPool(AbstractModel __instance,IReadOnlySet<RoomType> __result,HashSet<RoomType>? __state)
    {
        if(rollingRoom is not {} roll || __state==null)return;
        roll.Baseline??=__state;
        foreach(var room in __state.Except(__result).Concat(__result.Except(__state)))
        {
            bool added=__result.Contains(room);
            if(added==roll.Baseline.Contains(room))roll.Changes.Remove(room);
            else roll.Changes[room]=(__instance,added);
        }
    }
    internal static void ConfirmRoomRules(RunState run)
    {
        if(run.CurrentRoomCount!=1 || run.CurrentMapPointHistoryEntry is not {} history || run.CurrentMapPoint is not {} point ||
            MarkedVisits.TryGetValue(history,out _))return;
        MarkedVisits.Add(history,new());
        if(run.CurrentRoom is EventRoom room && ReplacedEvents.TryGetValue(room,out var provider) && Owner(provider) is {} eventOwner)
            RuleContributionCapture.RoomMetric(provider,eventOwner,"eventReplaced",1);
        foreach(var source in point.Quests.Distinct())
            if(source is CardModel or RelicModel && Owner(source) is {} owner)RuleContributionCapture.RoomMetric(source,owner,"questVisit",1);
        if(!RoomRolls.TryGetValue(run,out var roll))return;
        RoomRolls.Remove(run);
        if(point.PointType!=MapPointType.Unknown || run.CurrentRoom?.RoomType!=roll.Result)return;
        foreach(var group in roll.Changes.Values.GroupBy(s=>s))
            if(Owner(group.Key.Source) is {} owner)
                RuleContributionCapture.RoomMetric(group.Key.Source,owner,group.Key.Added?"roomTypeAdded":"roomTypeRemoved",group.Count());
    }

    [HarmonyPatch(typeof(PlayerCmd),nameof(PlayerCmd.CompleteQuest))]
    private static class QuestSettled
    {
        private static int Count(CardModel card)=>card.Owner.RunState.CurrentMapPointHistoryEntry?.GetEntry(card.Owner.NetId)
            .CompletedQuests.Count(id=>id==card.Id)??0;
        private static void Prefix(CardModel __0,out int __state)=>__state=Count(__0);
        private static void Postfix(CardModel __0,int __state)=>Observe(()=>
        {
            if(Count(__0)>__state)RuleContributionCapture.RoomMetric(__0,__0.Owner,"questComplete",1);
        });
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterForge))]
    private static class Forged
    {
        private static void Prefix(decimal __1,Player __2,AbstractModel? __3)
        {
            if((__3??Frame?.Model??Trigger()) is {} source)Observe(()=>RuleContributionCapture.RuleAmount(source,"forge",__1,Trigger(),__2));
            else if(__1>0 && MechanismCapture.Resource(__2,"forge") is {} mod)
                Observe(()=>RecordEffect(PlayerId(__2),mod,"","forge",__1));
        }
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterPreventingDeath))]
    private static class DeathPrevented
    {
        private static void Prefix(AbstractModel __2,Creature __3)=>Observe(()=>
        {
            if(PlayerOf(__3) is not {} player)return;
            if(state!=null)
            {
                if(__3.Player!=null && Current?.Report.Players.Find(p=>p.Id==PlayerId(player))?.Life is {} life)
                    life.DeathsPrevented++;
                RuleContributionCapture.RuleAmount(__2,"deathPrevented",1,Trigger(),player);
            }
            else if(__2 is RelicModel or CardModel)RuleContributionCapture.RoomMetric(__2,player,"deathPrevented",1);
        });
    }

    private static readonly ConditionalWeakTable<Player,AbstractModel> ExtraTurnSources=new();
    internal static void ExtraTurnAllowed(AbstractModel __instance,Player __0,bool __result)
    {
        if(__result)ExtraTurnSources.AddOrUpdate(__0,__instance);
    }
    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterTakingExtraTurn))]
    private static class ExtraTurnSettled
    {
        private static void Prefix(Player __1,object[] __args)
        {
            var model=__args.LastOrDefault() as AbstractModel??(ExtraTurnSources.TryGetValue(__1,out var allowed)?allowed:null);
            ExtraTurnSources.Remove(__1);
            if(model!=null)Observe(()=>RuleContributionCapture.RuleAmount(model,"extraTurn",1,null,__1));
        }
    }

    // Both releases run the same observer list. Earlier releases have no arrow notifications.
    [HarmonyPatch]
    private static class ProjectileSettled
    {
        private static IEnumerable<MethodBase> TargetMethods()=>typeof(Hook).GetMethods().Where(m=>
            m.Name is "AfterArrowShot" or "AfterArrowImpaled" or "AfterArrowDislodged");
        private static bool Prepare()=>TargetMethods().Any();
        private static void Prefix(MethodBase __originalMethod,CardModel? __4)
        {
            if((Frame?.Model??__4??Trigger()) is not {} source)return;
            string metric=__originalMethod.Name switch {"AfterArrowShot"=>"arrowShot","AfterArrowImpaled"=>"arrowImpaled",_=>"arrowDislodged"};
            Observe(()=>RuleContributionCapture.RuleAmount(source,metric,1,__4));
        }
    }
}
