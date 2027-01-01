using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using CombatStatistics.Game;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class HudRankings
{
    internal sealed record PlayerRankRow(VBoxContainer Root,Button Open,Label Amount,Label Gained,Label Divider,ColorRect Color,MarginContainer MeterHost);
    internal sealed record CardRankRow(HBoxContainer Root,Button Open,Label Amount,ProgressBar Meter)
    {
        internal DeckContributions? Source;
    }

    internal readonly Dictionary<Control,(HudWindow Pane,CardRankRow Row)> rankedFaces=[];
    private readonly Dictionary<string,int> assistSeats=new();

    internal static void ClearHudRows(Control parent)
    {
        foreach(var child in parent.GetChildren()){parent.RemoveChild(child);child.QueueFree();}
    }

    internal static Label HudText(string caption,int size,bool expand=false)
    {
        var label=new Label {Text=caption,MouseFilter=Control.MouseFilterEnum.Ignore};
        label.AddThemeFontSizeOverride("font_size",size);
        if(expand)
        {
            label.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            label.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
        }
        return label;
    }

    internal static string ProtectionDetails(TeamProtection defense)=>
        HudWorkspace.MetricTitle(HudMetric.GivenBlock)+"  "+N(defense.Granted)+"\n"+
        HudWorkspace.MetricTitle(HudMetric.Mitigation)+"  "+N(defense.Mitigated)+"\n"+
        GameLabels.SummonAmount+"  "+N(defense.Summoned)+"\n"+
        ModText.Get("team.actualProtection")+"  "+N(defense.Actual);

    private void DrawPlayerRanks(HudWindow id,MetricPane pane,BattleReport battle,bool force,int scope)
    {
        var options=overlay.preferences.Hud.Panes[id];
        var metric=options.Metric;
        bool run=scope==HudRanking.RunScope;
        var scores=overlay.Overview.LivePlayerScores(battle);
        var results=run?runRanking.Players(ModRuntime.History,ModRuntime.Current,metric,overlay.reports,scores):
            HudRanking.Players(battle,metric,scope,scores);
        var players=run?results.Select(r=>r.Player).ToList():battle.Players;
        if(force || players.Any(p=>!assistSeats.ContainsKey(p.Id)))
            IndexPlayerSeats(assistSeats,ModRuntime.History,battle);
        var bars=new PlayerDamageBar(overlay,players,assistSeats);
        Color ColorOf(string player)=>ReportPalette.Player(assistSeats[player]);
        var peak=Math.Max(1,results.Max(r=>r.Amount)??0);
        bool rate=!run && overlay.preferences.ShowTurnRates && metric==HudMetric.Damage;
        int? turns=rate?scope==0?overlay.reports.TeamTurns([battle]):1:null;
        foreach(var key in pane.Players.Keys.Where(key=>!players.Any(p=>p.Id==key)).ToArray())
        {
            var row=pane.Players[key].Root;
            pane.Body.RemoveChild(row);row.QueueFree();pane.Players.Remove(key);
        }
        var order=results.ToDictionary(r=>r.Player.Id,r=>r.Amount);
        foreach(var result in results)
        {
            var p=result.Player;
            string name=bars.Name(p);
            if(!pane.Players.TryGetValue(p.Id,out var row))
            {
                string rowName=id switch
                {
                    HudWindow.Damage=>"DamagePlayer_"+players.IndexOf(p),
                    HudWindow.Assists=>"AssistPlayer_"+p.Id,_=>"MetricPlayer_"+p.Id
                };
                var root=new VBoxContainer {Name=rowName,MouseFilter=Control.MouseFilterEnum.Ignore};
                root.SetMeta("player_id",p.Id);
                root.AddThemeConstantOverride("separation",2);
                pane.Body.AddChild(root);
                var title=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
                root.AddChild(title);
                var color=PlayerDamageBar.Marker(ColorOf(p.Id));
                title.AddChild(color);
                Button open=RankButton(id,()=>OpenMiniPlayer(pane.Battle,p.Id,
                    overlay.preferences.Hud.Panes[id].Round==HudRanking.RunScope));
                open.Name="OpenPlayerOverview";
                ReportHints.WhenClipped(open);
                title.AddChild(open);
                var amount=ReportMetricBadge.Add(title,id is HudWindow.Block or HudWindow.Draw?"MetricValue":"Amount",null,"",18);
                var divider=HudText("/",16);
                title.AddChild(divider);
                var gained=ReportMetricBadge.Add(title,"BlockGained",null,"",18);
                var meter=InsetPlayerRow(new VBoxContainer());
                root.AddChild(meter);
                pane.Players[p.Id]=row=new(root,open,amount,gained,divider,color,meter);
            }
            row.Color.Color=ColorOf(p.Id);
            row.Open.Text=name;
            row.Open.AccessibilityName=ModText.Get("miniWindow.openPlayerOverview",name);
            row.Open.Icon=overlay.CharacterPortrait(p.CharacterId);
            string value=result.Amount is not {} n?"—":rate?RateText("damage",n,turns):N(n);
            bool block=metric==HudMetric.Block;
            row.Divider.Visible=row.Gained.GetParent<Control>().Visible=block;
            ReportMetricBadge.SetIcon(row.Amount,block?HudWorkspace.RankingIcon(metric):null);
            var hint=new List<string>();
            if(result.Amount==null)hint.Add(ModText.Get("compare.missing"));
            if(result.Defense is {} defense)hint.Add(ProtectionDetails(defense));
            if(block)
            {
                string gained=result.Gained is {} g?N(g):"—";
                string caption=ModText.Get("hud.metric.Block");
                ReportMetricBadge.SetIcon(row.Gained,UtilityMetricIcon("blockGained",[],""));
                ReportMetricBadge.SetValue(row.Gained,gained,caption+" "+gained,
                    result.Gained.HasValue?caption:caption+"\n"+ModText.Get("compare.missing"));
            }
            if(metric==HudMetric.Contribution && result.Score is {} score)hint.Add(OverviewPage.ContributionBasis(score));
            if(rate && result.Amount is {} total)hint.Add(RateBasis(HudWorkspace.MetricTitle(metric),"damage",total,turns,team:true));
            List<SegmentedBar.Segment> parts;
            bool damage=metric is HudMetric.Damage or HudMetric.Contribution;
            if(damage)
                parts=bars.Segments(p.Id,metric==HudMetric.Contribution,result.Amount??0,result.Shares,result.Score??default,
                    rate?amount=>RateText("damage",amount,turns):null);
            else
            {
                parts=[];
                decimal rest=(result.Amount??0)-result.Shares.Values.Sum();
                if(rest>0)parts.Add(new(ColorOf(p.Id),rest,Hint:name+"  "+N(rest)));
                foreach(var other in players)
                {
                    if(!result.Shares.TryGetValue(other.Id,out var share))continue;
                    string peer=bars.Name(other);
                    string direction=metric.TeamOnly()?name+" → "+peer:peer+" → "+name;
                    if(metric!=HudMetric.Protection)hint.Add(direction+"  "+N(share));
                    parts.Add(new(ColorOf(other.Id),share,Icon:overlay.CharacterPortrait(other.CharacterId),Hint:direction,BadgeValue:N(share)));
                }
            }
            string titleText=block?HudWorkspace.MetricTitle(HudMetric.Absorbed):HudWorkspace.MetricTitle(metric);
            string details=string.Join("\n",hint);
            ReportHints.Set(row.Open,damage?"":details);
            string tip=details;
            if(!damage && (block || details.Length==0))tip=(titleText+"\n"+details).TrimEnd();
            ReportMetricBadge.SetValue(row.Amount,value,titleText+" "+value,tip);
            row.MeterHost.Visible=result.Amount.HasValue;
            var bar=row.MeterHost.GetChild<VBoxContainer>(0);
            if(!SegmentedBar.Update(bar,peak,parts))
            {
                row.MeterHost.RemoveChild(bar);bar.QueueFree();
                row.MeterHost.AddChild(SegmentedBar.Create(peak,parts,barHeight:PlayerBarHeight));
            }
        }
        overlay.Hud.OrderPlayerRows(pane.Body,id,options.Sort=="native"?null:order,ascending:options.Sort=="low",force:force);
    }

    private Button RankButton(HudWindow id,Action pressed)
    {
        var open=ActionButton("",pressed);
        open.ExpandIcon=true;open.AddThemeConstantOverride("icon_max_width",24);
        open.Flat=true;open.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        open.Alignment=HorizontalAlignment.Left;
        open.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
        open.AddThemeFontSizeOverride("font_size",18);
        open.AddThemeStyleboxOverride("normal",new StyleBoxEmpty());
        HudOpacity.ApplyButton(open,overlay.preferences.Hud.Panes[id].Background);
        return open;
    }

    private string CardOwner(MetricPane pane,BattleReport battle,bool force)
    {
        var picker=pane.CardOwner!;
        var owner=LiveDeck.LocalPlayer();
        string local=owner==null?"":GameCapture.PlayerId(owner);
        if(!battle.Players.Any(p=>p.Id==pane.Owner))pane.Owner=local;
        if(!picker.GetPopup().Visible && (force || picker.ItemCount!=battle.Players.Count))
        {
            picker.Clear();
            foreach(var p in battle.Players)
            {
                string caption=MemberName(battle.Players,p);
                ReportSortPicker.AddChoice(picker,p.Id,caption,overlay.CharacterPortrait(p.CharacterId));
                if(p.Id==pane.Owner)
                {
                    picker.Select(picker.ItemCount-1);
                    picker.Text="";
                    picker.AccessibilityName=caption;
                    ReportHints.Set(picker,caption);
                }
            }
        }
        picker.Visible=battle.Players.Count>1;
        return pane.Owner!;
    }

    private void DrawCardRanks(HudWindow id,MetricPane pane,BattleReport battle,bool force,int scope)
    {
        var options=overlay.preferences.Hud.Panes[id];
        string player=CardOwner(pane,battle,force);
        var result=player.Length==0?null:HudRanking.Cards(battle,player,options.Metric,scope,overlay.reports.Contributions([battle],player));
        decimal? Value(HudRanking.Card row)=>options.Sort switch
        {
            "plays"=>row.Plays,"average"=>row.Plays>0?row.Amount/row.Plays:null,_=>row.Amount
        };
        var ranked=(result??[]).OrderByDescending(Value).ThenBy(c=>c.Source.Row.CardId,StringComparer.Ordinal)
            .ThenBy(c=>c.Source.Row.UpgradeLevel).ToList();
        var keys=pane.Cards;
        var visible=options.Slice(ranked).ToList();
        CardIdentity.FaceKey Key(HudRanking.Card c)=>CardIdentity.Definition(c.Source.Row);
        if(!force && overlay.Hud.HoldHudOrder(overlay.Hud.panes[id].Root) && keys.Count>0)
            visible=ranked.Where(c=>keys.ContainsKey(Key(c))).OrderBy(c=>keys[Key(c)].Root.GetIndex()).ToList();
        var keep=visible.Select(Key).ToHashSet();
        foreach(var key in keys.Keys.Where(k=>!keep.Contains(k)).ToArray())
        {
            rankedFaces.Remove(keys[key].Open);
            var old=keys[key].Root;
            pane.Body.RemoveChild(old);old.QueueFree();keys.Remove(key);
        }
        if(pane.Empty==null){pane.Empty=HudText("",17);pane.Body.AddChild(pane.Empty);}
        pane.Empty.Text=result==null?"—":ModText.Get("hud.noCards");
        pane.Empty.Visible=visible.Count==0;
        int slot=0;
        decimal max=ranked.Max(Value)??0;
        foreach(var entry in visible)
        {
            var card=entry.Source.Row;
            var key=Key(entry);
            if(!keys.TryGetValue(key,out var row))
            {
                var line=new HBoxContainer {Name="RankedCard_"+slot,MouseFilter=Control.MouseFilterEnum.Ignore};
                var column=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
                column.AddThemeConstantOverride("separation",1);
                line.AddChild(column);pane.Body.AddChild(line);
                var top=new HBoxContainer();column.AddChild(top);
                var open=RankButton(id,()=>
                {
                    if(pane.Battle!=CurrentOrLastBattle() || !keys.TryGetValue(key,out var live) || live.Source==null ||
                        pane.Owner is not {} owner)return;
                    overlay.History.ReturnFromHistory(Page.Contributions,owner);
                    overlay.Navigation.SelectPlayer(owner);
                    overlay.DeckLinks.FocusContributionCard(live.Source,Page.Contributions);
                    overlay.SetOpen(true);
                });
                top.AddChild(open);
                ReportHints.WhenClipped(open);
                var amount=HudText("",18);amount.Name="Amount";top.AddChild(amount);
                var meter=ReportMeter.Create("RankBar",3);column.AddChild(meter);
                keys[key]=row=new(line,open,amount,meter);
                rankedFaces[open]=(id,row);
            }
            row.Source=entry.Source;
            string title=UtilityCardName(card,card.CardId,card.UpgradeLevel);
            row.Open.Text=title+(entry.Count>1?" ×"+entry.Count:"");
            if(force || row.Open.Icon==null)row.Open.Icon=RecordedCardArt(card,card.CardId);
            row.Open.AccessibilityName=row.Open.Text;
            var hint=new List<ReportHints.Detail>();
            if(options.Sort is "plays" or "average")
                hint.Add(new(HudWorkspace.MetricTitle(options.Metric),HudWorkspace.RankingIcon(options.Metric),N(entry.Amount)));
            if(options.Sort!="plays")
                hint.Add(new(ModText.Get("sort.plays"),UtilityMetricIcon("plays",[],""),N(entry.Plays)));
            ReportHints.SetDetails(row.Amount,hint);
            var value=Value(entry);
            row.Amount.Text=value is not {} n?"—":options.Sort switch
            {
                "plays"=>ModText.Get("hud.times",N(n)),
                "average"=>ModText.Get("hud.rateValue",N(n)),
                _=>N(n)
            };
            row.Meter.Visible=value.HasValue;
            StyleDamageMeter(row.Meter);
            ReportMeter.SetAmount(row.Meter,value??0,max);
            row.Root.SetMeta("card_id",card.CardId);
            if(row.Root.GetIndex()!=slot)pane.Body.MoveChild(row.Root,slot);
            slot++;
        }
    }
}
