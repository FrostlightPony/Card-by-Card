using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class AccoladesPage
{
    private void DrawPlayerAccolades(VBoxContainer host,List<BattleReport> range,List<Accolade> records,string character)
    {
        var moments=ReportAccolades.Moments(records).ToList();
        if(!overlay.Route.AggregateRange || moments.Count==0)
        {
            var featured=new List<Accolade>();
            if(moments.FirstOrDefault() is {} lead)
            {
                var battle=lead.Battle!;
                if(lead.Code is "O09" or "O10" && lead.Round is int turn)
                {
                    var same=records.Where(a=>a.Battle==battle).ToList();
                    var hit=same.Where(a=>a.Code=="O04" && a.Round==turn).MaxBy(a=>a.Amount);
                    var fight=same.FirstOrDefault(a=>a.Code is "O01" or "O02" or "O03");
                    if(hit!=null)featured.Add(hit);
                    featured.Add(lead);
                    if(fight!=null)featured.Add(fight);
                    string summary=lead.Percent is decimal share?ModText.Get("accolade.burst",N(share)):AwardResult(lead);
                    AwardLead(host,lead,character,summary);
                    var strip=RoomPage.RoomMenu(host,"AwardDamageLevels");
                    strip.AddThemeConstantOverride("h_separation",30);
                    foreach(var item in featured)
                    {
                        var part=new VBoxContainer();
                        strip.AddChild(part);
                        part.AddChild(ReportNote(ModText.Get(item==lead?"accolade.roundDamage":
                            item==hit?"accolade.hit":"accolade.fightDamage")));
                        AddAwardValue(part,range,item,AwardOpen(item));
                        if(item!=lead)part.AddChild(AwardBadge([item],AwardOpen(item),220));
                    }
                    DrawAwardHits(host,battle,turn);
                }
                else
                {
                    featured.Add(lead);
                    AwardLead(host,lead,character,AwardResult(lead));
                }
            }
            var rest=VisibleAwards(records.Where(a=>!featured.Exists(f=>f.Code==a.Code && f.Battle==a.Battle)));
            if(rest.Count>0)DrawAccoladeList(host,range,rest,character);

            return;
        }

        var signature=ReportAccolades.Signature(records,true);
        if(focusedSeries is {} code)
            signature=ReportAccolades.Signature(records.Where(a=>ReportAccolades.Series(a.Code)==code),true)??signature;
        if(signature!=null)
        {
            var entries=ReportAccolades.Appearances(records,signature.Code);
            int half=entries.Count(a=>a.Code is "O02" or "O03");
            string summary=signature.Code=="O01" && half>0
                ?ModText.Get("accolade.carrySummary",entries.Count,half):AwardCount(signature);
            AwardLead(host,signature,character,summary,true);
            overlay.Section(host,"awards.history."+signature.Code,ModText.Get("accolade.history"),body=>
            {
                foreach(var entry in entries)
                {
                    var row=new ReportDetailRow(body,BattleLabel(entry.Battle!),null,AwardOpen(entry));
                    if(entry.Code!=signature.Code)row.Metrics.AddChild(ReportNote(AwardName(entry)));
                    AddAwardValue(row.Metrics,range,entry,AwardOpen(entry));
                }
            },defaultOpen:focusedSeries!=null,viewState:overlay.Navigation.RoomFolds());
        }

        overlay.Section(host,"awards.moments",ModText.Get("accolade.moments"),body=>
        {
            var layout=ReportColumns.Layout(body,"AwardMoments",overlay.ReportWidth>=1240,18,false);
            foreach(var moment in moments)
            {
                var item=ReportColumns.Column(layout,"Moment_"+moment.Code,1,false,out _);
                var battle=moment.Battle!;
                string title=BattleLabel(battle);
                var row=new ReportSelectionRow(title+"  "+AwardName(moment),false,false,AwardOpen(moment));
                item.AddChild(row.Root);
                string subtitle=moment.Round>0?ModText.Get("damage.round",moment.Round):ModText.Get("accolade.fight");
                row.AddTitle(AwardName(moment),null,CardEventGroups.Join(title,subtitle));
                AddAwardValue(row.Content,range,moment,AwardOpen(moment));
                AwardHint(row.Action,moment);
                if(moment.Code is "O09" or "O10")
                {
                    var hit=records.Where(a=>a.Battle==battle && a.Code=="O04" && a.Round==moment.Round)
                        .MaxBy(a=>a.Amount);
                    if(hit!=null && battle.Plays.Find(p=>p.PlayerId==overlay.selectedPlayer && p.Id==hit.Play) is {} play)
                    {
                        string name=UtilityCardName(play.Card,play.CardId,play.UpgradeLevel);
                        Text(item,ModText.Get("accolade.strike",name,N(hit.Amount)),true).AddThemeFontSizeOverride("font_size",17);
                    }
                }

            }
        },viewState:overlay.Navigation.RoomFolds());
        overlay.Section(host,"awards.all",ModText.Get("accolade.all"),body=>
        {
            foreach(var group in records.Where(a=>a.Battle!=null).GroupBy(a=>a.Battle!)
                .OrderByDescending(g=>g.Key.Floor))
            {
                var entries=ReportAccolades.Highlights(group).ToList();
                var battle=group.Key;
                overlay.Section(body,"awards.battle."+battle.Id,BattleLabel(battle),items=>
                    DrawAccoladeList(items,range,entries,character,showFloor:false),
                    defaultOpen:false,viewState:overlay.Navigation.RoomFolds(),headerRight:overlay.CardDetails.CardDetailSummary(0,
                        [("accolades",ModText.Get("accolade.heading"),N(entries.Count))]));
            }
            foreach(var room in records.Where(a=>a.Battle==null).OrderByDescending(a=>a.Floor))
                DrawAccoladeList(body,range,[room],character);
        },defaultOpen:false,viewState:overlay.Navigation.RoomFolds());
    }

    private void AwardLead(VBoxContainer host,Accolade lead,string character,string value,bool signature=false)
    {
        var row=new HBoxContainer {Name="AccoladeHighlight"};
        row.AddThemeConstantOverride("separation",16);
        host.AddChild(row);
        if(overlay.CharacterPortrait(character) is {} face)
        {
            var icon=RoomPage.RoomImage("Owner",face,new(64,64));
            icon.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            row.AddChild(icon);
        }
        var text=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        row.AddChild(text);
        string caption=signature?ModText.Get(overlay.scope==Scope.Run?"accolade.signature":"accolade.rangeSignature"):
            lead.Round>0?ModText.Get("damage.round",lead.Round):ModText.Get("accolade.fight");
        text.AddChild(ReportNote(caption));
        var name=Text(text,AwardName(lead));
        name.AddThemeFontSizeOverride("font_size",30);
        name.AddThemeColorOverride("font_color",ReportPalette.Accent);
        Text(text,value).AddThemeFontSizeOverride("font_size",21);
        AwardHint(text,lead,signature);
        if(!signature && AwardOpen(lead) is {} open)
        {
            var link=ActionButton(ModText.Get("accolade.review"),open,false);
            link.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            row.AddChild(link);
        }

    }

    private void DrawAwardHits(VBoxContainer host,BattleReport battle,int turn)
    {
        var damage=battle.Hits.Where(h=>h.Round==turn && h.PlayerId==overlay.selectedPlayer && h.DamageOwners.Count==0 &&
            h.PlayId.Length>0 && h.Blocked+h.HpLoss>0 && DetailGroups.IsDirectCardHit(h,h.PlayerId,h.Source))
            .ToLookup(h=>h.PlayId);
        var plays=battle.Plays.Where(p=>p.PlayerId==overlay.selectedPlayer && damage.Contains(p.Id)).DistinctBy(p=>p.Id).ToList();
        if(plays.Count==0)return;
        overlay.Section(host,"awards.hits."+turn,ModText.Get("accolade.attacks",turn),body=>
        {
            foreach(var play in plays)
            {
                var row=new ReportDetailRow(body,UtilityCardName(play.Card,play.CardId,play.UpgradeLevel),
                    RecordedCardArt(play.Card,play.CardId));
                decimal amount=damage[play.Id].Sum(h=>h.Blocked+h.HpLoss);
                CardDetails.AddMetricBadges(row.Metrics,[("damage",GameLabels.Damage,N(amount))],[battle],play.PlayerId);
            }
        },viewState:overlay.Navigation.RoomFolds());
    }
}
