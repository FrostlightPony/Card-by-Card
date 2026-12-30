using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal sealed partial class DeckContributions
{
    internal sealed record Details(bool ByCopy,List<DeckContributions> Parts);
    private Details? details;

    // Split the selected row only. A stage receives its own plays and their
    // already settled results, including later payouts. Never prorate a hit.
    internal Details PermanentDetails(string owner)=>details??=Split(owner);

    private Details Split(string owner)
    {
        var visits=Row.Visits;
        if(visits.Count<2 || Row.FamilyOnly)return new(false,[]);
        bool copies=visits.Any(v=>v.Copy!=visits[0].Copy);
        if(!copies && (visits[0].Copy==null || visits.All(v=>CardIdentity.SameDefinition(v.Face,visits[0].Face))))
            return new(false,[]);

        var parts=new List<DeckContributions>();
        DeckContributions Create(DeckCardSnapshot face,bool unknown=false)
        {
            var row=DeckCardRow.FromFace(face);
            row.Origin="deck";
            row.FamilyOnly=unknown;
            row.Count=unknown?0:1;
            row.ExhaustKnown=Row.ExhaustKnown;
            var card=new DeckContributions(row) {Range=Range,RangeEffects=RangeEffects};
            parts.Add(card);
            return card;
        }
        DeckContributions? unknown=null;
        DeckContributions Unknown()=>unknown??=Create(Row,true);
        if(copies)
        {
            foreach(var group in visits.GroupBy(v=>v.Copy))
                (group.Key==null?Unknown():Create(group.Key)).Row.Visits.AddRange(group);
        }
        else
        {
            // Adjacent observations only. Restoring a former enchantment starts
            // a new stage even if its face has been seen earlier in the run.
            DeckContributions? stage=null;
            foreach(var visit in visits)
            {
                if(stage==null || !CardIdentity.SameDefinition(stage.Row,visit.Face))stage=Create(visit.Face);
                stage.Row.Visits.Add(visit);
            }
        }

        var choices=parts.SelectMany(part=>part.Row.Visits.Select(v=>(v.Battle,v.Face,Part:part))).ToLookup(x=>x.Battle);
        var plays=new Dictionary<(BattleReport,string),DeckContributions>();
        DeckContributions? Find(BattleReport battle,string play,string instance="",CardIdentity.FaceKey? variant=null,string run="")
        {
            if(play.Length>0 && plays.TryGetValue((battle,play),out var exact))return exact;
            var options=choices[battle].Where(x=>(run.Length==0 || x.Face.RunInstanceId==run) &&
                (instance.Length==0 || x.Face.InstanceId==instance)).ToList();
            if(options.Count==0 && run.Length==0 && instance.Length>0)
                options=choices[battle].Where(x=>x.Part.Row.Played.Any(p=>p.Battle==battle && p.Play.InstanceId==instance)).ToList();
            if(variant!=null && options.Any(x=>CardIdentity.Definition(x.Face)==variant))
                options.RemoveAll(x=>CardIdentity.Definition(x.Face)!=variant);
            return options.Count>0 && options.All(x=>x.Part==options[0].Part)?options[0].Part:null;
        }
        foreach(var (battle,play) in Row.Played)
        {
            var part=Find(battle,"",play.DeckInstanceId,play.Card==null?null:CardIdentity.Definition(play.Card),
                play.Card?.RunInstanceId??"")??Unknown();
            part.Row.Played.Add((battle,play));
            part.Row.Plays++;
            if(play.Id.Length>0 && !plays.TryAdd((battle,play.Id),part))plays[(battle,play.Id)]=Unknown();
        }
        foreach(var (battle,change) in Row.Modifications??[])
        {
            var target=Find(battle,"",change.DeckInstanceId,CardIdentity.Definition(change.Card),change.Card.RunInstanceId);
            if(target!=null)(target.Row.Modifications??=[]).Add((battle,change));
        }
        for(int i=0;i<Row.DamageDetails.Count;i++)
        {
            var (battle,hit,amount)=Row.DamageDetails[i];
            string play=Row.SharePlays?.GetValueOrDefault(i,hit.PlayId)??hit.PlayId;
            (Find(battle,play)??Unknown()).Row.AddDamage(battle,hit,amount,play);
        }
        foreach(var (battle,amount) in Row.UnlocatedDamage)
        {
            var target=(Find(battle,"")??Unknown()).Row;
            target.UnlocatedDamage.Add((battle,amount));
            target.Damage+=amount;
        }
        foreach(var credit in Row.DamageCredits??[])
        {
            var part=Find(credit.Battle,credit.Play)??Unknown();
            (part.Row.DamageCredits??=[]).Add(credit);
            part.AddCredit(credit);
        }
        DeckContributions Target(UtilityEffect effect)
        {
            var (play,instance)=EffectSource(effect,owner);
            return Find(effect.Battle,play,instance,effect.Source.Variant)??Unknown();
        }
        foreach(var effect in Effects)Target(effect).Effects.Add(effect);
        foreach(var outcome in DamageOutcomes)Target(outcome).DamageOutcomes.Add(outcome);
        foreach(var part in parts)
        {
            var row=part.Row;
            part.Add("damage",row.Damage);
            foreach(var (metric,value) in OrbProjection.Totals(part.Effects))part.Add(metric,value);
            var hits=row.DamageDetails.Select(d=>(d.Battle,d.Hit)).Concat(part.Bonuses.Keys)
                .Concat(part.Triggered.Keys).Concat(OrbProjection.SourceHits(part.Effects)).ToHashSet();
            part.Hits.AddRange(Hits.Where(hits.Contains));
            foreach(var (battle,resolve) in Row.SourceIndices)
            {
                if(part!=unknown && !choices[battle].Any(x=>x.Part==part))continue;
                row.SourceIndices[battle]=(id,play,instance,variant)=>resolve(id,play,instance,variant)==Row &&
                    (Find(battle,play,instance,variant)??unknown)==part?row:null;
                if(part==unknown){row.TurnsUncertain=true;continue;}
                var face=choices[battle].First(x=>x.Part==part).Face;
                var history=battle.Players.Find(p=>p.Id==owner)?.DeckTurns?.GetValueOrDefault(face.RunInstanceId);
                if(history==null)continue;
                var spans=copies || choices[battle].All(x=>x.Part==part)?history.Turns:
                    history.Definitions?.Find(d=>CardIdentity.SameDefinition(d.Face,face))?.Turns;
                if(spans==null){row.TurnsUncertain=true;continue;}
                row.Turns[battle]=spans;
                row.CopyTurns+=TurnSpan.Count(spans);
            }
        }
        return new(copies,parts.OrderBy(p=>p.Row.FamilyOnly).ToList());
    }
}
