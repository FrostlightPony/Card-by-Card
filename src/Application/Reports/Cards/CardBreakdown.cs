using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.Application.Reports;

internal readonly record struct BonusOrigin(string PlayerId,string Effect,string Source);
internal readonly record struct TriggerOrigin(string Owner, string Source, bool Doom, string Effect = "");

internal sealed partial class CardBreakdown
{
    public string Id { get; init; } = "";
    public decimal Direct { get; private set; }
    public decimal Own { get; private set; }
    public decimal Ally { get; private set; }
    public decimal Unsplit { get; private set; }
    internal Dictionary<string,decimal> UnownedEffects {get;}=new();
    public decimal UnownedBonus=>UnownedEffects.Values.Sum();
    public Dictionary<BonusOrigin,decimal> Bonuses {get;}=new();
    internal decimal DirectDamage=>Direct-IndirectOwned;
    public decimal Base => DirectDamage - Own - Ally - Unsplit - UnownedBonus;
    public decimal Triggered { get; private set; }
    public Dictionary<(string Owner,string Source),decimal> TriggeredSources { get; }=new();
    public Dictionary<TriggerOrigin,decimal> TriggerParts { get; }=new();
    public decimal IndirectOwned { get; private set; }
    public decimal EffectiveTriggered => Triggered + IndirectOwned;
    public decimal Doom { get; private set; }
    public decimal Bonus { get; private set; }
    public decimal Assist { get; private set; }
    public decimal Provided { get; private set; }
    internal Dictionary<string,decimal> OutcomeDamage {get;}=new();
    internal decimal Total=>Direct+Triggered+OutcomeDamage.Values.Sum();
    public decimal Width => Total+Provided;

    internal static bool IsIndirect(HitReport hit,string id)=>hit.DamageOwners.Count>0 ||
        EffectMetrics.IsDoom(hit.Source) || hit.Source!=id && AutonomousEffect(hit.Source);

    internal void AddOutcomes(IEnumerable<UtilityEffect> outcomes)
    {
        foreach(var e in outcomes)
        {
            if(e.OutcomeHit is {} hit && EffectMetrics.IsDoom(hit.Source))
            {
                Triggered+=e.Amount;
                AddTriggerPart(hit,e.Amount);
            }
            else OutcomeDamage[e.Metric]=OutcomeDamage.GetValueOrDefault(e.Metric)+e.Amount;
        }
    }

    public static string CardSource(BattleReport battle, string player, string source)
    {
        return DeckProjection.CardSource(battle,player,source);
    }

    public static CardBreakdown ForBattles(string player, string card, List<BattleReport> battles)
    {
        var aggregate = new CardBreakdown { Id = card };
        foreach (var b in battles)
        {
            var part = For(player, card, b.Hits, b.Entries, source => CardSource(b, player, source));
            aggregate.Add(part,b);
        }
        return aggregate;
    }

    internal static CardBreakdown Combine(string id,IEnumerable<CardBreakdown> cards)
    {
        var aggregate=new CardBreakdown {Id=id};
        foreach(var card in cards)aggregate.Add(card);
        return aggregate;
    }

    private void Add(CardBreakdown part,BattleReport? battle=null)
    {
        Direct+=part.Direct;
        Own+=part.Own;
        Ally+=part.Ally;
        Unsplit+=part.Unsplit;
        Triggered+=part.Triggered;
        IndirectOwned+=part.IndirectOwned;
        Doom+=part.Doom;
        Bonus+=part.Bonus;
        Assist+=part.Assist;
        Provided+=part.Provided;
        Merge(UnownedEffects,part.UnownedEffects);
        Merge(Bonuses,part.Bonuses);
        Merge(TriggerParts,part.TriggerParts);
        Merge(OutcomeDamage,part.OutcomeDamage);
        foreach(var (origin,amount) in part.TriggeredSources)
        {
            var key=battle==null?origin:(origin.Owner,CardSource(battle,origin.Owner,origin.Source));
            TriggeredSources[key]=TriggeredSources.GetValueOrDefault(key)+amount;
        }

        static void Merge<T>(Dictionary<T,decimal> totals,Dictionary<T,decimal> parts) where T:notnull
        {
            foreach(var (key,amount) in parts)totals[key]=totals.GetValueOrDefault(key)+amount;
        }
    }

