using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using CombatStatistics.Application.Reports;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class CardDetails(CombatReportOverlay overlay)
{
    internal Button CardDetailFold<T>(VBoxContainer parent,string key,string title,DeckCardSnapshot? face,string cardId,
        decimal count,IReadOnlyList<T> records,Action<VBoxContainer,T> draw,Func<T,string>? hint=null,
        IReadOnlyList<(string Kind,string Name,string Value)>? metrics=null,List<BattleReport>? battles=null,string owner="")
    {
        var toggle=overlay.Section(parent,key,title,body=>NumberedDetails.Draw(body,records,0,draw,hint),
            defaultOpen:false,viewState:overlay.Contribution.utilityActionFolds,headerRight:CardDetailSummary(count,metrics?.Take(2).ToList(),battles,owner),
            headerIcon:RecordedCardArt(face,cardId),local:true);
        ReportInspection.BindSourceInspection(toggle,cardId,face);
        return toggle;
    }

    internal static void AddMetricBadges(Container host,IEnumerable<(string Kind,string Name,string Value)> metrics,
        List<BattleReport> battles,string owner,string? provider=null,Action? open=null,string? nodeName=null,string? explanation=null,
        bool emphasized=false,Action<Control>? configureHint=null)
    {
        foreach(var metric in metrics)
        {
            // The number is already beside the icon. Keep the full reading for assistive technology.
            string name=metric.Name==metric.Value?"":metric.Name;
            var hint=explanation;
            string accessible=name.Length==0?metric.Value:name+" "+metric.Value;
            if(!string.IsNullOrEmpty(hint))accessible+="\n"+hint;
            var icon=UtilityMetricIcon(metric.Kind,battles,owner,provider);
            var label=ReportMetricBadge.Add(host,nodeName??"Metric_"+MetricNodeKey(metric.Kind),
                icon,metric.Value,20,accessible,open,emphasized:emphasized,configureHint:configureHint??ShowHint);
            void ShowHint(Control target)
            {
                if(string.IsNullOrEmpty(hint) || hint==name || hint==metric.Value)ReportHints.Set(target,name);
                else if(name.Length==0)ReportHints.SetDetails(target,[new(hint,icon)]);
                else ReportHints.SetDetails(target,[new(name,icon),new(hint)]);
            }
            bool harm=EffectMetrics.IsEnemyBenefit(metric.Kind) || CardStatsVo.IsSelfDamage(metric.Kind) || metric.Kind==TeamSupportEvent.ExtraHpLoss;
            label.AddThemeColorOverride("font_color",harm?ReportPalette.Harm:emphasized?ReportPalette.Ink:ReportPalette.Accent);
        }
    }

    internal static Control? FaceBadges(DeckCardRow? face,List<BattleReport> battles,string owner,Control? extra=null)
    {
        if(face==null || face.FamilyOnly)return extra;
        if(UnknownCardOrigin(face))
        {
            var origin=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            AddMetricBadges(origin,[("unknownSource",ModText.Get("cardEvents.originUnrecorded"),"")],
                battles,owner,nodeName:"FaceUnknownSource");
            if(extra!=null)origin.AddChild(extra);
            return origin;
        }
        if(face.Origin!="deck" && !face.IsTemporary)return extra;
        var (id,amount)=PermanentDeckIdentity.Enchantment(face);
        if(face.UpgradeLevel<=0 && id.Length==0)return extra;
        var strip=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        if(face.UpgradeLevel>0)
        {
            AddMetricBadges(strip,[("cardUpgraded",ReportLabels.MetricName("cardUpgraded"),face.UpgradeLevel>1?N(face.UpgradeLevel):"")],
                battles,owner,nodeName:"FaceUpgrade",explanation:RoomPage.CardDescriptionText(face.DescriptionText));
            ReportInspection.BindSourceInspection(strip.GetChild<Control>(-1),face.CardId,face);
        }
        if(id.Length>0)
        {
            string kind="cardEnchanted",name=ReportLabels.MetricName(kind);
            string text=RoomPage.CardDescriptionText(face.DescriptionText);
            if(RoomPage.RoomModel(id) is MegaCrit.Sts2.Core.Models.EnchantmentModel enchant)
            {
                if(RoomPage.ItemTexture("",id)!=null)kind=id;
                name=Name(id);
                try {text=ReportInspection.EnchantmentText(enchant,amount);}
                catch(Exception) { /* Keep the recorded rules if the mod requires a live owner. */ }
            }
            if(amount!=null)name+="  "+StackAmount(amount.Value);
            AddMetricBadges(strip,[(kind,name,"")],battles,owner,nodeName:"FaceEnchantment",explanation:text);
            if(kind==id)ReportInspection.BindSourceInspection(strip.GetChild<Control>(-1),id,amount:amount);
            else ReportInspection.BindSourceInspection(strip.GetChild<Control>(-1),face.CardId,face);
        }
        if(extra!=null)strip.AddChild(extra);
        return strip;
    }

    internal Control CardDetailSummary(decimal count,IReadOnlyList<(string Kind,string Name,string Value)>? metrics=null,
        List<BattleReport>? battles=null,string owner="",bool wrap=false,string? blockHint=null)
    {
        Container chips=wrap?new HFlowContainer {Alignment=FlowContainer.AlignmentMode.End,
            SizeFlagsHorizontal=Control.SizeFlags.ExpandFill}:new HBoxContainer();
        chips.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        chips.AddThemeConstantOverride(wrap?"h_separation":"separation",10);
        if(count>0)
        {
            string tooltip=count<=int.MaxValue && count==decimal.Truncate(count)
                ?GameLabels.CardCount((int)count):N(count);
            OverviewPage.GameStat(chips,"CardDetailCount",UtilityMetricIcon("cards",battles??[],owner),
                N(count),18,tooltip);
        }
        if(metrics is {Count:>0})
        {
            foreach(var item in metrics)
                AddMetricBadges(chips,[item],battles??[],owner,explanation:item.Kind==BlockContribution.Total?blockHint:null);
        }
        return chips;
    }
}
