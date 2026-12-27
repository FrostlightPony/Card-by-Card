using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

// Keep categories separate: the same play may be both generated and replayed.
// Only sum a single series. No follow-up amount is written into the combat ledger.
internal sealed class FollowUpReport
{
    internal sealed record Target(BattleReport Battle,string Recipient,DeckCardSnapshot Face,
        bool Complete,decimal Count=1,DeckCardSnapshot? Before=null)
    {
        internal readonly List<Fact> Facts=new();
        internal void Add(int? round,string metric,decimal value,UtilityEffect? evidence=null)=>
            Facts.Add(new(this,round,metric,value,evidence));
    }
    internal sealed record Fact(Target Target,int? Round,string Metric,decimal Value,UtilityEffect? Evidence);
    internal sealed class Group(string kind)
    {
        internal readonly string Kind=kind;
        internal readonly List<Target> Cards=new();
        internal bool Complete=true;
        internal decimal Count=>Cards.Sum(c=>c.Count);
        internal decimal Used=>Facts.Where(f=>f.Metric=="used").Sum(f=>f.Value);
        internal IEnumerable<Fact> Facts=>Cards.SelectMany(c=>c.Facts);
        internal Target Add(Target target)
        {
            Cards.Add(target);
            Complete&=target.Complete;
            return target;
        }
    }
    internal sealed record Series(Group Group,string Metric,List<Fact> Facts)
    {
        internal string Key=>Group.Kind+":"+Metric;
        // Only exact aliases can replace an existing chart entry. Damage totals, for
        // example, may also contain this source's own hits and must stay intact.
        internal string? SourceMetric=>Group.Kind switch
        {
            "created" when Metric=="generated"=>"generated",
            "replay" when Metric is "energySurcharge" or "starsSurcharge"=>Metric,
            "upgrade" when Metric=="cardUpgraded"=>Metric,
            "transformed" when Metric=="cardTransformed"=>Metric,
            "replay" when Metric=="cardReplay"=>Metric,
            "retained" when Metric=="held"=>"cardRetained",
            "replay" when Metric=="plays"=>"cardReplayed",
            "auto" when Metric=="plays"=>"cardAutoPlayed",
            _ when Metric is "plays" or "used" or "cardReplay" or "cardTransformed"=>null,
            "created"=>GeneratedOutcomes.Metric(Metric),
            "transformed"=>GeneratedOutcomes.TransformMetric(Metric),
            "replay"=>GeneratedOutcomes.ReplayPrefix+Metric,
            "auto"=>GeneratedOutcomes.AutoPrefix+Metric,
            _=>null
        };
        internal decimal Amount=>Facts.Sum(f=>f.Value);
        internal IEnumerable<Fact> Select(BattleReport? battle,int? round,DoomTimeline? byApplication=null)=>Facts.Where(f=>
            (battle==null || battle==f.Target.Battle) && (round==null || round==(
                byApplication!=null && f.Evidence is {OutcomeHit:{} hit} e?byApplication.Turn(hit,e.OutcomeShare):f.Round)));
    }

    internal readonly List<Group> Groups=new();
    internal readonly List<Series> Metrics=new();
    internal List<ContributionTrend.Sample> Samples(IEnumerable<Series>? series=null)=>(series??Metrics).SelectMany(m=>m.Facts.Select(f=>
        new ContributionTrend.Sample(f.Target.Battle,f.Round,m.Key,f.Value))).ToList();

