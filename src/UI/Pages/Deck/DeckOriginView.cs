using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;
using Acquisition=CombatStatistics.Application.Reports.DeckOrigins.Acquisition;

namespace CombatStatistics.UI;

public sealed partial class DeckView
{
    internal string AcquisitionText(DeckCardSnapshot card)=>Origins==null?"":string.Join("  ",AcquisitionLines(Origins.For(card)));

    private static IEnumerable<ReportHints.Detail> AcquisitionLines(Acquisition origin)
    {
        string floor=origin.Floor>0?ModText.Get("origin.acquired",origin.Floor):"";
        string source=origin.Source.Length>0?Display([],"",origin.Source):"";
        var icon=origin.Kind switch
        {
            "shop" or "event"=>UiTexture("images/ui/run_history/"+origin.Kind+".png"),
            "reward" or "transform" or "grant" when source.Length>0=>UtilityArt([],new("",origin.Source)),
            "reward"=>ReportIcons.Metric("rewardOffered"),
            "transform"=>ReportIcons.Metric("cardTransformed"),
            "console"=>ReportIcons.Metric("command"),
            "initial"=>ReportIcons.Metric("deck"),
            _=>null
        };
        string label=origin.Kind switch
        {
            "initial"=>ModText.Get("origin.initial"),
            "shop"=>RouteNavigation.RoomName("Shop"),
            "event"=>origin.Source.Length>0?GameLabels.Name(origin.Source):RouteNavigation.RoomName("Event"),
            "reward"=>CardEventGroups.Join(source,GameLabels.NativeTerm("static_hover_tips","CARD_REWARD.title")),
            "transform"=>source.Length>0?ModText.Get("origin.transformedBy",source):ModText.Get("origin.transformed"),
            "console"=>ModText.Get("origin.console"),
            "grant"=>ModText.Get("origin.addedBy",source),
            _=>origin.Floor>0?"":ModText.Get("common.unknownSource")
        };
        if(origin.Place.Length>0)
        {
            yield return new(CardEventGroups.Join(floor,GameLabels.Name(origin.Place)),UiTexture("images/ui/run_history/event.png"));
            floor="";
        }
        yield return new(CardEventGroups.Join(floor,label),icon);
    }

    internal static string GrantName(DeckOrigins.EnchantmentGrant grant)=>
        grant.Source.StartsWith("EVENT.",System.StringComparison.Ordinal)?GameLabels.Name(grant.Source):
            Display([],grant.Owner,grant.Source);

    private void SetOrigin(Cell cell)
    {
        var row=cell.Copy??cell.Row;
        var face=cell.Generated?.Face??row;
        var copies=DeckOrigins.Copies(row);
        if(row.Origin=="deck" && Origins!=null)
        {
            var groups=copies.GroupBy(Origins.For).ToList();
            foreach(var group in groups)
            {
                cell.Hint.AddRange(AcquisitionLines(group.Key));
                if(groups.Count>1)cell.Hint[^1]=cell.Hint[^1] with {Value="×"+group.Count()};
            }
            if(groups.Count==0)
            {
                if(Origins.For(row) is {Kind:"initial"} initial)cell.Hint.AddRange(AcquisitionLines(initial));
                else cell.Hint.Add(new(ModText.Get("common.unknownSource")));
            }
            if(face.ConsoleCommand is {} command)
                cell.Hint.Add(new(ModText.Get("origin.cardCommand")+"  "+command,ReportIcons.Metric("command")));
        }
        else if(GeneratedCardOrigins.For(row,cell.Generated?.Face) is {Sources.Count:>0} created)
        {
            var source=created.Sources[0];
            var art=created.FromConsole?ReportIcons.Metric("command"):created.Sources.Count==1 && !source.MissingCreator?
                UtilityArt(source.Fights.Select(f=>f.Battle).ToList(),new(source.Owner,source.Id)):null;
            cell.Hint.Add(new(created.Hint(),art));
        }
        if(face.SourceMod is {Length:>0} || face.ExternalModel)
            cell.Hint.Add(new(ModText.Get("origin.content",face.SourceMod is {Length:>0} modName?modName:ModText.Get("chart.missing")),
                ReportIcons.Metric("effects")));
        var (id,amount)=PermanentDeckIdentity.Enchantment(face);
        if(id.Length==0)return;
        var icon=RoomPage.ItemTexture("",id)??ReportIcons.Metric("cardEnchanted");
        var grants=copies.Select(c=>Origins?.Enchantment(c,id,amount)).Distinct().DefaultIfEmpty();
        foreach(var grant in grants)
            cell.Hint.Add(grant is {} item
                ?new(CardEventGroups.Join(GameLabels.Name(id),GrantName(item)),icon,GameLabels.Floor(item.Floor))
                :new(GameLabels.Name(id),icon,ModText.Get("chart.missing")));
    }
}
