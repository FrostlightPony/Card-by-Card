using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    private static string ViewName(bool credit)=>ModText.Get(credit?"source.credit":"source.actual");

    private Control ViewSwitch()=>CreditSwitch("SourceCreditSwitch",overlay.preferences.ShowSourceCredit,value=>
    {
        if(overlay.preferences.ShowSourceCredit==value)return;
        overlay.preferences.ShowSourceCredit=value;
        ModRuntime.SavePreferences(overlay.preferences);
        overlay.refreshRequested=true;
    });

    internal static Control CreditSwitch(string name,bool credit,Action<bool> change)
    {
        var row=new HBoxContainer {Name="SourcePerspective",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        var actual=new Label {Text=ViewName(false)};
        var attributed=new Label {Text=ViewName(true)};
        var toggle=new ReportSwitch(name,credit,on=>{Highlight(on);change(on);});
        toggle.Button.AccessibilityName=attributed.Text;
        row.AddChild(actual);
        row.AddChild(toggle.Button);
        row.AddChild(attributed);
        Highlight(credit);
        return row;

        void Highlight(bool on)
        {
            actual.AddThemeColorOverride("font_color",on?ReportPalette.Muted:ReportPalette.Ink);
            attributed.AddThemeColorOverride("font_color",on?ReportPalette.Ink:ReportPalette.Muted);
        }
    }

    private List<ContributionSource> ProjectSources(List<BattleReport> battles,string owner,
        List<DeckContributions> cards,List<ContributionSource> rows,bool selectedOnly=false)
    {
        var book=SourceResults.Read(battles,owner,cards,combineSummons:true);
        bool credit=overlay.preferences.ShowSourceCredit;
        for(int i=0;i<rows.Count;i++)
        {
            var row=rows[i];
            book.Remove(new(row.Source,row.Card?.Row),out var result);
            rows[i]=WithResults(row,result??new(),credit);
        }
        if(selectedOnly)return rows;
        foreach(var (key,result) in book)
        {
            bool incoming=key.Source.Owner!=owner;
            rows.Add(WithResults(new(key.Source,null,[],[]){ReceivedBy=incoming?owner:null},result,credit));
        }
        return rows;
    }

    internal void OpenProvider(List<BattleReport> battles,UtilitySource source,BattleReport battle,string play,bool focusEffect=false)
    {
        if(source.Id==CommandSource.Id)
        {
            OpenCommand(CommandSource.Issuer(source.Owner));
            return;
        }
        if(source.Id.StartsWith("CARD.",StringComparison.Ordinal))
        {
            var cards=overlay.reports.Contributions(battles,source.Owner,splitGeneratedBySource:true);
            var exact=cards.Find(c=>c.Row.CardId==source.Id && play.Length>0 &&
                c.Row.Played.Any(p=>p.Battle==battle && p.Play.Id==play && p.Play.PlayerId==source.Owner));
            if(exact!=null)
            {
                overlay.DeckLinks.FocusContributionCard(exact,Page.Contributions,owner:source.Owner);
                if(focusEffect)
                {
                    utilityDetailSelection.Requested=true;
                    utilityDetailSelection.Battle=battle;
                    utilityDetailSelection.Play="play:"+play;
                    var row=new ContributionSource(source,exact,[],[]);
                    string key=PlayDetailKey(row,Page.Utility);
                    sourceFolds[$"sourceGroup:{Page.Utility}:{key}"]=true;
                    playDetailFolds[key]=true;
                }
                return;
            }
        }
        OpenContributionSource(source,Page.Contributions,rememberSource:true);
    }

    private void DrawReceived(VBoxContainer content,VBoxContainer? trends,List<BattleReport> battles,ContributionSource row)
    {
        var players=battles.SelectMany(b=>b.Players).DistinctBy(p=>p.Id).ToList();
        var giver=row.Source.Owner;
        string direction=RoomPage.RoomPlayerName(players,giver)+" → "+RoomPage.RoomPlayerName(players,row.ReceivedBy!);
        var lines=row.Results!.Lines.Where(l=>overlay.page==Page.Contributions || InRanking(overlay.page,l.Metric)).ToList();
        if(lines.Count==0)return;
        var link=new ReportDetailRow(content,direction,overlay.CharacterPortrait(players.Find(p=>p.Id==giver)?.CharacterId??""),
            ()=>OpenProvider(battles,row.Source,lines[0].Battle,lines[0].Play));
        link.Target.Name="ContributionProvider";
        link.Target.SetMeta("player_id",giver);
        link.Target.SetMeta("recipient_id",row.ReceivedBy!);
        var category=overlay.page==Page.Contributions?MetricPage(lines[0].Metric):DetailCategory;
        var selection=category==Page.Block?blockDetailSelection:utilityDetailSelection;
        DrawSourceTrend(trends??content,battles,row,overlay.page==Page.Contributions?null:category,selection);
        var shown=lines.Where(l=>(selection.Battle==null || selection.Battle==l.Battle) &&
            (selection.AllRounds || selection.Round==l.Round));
        foreach(var fight in shown.GroupBy(l=>l.Battle))
        {
            if(battles.Count>1)Text(content,BattleLabel(fight.Key),true);
            foreach(var group in fight.GroupBy(l=>(l.Round,l.Play)).OrderBy(g=>g.Key.Round))
            {
                string turn=group.Key.Round is int n?GameLabels.Turn(n):ModText.Get("damage.unknownRound");
                var line=new ReportDetailRow(content,turn,UtilityArt([fight.Key],row.Source),
                    ()=>OpenProvider(battles,row.Source,fight.Key,group.Key.Play));
                var amounts=group.GroupBy(l=>l.Metric).ToDictionary(g=>g.Key,g=>g.Sum(l=>l.Actual));
                CardDetails.AddMetricBadges(line.Metrics,amounts.Select(p=>
                    (p.Key,UtilityMetricName(p.Key,battles,row.Source),UtilityAmount(p.Key,p.Value))),[fight.Key],giver);
            }
        }
    }

    private static ContributionSource WithResults(ContributionSource row,SourceResults results,bool credit)
    {
        var totals=results.Totals(row.Totals,credit);
        decimal extra=results.Lines.Where(l=>l.ExtraHealing).Sum(l=>l.Value(credit));
        var block=new BlockContribution(totals.GetValueOrDefault("blockGained"),totals.GetValueOrDefault("blockAbsorbed"),
            totals.GetValueOrDefault("summon")-extra,totals.GetValueOrDefault("damagePrevented"),totals.GetValueOrDefault("summonLost"),
            credit?totals.GetValueOrDefault("blockBonus"):0,credit?totals.GetValueOrDefault("blockBonusAbsorbed"):0);
        return row with {Results=results,Credit=credit,Totals=totals,Block=block,ExtraHealing=extra};
    }

    private static ContributionSource PartSource(ContributionSource root,DeckContributions part)
    {
        var row=CardSource(root.Source.Owner,part);
        if(root.Results==null)return row;
        var plays=part.Row.Played.Select(p=>(p.Battle,p.Play.Id)).ToHashSet();
        var results=new SourceResults();
        results.Lines.AddRange(root.Results.Lines.Where(l=>plays.Contains((l.Battle,l.Play)) ||
            l.Play.Length==0 && part.Row.SourceIndices.ContainsKey(l.Battle) && part.Row.FamilyOnly));
        return WithResults(row,results,root.Credit);
    }

    private void DrawResultPair(VBoxContainer parent,ContributionSource row)
    {
        if(row.Results is not {} result)return;
        string metric=RankedMetric(RankingKey(overlay.page));
        if(metric is BlockContribution.Total)metric="blockGained";
        if(!SourceResults.Supports(metric))
        {
            if(overlay.page is Page.Utility or Page.Block)return;
            metric="damage";
        }
        decimal actual=result.Amount(metric,false),credit=result.Amount(metric,true);
        if(actual==credit)return;
        var line=new ReportDetailRow(parent,metric=="damage"?GameLabels.Damage:MetricName(metric),null);
        foreach(bool selected in new[]{false,true})
            ReportMetricBadge.Add(line.Metrics,selected?"SourceCredit":"SourceActual",
                null,ViewName(selected)+" "+N(selected?credit:actual),18,emphasized:selected==row.Credit);
    }

    private List<DamagePart> SourceDamageParts(List<BattleReport> battles,ContributionSource row,SourceResults results,
        Func<decimal,string> format)
    {
        var parts=new List<DamagePart>();
        var source=row.Source;
        List<PlayerReport>? players=null;
        string title=Display(battles,source.Owner,source.Id);
        foreach(var segment in results.DamageSegments(source,row.Credit))
        {
            bool same=segment.Id==source.Id;
            var other=same?source:new UtilitySource(segment.Shares[0].Owner,segment.Id);
            string caption=same?title:Display(battles,other.Owner,other.Id);
            var color=ReportPalette.TriggerSource(segment.Id);
            string value=format(segment.Amount);
            bool whole=segment.Amount==row.Dealt;
            if(whole && same && segment.Shares.Count==1 && segment.Shares[0].Owner==source.Owner)
            {
                parts.Add(new("",color,segment.Amount,null,value,null,caption));
                continue;
            }
            var icon=same && row.Card!=null?RecordedCardArt(row.Card.Row,source.Id):UtilityArt(battles,other);
            List<ReportHints.Share>? details=null;
            foreach(var share in segment.Shares)
            {
                if(segment.Shares.Count==1 && share.Owner==source.Owner)break;
                players??=battles.SelectMany(b=>b.Players).DistinctBy(p=>p.Id).ToList();
                var player=players.Find(p=>p.Id==share.Owner);
                string name=player==null?ModText.Get("common.playerUnrecorded"):MemberName(players,player);
                if(segment.Shares.Count==1)caption=name+"  "+caption;
                else (details??=[]).Add(new(name,overlay.CharacterPortrait(player?.CharacterId??""),format(share.Amount)));
            }
            string hint=same?caption:row.Credit?title+" → "+caption:caption+" → "+title;
            if(!whole)hint+="  ("+N(100*segment.Amount/row.Dealt)+"%)";
            if(icon==null)
            {
                hint+="  "+value;
                if(details!=null)foreach(var item in details)hint+="\n"+item.Name+"  "+item.Amount;
            }
            parts.Add(new("",color,segment.Amount,icon,value,hint,caption,details));
        }
        return parts;
    }

    private List<DamagePart> RankParts(List<BattleReport> battles,ContributionSource row,CardBreakdown? damage,
        Func<decimal,string> format,int? turns,BattleReport? battle=null,int? round=null)
    {
        if(damage!=null && (row.Results==null || !row.Credit && row.Dealt==damage.Total))
            return DamageParts(battles,damage,format,turns);
        if(damage==null && !row.Credit && row.Family is {} family && family.All(m=>m.Damage?.Total==m.Dealt))
            return DamageParts(battles,CardBreakdown.Combine(row.Source.Id,family.Select(m=>m.Damage!)),format,turns);
        var parts=new List<DamagePart>();
        if(row.Results==null)return parts;
        foreach(var group in row.Results.Lines.Where(l=>l.Metric=="damage" &&
            (battle==null || l.Battle==battle) && (round==null || l.Round==round)).GroupBy(l=>l.Kind))
        {
            decimal amount=group.Sum(l=>l.Value(row.Credit));
            if(amount==0)continue;
            string label=ModText.Get("source.part."+group.Key);
            string icon=group.Key switch
            {
                "bonus"=>"bonus","auto"=>"cardAutoPlayed","replay"=>"cardReplayed",
                "created" or "copied"=>"generated",_=>"damage"
            };
            string value=format(amount);
            parts.Add(new("",group.Key=="own"?ReportPalette.BaseDamage:ReportPalette.TriggerSource(group.Key),
                amount,UtilityMetricIcon(icon,battles,row.Source.Owner),value,
                turns is >0?AverageHint(label,amount,turns.Value):label+" "+value,label));
        }
        return parts;
    }
}