    internal static CardBreakdown ForRelic(BattleReport battle,string owner,string id,IReadOnlyList<StatEntry> entries)=>
        For(owner,id,battle.Hits,entries,source=>RelicProjection.Id(battle,owner,source)??source);

    public static CardBreakdown For(string player, string id, IReadOnlyList<HitReport> hits,
        IReadOnlyList<StatEntry> entries, Func<string, string>? sourceCard = null)
    {
        string Source(string key) => sourceCard?.Invoke(key) ?? key;
        var sources = entries.Where(e => e.PlayerId == player && Source(e.Source) == id).ToList();
        var triggers = entries.Where(e => e.Trigger == id &&
            (e.TriggerPlayerId.Length == 0 ? e.PlayerId : e.TriggerPlayerId) == player &&
            !(e.PlayerId == player && Source(e.Source) == id)).ToList();
        decimal direct = sources.Where(e => e.Metric == "damage").Sum(e => e.Amount);
        var row = new CardBreakdown
        {
            Id = id,
            Direct = direct,
            Bonus = sources.Where(e => e.Metric == "bonus").Sum(e => e.Amount),
            Assist = sources.Where(e => e.Metric == "assist").Sum(e => e.Amount)
        };
        // A provider has its own contribution row. Subtract shares already
        // included in damage dealt or triggered by that very same card.
        var alreadyShown = hits.Where(h => h.PlayerId==player && Source(h.Source)==id ||
            (h.TriggerPlayerId.Length>0?h.TriggerPlayerId:h.PlayerId)==player && h.Trigger==id)
            .SelectMany(h=>h.Contributions).Where(c=>c.PlayerId==player && Source(c.Source)==id).Sum(c=>c.Amount);
        row.Provided = Math.Max(0,row.Bonus-alreadyShown);
        var separateParts = new Dictionary<string, decimal>();
        foreach (var hit in hits.Where(h => h.PlayerId == player && Source(h.Source) == id &&
            (h.Trigger.Length == 0 || h.Trigger == h.Source)))
        {
            decimal amount=hit.Blocked+hit.HpLoss;
            decimal bonus=hit.Contributions.Sum(c=>c.Amount);
            bool unsplit=hit.AttributionStatus is "unresolved" or "limit" ||
                bonus>amount;
            if (hit.Trigger.Length==0 && AutonomousEffect(hit.Source))
                separateParts[hit.Source]=separateParts.GetValueOrDefault(hit.Source)+(unsplit?amount:bonus);
            if (unsplit)
            {
                row.Unsplit+=amount;
                continue;
            }
            row.AddModifiers(player,hit);
        }
        var payouts = StatusPayouts(hits).ToLookup(p => p.Origin);
        row.AddTriggers(sources, payouts, includedInDirect:true, separateParts);
        row.AddTriggers(triggers, payouts, includedInDirect:false);
        foreach(var hit in hits)
            if(hit.TriggerShares is {} shares)
                foreach(var part in shares)
                    if(part.PlayerId==player && Source(part.Source)==id)
                    {
                        row.Triggered+=part.Amount;
                        row.AddTriggerPart(hit,part.Amount);
                    }
        return row;
    }

    private void AddModifiers(string player,HitReport hit)
    {
        foreach(var c in hit.Contributions)
        {
            if(c.Amount==0)continue;
            string effect=c.EffectSource.Length==0?c.Source:c.EffectSource;
            if(c.PlayerId.Length==0)
            {
                UnownedEffects[effect]=UnownedEffects.GetValueOrDefault(effect)+c.Amount;
                continue;
            }
            var key=new BonusOrigin(c.PlayerId,effect,c.Source);
            Bonuses[key]=Bonuses.GetValueOrDefault(key)+c.Amount;
            if(c.PlayerId==player)Own+=c.Amount;
            else Ally+=c.Amount;
        }
    }

