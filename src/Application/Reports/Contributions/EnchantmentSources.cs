using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// A card can pay out on several plays. A play can have many hits, or grant
// Block which is absorbed later. Count these independently of the amounts.
internal sealed record EnchantmentSources(List<DeckCardSnapshot> Faces,bool CountKnown,decimal? Amount,
    int? Plays,int? Turns,int Fights)
{
    internal static EnchantmentSources? For(IEnumerable<BattleReport> battles,UtilitySource source,DeckOrigins? origins=null)
    {
        if(!source.Id.StartsWith("ENCHANTMENT.",StringComparison.Ordinal))return null;
        var targets=new Dictionary<(string Model,string Instance),DeckCardSnapshot>();
        var amounts=new HashSet<decimal?>();
        bool known=true;
        int? plays=0,turns=0;
        int fights=0;
        foreach(var battle in battles.Distinct())
        {
            var triggers=Triggers(battle,source).Distinct().ToList();
            if(triggers.Count==0)continue;
            fights++;
            var deck=battle.Players.Find(p=>p.Id==source.Owner)?.Deck??[];
            var played=battle.Plays.Where(p=>p.PlayerId==source.Owner).ToLookup(p=>p.CardId);
            var ids=new HashSet<string>();
            var rounds=new HashSet<int>();
            DeckCardSnapshot? Face(CardPlayReport p)=>p.Card??deck.Find(c=>p.DeckInstanceId.Length>0 && c.InstanceId==p.DeckInstanceId);
            bool Matches(DeckCardSnapshot? face)=>face!=null && PermanentDeckIdentity.Enchantment(face).Id==source.Id;
            foreach(var (card,id,round) in triggers)
            {
                var candidates=played[card].Where(p=>id.Length>0?p.Id==id:round==null || p.Round==round)
                    .Where(p=>Matches(Face(p))).ToList();
                // Old aggregates without play IDs are usable only with one
                // matching enchanted play in that turn. Never infer from stacks.
                string play=id.Length>0?id:round!=null && candidates.Count==1?candidates[0].Id:"";
                if(play.Length>0)ids.Add(play);
                else plays=null;
                if((round??candidates.FirstOrDefault()?.Round) is {} turn)rounds.Add(turn);
                else turns=null;

                var faces=candidates.Select(p=>Face(p)!);
                if(play.Length==0)faces=faces.Concat(deck.Where(f=>f.CardId==card && Matches(f)));
                var matches=faces.Distinct().ToList();
                if(matches.Count==0)
                {
                    known=false;
                    amounts.Add(null);
                    continue;
                }
                foreach(var match in matches)amounts.Add(PermanentDeckIdentity.Enchantment(match).Amount);
                var copies=matches.GroupBy(f=>origins?.CopyId(f)??f.RunInstanceId).ToList();
                if(copies.Count==1 && copies[0].Key.Length>0)
                    targets[(card,copies[0].Key)]=copies[0].First();
                else
                {
                    known=false;
                    targets.TryAdd((card,""),new(){CardId=card,UpgradeLevel=-1});
                }
            }
            plays+=ids.Count;
            turns+=rounds.Count;
        }
        return fights==0?null:new(targets.Values.ToList(),known,amounts.Count==1?amounts.First():null,plays,turns,fights);
    }

    private static IEnumerable<(string Card,string Play,int? Round)> Triggers(BattleReport battle,UtilitySource source)
    {
        foreach(var e in battle.Entries)
        {
            if(e.PlayerId!=source.Owner || e.Source!=source.Id || e.Amount==0 ||
                e.TriggerPlayerId.Length>0 && e.TriggerPlayerId!=source.Owner)continue;
            if(e.TriggerPlayId.Length==0 && e.Timing is EffectTiming.Unspecified or EffectTiming.OnPlay &&
                e.AppliedByRound is {Count:>0} rounds && rounds.Values.Sum()==e.Amount)
            {
                foreach(var (turn,amount) in rounds)
                    if(amount!=0)yield return (e.Trigger,"",turn);
            }
            else yield return (e.Trigger,e.TriggerPlayId,null);
        }
        foreach(var hit in battle.Hits)
            if(hit.PlayerId==source.Owner && hit.Contributions.Any(c=>c.PlayerId==source.Owner && c.Source==source.Id && c.Amount!=0))
                yield return (hit.Source,hit.PlayId,hit.Round);
    }
}
