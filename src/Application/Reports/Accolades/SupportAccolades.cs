using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed partial class ReportAccolades
{
    private static bool Benefit(TeamSupportEvent e)=>e.Amount>0 && e.Kind is "bonusDamage" or "prevented" or "equivalentBlock" or "heal"
        or "energy" or "draw" or "cardCreated" or "cardGiven" or "stars" or "summon" or OrbChannels.Kind or "buff";

    private void Teamwork(Fight f)
    {
        var b=f.Battle;
        var me=f.Scores[owner];
        var scores=f.Scores.Values;
        var given=f.Team.Where(e=>e.GiverId==owner && f.Scores.ContainsKey(e.RecipientId)).ToList();
        decimal Total(string kind)=>given.Where(e=>e.Kind==kind).Sum(e=>e.Amount);
        if(me.Assist>=50 && me.Assist==scores.Max(s=>s.Assist) && Share(me.Assist,f.Average) is >=25)
            players.Add(new("T01","assist",me.Assist,b));
        if(me.Assist>me.Dealt && me.Assist>=50 && Share(me.Assist,f.Average) is >=10)
            players.Add(new("T02","assist",me.Assist,b));
        if(me.Contribution>0 && me.Contribution==scores.Max(s=>s.Contribution) && me.Dealt<scores.Max(s=>s.Dealt))
            players.Add(new("T03","personalContribution",me.Contribution,b));
        foreach(var (code,kind,metric,min) in new[]{("T04","prevented","blockAbsorbed",65),
            ("T05","equivalentBlock","damagePrevented",100),("T06","heal","heal",15)})
        {
            var recipients=given.Where(e=>e.Kind==kind).GroupBy(e=>e.RecipientId).ToList();
            if(recipients.Count>0 && recipients.All(g=>f.MaxHp(g.Key)>0) &&
                recipients.Average(g=>f.HealthShare(g.Sum(e=>e.Amount),g.Key)!.Value)>=min)
                players.Add(new(code,metric,Total(kind),b));
        }
        foreach(var (code,kind,metric,min) in new[]{("T07","energy","energy",3),("T08","draw","draw",5),
            ("T09","cardCreated","generated",3),("T10","cardGiven","cardGiven",3)})
        {
            decimal total=Total(kind);
            int recipients=given.Where(e=>e.Kind==kind).Select(e=>e.RecipientId).Distinct().Count();
            if(recipients>0 && total>=min*recipients)players.Add(new(code,metric,total,b));
        }
        // A single Vulnerable or Weak application can credit every teammate for several turns.
        // Count distinct rounds of direct help for each recipient, including actual Block used.
        if(f.Scores.Count>=3)
        {
            int peers=given.Where(e=>Benefit(e) && e.Round>0 && e.Kind is not ("bonusDamage" or "equivalentBlock"))
                .GroupBy(e=>e.RecipientId).Count(g=>g.Select(e=>e.Round).Distinct().Skip(1).Any());
            if(peers==f.Scores.Count-1)players.Add(new("T11","teammates",peers,b));
        }
        int effects=given.Where(e=>Benefit(e) && e.Round>0).GroupBy(e=>e.Kind)
            .Count(g=>g.Select(e=>e.Round).Distinct().Skip(1).Any());
        if(effects>=4)players.Add(new("T12","effects",effects,b));
        decimal damageBoost=Total("bonusDamage"),mitigation=Total("equivalentBlock");
        if(damageBoost>=50 && mitigation>=50)
            players.Add(new("T13","bonusDamage",damageBoost,b,Prevented:mitigation));

        foreach(string peer in f.Scores.Keys.Where(id=>id!=owner))
        {
            decimal Out(string kind)=>given.Where(e=>e.RecipientId==peer && e.Kind==kind).Sum(e=>e.Amount);
            decimal In(string kind)=>f.Team.Where(e=>e.GiverId==peer && e.RecipientId==owner && e.Kind==kind).Sum(e=>e.Amount);
            decimal a=Out("bonusDamage"),z=In("bonusDamage"),other=f.Scores[peer].Dealt;
            bool boost=a>=30 && Share(a,other) is >=15;
            bool receive=z>=30 && Share(z,me.Dealt) is >=15;
            void Both(string code,string metric,decimal value,decimal? reverse=null)=>
                pairs.Add(new(code,metric,value,b,Peer:peer,Reverse:reverse));
            if(boost && receive)Both("D01","assist",a,z);
            decimal combined=me.Contribution+f.Scores[peer].Contribution;
            if(f.Scores.Count>=3 && Share(combined,f.Total) is >=80 &&
                Share(Math.Min(me.Contribution,f.Scores[peer].Contribution),f.Total) is >=25)
                Both("D02","damageShare",Share(combined,f.Total)!.Value);
            void Directed(string code,string metric,decimal value,bool incoming,decimal? protection=null)=>
                pairs.Add(new(code,metric,value,b,Peer:peer,Incoming:incoming,Absorbed:protection));
            foreach(bool incoming in new[]{false,true})
            {
                decimal Value(string kind)=>incoming?In(kind):Out(kind);
                string receiver=incoming?owner:peer;
                decimal benefit=Value("bonusDamage");
                if(benefit>=100 && Share(benefit,f.Scores[receiver].Dealt) is >=25)
                    Directed("D03","assist",benefit,incoming);
                if(f.HealthShare(Value("prevented"),receiver) is >=100)
                    Directed("D04","blockAbsorbed",Value("prevented"),incoming);
                if(Value("energy")>=8)Directed("D05","energy",Value("energy"),incoming);
                if(f.HealthShare(Value("heal"),receiver) is >=20)Directed("D06","heal",Value("heal"),incoming);
            }
            decimal sent=Out("cardGiven"),received=In("cardGiven");
            if(sent>0 && received>0)Both("D07","cardGiven",sent,received);
            if(boost && f.HealthShare(In("prevented"),owner) is >=50)
                Directed("D08","assist",a,false,In("prevented"));
            if(receive && f.HealthShare(Out("prevented"),peer) is >=50)
                Directed("D08","assist",z,true,Out("prevented"));
            bool Low(string id)=>b.Players.Find(p=>p.Id==id)?.Vitals?.Hp>0 &&
                f.Rounds.Any(r=>r.Vitals.GetValueOrDefault(id) is {Hp:>0,MaxHp:>0} v && v.Hp*10m<=v.MaxHp);
            if(Low(owner) && Low(peer))Both("D09","teammates",2);
            if(sent+received>=3)Both("D10","cardGiven",sent+received);
        }
    }

    // One inventory entry per battle. A flash alone does not establish an outcome.
    internal static (int Held,int Active) RelicUsage(IEnumerable<List<StatEntry>> battles)
    {
        int held=0,active=0;
        foreach(var entries in battles)
        {
            held++;
            if(entries.Any(e=>e.Metric!="relicFlashes" && e.Amount>0))active++;
        }
        return (held,active);
    }

    private bool readRelics;
    private void ReadRelics()
    {
        if(readRelics)return;
        readRelics=true;
        var visits=rooms.SelectMany(r=>RelicProjection.RoomEntries(r.Room,owner)
            .Select(e=>(r.Floor,Entry:e))).ToLookup(x=>x.Entry.Source);
        void Add(string id,Accolade award)
        {
            if(!relics.TryGetValue(id,out var list))relics[id]=list=[];
            list.Add(award);
        }
        foreach(var f in fights)
        foreach(var (id,entries) in f.Relics)
        {
            decimal damage=entries.Where(e=>e.Metric=="damage").Sum(e=>e.Amount);
            if(damage>=100 && Share(damage,f.Damage) is >=40 and <=100)
                Add(id,new("R01","damage",damage,f.Battle,Share(damage,f.Damage)));
            decimal absorbed=entries.Where(e=>e.Metric=="blockAbsorbed").Sum(e=>e.Amount);
            if(f.HealthShare(absorbed,owner) is >=30 && Share(absorbed,f.Metric("blockAbsorbed")) is >=40 and <=100)
                Add(id,new("R10","blockAbsorbed",absorbed,f.Battle,Share(absorbed,f.Metric("blockAbsorbed"))));
            decimal saved=entries.Where(e=>e.Metric=="deathPrevented").Sum(e=>e.Amount);
            if(saved>0)Add(id,new("R04","deathPrevented",saved,f.Battle));
        }
        foreach(var group in visits)
        foreach(var item in group.Where(v=>v.Entry.Metric=="deathPrevented" && v.Entry.Amount>0))
            Add(group.Key,new("R04","deathPrevented",item.Entry.Amount,Floor:item.Floor));
        if(!wholeRun)return;
        foreach(string id in fights.SelectMany(f=>f.Relics.Keys).Concat(visits.Select(v=>v.Key)).Distinct())
        {
            // Entries includes empty inventory rows. Count quiet fights too, and stop at removal.
            var held=fights.Where(f=>f.Relics.ContainsKey(id)).ToList();
            var groups=held.Select(f=>f.Relics[id]).ToList();
            void Fraction(string code,string metric,decimal total,decimal percent)
            {
                var values=held.Select(f=>metric=="bonus" && f.Relics[id].Any(e=>e.Metric==metric)
                    ?CardBreakdown.ForRelic(f.Battle,owner,id,f.Relics[id]).Provided
                    :f.Relics[id].Where(e=>e.Metric==metric).Sum(e=>e.Amount)).ToList();
                int count=values.Count(v=>v>0);
                decimal amount=values.Sum();
                if(count>=3 && Share(amount,total) is decimal ratio && ratio>=percent && ratio<=100)
                    Add(id,new(code,metric,amount,Percent:ratio,Active:count,Held:held.Count,Total:total));
            }
            Fraction("R02","energy",held.Sum(f=>f.Metric("energy")),25);
            Fraction("R03","blockAbsorbed",held.Sum(f=>f.Metric("blockAbsorbed")),15);
            Fraction("R08","bonus",held.Sum(f=>f.Damage+f.Scores[owner].Assist),10);
            var gold=visits[id].Where(v=>v.Entry.Metric=="goldGained").GroupBy(v=>v.Floor)
                .Select(g=>g.Sum(v=>v.Entry.Amount)).Where(v=>v>0).ToList();
            if(gold.Count>=2 && gold.Average()>=25)Add(id,new("R05","goldGained",gold.Sum()));
            var purchases=rooms.SelectMany(r=>r.Room.Shop?.Visitors??[]).Where(v=>v.PlayerId==owner)
                .SelectMany(v=>v.Purchases).Where(p=>p.PriceChanges.Any(s=>s.PlayerId==owner && s.Source==id)).ToList();
            decimal saved=purchases.SelectMany(p=>p.PriceChanges).Where(s=>s.PlayerId==owner && s.Source==id)
                .Sum(s=>s.Before-s.After);
            decimal prices=purchases.Sum(p=>p.PriceChanges[0].Before);
            if(purchases.Count>=2 && Share(saved,prices) is >=15)
                Add(id,new("R06","shopSaved",saved,Percent:Share(saved,prices)));
            int changes=rooms.Sum(r=>r.Room.RelicCardChanges.Count(c=>c.PlayerId==owner && c.Source==id && c.After!=c.Before));
            if(changes>=5)Add(id,new("R07","changes",changes));
            var usage=RelicUsage(groups);
            if(usage.Active>=5 && Share(usage.Active,usage.Held) is >=80)
                Add(id,new("R09","fights",usage.Active,Percent:Share(usage.Active,usage.Held),Active:usage.Active,Held:usage.Held));
        }
    }
}
