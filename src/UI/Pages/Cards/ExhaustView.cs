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
    internal void AddExhaustSection(VBoxContainer host,List<UtilityEffect> selected,UtilitySource source,List<BattleReport> battles)
    {
        var container=new VBoxContainer {Name="ExhaustEvents"};
        host.AddChild(container,true);
        foreach(var group in selected.Where(e=>e.Metric is "exhaust" or "receivedExhaust" or "selfExhaust")
            .GroupBy(e=>e.Metric))
        {
            var firstEffect=group.First();
            string key="exhaustSource:"+source+":"+firstEffect.Battle.Id+":"+ContributionPage.UtilityDetailPlay(firstEffect)+":"+group.Key;
            var toggle=overlay.Section(container,key,MetricName(group.Key),rows=>
            {
                var ethereal=group.Where(e=>e.Metric!="exhaust" && e.Exhausted?.Reason=="ethereal").ToList();
                if(ethereal.Count>0)
                {
                    var summary=CardDetailSummary(0,[(group.Key,MetricName(group.Key),N(ethereal.Count))],battles,source.Owner);
                    overlay.Section(rows,key+":ethereal",GameLabels.Ethereal,body=>
                        NumberedDetails.Draw(body,ethereal,0,(list,e)=>DrawEthereal(list,e,battles),
                            e=>GameLabels.Turn(e.Exhausted!.Round)),viewState:overlay.Contribution.utilityActionFolds,
                        headerRight:summary,local:true).Name="EtherealExhaust";
                }
                foreach(var cardGroup in group.Where(e=>e.Exhausted!=null && (e.Metric=="exhaust" || e.Exhausted.Reason!="ethereal")).GroupBy(e=>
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

    private void DrawEthereal(VBoxContainer host,UtilityEffect effect,List<BattleReport> battles)
    {
        var item=effect.Exhausted!;
        string when=item.Round>0?ModText.Get("cardEvents.turnEnd",GameLabels.Turn(item.Round)):"";
        string where=item.FromPile.Length>0?GameLabels.Pile(item.FromPile):"";
        Text(host,CardEventGroups.Join(when,where),true);
        if(item.GrantedEthereal!=true)return;
        var battle=effect.Battle;
        var source=new UtilitySource(item.SourcePlayerId,item.Source);
        string name=Display([battle],source.Owner,source.Id);
        string player=source.Owner==item.PlayerId?"":CardEventGroups.Player(battle,source.Owner);
        string title=CardEventGroups.Join(player,name,CardEventGroups.Action(battle,item.PlayId,source.Id,source.Owner));
        var link=new ReportDetailRow(host,title,UtilityArt([battle],source),
            ()=>overlay.Contribution.OpenProvider(battles,source,battle,item.PlayId,focusEffect:true),
            hint:ModText.Get("cardEvents.grantedExhaust",name,UtilityCardName(item.Card,item.CardId,item.UpgradeLevel),GameLabels.Ethereal));
        link.Target.Name="EtherealProvider";
        link.Target.SetMeta("play_id",item.PlayId);
        link.Target.SetMeta("player_id",source.Owner);
    }
}
