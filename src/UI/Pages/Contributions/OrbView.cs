using CombatStatistics.Application.Reports;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    private static string OrbOwner(BattleReport battle,string id)=>
        battle.Players.Find(p=>p.Id==id) is {} player?MemberName(battle.Players,player):id;

    private static string OrbSlot(int? slot)=>slot is {} position?ModText.Get("orbs.slotFormat", position):"";

    private static string OrbTitle(BattleReport battle,OrbInstanceReport orb)=>
        Display([battle],orb.PlayerId,orb.ModelId)+" "+orb.Id;

    private static string OrbSourceName(BattleReport battle,OrbCause? cause)=>cause==null?ModText.Get("common.unknownSource"):
        cause.Card is {} face?UtilityCardName(face,face.CardId,face.UpgradeLevel):Display([battle],cause.PlayerId,cause.Source);

    private static string OrbCauseName(BattleReport battle,OrbCause? cause)
    {
        if(cause==null)return ModText.Get("common.unknownSource");
        string name=OrbSourceName(battle,cause);
        string play=CardEventGroups.Action(battle,cause.PlayId,cause.Source,cause.PlayerId);
        string trigger=cause.TriggerPlayId.Length>0 && cause.TriggerPlayId!=cause.PlayId?
            CardEventGroups.Action(battle,cause.TriggerPlayId,cause.Source,cause.PlayerId):"";
        return CardEventGroups.Join(OrbOwner(battle,cause.PlayerId),name,play,trigger);
    }

    private static IEnumerable<string> OrbCauseLines(BattleReport battle,string label,OrbCause? cause)
    {
        yield return label+"  "+OrbCauseName(battle,cause);
        if(cause?.Origins==null)yield break;
        foreach(var p in cause.Origins.Where(p=>p.Amount>0))
        {
            var played=battle.Plays.Find(c=>p.PlayId.Length>0 && c.Id==p.PlayId && c.CardId==p.Source && c.PlayerId==p.PlayerId);
            string title=played==null?Display([battle],p.PlayerId,p.Source):UtilityCardName(played.Card,played.CardId,played.UpgradeLevel);
            string source=CardEventGroups.Join(OrbOwner(battle,p.PlayerId),title,CardEventGroups.Action(battle,p.PlayId,p.Source,p.PlayerId));
            if(source.Length>0)yield return ModText.Get("common.powerOrigin")+source;
        }
    }

    private static void OrbCauseRows(VBoxContainer rows,BattleReport battle,string label,OrbCause? cause)
    {
        foreach(var line in OrbCauseLines(battle,label,cause))Text(rows,line,true);
    }

    private static string OrbReason(string reason)=>reason switch
    {
        "fullQueue"=>ModText.Get("orbs.fullQueue",GameLabels.OrbSlot),
        "turnStart"=>ModText.Get("orbs.startOfTurn"),
        "turnEnd"=>ModText.Get("orbs.endOfTurn"),
        "extraPassive"=>ModText.Get("orbs.extraPassive"),
        "card"=>ModText.Get("orbs.cardEffect"),
        "effect"=>ModText.Get("orbs.triggeredEffect"),
        _=>ModText.Get("orbs.triggerReasonUnavailable")
    };

    private static string ActivationTitle(OrbActivationReport a)=>
        CardEventGroups.Join(ModText.Get("orbs.activation",a.Id),a.Round>0?GameLabels.Turn(a.Round):"",
            a.Kind switch {OrbHistory.Evoke=>GameLabels.Evoke,OrbHistory.Passive=>ModText.Get("orbs.passive"),_=>""},
            OrbReason(a.Reason),OrbSlot(a.Slot),a.RemovedFromQueue switch {
                true=>ModText.Get("orbs.removedFromQueue",GameLabels.OrbSlot),
                false=>ModText.Get("orbs.keptInQueue",GameLabels.OrbSlot),null=>""});

    internal void DrawOrbRecords(VBoxContainer host,BattleReport battle,List<UtilityEffect> effects,bool showBattle)
    {
        var records=effects.Select(e=>e.Orb).OfType<OrbEvidence>().ToList();
        if(records.Count==0)return;
        // A single activation can be reached from both the channel and the trigger.
        var settlements=records.Select(e=>e.Settlement).OfType<OrbSettlement>()
            .DistinctBy(s=>s.Activation.Id).ToList();
        var byOrb=settlements.ToLookup(s=>s.Orb.Id);
        var orbs=records.Select(e=>e.Orb).OfType<OrbInstanceReport>().DistinctBy(o=>o.Id).ToList();
        Control? Summary(IEnumerable<OrbSettlement> results,string owner)
        {
            var totals=new List<(string,string,string)>();
            void Add(string key,decimal amount,string? icon=null)
            {
                if(amount!=0)totals.Add((icon??key,MetricName(key),N(amount)));
            }
            Add(OrbProjection.Damage,results.Sum(s=>s.Hits.Sum(hit=>hit.Blocked+hit.HpLoss)),"damage");
            Add(OrbProjection.Gained,results.Sum(s=>s.Activation.BlockGained),"blockGained");
            Add(OrbProjection.Absorbed,results.Sum(s=>s.Activation.BlockAbsorbed),"blockAbsorbed");
            Add(OrbProjection.Energy,results.Sum(s=>s.Activation.Energy),"energy");
            Add(OrbProjection.Charge,results.Sum(s=>s.Activation.Charge));
            return totals.Count==0?null:overlay.CardDetails.CardDetailSummary(0,totals.Take(2).ToList(),[battle],owner);
        }
        string scope=$"orbRecords:{effects[0].Source}:{battle.Id}";
        var types=orbs.GroupBy(o=>(o.PlayerId,o.ModelId)).ToList();
        var slots=records.Select(r=>r.Slot).OfType<OrbSlotChangeReport>().Distinct().ToList();
        void ByType(VBoxContainer rows)
        {
            foreach(var kind in types)
            {
                var (owner,model)=kind.Key;
                if(kind.Count()==1)
                {
                    DrawOrb(rows,kind.First(),false);
                    continue;
                }
                string name=Display([battle],owner,model);
                if(types.Any(g=>g.Key.ModelId==model && g.Key.PlayerId!=owner))
                    name=CardEventGroups.Join(OrbOwner(battle,owner),name);
                string label=name+" ×"+kind.Count();
                var toggle=overlay.Section(rows,$"{scope}:{owner}:{model}",label,items=>
                {
                    foreach(var orb in kind.OrderBy(o=>o.Id))DrawOrb(items,orb,true);
                },defaultOpen:false,headerIcon:UtilityArt([battle],new(owner,model)),
                    headerRight:Summary(kind.SelectMany(o=>byOrb[o.Id]),owner),viewState:utilityActionFolds,local:true);
                toggle.Name="OrbKind";
                ReportInspection.BindSourceInspection(toggle,model,art:toggle.Icon);
                toggle.SetMeta("orb_model",model);
                toggle.SetMeta("orb_count",kind.Count());
            }
            foreach(var slot in slots)
            {
                Text(rows,CardEventGroups.Join(slot.Round>0?GameLabels.Turn(slot.Round):"",OrbOwner(battle,slot.PlayerId),
                    GameLabels.OrbSlot+"  "+slot.Before+" → "+slot.After));
                OrbCauseRows(rows,battle,ModText.Get("orbs.source"),slot.Cause);
            }
        }
        if(showBattle || types.Count!=1 || slots.Count>0)
            overlay.Section(host,scope,showBattle?BattleLabel(battle):GameLabels.OrbDetails,ByType,defaultOpen:!showBattle,
                headerRight:showBattle?Summary(settlements,effects[0].Source.Owner):null,
                local:true,viewState:utilityActionFolds).Name="OrbRecords";
        else ByType(host);

        void DrawOrb(VBoxContainer rows,OrbInstanceReport orb,bool grouped)
        {
            var group=byOrb[orb.Id];
            string caption=!grouped && types.Count>1?Display([battle],orb.PlayerId,orb.ModelId):
                CardEventGroups.Join(grouped?ModText.Get("orbs.number",orb.Id):OrbTitle(battle,orb),orb.ChannelObserved && orb.Round>0?GameLabels.Turn(orb.Round):"");
            var fold=overlay.Section(rows,scope+":"+orb.Id,caption,body=>
            {
                Texture2D? Art(OrbCause? cause)=>cause==null?null:cause.Card is {} card?
                    RecordedCardArt(card,cause.Source):UtilityArt([battle],new UtilitySource(cause.PlayerId,cause.Source));
                string generatorHint=string.Join("\n",OrbCauseLines(battle,GameLabels.ChannelSource,orb.Generator));
                string location=CardEventGroups.Join(OrbOwner(battle,orb.PlayerId),OrbSlot(orb.ChannelSlot));
                var origin=new ReportDetailRow(body,CardEventGroups.Join(GameLabels.ChannelSource,OrbSourceName(battle,orb.Generator)),
                    orb.Generator==null?ReportIcons.Metric("unknownSource"):Art(orb.Generator),
                    hint:location.Length>0?location+"\n"+generatorHint:generatorHint);
                if(orb.Generator is {} generator)ReportInspection.BindSourceInspection(origin.Target,generator.Source,generator.Card);
                foreach(var settlement in group)
                {
                    var a=settlement.Activation;
                    var entry=new VBoxContainer {Name="OrbActivation_"+a.Id};
                    entry.SetMeta("orb_id",orb.Id);
                    entry.SetMeta("activation_id",a.Id);
                    body.AddChild(entry,true);
                    string hint=ActivationTitle(a);
                    if(a.Trigger!=null)hint+="\n"+string.Join("\n",OrbCauseLines(battle,ModText.Get("common.triggerSource"),a.Trigger));
                    string action=a.Kind switch {OrbHistory.Evoke=>GameLabels.Evoke,OrbHistory.Passive=>ModText.Get("orbs.passive"),_=>OrbReason(a.Reason)};
                    string title=CardEventGroups.Join(a.Round>0?GameLabels.Turn(a.Round):"",action,
                        a.Trigger==null?"":OrbSourceName(battle,a.Trigger));
                    var result=new ReportDetailRow(entry,title,Art(a.Trigger),hint:hint);
                    if(a.Trigger is {} trigger)ReportInspection.BindSourceInspection(result.Target,trigger.Source,trigger.Card);
                    int number=0;
                    foreach(var hit in settlement.Hits)
                    {
                        var line=Text(entry,CardEventGroups.Join(ModText.Get("damage.hitNumber",++number),EnemyVitalsText.ForHit(battle,hit)));
                        DrawHitOutcome(entry,hit,[battle]);
                        line.SetMeta("target_id",hit.TargetId);
                    }
                    var metrics=new List<(string Kind,string Name,string Value)>();
                    if(a.BlockGained>0 || a.BlockAbsorbed>0)
                    {
                        metrics.Add(("blockGained",GameLabels.BlockGained,N(a.BlockGained)));
                        metrics.Add(("blockAbsorbed",GameLabels.BlockAbsorbed,N(a.BlockAbsorbed)));
                    }
                    if(a.Energy>0)metrics.Add(("energy",MetricName("energy"),N(a.Energy)));
                    if(a.Charge!=0 || a.ChargeBefore.HasValue && a.ChargeAfter.HasValue)
                    {
                        string value=a.ChargeBefore is {} before && a.ChargeAfter is {} after?
                            N(before)+" → "+N(after):N(a.Charge);
                        metrics.Add((OrbProjection.Charge,ModText.Get("orbs.darkCharge",GameLabels.DarkOrb),value));
                    }
                    CardDetails.AddMetricBadges(result.Metrics,metrics,[battle],orb.PlayerId);
                }
            },defaultOpen:!grouped && orbs.Count==1 && settlements.Count<=6,headerRight:Summary(group,orb.PlayerId),
                headerIcon:grouped?null:UtilityArt([battle],new UtilitySource(orb.PlayerId,orb.ModelId)),local:true,viewState:utilityActionFolds);
            ReportInspection.BindSourceInspection(fold,orb.ModelId,art:fold.Icon);
            fold.SetMeta("orb_id",orb.Id);
        }
    }
}
