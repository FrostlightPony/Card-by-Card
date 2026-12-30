using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

// Process runs on the executing peer as well as on the sender. Its async
// continuations inherit this scope. The caller never inherits it on return.
// Opening a scope alone creates no record, including on failed commands.
[HarmonyPatch]
internal static class CommandCapture
{
    private sealed record Scope(Player Player,BattleLedger? Battle,string Kind,CommandVisit Action)
    {
        internal string Account=>CommandSource.Account(PlayerId(Player));
    }

    private static readonly AsyncLocal<Scope?> Active=new();
    private static readonly Dictionary<Type,string> Kinds=new()
    {
        [typeof(KillConsoleCmd)]="kill",[typeof(WinConsoleCmd)]="win",[typeof(TravelConsoleCmd)]="travel",
        [typeof(DieConsoleCmd)]="die",[typeof(RemoveCardConsoleCmd)]="remove_card",
        [typeof(FightConsoleCmd)]="fight",[typeof(EventConsoleCmd)]="event",[typeof(RoomConsoleCmd)]="room",
        [typeof(ActConsoleCmd)]="act",[typeof(AncientConsoleCmd)]="ancient",
        [typeof(DamageConsoleCmd)]="damage",[typeof(BlockConsoleCmd)]="block",
        [typeof(HealConsoleCmd)]="heal",[typeof(DrawConsoleCmd)]="draw",
        [typeof(StarsConsoleCmd)]="stars",[typeof(EnergyConsoleCmd)]="energy",
        [typeof(ApplyPowerConsoleCmd)]="power",[typeof(GodModeConsoleCmd)]="power",
        [typeof(UpgradeCardConsoleCmd)]="cardUpgraded",[typeof(EnchantConsoleCmd)]="cardEnchanted",
        [typeof(AfflictConsoleCmd)]="cardAfflicted",[typeof(GoldConsoleCmd)]="gold",
        [typeof(RelicConsoleCmd)]="relic",[typeof(PotionConsoleCmd)]="potion"
    };

    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach(var type in Kinds.Keys)
            yield return AccessTools.DeclaredMethod(type,nameof(CardConsoleCmd.Process));
    }
    private static void Prefix(object __instance,Player __0,string[] __1,out Scope? __state)
    {
        __state=Active.Value;
        Active.Value=null;
        if(__0==null || !Kinds.TryGetValue(__instance.GetType(),out var kind))return;
        string verb=__instance is GodModeConsoleCmd?"godmode":kind switch
        {
            "cardUpgraded"=>"upgrade","cardEnchanted"=>"enchant","cardAfflicted"=>"afflict",_=>kind
        };
        int count=verb switch
        {
            "power" or "enchant" or "afflict"=>3,
            "fight" or "ancient" or "damage" or "heal" or "block" or "remove_card" or "relic"=>2,
            "travel" or "godmode" or "die"=>0,_=>1
        };
        Begin(__0,kind,Action(__0,verb,__1,count));
    }
    internal static CommandVisit Action(Player player,string verb,string[] args,int count)
    {
        // Persist only the command's bounded, structured arguments, never console input.
        var words=args.Take(count).TakeWhile(s=>s.Length is >0 and <=128 &&
            s.All(c=>char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or ':' or '+'));
        return new(PlayerId(player),string.Join(" ",words.Prepend(verb))) {ExecutionId=Guid.NewGuid().ToString("N")};
    }
    private static void Begin(Player player,string kind,CommandVisit action)
    {
        Active.Value=new(player,Current,kind,action);
        if(Current is {} ledger)ledger.ActiveCommand=For;
    }
    internal static CommandVisit? For(string account)=>Active.Value is {} scope && scope.Account==account &&
        ReferenceEquals(scope.Battle,Current)?scope.Action:null;
    internal static CommandVisit? Execution=>Active.Value?.Action;
    private static void Finalizer(Scope? __state)=>Active.Value=__state;

    // A toggled God Mode can reapply powers at the start of a later fight.
    [HarmonyPatch]
    private static class Reapply
    {
        private static IEnumerable<MethodBase> TargetMethods()=>AccessTools.GetDeclaredMethods(typeof(GodModeConsoleCmd))
            .Where(m=>m.Name is "EnableGodMode" or "DisableGodMode");
        private static void Prefix(Player __0,MethodBase __originalMethod,out Scope? __state)
        {
            __state=Active.Value;
            string action=__originalMethod.Name=="DisableGodMode"?"godmode off":__state==null?"godmode":"godmode on";
            Begin(__0,"power",Action(__0,action,[],0));
        }
        private static void Finalizer(Scope? __state)=>Active.Value=__state;
    }

    private static readonly ConditionalWeakTable<MapPointRoomHistoryEntry,CommandVisit> Visits=new();
    private static readonly ConditionalWeakTable<MapPointRoomHistoryEntry,CommandVisit> ActArrivals=new();
    private sealed class Moves
    {
        internal CommandVisit? Enabled;
        internal (int Act,MapCoord Target,CommandVisit Action)? Click;
        internal (int Act,CommandVisit Action)? NextAct;
    }
    private static readonly ConditionalWeakTable<IRunState,Moves> Movement=new();
    private static void Postfix(MegaCrit.Sts2.Core.DevConsole.CmdResult __result)
    {
        if(!__result.success || Active.Value is not {Kind:"travel"} scope || scope.Player.RunState is not {} run)return;
        var moves=Movement.GetOrCreateValue(run);
        moves.Enabled=NMapScreen.Instance?.IsDebugTravelEnabled==true?scope.Action:null;
        moves.Click=null;
    }
    [HarmonyPatch(typeof(NMapScreen),"OnMapPointSelectedLocally")]
    private static class SelectedPoint
    {
        private static void Prefix(NMapScreen __instance,NMapPoint __0,RunState ____runState)
        {
            if(____runState==null || !Movement.TryGetValue(____runState,out var moves))return;
            moves.Click=null;
            // A vote alone cannot prove whose selection moved the party.
            if(____runState.Players.Count==1 && __instance.IsDebugTravelEnabled && moves.Enabled is {} enabled &&
                __0.State==MapPointState.Untravelable)
                moves.Click=(____runState.CurrentActIndex,__0.Point.coord,enabled);
        }
    }
    [HarmonyPatch(typeof(RunManager),nameof(RunManager.EnterAct))]
    private static class EnteringAct
    {
        private static void Prefix(int __0)
        {
            if(Active.Value is {Kind:"act"} scope && scope.Player.RunState is {} run)
                Movement.GetOrCreateValue(run).NextAct=(__0,scope.Action);
        }
    }
    internal static void Enter(IRunState run,MapPointRoomHistoryEntry visit)
    {
        if(Visits.TryGetValue(visit,out _))return;
        CommandVisit? action=Active.Value is {Kind:"fight" or "event" or "room" or "ancient"} scope &&
            ReferenceEquals(run,scope.Player.RunState)?scope.Action:null;
        if(Movement.TryGetValue(run,out var moves))
        {
            if(moves.Click is {} click && click.Act==run.CurrentActIndex && run.CurrentMapCoord==click.Target)
                action??=click.Action;
            if(moves.NextAct is {} act && act.Act==run.CurrentActIndex)ActArrivals.AddOrUpdate(visit,act.Action);
            moves.Click=null;
            moves.NextAct=null;
        }
        if(action!=null)Visits.Add(visit,action);
    }
    internal static CommandVisit? Visit(MapPointRoomHistoryEntry visit)=>Visits.TryGetValue(visit,out var value)?value:null;

    internal static CommandVisit? Act(MapPointRoomHistoryEntry visit)=>ActArrivals.TryGetValue(visit,out var action)?action:null;
    internal static CommandVisit? End()=>Active.Value is {Kind:"win" or "die"} scope && scope.Action.Command!="win run" &&
        scope.Battle==Current?scope.Action:null;
    internal static CommandVisit? Outcome(bool won)=>Active.Value is {} scope &&
        ReferenceEquals(scope.Player.RunState,RunIdentity.selectedRun) &&
        (won?scope.Action.Command=="win run":scope.Kind=="die")?scope.Action:null;

    internal static string? Provider(string kind)=>Active.Value is {} scope && scope.Kind==kind &&
        ReferenceEquals(scope.Battle,Current) && Frame?.Model==null && Trigger()==null?scope.Account:null;

    internal static (string? Issuer,string? Kind) HealthChange(int before,int after)
    {
        if(Active.Value is not {} scope || Provider(scope.Kind)==null)return default;
        return (scope.Kind is "kill" or "win" or "die" && before>0 && after==0 ||
            scope.Kind=="damage" && before>after || scope.Kind=="heal" && after>before)
            ?(PlayerId(scope.Player),scope.Kind):default;
    }

    internal static bool Item(Player recipient,string metric,int amount,PotionModel? potion=null,RelicModel? relic=null)
    {
        string kind=metric switch
        {
            "goldGained" or "goldLost"=>"gold","relicGained" or "relicRemoved"=>"relic",
            "potionGained"=>"potion","heal"=>"heal",_=>""
        };
        if(amount<=0 || Provider(kind) is not {} account || Active.Value is not {} scope ||
            !ReferenceEquals(recipient.RunState,scope.Player.RunState) || RoomCapture.RoomSource(recipient.RunState,true)!=null)return false;
        if(relic!=null && metric=="relicGained")CommandInventory.Remember(relic,scope.Action);
        var entry=new StatEntry {PlayerId=account,Source=CommandSource.Id,RecipientId=PlayerId(recipient),CommandAction=scope.Action,
            Metric=metric,Amount=amount,Potion=potion==null?null:PotionCapture.PotionFace(potion),RelicId=relic==null?null:SourceId(relic),
            SourceInstanceId=relic==null?null:CommandInventory.Origin(relic)?.ExecutionId};
        if(Current is {} ledger && state!=null && ReferenceEquals(state,recipient.Creature.CombatState))
        {
            if(ledger.CurrentRound is int round)entry.AppliedByRound=new(){{round,amount}};
            ledger.Report.Entries.Add(entry);
            ModRuntime.Touch();
        }
        else if(recipient.RunState is {} run)
            RoomCapture.SaveRoomEffect(run,room=>(room.CommandEffects??=[]).Add(entry));
        return true;
    }
}
