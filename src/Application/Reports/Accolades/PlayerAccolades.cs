using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed partial class ReportAccolades
{
    private bool readPlayers;
    private void ReadPlayers()
    {
        if(readPlayers)return;
        readPlayers=true;
        foreach(var f in fights)
        {
            Offense(f);
            Survival(f);
            PlayStyle(f);
            Specialties(f);
            if(f.Scores.Count>1)Teamwork(f);
        }
        foreach(var (floor,room) in rooms)
        foreach(var v in room.Shop?.Visitors.Where(v=>v.PlayerId==owner)??[])
        {
            if(v.GoldOnEntry is not >0 || v.Purchases.Count==0)continue;
            decimal spent=v.Purchases.Sum(s=>(decimal)Math.Max(0,s.Price));
            if(spent>=300 && Share(spent,v.GoldOnEntry.Value) is >=75)
                players.Add(new("F12","goldLost",spent,Percent:Share(spent,v.GoldOnEntry.Value),Floor:floor));
            if(v.GoldOnEntry>=200 && v.GoldOnExit is >=0 and <=5 && spent>=v.GoldOnEntry-5)
                players.Add(new("F15","goldLost",spent,Floor:floor));
        }
    }

    private void Offense(Fight f)
    {
        var b=f.Battle;
        decimal dealt=f.Damage;
        decimal? share=Share(dealt,f.Total);
        int n=f.Scores.Count;
        if(n>=3 && share is >=75)players.Add(new("O03","damage",dealt,b,share));
        else if(n>=3 && share is >=50)players.Add(new("O02","damage",dealt,b,share));
        else if(n>=2 && dealt>0 && dealt>=1.5m*f.Average && dealt==f.Scores.Values.Max(s=>s.Dealt))
            players.Add(new("O01","damage",dealt,b,share));

        var peak=f.Direct.MaxBy(h=>h.Blocked+h.HpLoss);
        if(peak!=null)
        {
            decimal hit=peak.Blocked+peak.HpLoss;
            if(hit>=100 && Share(hit,dealt) is >=25)
                players.Add(new("O04","damage",hit,b,Share(hit,dealt),Play:peak.PlayId,Round:peak.Round));
        }
        foreach(var group in f.Direct.GroupBy(h=>h.PlayId))
        {
            decimal amount=group.Sum(h=>h.Blocked+h.HpLoss);
            int targets=group.Select(h=>h.TargetId).Distinct().Count();
            if(group.Count()>1 && amount>=200 && Share(amount,dealt) is >=30)
                players.Add(new("O05","damage",amount,b,Share(amount,dealt),Play:group.Key));
            if(group.Count()>=10)players.Add(new("O06","hits",group.Count(),b,Play:group.Key));
            if(targets>=4)players.Add(new("O07","targets",targets,b,Play:group.Key));
        }
        foreach(var r in f.Rounds)
        {
            if(!r.Players.TryGetValue(owner,out var turn))continue;
            decimal amount=turn.Damage;
            decimal? ratio=Share(amount,dealt);
            if(r.Number==1 && amount>=150 && ratio is >=50)
                players.Add(new("O09","damage",amount,b,ratio,Round:r.Number));
            if(amount>=500 && ratio is >=50)players.Add(new("O10","damage",amount,b,ratio,Round:r.Number));
            if(n>=3 && amount>=150 && Share(amount,r.Players.Values.Sum(t=>t.Damage)) is >=95)
                players.Add(new("F13","damage",amount,b,Share(amount,r.Players.Values.Sum(t=>t.Damage)),Round:r.Number));
        }
    }

    private void Survival(Fight f)
    {
        var b=f.Battle;
        var p=f.Player;
        var start=f.Rounds.FirstOrDefault()?.StartingVitals.GetValueOrDefault(owner);
        decimal gained=f.Metric("blockGained"),used=f.Metric("blockAbsorbed");
        decimal received=f.Rounds.Sum(r=>r.Players.GetValueOrDefault(owner)?.Block??0);
        if(received>f.Damage && f.HealthShare(received,owner) is >=180)
            players.Add(new("S01","blockGained",received,b));
        if(f.HealthShare(used,owner) is >=150)players.Add(new("S02","blockAbsorbed",used,b));
        if(f.HealthShare(gained,owner) is >=60 && Share(used,gained) is >=95 and <=100)
            players.Add(new("S04","blockAbsorbed",used,b,Share(used,gained),Total:gained));
        if(f.HealthShare(gained,owner) is >=180 && Share(used,gained) is <20)
            players.Add(new("S05","blockGained",gained,b,Share(used,gained),Absorbed:used));
        int streak=0;
        foreach(var r in f.Rounds)
        {
            var turn=r.Players.GetValueOrDefault(owner);
            if(turn!=null && turn.Damage==0 && f.HealthShare(turn.Block,owner) is >=50)
                players.Add(new("S03","blockGained",turn.Block,b,Round:r.Number));
            if(turn!=null && f.HealthShare(turn.Block,owner) is >=100 && b.Players.Count==1 &&
                !b.Entries.Exists(e=>e.Metric=="blockAbsorbed" && e.Amount>0))
                players.Add(new("S13","blockGained",turn.Block,b,Round:r.Number));
            int? hp=r.Vitals.GetValueOrDefault(owner)?.Hp;
            streak=hp<r.StartingVitals.GetValueOrDefault(owner)?.Hp?streak+1:0;
            if(streak>=3)players.Add(new("S06","turns",streak,b,Round:r.Number));
            if(hp==1 && r.Number<f.Rounds.Count && p.Vitals?.Hp>1)
                players.Add(new("S14","hp",1,b,Round:r.Number));
        }
        if(f.HealthShare(f.Metric("selfHpLoss"),owner) is >=20)
            players.Add(new("S07","selfHpLoss",f.Metric("selfHpLoss"),b));
        if(p.Vitals?.Hp==1)players.Add(new("S08","hp",1,b));
        if(p.Life is {} life)
        {
            if(life.DeathsPrevented>0)players.Add(new("S09","deathPrevented",life.DeathsPrevented,b));
            if(life.Lost==0 && b.BattleKind is "elite" or "boss" && p.Vitals?.Hp>0 && start?.Hp>0)
                players.Add(new("S10","hpLost",0,b));
            if(f.HealthShare(life.Healed,owner) is >=100)players.Add(new("S11","heal",life.Healed,b));
            if(life.RevivedRounds.Count>0)
                players.Add(new("S12","revives",life.RevivedRounds.Count,b,Round:life.RevivedRounds.Last()));
        }
        if(start!=null && p.Vitals is {} end && f.HealthShare(end.Hp-start.Hp,owner) is >=25)
            players.Add(new("S15","heal",end.Hp-start.Hp,b));
    }

    private void PlayStyle(Fight f)
    {
        var b=f.Battle;
        int count=f.Plays.Count;
        var powers=f.Plays.Where(p=>p.Card?.Type=="Power").ToList();
        if(count==0 && f.Metric("plays")==0 && b.Plays.Any(p=>p.PlayerId!=owner && f.Scores.ContainsKey(p.PlayerId)) &&
            b.TurnCaptureVersion>0 && f.Rounds.FirstOrDefault()?.StartingVitals.GetValueOrDefault(owner)?.Hp>0)
            players.Add(new("P05","plays",0,b));
        if(f.Rounds.Count>0 && f.Plays.All(p=>p.Round>0))
        {
            int last=f.Rounds[^1].Number;
            var powerIds=powers.ToDictionary(p=>p.Id,p=>p.Round!.Value);
            // An earlier payoff, even in the round the Power was played, rules out a late start.
            bool PaidOff(HitReport h,int before)
            {
                bool Played(string play)=>powerIds.TryGetValue(play,out var round) && round<before;
                return h.HpLoss+h.Blocked>0 && (h.PlayerId==owner && h.DamageOwners.Count==0 && Played(h.PlayId) ||
                    h.DamageOwners.Any(a=>a.PlayerId==owner && a.Amount>0 && Played(a.PlayId)) ||
                    h.Contributions.Any(a=>a.PlayerId==owner && a.Amount>0 && Played(a.PlayId)));
            }
            var first=powers.Count==0?null:b.Hits.FirstOrDefault(h=>PaidOff(h,int.MaxValue));
            if(first?.Round==last && PaidOff(first,last))players.Add(new("P02","powers",powers.Count,b,Round:last));
            else if(first==null && powers.Count>=2 && f.Damage==0 && f.Scores[owner].Assist==0)
            {
                if(powers.Count>=3 && 5*powers.Count>=4*count)players.Add(new("P06","powers",powers.Count,b));
                else players.Add(new("P01","powers",powers.Count,b));
            }
            if(last>=2 && f.Rounds.Take(2).All(r=>RoundTotals.Read(b,owner,r.Number)?.Damage==0))
            {
                var burst=f.Rounds.Skip(2).MaxBy(r=>r.Players.GetValueOrDefault(owner)?.Damage??0);
                decimal amount=burst?.Players.GetValueOrDefault(owner)?.Damage??0;
                if(burst!=null && powers.Any(p=>p.Round<=2) && amount>=150 && Share(amount,f.Damage) is >=50)
                    players.Add(new("P04","damage",amount,b,Share(amount,f.Damage),Round:burst.Number));
                if(f.Plays.Count(p=>p.Round<=2)>=6 && f.Team.Any(e=>e.GiverId==owner && e.Round is 1 or 2 && Benefit(e)))
                    players.Add(new("P19","plays",f.Plays.Count(p=>p.Round<=2),b));
            }
            foreach(var r in f.Rounds)
            {
                int played=f.Plays.Count(p=>p.Round==r.Number);
                int power=powers.Count(p=>p.Round==r.Number);
                if(power>=5)players.Add(new("P03","powers",power,b,Round:r.Number));
                if(played>=12 && Share(played,count) is >=25)
                    players.Add(new("P07","plays",played,b,Round:r.Number));
            }
        }
        int drawn=0;
        foreach(var r in f.Rounds)
        {
            int cards=r.Players.GetValueOrDefault(owner)?.Drawn??0;
            drawn+=cards;
            if(cards>=15 && cards>=.5m*f.Player.StartingDeck?.Count)
                players.Add(new("P08","draw",cards,b,Round:r.Number));
        }
        if(f.Player.StartingDeck is {Count:>0} deck && drawn>=deck.Count*5)
            players.Add(new("P09","draw",drawn,b));
        int discarded=b.Exhausts.Count(x=>x.PlayerId==owner);
        if(count>0 && f.Metric("generated")>=20 && f.Metric("generated")>=count*.4m)
            players.Add(new("P10","generated",f.Metric("generated"),b));
        if(count>0 && discarded>=20 && discarded>=count*.4m)players.Add(new("P11","exhausted",discarded,b));
        if(count>0 && f.Metric("energy")>=25 && f.Metric("energy")>=count*.5m)
            players.Add(new("P12","energy",f.Metric("energy"),b));
        int potions=b.PotionUses.Count(p=>p.PlayerId==owner);
        if(potions>=3)players.Add(new("P13","potions",potions,b));
        // C11 rewards one heavily played copy. P14 describes cycling several distinct copies.
        var repeated=f.Plays.Where(p=>p.InstanceId.Length>0).GroupBy(p=>p.InstanceId)
            .Select(g=>g.Count()).Where(n=>n>=4).ToList();
        int repeatedPlays=repeated.Sum();
        if(repeated.Count>=2 && Share(repeatedPlays,count) is decimal repeatShare && repeatShare>=30)
            players.Add(new("P14","plays",repeatedPlays,b,repeatShare));
        int automatic=ExtraPlay.Confirmed(b).Count(e=>e.Change.Metric=="cardAutoPlayed" && e.Play.PlayerId==owner);
        if(automatic>=10 && Share(automatic,count) is >=25)players.Add(new("P15","cardAutoPlayed",automatic,b));
        if(count>0 && f.Metric("energySaved")>=10 && f.Metric("energySaved")>=count*.25m)
            players.Add(new("P16","energySaved",f.Metric("energySaved"),b));
        if(f.Metric("extraTurn")>0)players.Add(new("P17","extraTurn",f.Metric("extraTurn"),b));
        if(count>=80)players.Add(new("P18","plays",count,b));
    }

    private void Specialties(Fight f)
    {
        var b=f.Battle;
        decimal Owned(HitReport h)=>h.DamageOwners.Count==0?(h.PlayerId==owner?h.HpLoss+h.Blocked:0):
            h.DamageOwners.Where(c=>c.PlayerId==owner).Sum(c=>c.Amount);
        decimal poison=b.Hits.Where(h=>h.Source is "POWER.POISON_POWER" or "POWER.POISON" or "POISON").Sum(Owned);
        decimal doom=f.Metric("effectiveDoom");
        if(poison>=100 && Share(poison,f.Damage) is >=50)players.Add(new("F01","damage",poison,b,Share(poison,f.Damage)));
        if(doom>=150 && Share(doom,f.Damage) is >=30)players.Add(new("F02","effectiveDoom",doom,b,Share(doom,f.Damage)));
        int ends=b.Hits.Count(h=>EffectMetrics.IsDoom(h.Source) && Owned(h)>0);
        if(ends>=3)players.Add(new("F03","kills",ends,b));
        if(f.HealthShare(f.Metric("summon"),owner) is >=90)players.Add(new("F04","summon",f.Metric("summon"),b));
        if(f.HealthShare(f.Metric("summonLost"),owner) is >=45)players.Add(new("F05","summonLost",f.Metric("summonLost"),b));
        int orbs=b.Orbs.Count(o=>o.PlayerId==owner && o.ChannelObserved);
        if(orbs>=20)players.Add(new("F06","orbs",orbs,b));
        var settled=OrbHistory.Settlements(b).Where(s=>s.Orb.PlayerId==owner && s.Activation.Completed).ToList();
        decimal lightning=settled.Where(s=>s.Orb.ModelId.EndsWith("LIGHTNING_ORB",StringComparison.Ordinal))
            .SelectMany(s=>s.Hits).Distinct().Sum(Owned);
        decimal frost=settled.Where(s=>s.Orb.ModelId.EndsWith("FROST_ORB",StringComparison.Ordinal))
            .Sum(s=>s.Activation.BlockAbsorbed);
        if(lightning>=100 && Share(lightning,f.Damage) is >=40)players.Add(new("F07","damage",lightning,b,Share(lightning,f.Damage)));
        if(f.HealthShare(frost,owner) is >=100)players.Add(new("F08","blockAbsorbed",frost,b));
        if(f.Plays.Count>0 && f.Metric("stars")>=20 && f.Metric("stars")>=f.Plays.Count*.5m)players.Add(new("F09","stars",f.Metric("stars"),b));
        if(f.Plays.Count>0 && f.Metric("forge")>=80 && f.Metric("forge")>=f.Plays.Count*2)players.Add(new("F10","forge",f.Metric("forge"),b));
        decimal buff=b.Hits.Where(h=>h.PlayerId==owner).SelectMany(h=>h.Contributions)
            .Where(c=>c.PlayerId==owner && c.Amount>0).Sum(c=>c.Amount);
        if(buff>=60 && Share(buff,f.Damage) is >=40)players.Add(new("F11","bonus",buff,b,Share(buff,f.Damage)));
        int gold=Math.Max(f.Player.Vitals?.Gold??0,f.Rounds.Select(r=>r.Vitals.GetValueOrDefault(owner)?.Gold??0).DefaultIfEmpty().Max());
        if(gold>=1000)players.Add(new("F14","gold",gold,b));
        // Count a payout once, even when both the origin and the trigger were relics.
        bool Relic(string source,string trigger,string by)=>RelicProjection.Id(b,owner,source)!=null ||
            trigger.Length>0 && (by.Length==0 || by==owner) && RelicProjection.Id(b,owner,trigger)!=null;
        decimal relic=b.Hits.Sum(h=>h.DamageOwners.Count==0?
            (h.PlayerId==owner && Relic(h.Source,h.Trigger,h.TriggerPlayerId)?h.Blocked+h.HpLoss:0):
            h.DamageOwners.Where(s=>s.PlayerId==owner && Relic(s.Source,
                s.Trigger.Length>0?s.Trigger:h.Trigger,s.Trigger.Length>0?s.TriggerPlayerId:h.TriggerPlayerId)).Sum(s=>s.Amount));
        if(relic>=100 && Share(relic,f.Damage) is >=60 and <=100)players.Add(new("F16","damage",relic,b,Share(relic,f.Damage)));
        if(f.Rounds.Count>=20)players.Add(new("F17","turns",f.Rounds.Count,b));
    }
}