    internal static FollowUpReport Read(List<BattleReport> battles,UtilitySource source,DeckCardRow? row,
        List<UtilityEffect> effects,decimal held)
    {
        var report=new FollowUpReport();
        var owner=source.Owner;
        var replacements=effects.Where(e=>e is {Metric:"cardTransformed",Change:not null})
            .Select(e=>(e.Battle,e.Change!.PlayId,e.Change.RecipientId,e.Change.Card.InstanceId)).ToHashSet();
        var upgrades=new Group("upgrade");
        var plays=new Dictionary<FollowUpPlay,Target>();
        foreach(var item in UpgradeOutcomes.For(effects))
        {
            var c=item.Change;
            if(c.PlayId.Length>0 && c.Card.InstanceId.Length>0 &&
                replacements.Contains((item.Battle,c.PlayId,c.RecipientId,c.Card.InstanceId)))continue;
            var target=upgrades.Add(new(item.Battle,c.RecipientId,c.Card,item.Complete));
            target.Add(c.Round,"cardUpgraded",1);
            foreach(var play in item.Plays)
                plays.TryAdd(new(item.Battle,play,1,item.DamageBefore,item.DamageAfter,c.UpgradeStats),target);
        }
        AttachResults(plays);
        report.Include(upgrades);

        var replay=new Group("replay");
        var auto=new Group("auto");
        var created=new Group("created");
        var transformed=new Group("transformed");
        foreach(var fight in effects.Where(e=>e.Metric is "generated" or "cardTransformed" or "cardAutoPlayed" or
            "cardReplayed" or "cardReplay" or "energySurcharge" or "starsSurcharge" || GeneratedOutcomes.OriginalMetric(e.Metric)!=null).GroupBy(e=>e.Battle))
        {
            var battle=fight.Key;
            var full=battle.Completed && !battle.JoinedMidCombat && battle.Rounds?.Exists(r=>r.Partial)!=true;
            var results=OrbProjection.Unique(fight.Where(e=>GeneratedOutcomes.OriginalMetric(e.Metric)!=null))
                .ToLookup(e=>(e.Generated,e.Change));
            void Attach(Target target,GeneratedCardReport? generated,CardChangeReport? change)
            {
                foreach(var e in results[(generated,change)])
                    target.Add(e.RecordedRound,GeneratedOutcomes.OriginalMetric(e.Metric)!,e.Amount,e);
            }
            // Count the instance once, even if it changes grade. A delayed settlement
            // uses the face from the originating play, not the end-of-battle preview.
            void AttachUses(Group group,Target original,List<CardPlayReport> uses,
                GeneratedCardReport? g,CardChangeReport? change)
            {
                var targets=new Dictionary<CardPlayReport,Target>();
                foreach(var play in uses)
                {
                    var face=play.Card??(play.UpgradeLevel==0 || play.UpgradeLevel==original.Face.UpgradeLevel?original.Face:
                        new DeckCardSnapshot{CardId=play.CardId,InstanceId=play.InstanceId,UpgradeLevel=play.UpgradeLevel});
                    var target=targets.Count==0 && DeckProjection.SameFace(face,original.Face)?original:
                        group.Add(new(battle,original.Recipient,face,original.Complete,0,original.Before));
                    targets.Add(play,target);
                    target.Add(play.Round,"plays",1);
                    if(targets.Count==1)target.Add(play.Round,"used",1);
                }
                foreach(var e in results[(g,change)])
                    if(e.OutcomePlay is {} play && targets.TryGetValue(play,out var target))
                        target.Add(e.RecordedRound,GeneratedOutcomes.OriginalMetric(e.Metric)!,e.Amount,e);
            }
            var byId=battle.Plays.ToLookup(p=>(p.PlayerId,p.Id));
            var linked=GeneratedOutcomes.LinkedPlays(battle,owner).ToLookup(x=>x.Value,x=>x.Key);
            var missing=battle.Plays.Where(p=>p.InstanceId.Length==0 || p.Id.Length==0 ||
                byId[(p.PlayerId,p.Id)].Count()!=1).Select(p=>(p.PlayerId,p.CardId)).ToHashSet();
            bool Known(string recipient,DeckCardSnapshot face)=>full && recipient.Length>0 &&
                !missing.Contains((recipient,face.CardId));
            List<CardPlayReport> Uses(GeneratedCardReport? g,CardChangeReport? change)=>
                linked[(g,change)].Where(k=>byId[k].Count()==1).Select(k=>byId[k].First()).ToList();
            foreach(var change in fight.Where(e=>e.Metric=="cardTransformed" || GeneratedOutcomes.IsTransformedOutcome(e.Metric))
                .Select(e=>e.Change).OfType<CardChangeReport>().Distinct())
            {
                var face=change.Card;
                var used=Uses(null,change);
                var after=effects.FirstOrDefault(e=>e.Battle==battle && e.Metric=="cardUpgraded" && change.PlayId.Length>0 &&
                    e.Change is {} c && c.PlayId==change.PlayId && c.RecipientId==change.RecipientId &&
                    c.Card.InstanceId==face.InstanceId)?.Change?.Card??face;
                var target=transformed.Add(new(battle,change.RecipientId,
                    after,Known(change.RecipientId,face) && face.InstanceId.Length>0 && change.BeforeCard!=null &&
                    change.BeforeCard.InstanceId!=face.InstanceId,Before:change.BeforeCard));
                target.Add(change.Round,"cardTransformed",1);
                AttachUses(transformed,target,used,null,change);
            }
            // A team delivery and its later outcome can reference the same generated instance.
            var generated=fight.Where(e=>e.Metric=="generated" || GeneratedOutcomes.IsCreatedOutcome(e.Metric))
                .Select(e=>e.Generated).OfType<GeneratedCardReport>().ToHashSet();
            foreach(var delivery in fight.Where(e=>e.Metric=="generated" && e.Delivery!=null).Select(e=>e.Delivery!))
            {
                var face=delivery.Card??new DeckCardSnapshot{CardId=delivery.Subject};
                var matches=battle.GeneratedCards.Where(g=>g.PlayerId==owner && g.RecipientId==delivery.RecipientId &&
                    g.CardId==face.CardId && g.Source==delivery.Source && face.InstanceId.Length>0 &&
                    (g.InstanceId==face.InstanceId || g.Card?.InstanceId==face.InstanceId)).Take(2).ToList();
                if(matches.Count==1)generated.Add(matches[0]);
                else created.Complete=false;
            }
            foreach(var g in generated)
            {
                string recipient=g.RecipientId.Length>0?g.RecipientId:g.PlayerId;
                var face=g.Card??GeneratedOutcomes.CreatedFace(g)??new DeckCardSnapshot{CardId=g.CardId};
                var used=Uses(g,null);
                var target=created.Add(new(battle,recipient,face,
                    Known(recipient,face) && g.Amount==1 && (g.InstanceId.Length>0 || face.InstanceId.Length>0),g.Amount));
                target.Add(g.Round,"generated",g.Amount);
                AttachUses(created,target,used,g,null);
            }
            var grants=fight.Where(e=>e.Metric=="cardReplay").Select(e=>e.Change).OfType<CardChangeReport>().Distinct().ToList();
            if(grants.Count>0)
            {
                replay.Complete&=FollowUpPlays.ReplayComplete(battle);
                foreach(var c in grants)
                    replay.Add(new(battle,c.RecipientId,c.Card,replay.Complete,0)).Add(c.Round,"cardReplay",c.After-c.Before);
            }
            // SpendResources emits one adjustment per payment step. It has no
            // target play ID. Keep the receipt at its own round, never per replay.
            foreach(var receipt in fight.Where(e=>e.Metric is "energySurcharge" or "starsSurcharge"))
            {
                if(receipt.Change is not {Paid:>0,Card.InstanceId.Length:>0} cost || cost.After<=cost.Before)continue;
                string grantingPlay=cost.SourcePlayId;
                if(grantingPlay.Length==0)
                {
                    // Older receipts can identify the grant by a unique price step.
                    string price=cost.Metric=="energySurcharge"?"cardCostIncrease":"starCostIncrease";
                    var matches=battle.CardChanges.Where(c=>c.Metric==price && c.PlayerId==cost.PlayerId &&
                        c.Source==cost.Source && c.RecipientId==cost.RecipientId && c.Card.InstanceId==cost.Card.InstanceId &&
                        c.Round<=cost.Round && c.Before==cost.Before && c.After==cost.After)
                        .Select(c=>c.PlayId).Distinct().Take(2).ToList();
                    if(matches.Count!=1)continue;
                    grantingPlay=matches[0];
                }
                if(!grants.Any(g=>g.RecipientId==cost.RecipientId && g.Card.InstanceId==cost.Card.InstanceId &&
                    g.PlayId.Length>0 && g.PlayId==grantingPlay && g.Round<=cost.Round))continue;
                decimal extra=Math.Min(cost.After,cost.Paid.Value)-cost.Before;
                if(extra>0)replay.Add(new(battle,cost.RecipientId,cost.Card,true,0)).Add(cost.Round,receipt.Metric,extra);
            }
            var confirmed=ExtraPlay.Confirmed(battle).ToDictionary(x=>x.Change,x=>x.Play);
            foreach(var c in fight.Where(e=>ExtraPlay.IsMetric(e.Metric) || GeneratedOutcomes.IsExtraPlayOutcome(e.Metric))
                .Select(e=>e.Change).OfType<CardChangeReport>().Distinct())
            {
                bool repeat=c.Metric=="cardReplayed";
                var group=repeat?replay:auto;
                if(!confirmed.TryGetValue(c,out var play))continue;
                var target=group.Add(new(battle,c.RecipientId,play.Card??c.Card,repeat?FollowUpPlays.ReplayComplete(battle):full));
                target.Add(play.Round,"plays",1);
                Attach(target,null,c);
            }
        }
        report.Include(replay);
        report.Include(auto);
        report.Include(transformed);
        report.Include(created);

        if(held>0 || row!=null && battles.Any(b=>b.Retentions is {Count:>0}))
        {
            var retained=new Group("retained");
            var intervals=FollowUpPlays.Retentions(battles,owner,source.Id,row);
            retained.Complete=Math.Abs(held-intervals.Where(x=>!x.Intrinsic).Sum(x=>x.Credit))<0.000001m;
            plays.Clear();
            foreach(var episode in intervals.GroupBy(x=>(x.Battle,x.Episode)))
            {
                var item=episode.First();
                var share=Math.Min(1,episode.Sum(x=>x.Share));
                var target=retained.Add(new(item.Battle,item.RecipientId,item.Card,item.Resolved,share));
                target.Add(item.StartRound==item.LastRound?item.StartRound:null,"held",episode.Sum(x=>x.Credit));
                if(item.Resolved && item.Play!=null)plays.TryAdd(new(item.Battle,item.Play,share),target);
            }
            AttachResults(plays);
            report.Include(retained);
        }
        return report;
    }