    private void AddTriggerPart(HitReport hit,decimal amount,bool owned=false)
    {
        var key=(hit.PlayerId,hit.Source);
        if(!owned)TriggeredSources[key]=TriggeredSources.GetValueOrDefault(key)+amount;
        bool doom=EffectMetrics.IsDoom(hit.Source);
        if(doom)Doom+=amount;
        var part=new TriggerOrigin(hit.PlayerId,hit.Source,doom);
        TriggerParts[part]=TriggerParts.GetValueOrDefault(part)+amount;
    }

    private readonly record struct EntryOrigin(string PlayerId, string Source, string Trigger, string TriggerOwner);
    private readonly record struct StatusShare(EntryOrigin Origin, string Effect, decimal Amount);

    private static IEnumerable<StatusShare> StatusPayouts(IReadOnlyList<HitReport> hits)
    {
        foreach (var hit in hits)
        {
            if (hit.DamageOwners.Count == 0) continue;
            string effect = hit.Source;
            if (EffectMetrics.IsDoom(effect)) continue;
            if (effect == "POISON") effect = "POWER.POISON_POWER";
            foreach (var share in hit.DamageOwners)
            {
                var origin=EffectOrigin.FromHit(hit,share);
                yield return new(new(share.PlayerId, share.Source, origin.Trigger,
                    origin.TriggerPlayerId.Length>0?origin.TriggerPlayerId:share.PlayerId),
                    effect, share.Amount);
            }
        }
    }

    internal static bool AutonomousEffect(string source) =>
        source.StartsWith("POWER.", StringComparison.Ordinal) || source.StartsWith("ORB.", StringComparison.Ordinal) ||
        source.StartsWith("RELIC.", StringComparison.Ordinal) || source.StartsWith("ENCHANTMENT.", StringComparison.Ordinal);

    private void AddTriggers(List<StatEntry> entries, ILookup<EntryOrigin, StatusShare> payouts, bool includedInDirect,
        Dictionary<string, decimal>? separateParts = null)
    {
        var groups = entries.Where(e => e.Metric is "damage" or "triggeredDamage" or "effectiveDoom")
            .GroupBy(e => new EntryOrigin(e.PlayerId, e.Source, e.Trigger, e.TriggerPlayerId.Length > 0 ? e.TriggerPlayerId : e.PlayerId));
        foreach (var group in groups)
        {
            // Realized Doom is also booked as triggered damage. Older reports can lack one of the two entries.
            decimal doom = group.Where(e => e.Metric == "effectiveDoom").Sum(e => e.Amount);
            var statusShares = payouts[group.Key];
            decimal triggered = Math.Max(doom + statusShares.Sum(p => p.Amount),
                group.Where(e => e.Metric == "triggeredDamage").Sum(e => e.Amount));
            if (includedInDirect)
            {
                decimal damage=group.Where(e => e.Metric == "damage").Sum(e => e.Amount);
                // Passive payouts have no outer card to record as a trigger. Their modifiers already have segments.
                triggered = group.Key.Trigger.Length==0 && AutonomousEffect(group.Key.Source)
                    ? damage - separateParts!.GetValueOrDefault(group.Key.Source)
                    : Math.Min(triggered, damage);
            }
            if (triggered <= 0) continue;

            var origin = (group.Key.PlayerId, group.Key.Source);
            if (includedInDirect)
                IndirectOwned += triggered;
            else
            {
                Triggered += triggered;
                TriggeredSources[origin] = TriggeredSources.GetValueOrDefault(origin) + triggered;
            }
            doom = Math.Clamp(doom, 0, triggered);
            Doom += doom;
            AddPart(true, doom);
            decimal remaining = triggered - doom;
            foreach (var share in statusShares)
            {
                decimal amount = Math.Clamp(share.Amount, 0, remaining);
                AddPart(false, amount, share.Effect);
                remaining -= amount;
            }
            AddPart(false, remaining);

            void AddPart(bool isDoom, decimal amount, string effect = "")
            {
                if (amount == 0) return;
                var key = new TriggerOrigin(origin.PlayerId, origin.Source, isDoom, effect);
                TriggerParts[key] = TriggerParts.GetValueOrDefault(key) + amount;
            }
        }
    }
}
