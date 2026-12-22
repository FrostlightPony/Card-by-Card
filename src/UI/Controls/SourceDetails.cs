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
    internal Button? SelectedPlayButton { get; private set; }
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
        Func<Choice,int?>? recordedPlayNumber=null)
    {
        if(choices.Count==0)return [];
        var active=choices.FirstOrDefault(c=>c.Index==selected)??choices[0];
        if(selection.Requested)
        {
            active=choices.FirstOrDefault(c=>c.Battle==selection.Battle && (selection.AllRounds || c.Round==selection.Round))??active;
            select(active.Index);
            selection.Requested=false;
        }
        var battles=choices.GroupBy(c=>c.Battle).ToList();
        int battleIndex=battles.FindIndex(g=>g.Key==active.Battle);
        var rounds=battles[battleIndex].GroupBy(c=>c.Round).OrderBy(g=>g.Key??int.MaxValue).ToList();
        if(!ReferenceEquals(selection.Battle,active.Battle))
        {
            selection.Reset();
            selection.Battle=active.Battle;
        }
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
            select(choice.Index);
            refresh();
        }

        var names=active.Battle.Enemies.Select(e=>CombatReportOverlay.ModelLabel("MONSTER",e.ModelId,e.Name))
            .Where(name=>name.Length>0).Distinct().ToList();
        var title=new Label {Text=names.Count>0?string.Join(" · ",names):
            CombatReportOverlay.ModelLabel("ENCOUNTER",active.Battle.EncounterId,active.Battle.Name),
            ClipText=true,CustomMinimumSize=new Vector2(120,0)};
        var floor=new Label {Text=GameLabels.Floor(active.Battle.Floor)+" · "+ModText.Get("route.fight")};
        floor.AddThemeColorOverride("font_color",ReportPalette.Muted);
        ReportHints.Set(title,title.Text);

        Button Arrow(string caption,int index)
        {
            var arrow=CombatReportOverlay.ActionButton(caption,()=>Pick(battles[index].First()));
            arrow.Disabled=index<0 || index>=battles.Count;
            return arrow;
        }

        var strip=new ReportNavigationStrip("DetailNavigation",title,floor,
            battles.Count>1?Arrow("‹",battleIndex-1):null,battles.Count>1?Arrow("›",battleIndex+1):null);
        strip.SetBackground(CombatReportOverlay.Plate(ReportPalette.Route,ReportPalette.Rule,5));
        strip.Scroll.Name="DetailRounds";
        Content.AddChild(strip.Root);

        void AddRoundOption(bool all,int? round)
        {
            string caption=all?ModText.Get("details.allRounds"):
                round is int number?ModText.Get("damage.round",number):ModText.Get("damage.unknownRound");
            bool isSelected=all?selection.AllRounds:!selection.AllRounds && round==selection.Round;
            var button=CombatReportOverlay.ActionButton("",()=>
            {
                selection.AllRounds=all;
                selection.Round=round;
                RefreshSelection();
            });
            button.AccessibilityName=caption;
            button.CustomMinimumSize=new Vector2(88,72);
            button.ToggleMode=true;
            RouteNavigation.StyleRouteChoice(button);
            strip.AddNode(button);
            var tile=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore,Alignment=BoxContainer.AlignmentMode.Center};
            button.AddChild(tile);
            tile.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var badge=new PanelContainer {MouseFilter=Control.MouseFilterEnum.Ignore,
                SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter,CustomMinimumSize=new Vector2(32,32)};
            badge.AddThemeStyleboxOverride("panel",CombatReportOverlay.Plate(ReportPalette.ButtonFace,ReportPalette.GoldLine,12));
            tile.AddChild(badge);
            badge.AddChild(new Label {Text=all?"Σ":round?.ToString()??"?",HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,MouseFilter=Control.MouseFilterEnum.Ignore});
            var label=new Label {Text=caption,HorizontalAlignment=HorizontalAlignment.Center,MouseFilter=Control.MouseFilterEnum.Ignore};
            label.AddThemeFontSizeOverride("font_size",18);
            tile.AddChild(label);
            button.CustomMinimumSize=new Vector2(Math.Max(88,label.GetCombinedMinimumSize().X+12),72);
            button.SetPressedNoSignal(isSelected);
            if(isSelected)Callable.From(()=>
            {
                if(GodotObject.IsInstanceValid(button) && button.IsInsideTree())strip.Scroll.EnsureControlVisible(button);
            }).CallDeferred();
        }

        AddRoundOption(true,null);
        foreach(var round in rounds)AddRoundOption(false,round.Key);

        var playChoices=battleChoices.GroupBy(c=>c.Play).ToList();
        if(recordedPlayNumber!=null)playChoices=playChoices.OrderBy(play=>recordedPlayNumber(play.First())??int.MaxValue).ToList();
        if(playChoices.Count>0)
        {
            var playLine=new HFlowContainer {Name="DetailPlays"};
            Content.AddChild(playLine);
            void AddPlayOption(string? play,string caption)
            {
                var button=CombatReportOverlay.ActionButton(caption,()=>
                {
                    selection.Play=play;
                    RefreshSelection(playOnly:true);
                });
                button.ClipText=false;
                button.ToggleMode=true;
                bool isSelected=play==selection.Play;
                button.SetPressedNoSignal(isSelected);
                if(isSelected)SelectedPlayButton=button;
                playLine.AddChild(button);
            }
            AddPlayOption(null,ModText.Get("details.allPlays"));
            int playNumber=0;
            foreach(var play in playChoices)
            {
                var first=play.First();
                int? number=recordedPlayNumber!=null?recordedPlayNumber(first):
                    play.Key.StartsWith("play:",StringComparison.Ordinal)?++playNumber:null;
                string label=number is {} index?ModText.Get("damage.playNumber",index):ModText.Get("damage.unknownPlay");
                AddPlayOption(play.Key,label);
            }
        }
        var result=battleChoices.Where(c=>MatchesRound(c) && (selection.Play==null || c.Play==selection.Play)).ToList();
        if(result.Count==0)Content.AddChild(new Label {Text=ModText.Get("details.emptySelection")});
        return result;
    }
}
