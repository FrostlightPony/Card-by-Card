using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed partial class ReportAccolades
{
    private bool readCards;
    private void ReadCards()
    {
        if(readCards || fights.Count==0)return;
        readCards=true;
        var range=fights.Select(f=>f.Battle).ToList();
        var all=query.Contributions(range,owner,splitGeneratedBySource:true)
            .Where(c=>!c.Row.IsFallback && c.Row.UpgradeLevel>=0 && c.Row.GeneratedCreator!="enemy").ToList();
        if(all.Count==0)return;
        decimal damage=fights.Sum(f=>f.Damage);
        decimal assist=fights.Sum(f=>f.Scores[owner].Assist);
        decimal plays=fights.Sum(f=>f.Plays.Count);
        decimal block=fights.Sum(f=>f.Metric("blockAbsorbed"));
        decimal generated=wholeRun?all[0].RangeEffects.Where(e=>e.Metric=="generated").Sum(e=>e.Amount):0;
        decimal Damage(DeckContributions c)=>c.Row.Damage+c.Totals.GetValueOrDefault("triggeredDamage");
        decimal Block(DeckContributions c)=>c.Totals.GetValueOrDefault("blockAbsorbed")+c.Totals.GetValueOrDefault(OrbProjection.Absorbed);
        decimal bestDamage=all.Max(Damage),bestBlock=all.Max(Block);
        int bestPlays=all.Max(c=>c.Row.Plays);
        var acts=wholeRun?ActComparison.Read(route,range):[];
        foreach(var c in all)
        {
            var row=c.Row;
            var awards=new List<Accolade>();
            if(wholeRun)
            {
                decimal dealt=Damage(c),absorbed=Block(c),bonus=CardBreakdown.ForDeck(owner,c).Provided;
                if(dealt==bestDamage && Share(dealt,damage) is >=25 and <=100 &&
                    row.DamageDetails.Where(d=>d.Amount>0).Select(d=>d.Battle)
                        .Concat(c.Triggered.Keys.Select(k=>k.Item1)).Distinct().Count()>=3)
                    awards.Add(new("C01","damage",dealt,Percent:Share(dealt,damage)));
                if(row.Plays==bestPlays && Share(row.Plays,plays) is >=10 &&
                    fights.Count(f=>f.Plays.Any(p=>row.Matches(f.Battle,p.CardId,p.Id,p.InstanceId)))>=5)
                    awards.Add(new("C02","plays",row.Plays,Percent:Share(row.Plays,plays)));
                if(bonus>dealt && Share(bonus,damage+assist) is >=20 &&
                    c.Bonuses.Keys.Select(k=>k.Item1).Distinct().Count()>=3)
                    awards.Add(new("C03","bonus",bonus,Percent:Share(bonus,damage+assist)));
                if(absorbed==bestBlock && Share(absorbed,block) is >=25 and <=100 &&
                    c.Effects.Where(e=>e.Metric is "blockAbsorbed" or OrbProjection.Absorbed && e.Amount>0)
                        .Select(e=>e.Battle).Distinct().Count()>=3)
                    awards.Add(new("C04","blockAbsorbed",absorbed,Percent:Share(absorbed,block)));
                var created=c.Effects.Where(e=>e.Metric=="generated" && e.Amount>0).ToList();
                decimal count=created.Sum(e=>e.Amount);
                if(count>=10 && Share(count,generated) is >=40 && created.Select(e=>e.Battle).Distinct().Count()>=3)
                    awards.Add(new("C05","generated",count,Percent:Share(count,generated)));
                if(row.Origin=="deck")
                {
                    Lifetime(c,awards);
                    if(acts.Count>1)CompareActs(c,acts,awards);
                }
            }
            foreach(var fight in fights)CardInFight(fight,c,awards);
            if(wholeRun)
            {
                var engines=awards.Where(a=>a.Code is "C05" or "C06" or "C07")
                    .GroupBy(a=>a.PlayedLevel??row.UpgradeLevel).ToList();
                foreach(var group in engines)
                {
                    int count=group.Select(a=>a.Code).Distinct().Count();
                    if(count>=2)awards.Add(new("C18","effects",count,PlayedLevel:group.Key));
                }
            }
            if(awards.Count>0)cards.Add(c,awards);
        }
    }

    private void CardInFight(Fight f,DeckContributions c,List<Accolade> result)
    {
        var b=f.Battle;
        var row=c.Row;
        var plays=f.Plays.Where(p=>row.Matches(b,p.CardId,p.Id,p.InstanceId)).ToList();
        var resources=c.Effects.Where(e=>e.Battle==b && e.Amount>0 && e.Metric is "draw" or "energy").ToList();
        if(resources.Count>0)
        {
            // A permanent card may have been upgraded later. A turn or play keeps the grade it had then.
            var byPlay=plays.ToDictionary(p=>p.Id);
            foreach(var grade in resources.GroupBy(e=>byPlay.TryGetValue(e.PlayId,out var p)
                ?p.Card?.UpgradeLevel??p.UpgradeLevel:row.UpgradeLevel))
                CardResources(b,byPlay,grade.Key,grade,result);
        }
        foreach(var instance in plays.Where(p=>p.InstanceId.Length>0).GroupBy(p=>p.InstanceId))
        {
            int count=instance.Count();
            if(count>=8 && Share(count,f.Plays.Count) is >=15)
                result.Add(new("C11","plays",count,b,Share(count,f.Plays.Count),Play:instance.First().Id));
            int reused=instance.Count(p=>p.Retrieved);
            if(reused>=3)result.Add(new("C16","retrieve",reused,b,Play:instance.Last(p=>p.Retrieved).Id));
        }
        foreach(var play in f.Direct.Where(h=>row.Matches(b,h.Source,h.PlayId)).GroupBy(h=>h.PlayId))
        {
            var kills=play.Where(h=>h.HpLoss>0 && h.TargetHpAfter==0 &&
                b.Enemies.Exists(e=>e.Id==h.TargetId && e.CurrentHp==0) &&
                ReferenceEquals(h,b.Hits.LastOrDefault(x=>x.TargetId==h.TargetId && x.HpLoss>0)))
                .Select(h=>h.TargetId).Distinct().Count();
            if(kills>=3)result.Add(new("C12","kills",kills,b,Play:play.Key));
            decimal amount=play.Sum(h=>h.HpLoss+h.Blocked);
            if(f.Plays.Count>=5 && amount>=50 && Share(amount,f.Damage) is >=50)
                result.Add(new("C13","damage",amount,b,Share(amount,f.Damage),Play:play.Key));
        }
        foreach(var group in f.Team.Where(e=>e.GiverId==owner && e.Kind is "bonusDamage" or "prevented" &&
            row.Matches(b,DeckProjection.CardSource(b,owner,e.Source),e.SourcePlayId,
                e.SourceCard?.InstanceId??"")).GroupBy(e=>e.RecipientId))
        {
            var bonus=group.Where(e=>e.Kind=="bonusDamage").ToList();
            decimal boost=bonus.Sum(e=>e.Amount),total=f.Scores.GetValueOrDefault(group.Key).Dealt;
            if(Share(boost,total) is >=25 && bonus.Where(e=>e.HitNumber>0).Select(e=>e.HitNumber).Distinct().Count()>=3)
                result.Add(new("C14","assist",boost,b,Share(boost,total),group.Key));
            var shield=group.Where(e=>e.Kind=="prevented" && e.Round>0).ToList();
            decimal used=shield.Sum(e=>e.Amount);
            if(shield.Select(e=>e.Round).Distinct().Count()>=2 && f.HealthShare(used,group.Key) is >=50)
                result.Add(new("C15","blockAbsorbed",used,b,f.HealthShare(used,group.Key),group.Key));
        }
        decimal self=c.Effects.Where(e=>e.Battle==b && e.Metric=="selfDamageUnblocked").Sum(e=>e.Amount);
        if(f.HealthShare(self,owner) is >=15)result.Add(new("C17","selfDamageUnblocked",self,b,f.HealthShare(self,owner)));
    }

    private static void CardResources(BattleReport battle,Dictionary<string,CardPlayReport> byPlay,int level,
        IEnumerable<UtilityEffect> effects,List<Accolade> awards)
    {
        // A delayed draw belongs to the turn it settled in. Do not assign undated totals to the casting turn.
        var turns=ContributionTrend.ByRound(effects).Where(t=>t.Key>0).ToList();
        foreach(var turn in turns)
        {
            foreach(var group in turn.GroupBy(e=>e.Metric))
            {
                bool draw=group.Key=="draw";
                decimal amount=group.Sum(e=>e.Amount);
                if(amount<(draw?4:3))continue;
                string id=group.Select(e=>e.PlayId).Distinct().Take(2).Count()==1?group.First().PlayId:"";
                awards.Add(new(draw?"C06":"C07",group.Key,amount,battle,Play:id,Round:turn.Key,PlayedLevel:level));
            }
        }

        // The play ID survives across turns. Only combine payouts to the same player at the same time.
        foreach(var played in turns.SelectMany(t=>t).Where(e=>e.RecipientId is {Length:>0} && byPlay.ContainsKey(e.PlayId))
            .GroupBy(e=>e.PlayId))
        {
            var play=byPlay[played.Key];
            if(play.Round is not >0)continue;
            var candidates=new List<Accolade>();
            foreach(var recipient in played.GroupBy(e=>e.RecipientId!))
            {
                string peer=recipient.Key==play.PlayerId?"":recipient.Key;
                var immediate=recipient.Where(e=>e.RecordedRound==play.Round && e.Timing==EffectTiming.OnPlay &&
                    (e.TriggerPlayId.Length==0 || e.TriggerPlayId==play.Id) &&
                    (e.Trigger.Length==0 || e.Trigger==play.CardId) &&
                    (e.TriggerOwner.Length==0 || e.TriggerOwner==play.PlayerId));
                decimal draw=immediate.Where(e=>e.Metric=="draw").Sum(e=>e.Amount);
                decimal energy=immediate.Where(e=>e.Metric=="energy").Sum(e=>e.Amount);
                if(draw>=2 && energy>=2)
                    candidates.Add(new("C23","draw",draw,battle,Peer:peer,Play:play.Id,Round:play.Round,Energy:energy,PlayedLevel:level));

                var later=recipient.Where(e=>e.Timing==EffectTiming.TurnStart && e.RecordedRound>play.Round)
                    .GroupBy(e=>e.RecordedRound).Select(g=>new {Round=g.Key,
                        Draw=g.Where(e=>e.Metric=="draw").Sum(e=>e.Amount),
                        Energy=g.Where(e=>e.Metric=="energy").Sum(e=>e.Amount)}).ToList();
                if(later.Count==0)continue;
                var paired=later.Where(t=>t.Draw>=1 && t.Energy>=1).ToList();
                if(paired.Count>=2)
                    candidates.Add(new("C24","draw",paired.Sum(t=>t.Draw),battle,Peer:peer,Play:play.Id,
                        Energy:paired.Sum(t=>t.Energy),PlayedLevel:level,PayoutRounds:paired.Count));
                else if(paired.SingleOrDefault() is {} next && next.Round==play.Round+1 && next.Draw>=2 && next.Energy>=2)
                    candidates.Add(new("C26","draw",next.Draw,battle,Peer:peer,Play:play.Id,
                        Round:next.Round,Energy:next.Energy,PlayedLevel:level));
                else
                {
                    var draws=later.Where(t=>t.Draw>=1).ToList();
                    var gains=later.Where(t=>t.Energy>=1).ToList();
                    if(draws.Count>=4 && draws.Count>=gains.Count)
                        candidates.Add(new("C25","draw",draws.Sum(t=>t.Draw),battle,Peer:peer,Play:play.Id,
                            PlayedLevel:level,PayoutRounds:draws.Count));
                    else if(gains.Count>=4)
                        candidates.Add(new("C25","energy",gains.Sum(t=>t.Energy),battle,Peer:peer,Play:play.Id,
                            PlayedLevel:level,PayoutRounds:gains.Count));
                }
            }
            // A party-wide play earns each title once. Keep the chosen recipient's actual values together.
            foreach(var group in candidates.GroupBy(a=>a.Code))
                awards.Add(group.OrderByDescending(a=>a.PayoutRounds).ThenByDescending(a=>a.Amount)
                    .ThenByDescending(a=>a.Energy).First());
        }
    }

    private void Lifetime(DeckContributions card,List<Accolade> result)
    {
        var row=card.Row;
        var starts=row.Visits.Where(v=>v.Copy!=null).ToLookup(v=>v.Battle);
        var actionsByBattle=row.Played.ToLookup(p=>p.Battle,p=>p.Play);
        var visits=fights.SelectMany((f,index)=>starts[f.Battle]
            .Where(v=>f.Player.StartingDeck?.Contains(v.Face)==true)
            .Select(v=>(Fight:f,Index:index,v.Face,v.Copy)));
        foreach(var life in visits.GroupBy(v=>v.Copy))
        {
            int turns=0,draws=0,streak=0,longest=0,previous=-2,upgraded=-1;
            var played=new List<(Fight Fight,CardPlayReport Play)>();
            var list=life.OrderBy(v=>v.Index).ToList();
            int previousGrade=0;
            foreach(var (f,index,face,_) in list)
            {
                var actions=actionsByBattle[f.Battle].Where(p=>p.Card?.RunInstanceId==face.RunInstanceId ||
                    face.InstanceId.Length>0 && p.DeckInstanceId==face.InstanceId).ToList();
                played.AddRange(actions.Select(p=>(f,p)));
                streak=actions.Count==0?0:index==previous+1?streak+1:1;
                longest=Math.Max(longest,streak);
                if(index==previous+1 && face.UpgradeLevel>previousGrade)upgraded=index;
                previousGrade=face.UpgradeLevel;
                previous=index;
                if(f.Player.DeckTurns?.GetValueOrDefault(face.RunInstanceId) is not {} history)continue;
                turns+=TurnSpan.Count(history.Turns);
                draws+=history.PlayableDraws;
            }
            if(longest>=10)result.Add(new("C08","fights",longest));
            if(list.Count>=3 && played.Count==1)
            {
                var (f,play)=played[0];
                decimal amount=f.Direct.Where(h=>h.PlayId==play.Id).Sum(h=>h.Blocked+h.HpLoss);
                if(Share(amount,f.Damage) is >=40)
                    result.Add(new("C09","damage",amount,f.Battle,Share(amount,f.Damage),Play:play.Id));
            }
            if(turns>=20 && draws>=3 && played.Count==0 && row.Plays==0 && card.Hits.Count==0 &&
                !card.Effects.Any(e=>e.Amount!=0) &&
                list.All(v=>v.Face.Type is "Attack" or "Skill" or "Power" &&
                    !v.Fight.Battle.Entries.Exists(e=>e.PlayerId==owner && e.Source==row.CardId && e.Amount>0)))
                result.Add(new("C10","turns",turns));
            if(upgraded>=0 && played.All(p=>p.Fight.Battle.Floor<fights[upgraded].Battle.Floor) &&
                list.Count(v=>v.Index>=upgraded)==fights.Count-upgraded &&
                list[^1].Index==fights.Count-1 && fights[^1].Player.Deck?.Contains(life.Key!)==true)
                result.Add(new("C21","fights",list.Count(v=>v.Index>=upgraded),Floor:fights[upgraded].Battle.Floor));
            var first=list[0];
            if(list.Count==1 && first.Face.FloorAddedToDeck is int acquired &&
                (first.Index==0 || acquired>=fights[first.Index-1].Battle.Floor &&
                    fights[first.Index-1].Player.StartingDeck is {} previousDeck && !previousDeck.Exists(c=>c.RunInstanceId==first.Face.RunInstanceId)) &&
                first.Fight.Player.StartingDeck!.Count(c=>c.CardId==row.CardId)==1 &&
                first.Index+1<fights.Count && fights[first.Index+1].Player.StartingDeck is {} next &&
                !next.Exists(c=>c.CardId==row.CardId) &&
                route.Any(n=>n.Floor>=first.Fight.Battle.Floor && n.Floor<=fights[first.Index+1].Battle.Floor &&
                    n.Players.Any(p=>p.PlayerId==owner && p.Results.Exists(r=>r.Kind=="CardsRemoved" &&
                        r.ModelId==row.CardId && r.UpgradeLevel==first.Face.UpgradeLevel))))
                result.Add(new("C22","fights",1,first.Fight.Battle));
        }
    }

    private void CompareActs(DeckContributions card,List<ActComparison> acts,List<Accolade> result)
    {
        var row=card.Row;
        (int Act,decimal Rate,decimal Share)? last=null;
        foreach(var act in acts)
        {
            if(!act.Complete)continue;
            var members=fights.Where(f=>act.Battles.Contains(f.Battle)).ToList();
            decimal total=members.Sum(f=>f.Damage);
            int played=members.Sum(f=>f.Plays.Count(p=>row.Matches(f.Battle,p.CardId,p.Id,p.InstanceId)));
            if(played<3 || total<=0)continue;
            decimal damage=row.DamageDetails.Where(d=>act.Battles.Contains(d.Battle)).Sum(d=>d.Amount)+
                card.Triggered.Where(p=>act.Battles.Contains(p.Key.Item1)).Sum(p=>p.Value);
            decimal share=damage/total;
            decimal rate=share*members.Sum(f=>f.Plays.Count)/played;
            if(last is {} before && before.Act+1==act.Number)
            {
                if(before.Rate>0 && rate>=2*before.Rate)result.Add(new("C19","growth",rate/before.Rate));
                if(before.Act==1 && before.Share>=.3m && share<.1m)
                    result.Add(new("C20","damageShare",100*before.Share));
            }
            last=(act.Number,rate,share);
        }
    }
}
