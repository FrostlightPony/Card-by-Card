using System;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class SettingsPage
{
    private sealed record Term(string Key,string? Related,Page? Location=null,string? Demo=null,bool ShowRule=false);
    private sealed record Topic(string Key,Term[] Terms);

    private static readonly Topic Rules=new("rules",[
        new("linear","damagePrevented",Demo:"linear"),
        new("shapley","bonus",Demo:"shapley"),
        new("timing","assist",Demo:"timing"),
        new("once","triggeredDamage")]);

    private static readonly Topic[] Topics=[
        new("damage",[
            new("damage","enemyLoss",Page.Overview,"doom"),
            new("enemyLoss","damage",Page.Overview,"doom"),
            new("totalDamage","indirectDamage",Page.Damage,"doom"),
            new("directDamage","indirectDamage",Page.Damage,"doom"),
            new("indirectDamage","effectiveDoom",Page.Damage,"doom",ShowRule:true),
            new("effectiveDoom","doomStacks",Page.Damage,"doom",ShowRule:true),
            new("doomStacks","totalDamage",Page.Damage,"doom",ShowRule:true),
            new("poison","linear",Page.Damage,"poison")]),
        new("defense",[
            new("blockGained","blockAbsorbed",Page.Block,"block"),
            new("blockAbsorbed","absorbed",Page.Block,"block"),
            new("absorbed","blockAbsorbed",Page.Overview,"block",ShowRule:true),
            new("totalBlock","blockAbsorbed",Page.Block),
            new("damagePrevented","linear",Page.Block),
            new("summon","totalBlock",Page.Block)]),
        new("team",[
            new("contribution","assist",Page.Overview,"assist"),
            new("assist","receivedAssist",Page.Overview,"assist"),
            new("receivedAssist","contribution",Page.Overview,"assist"),
            new("bonus","shapley",Page.Damage,"assist"),
            new("protection","totalBlock",Page.TeamSupport,ShowRule:true)]),
        new("cards",[
            new("plays","cardReplayed",Page.Contributions,ShowRule:true),
            new("generated","cardCopied",Page.Utility,"generated",true),
            new("cardCopied","forge",Page.Utility,"cardCopied",true),
            new("cardReplayed","plays",Page.Utility),
            new("cardAutoPlayed","cardReplayed",Page.Utility,"cardAutoPlayed",true),
            new("triggeredDamage","once",Page.Damage),
            new("upgrade","bonus",Page.Contributions,ShowRule:true)]),
        new("resources",[
            new("draw","generated",Page.Utility,ShowRule:true),
            new("energy",null,Page.Utility,ShowRule:true),
            new("heal",null,Page.Utility),
            new("forge","timing",Page.Utility,"forge",true),
            new("stacks","timing",Page.Utility,ShowRule:true),
            new("channel","orbEvoke",Page.Utility),
            new("orbEvoke","channel",Page.Utility,ShowRule:true)]),
        new("rates",[
            new("turns","perTurn",Page.Contributions,"rate",ShowRule:true),
            new("perTurn","heldDamage",Page.Damage,"rate",ShowRule:true),
            new("eachDamage","perTurn",Page.Contributions,"rate"),
            new("heldDamage","eachDamage",Page.Contributions,"rate"),
            new("eachBlock","heldBlock",Page.Contributions),
            new("heldBlock","eachBlock",Page.Contributions),
            new("mean","share",Page.Acts),
            new("share","damage",Page.Acts)]),
        Rules
    ];

    private Term guideTerm=Topics[0].Terms[0];
    private readonly GuideExamples guideExamples=new();

    internal static string TermName(string key)=>key switch
    {
        "totalDamage" or "directDamage"=>ModText.Get("chart."+key),
        "cardCopied"=>ModText.Get("metric.cardCopied"),
        "indirectDamage"=>ModText.Get("damage.indirect"),
        "effectiveDoom"=>ModText.Get("damage.shortDoom",GameLabels.Doom),
        "doomStacks"=>MetricName(EffectMetrics.DoomStacks),
        "poison"=>ModText.Get("guide.poison",GameLabels.Poison),
        "enemyLoss"=>ModText.Get("enemy.totalLost"),
        "blockAbsorbed"=>ModText.Get("compare.effective"),
        "mean" or "share"=>ModText.Get("compare."+key),
        "absorbed"=>ModText.Get("hud.metric.Absorbed"),
        "protection"=>ModText.Get("hud.metric.Protection"),
        "summon"=>GameLabels.SummonAmount,
        "contribution"=>OverviewPage.PersonalContributionName,
        "upgrade"=>ModText.Get("follow.gain"),
        "channel"=>GameLabels.OrbsChanneled,
        "eachDamage" or "eachBlock" or "heldDamage" or "heldBlock"=>ModText.Get("origin."+key),
        "stacks" or "turns" or "perTurn" or "linear" or "shapley" or "timing" or "once"=>ModText.Get("guide."+key),
        _=>MetricName(key)
    };

    internal static Texture2D? TermIcon(string key)=>UtilityMetricIcon(key switch
    {
        "cardCopied"=>"generated", "enemyLoss"=>"loss", "directDamage"=>"damage", "doomStacks"=>EffectMetrics.DoomStacks,
        "poison"=>"POWER.POISON_POWER", "absorbed"=>"blockAbsorbed", "protection"=>BlockContribution.Total,
        "contribution"=>"personalContribution", "upgrade"=>"upgradeGain", "channel"=>"orbChanneled",
        "stacks"=>"powerStacksAdded", "turns" or "perTurn" or "timing"=>"rounds", "share" or "linear"=>"damageShare",
        "shapley"=>"bonus", "once"=>"hitCount",
        "eachDamage" or "heldDamage" or "mean"=>"averageDamage", "eachBlock" or "heldBlock"=>"blockAbsorbed",
        _=>key
    },[],"");

    private void ShowTerm(Term term)
    {
        guideTerm=term;
        settingsCategory="Guide";
        if(overlay.page!=Page.Settings)overlay.Navigation.SetPage(Page.Settings);
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    // Read the current selection on click. Some pickers update without rebuilding the header.
    internal Control? GuideLink(Func<string> metric,Control? picker=null)
    {
        Term? Selected()
        {
            string key=metric();
            if(key=="petHeal")key="summon";
            if(key==EffectMetrics.DoomStacks)key="doomStacks";
            else if(EffectMetrics.IsAppliedStacks(key))key="stacks";
            return Topics.SelectMany(t=>t.Terms).FirstOrDefault(t=>t.Key==key);
        }
        if(Selected()==null)return picker;
        var row=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        if(picker!=null)row.AddChild(picker);
        var help=ActionButton("",()=>
        {
            if(Selected() is not {} term)return;
            guideExamples.Credit=ContributionPage.IsContributionPage(overlay.page) && overlay.preferences.ShowSourceCredit;
            ShowTerm(term);
        });
        help.Name="OpenStatGuide";
        help.AccessibilityName=ModText.Get("guide.open");
        help.Icon=ReportIcons.Line("book");
        help.IconAlignment=HorizontalAlignment.Center;
        help.ExpandIcon=true;
        help.CustomMinimumSize=new(36,36);
        help.AddThemeConstantOverride("icon_max_width",21);
        ReportIcons.Tint(help);
        ReportHints.Set(help,help.AccessibilityName);
        row.AddChild(help);
        return row;
    }

    private void DrawGuide(VBoxContainer parent)
    {
        parent.AddThemeConstantOverride("separation",12);
        var tabs=new HFlowContainer {Name="GuideTopics"};
        parent.AddChild(tabs);
        var active=Topics.Single(t=>t.Terms.Contains(guideTerm));
        bool rules=active==Rules;
        string LabelFor(Term t)=>rules?ModText.Get("guide.question."+t.Key):TermName(t.Key);
        foreach(var topic in Topics)
            AddSettingsTab(tabs,"GuideTopic_"+topic.Key,ModText.Get("guide.topic."+topic.Key),
                topic==Rules?ReportIcons.Line("book",ReportPalette.Ink):TermIcon(topic.Terms[0].Key),topic==active,
                ()=>ShowTerm(topic==active?guideTerm:topic.Terms[0]));

        var (list,detail,_,_)=ReportColumns.Add(parent,"StatGuide","GuideTerms","GuideDetail",overlay.ReportWidth>=850,16,2.4f);
        if(overlay.ReportWidth<850)
            list.AddChild(ReportSortPicker.Create("GuidePicker",guideTerm.Key,
                active.Terms.Select(t=>(t.Key,LabelFor(t))),key=>ShowTerm(active.Terms.Single(t=>t.Key==key))));
        else foreach(var term in active.Terms)
        {
            string label=LabelFor(term);
            var row=new ReportSelectionRow(label,false,term==guideTerm,()=>ShowTerm(term));
            row.Action.Name="GuideTerm_"+term.Key;
            if(term!=guideTerm)ReportHints.Set(row.Action,ModText.Get("guide.def."+term.Key));
            row.AddTitle(label,TermIcon(term.Key),iconSize:new(24,24));
            list.AddChild(row.Root);
        }

        string key=guideTerm.Key;
        var body=ReportColumns.AddHelp(detail,"Guide");
        body.AddThemeConstantOverride("separation",12);
        var title=new HBoxContainer();
        body.AddChild(title);
        var heading=ReportSelectionRow.AddTitle(title,TermName(key),TermIcon(key));
        heading.Name="GuideHeading";
        heading.AddThemeFontSizeOverride("font_size",24);
        string definition=ModText.Get("guide.def."+key);
        if(!rules && !guideTerm.ShowRule)ReportHints.Set(heading,definition);
        var back=ActionButton(ModText.Get("navigation.previous"),()=>overlay.Navigation.SetPage(Page.Settings),false);
        back.Name="GuideBack";
        title.AddChild(back);
        body.AddChild(new HSeparator());
        guideExamples.Draw(body,key,guideTerm.Demo);
        if(rules || guideTerm.ShowRule)Text(body,definition,true).Name="GuideRule";

        body.AddChild(new HSeparator());
        if(guideTerm.Location is {} location)AddLocations(body,location,key);
        if(guideTerm.Related==null)return;
        var related=Topics.SelectMany(t=>t.Terms).Single(t=>t.Key==guideTerm.Related);
        string target=Rules.Terms.Contains(related)?ModText.Get("guide.question."+related.Key):TermName(related.Key);
        string action=ModText.Get("guide.related",target);
        var link=ActionButton(action,()=>ShowTerm(related),false);
        link.Name="GuideRelated";
        link.AutowrapMode=TextServer.AutowrapMode.WordSmart;
        link.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        body.AddChild(link);
    }

    private void AddLocations(Container body,Page location,string key)
    {
        string path=overlay.Navigation.PageName(location);
        if(location is Page.Damage or Page.Utility or Page.Block)
            path=overlay.Navigation.PageName(Page.Contributions)+" → "+path;
        if(key=="summon")
            path=overlay.Navigation.PageName(Page.Contributions)+" → "+ModText.Get("contributions.more")+" → "+TermName(key);
        if(key=="protection")path+=" → "+TermName("totalBlock");
        if(key=="assist")path+=" → "+ModText.Get("overview.playerRanking")+" → "+TermName("contribution")+" → "+ModText.Get("overview.forAllies");
        var row=new HFlowContainer {Name="GuideLocations"};
        row.AddThemeConstantOverride("h_separation",16);
        body.AddChild(row);
        var label=new Label {Text=ModText.Get("guide.where")};
        label.AddThemeColorOverride("font_color",ReportPalette.Muted);
        row.AddChild(label);
        if(key is "totalDamage" or "directDamage" or "doomStacks" or "draw" or "blockGained" or "blockAbsorbed")
        {
            ReportMetricBadge.Add(row,"GuidePlayerPath",ReportIcons.Metric("teammates"),
                ModText.Get("guide.byPlayer",overlay.Navigation.PageName(Page.Overview)),18);
            ReportMetricBadge.Add(row,"GuideSourcePath",ReportIcons.Metric("effects"),ModText.Get("guide.bySource",path),18);
        }
        else row.AddChild(new Label {Text=path});
    }
}
