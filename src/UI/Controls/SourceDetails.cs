using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;

namespace CombatStatistics.UI;

internal sealed class SourceDetails
{
    internal sealed record Choice(BattleReport Battle,int? Round,string Play,int Index);

    internal sealed class Selection
    {
        internal bool Requested;
        internal BattleReport? Battle;
        internal bool AllRounds=true;
        internal int? Round;
        internal string? Play;
        internal void Reset() { Requested=false;Battle=null;AllRounds=true;Round=null;Play=null; }
    }
    private readonly Selection selection;
    internal bool AllRounds=>selection.AllRounds;
    internal string ScopeKey=>(selection.AllRounds?"all-rounds":selection.Round?.ToString()??"unknown-round")+":"+(selection.Play??"all-plays");

    internal VBoxContainer Content { get; }
    internal HBoxContainer? PlaySequence { get; private set; }
    private readonly Action refresh;
    private readonly Action refreshPlay;
    private HFlowContainer? summary;

    internal SourceDetails(VBoxContainer content,Action refresh,Action refreshPlay,Selection selection)
    {
        this.selection=selection;
        Content=content;
        this.refresh=refresh;
        this.refreshPlay=refreshPlay;
    }

    internal void AddMetric(string value,string name,Texture2D? icon,string hint,string? summaryName=null,Color? color=null)
    {
        if(summary==null)
        {
            summary=new HFlowContainer();
            if(summaryName!=null)summary.Name=summaryName;
            summary.AddThemeConstantOverride("h_separation",18);
            Content.AddChild(summary);
        }
        var label=ReportMetricBadge.Add(summary,name,icon,value,20,hint);
        label.AddThemeColorOverride("font_color",color??ReportPalette.Accent);
    }

    internal IReadOnlyList<Choice> Select(IReadOnlyList<Choice> choices,int selected,Action<int> select,
        Func<Choice,int?>? recordedPlayNumber=null,bool showPlays=true)
    {
        if(choices.Count==0)return [];
        var active=choices.FirstOrDefault(c=>c.Index==selected)??choices[0];
        if(selection.Requested)
        {
            var requested=choices.FirstOrDefault(c=>c.Battle==selection.Battle && (selection.AllRounds || c.Round==selection.Round))
                ??choices.FirstOrDefault(c=>c.Battle==selection.Battle);
            if(requested==null && selection.Battle!=null)
            {
                Content.AddChild(new Label {Text=ModText.Get("details.emptySelection")});
                return [];
            }
            active=requested??active;
            select(active.Index);
            selection.Requested=false;
        }
        var battles=choices.GroupBy(c=>c.Battle).ToList();
        int battleIndex=battles.FindIndex(g=>g.Key==active.Battle);
        var rounds=battles[battleIndex].GroupBy(c=>c.Round).OrderBy(g=>g.Key??int.MaxValue).ToList();
        // Opening the first play must not filter the chart or sibling results to its fight.
        if(selection.Battle!=null && selection.Battle!=active.Battle)selection.Reset();
        var battleChoices=battles[battleIndex].ToList();
        bool MatchesRound(Choice choice)=>selection.AllRounds || choice.Round==selection.Round;
        void RefreshSelection(bool playOnly=false)
        {
            var first=battleChoices.FirstOrDefault(c=>MatchesRound(c) && (selection.Play==null || c.Play==selection.Play));
            if(first!=null)select(first.Index);
            if(playOnly)refreshPlay();else refresh();
        }

        void Pick(Choice choice)
        {
            selection.Reset();
            selection.Battle=choice.Battle;
            select(choice.Index);
            refresh();
        }

        int number=0;
        var plays=battleChoices.GroupBy(c=>c.Play).Select(group=>
        {
            int? index=recordedPlayNumber!=null?recordedPlayNumber(group.First()):
                group.Key.StartsWith("play:",StringComparison.Ordinal)?++number:null;
            return (group.Key,Number:index,Visible:group.Any(MatchesRound));
        }).ToList();
        var names=active.Battle.Enemies.Select(e=>CombatReportOverlay.ModelLabel("MONSTER",e.ModelId,e.Name))
            .Where(name=>name.Length>0).Distinct().ToList();
        var title=new Label {Text=names.Count>0?string.Join(GameLabels.English?", ":"、",names):
            CombatReportOverlay.ModelLabel("ENCOUNTER",active.Battle.EncounterId,active.Battle.Name),
            ClipText=true,CustomMinimumSize=new Vector2(120,0)};
        var floor=new Label {Name="DetailLocation",Text=GameLabels.Floor(active.Battle.Floor)};
        floor.AddThemeColorOverride("font_color",ReportPalette.Muted);
        ReportHints.WhenClipped(title);

        Button Arrow(string caption,int index)
        {
            var arrow=CombatReportOverlay.ActionButton(caption,()=>Pick(battles[index].First()));
            arrow.Disabled=index<0 || index>=battles.Count;
            return arrow;
        }

        var strip=new ReportNavigationStrip("DetailNavigation",title,floor,
            battles.Count>1?Arrow("‹",battleIndex-1):null,battles.Count>1?Arrow("›",battleIndex+1):null,stacked:true);
        strip.SetBackground(CombatReportOverlay.Plate(ReportPalette.Route,ReportPalette.Rule,5));
        strip.Scroll.Name="DetailRounds";
        Content.AddChild(strip.Root);

        void PickRound(bool all,int? round)
        {
            selection.Battle=active.Battle;
            selection.AllRounds=all;
            selection.Round=round;
            selection.Play=null;
            RefreshSelection();
        }

        plays.RemoveAll(p=>!p.Visible);
        if(recordedPlayNumber!=null)plays=plays.OrderBy(p=>p.Number??int.MaxValue).ToList();
        void PickPlay(string? play)
        {
            selection.Battle=active.Battle;
            selection.Play=play;
            RefreshSelection(playOnly:true);
        }

        int turn=selection.AllRounds?-1:rounds.FindIndex(g=>g.Key==selection.Round);
        var turns=ReportPages.Sequence("RoundSequence",turn,rounds.Count,
            i=>PickRound(i<0,i<0?null:rounds[i].Key),ModText.Get("details.allRounds"));
        if(turn>=0 && rounds[turn].Key!=turn+1)
            floor.Text+="    "+(rounds[turn].Key is int r?ModText.Get("damage.round",r):ModText.Get("damage.unknownRound"));
        var controls=new VBoxContainer();
        strip.AddNode(controls);
        controls.AddChild(turns);
        if(showPlays)
        {
            int play=plays.FindIndex(p=>p.Key==selection.Play);
            PlaySequence=ReportPages.Sequence("DetailPlays",play,plays.Count,
                i=>PickPlay(i<0?null:plays[i].Key),ModText.Get("details.allPlays"));
            if(play>=0 && (!selection.AllRounds || plays[play].Number!=play+1))
                floor.Text+="    "+(plays[play].Number is int n?ModText.Get("damage.playNumber",n):ModText.Get("damage.unknownPlay"));
            controls.AddChild(PlaySequence);
        }
        else selection.Play=null;

        var result=battleChoices.Where(c=>MatchesRound(c) && (selection.Play==null || c.Play==selection.Play)).ToList();
        if(result.Count==0)Content.AddChild(new Label {Text=ModText.Get("details.emptySelection")});
        return result;
    }
}