    private static void AttachResults(Dictionary<FollowUpPlay,Target> plays)
    {
        var indexed=FollowUpResult.Index(plays.Keys,(play,round,kind,value)=>
            plays[play].Add(round,kind,value));
        foreach(var group in indexed.Keys.GroupBy(p=>plays[p]))
        {
            foreach(var play in group)group.Key.Add(play.Play.Round,"plays",play.Share);
            group.Key.Add(group.First().Play.Round,"used",group.Key.Count);
        }
    }

    private void Include(Group group)
    {
        if(group.Cards.Count==0 && (group.Complete || group.Kind=="created"))return;
        Groups.Add(group);
        var series=group.Facts.Where(f=>f.Metric!="hits" && (f.Metric!="used" || group.Complete && group.Kind!="retained"))
            .GroupBy(f=>f.Metric).Select(g=>new Series(group,g.Key,g.ToList()));
        Metrics.AddRange(series.OrderBy(s=>s.Metric switch
        {
            "gain"=>0,
            "used" when group.Kind=="upgrade"=>1,
            "plays"=>1,
            "damage"=>2,"blockGained"=>3,"draw"=>4,
            "cardTransformed" or "generated" or "cardUpgraded" or "cardReplay" or "held"=>7,
            _=>6
        }));
    }
}
