using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal static class DetailGroups
{
    internal sealed record DamageDetail(BattleReport Battle,HitReport Hit,string Play,List<Contribution>? Shares,
        decimal? ChargeDamage=null);

    internal static List<DamageDetail> DamageDetails(IEnumerable<(BattleReport Battle,HitReport Hit)> hits,
        string player,string card,DeckCardRow? focus=null,IEnumerable<UtilityEffect>? outcomes=null)
    {
        var result=new List<DamageDetail>();
        var charged=outcomes?.Where(e=>e.Metric==OrbProjection.Damage && e.ChargePart!=null)
            .ToLookup(e=>e.OutcomeHit!);
        foreach(var (battle,hit) in hits)
        {
            if(charged?.Contains(hit)==true)
            {
                foreach(var play in charged[hit].GroupBy(e=>e.PlayId))
                    result.Add(new(battle,hit,play.Key.Length>0?"play:"+play.Key:"unknown:"+result.Count,
                        null,play.Sum(e=>e.Amount)));
                continue;
            }
            var shares=StatusPayoutView.Parts(hit).SelectMany(part=>StatusPayoutView.Origins(battle,hit,part,player)
                .Where(origin=>focus?.Matches(battle,origin.Source,origin.Play,origin.Instance)??(origin.Source==card))
                .Select(origin=>(origin.Play,Part:part))).Distinct().ToList();
            if(shares.Count>0)
            {
                foreach(var group in shares.GroupBy(s=>s.Play))
                    result.Add(new(battle,hit,group.Key.Length>0?"play:"+group.Key:"unknown:"+result.Count,
                        group.Select(s=>s.Part).Distinct().ToList()));
            }
            else result.Add(new(battle,hit,PlayKey(battle,hit,player,card,result.Count,focus),null));
        }
        return result;
    }

    internal static List<IGrouping<BattleReport,(BattleReport Battle,HitReport Hit,int Index)>> Battles(
        IEnumerable<(BattleReport Battle,HitReport Hit)> hits) =>
        hits.Select((x,i)=>(x.Battle,x.Hit,Index:i)).GroupBy(x=>x.Battle).ToList();

    internal static string PlayKey(BattleReport battle,HitReport hit,string player,string card,int index,DeckCardRow? focus=null)
    {
        bool IsPlay(string source,string playId) => playId.Length>0 &&
            (focus?.Matches(battle,source,playId)??(source==card));
        string play="";
        if(hit.PlayerId==player && IsPlay(CardBreakdown.CardSource(battle,player,hit.Source),hit.PlayId))play=hit.PlayId;
        if(play.Length==0 && (hit.TriggerPlayerId.Length>0?hit.TriggerPlayerId:hit.PlayerId)==player &&
            IsPlay(hit.Trigger,hit.TriggerPlayId))
            play=hit.TriggerPlayId;
        if(play.Length==0)
        {
            var modifierPlays=hit.Contributions.Where(c=>c.PlayerId==player &&
                IsPlay(CardBreakdown.CardSource(battle,player,c.Source),c.PlayId)).Select(c=>c.PlayId).Distinct().Take(2).ToList();
            if(modifierPlays.Count==1)play=modifierPlays[0];
            else if(modifierPlays.Count>1)return "unknown:"+index;
        }
        if(play.Length==0)
        {
            var ownerPlays=StatusPayoutView.Parts(hit)
                .SelectMany(p=>StatusPayoutView.Origins(battle,hit,p,player))
                .Where(p=>focus?.Matches(battle,p.Source,p.Play,p.Instance)??(p.Source==card))
                .Select(p=>p.Play).Distinct().Take(2).ToList();
            if(ownerPlays.Count==1)play=ownerPlays[0];
        }
        return play.Length>0?"play:"+play:"unknown:"+index;
    }

    internal static bool IsDirectCardHit(HitReport hit,string player,string card) =>
        hit.PlayerId==player && hit.Source==card && hit.OrbActivationId==0 && hit.DamageOwners.Count==0;

    internal static int? UtilityRound(BattleReport battle,string play,IReadOnlyList<UtilityEffect> effects)
    {
        var rounds=effects.Select(e=>e.Change?.Round??e.Exhausted?.Round??e.Delivery?.Round??e.Orb?.Slot?.Round??
            e.Orb?.Settlement?.Activation.Round??e.Orb?.Orb?.Round)
            .Where(r=>r is >0).Distinct().ToList();
        if(rounds.Count==0 && play.Length>0)
            rounds=battle.Hits.Where(h=>h.PlayId==play || h.TriggerPlayId==play)
                .Select(h=>h.Round).Where(r=>r is >0).Distinct().ToList();
        return rounds.Count==1?rounds[0]:null;
    }

    internal static List<IGrouping<string,(BattleReport Battle,TeamSupportEvent Event)>> Effects(
        IEnumerable<(BattleReport Battle,TeamSupportEvent Event)> events) =>
        events.GroupBy(r=>r.Event.Subject.Length>0?r.Event.Subject:r.Event.Source)
            .OrderByDescending(g=>g.Sum(r=>r.Event.Amount)).ToList();
}
