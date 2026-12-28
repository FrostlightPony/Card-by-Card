using CombatStatistics.Application.Reports;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class CardDetails
{
    internal void AddExhaustSection(VBoxContainer host,List<UtilityEffect> selected,UtilitySource source)
    {
        var container=new VBoxContainer {Name="ExhaustEvents"};
        host.AddChild(container,true);
        foreach(var group in selected.Where(e=>e.Metric is "exhaust" or "receivedExhaust" or "selfExhaust").GroupBy(e=>e.Metric))
        {
            var firstEffect=group.First();
            string key="exhaustSource:"+source+":"+firstEffect.Battle.Id+":"+ContributionPage.UtilityDetailPlay(firstEffect)+":"+group.Key;
            var toggle=overlay.Section(container,key,MetricName(group.Key),rows=>
            {
                foreach(var cardGroup in group.Where(e=>e.Exhausted!=null).GroupBy(e=>
                {
                    var card=e.Exhausted!;
                    return CardIdentity.Face(card.Card??new DeckCardSnapshot {CardId=card.CardId,UpgradeLevel=card.UpgradeLevel});
                }))
                {
                    var records=cardGroup.ToList();
                    var first=records[0].Exhausted!;
                    string name=UtilityCardName(first.Card,first.CardId,first.UpgradeLevel);
                    CardDetailFold(rows,key+":"+cardGroup.Key,name,first.Card,first.CardId,records.Sum(e=>e.Amount),
                        records,(body,e)=>overlay.Contribution.DrawCardEvents(body,CardEventGroups.Exhaust([(e.Battle,e.Exhausted!)],source.Owner),
                            source,"ExhaustCard"),
                        e=>e.Exhausted!.Round>0?GameLabels.Turn(e.Exhausted.Round):BattleLabel(e.Battle));
                }
                foreach(var effect in group.Where(e=>e.Exhausted==null))
                    Text(rows,ModText.Get("common.cardNameUnavailable")+" ×"+N(effect.Amount),true);
            },headerRight:CardDetailSummary(group.Sum(e=>e.Amount)));
            toggle.SetMeta("exhaust_source",source.Id);
        }
    }
}
