using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace CombatStatistics.Core;

internal static class TargetExpansion
{
    // Without a selected enemy, only equal settlements leave a unique answer.
    internal static AdditionalTargets? FromSingle(IReadOnlyList<decimal> hits)
    {
        if(hits.Count<2 || hits.Any(h=>h<0))return null;
        int extra=hits.Count-1;
        return new(extra,hits.All(h=>h==hits[0])?extra*hits[0]:null);
    }
}

// A request or replay allowance doesn't establish a play. All views use the
// same recipient and play identity, including when reading a duplicated archive.
internal readonly record struct ExtraPlay(CardChangeReport Change,CardPlayReport Play)
{
    internal static bool IsMetric(string metric)=>metric is "cardReplayed" or "cardAutoPlayed";

    internal static IEnumerable<ExtraPlay> Confirmed(BattleReport battle)
    {
        if(!battle.CardChanges.Exists(c=>IsMetric(c.Metric)))yield break;
        var plays=battle.Plays.ToLookup(p=>(p.PlayerId,p.Id));
        foreach(var group in battle.CardChanges.Where(c=>IsMetric(c.Metric) &&
            c.RecipientId.Length>0 && c.PlayId.Length>0).GroupBy(c=>(c.RecipientId,c.PlayId)))
        {
            var c=group.First();
            var matches=plays[group.Key];
            if(matches.Count()!=1 || c.PlayerId.Length==0 || !SourceIdentity.Known(c.Source) ||
                c.Metric=="cardReplayed" && c.ReplayIndex<=0)continue;
            var play=matches.First();
            if(group.Any(x=>x.After<=x.Before || x.Metric!=c.Metric || x.PlayerId!=c.PlayerId ||
                x.Source!=c.Source || x.SourcePlayId!=c.SourcePlayId || x.ReplayIndex!=c.ReplayIndex ||
                x.Card.CardId!=play.CardId || x.Card.InstanceId!=c.Card.InstanceId ||
                x.Origin!=c.Origin || x.Subject!=c.Subject || x.DeckInstanceId!=c.DeckInstanceId ||
                x.Card.RunInstanceId!=c.Card.RunInstanceId || x.Round!=c.Round ||
                x.SourceCard?.InstanceId!=c.SourceCard?.InstanceId ||
                x.Round>0 && play.Round>0 && x.Round!=play.Round))continue;
            // Early autoplay records can have only a permanent-deck identifier on the play.
            if(c.Card.InstanceId.Length>0 && (c.Metric=="cardReplayed" || play.InstanceId.Length>0) &&
                c.Card.InstanceId!=play.InstanceId)continue;
            if(c.DeckInstanceId.Length>0 && play.DeckInstanceId.Length>0 && c.DeckInstanceId!=play.DeckInstanceId)continue;
            yield return new(c,play);
        }
    }

    internal static IEnumerable<CardChangeReport> Changes(BattleReport battle,IEnumerable<ExtraPlay>? plays=null)
    {
        HashSet<CardChangeReport>? confirmed=null;
        foreach(var c in battle.CardChanges)
        {
            if(!IsMetric(c.Metric)){yield return c;continue;}
            confirmed??=(plays??Confirmed(battle)).Select(x=>x.Change).ToHashSet();
            if(confirmed.Remove(c))yield return c;
        }
    }
}

// Only known replay slots are stored. Slot zero is always the original play.
// Untracked, innate and enchanted slots keep their place without inheriting a provider.
internal sealed class ReplayLayers<T> where T:class
{
    private readonly record struct Layer(int Start,int End,T Provider);
    private readonly List<Layer> layers=[];
    private int? expected;

    internal bool Sync(int count)
    {
        bool matches=count>=0 && (expected==null || expected==count);
        if(!matches)layers.Clear();
        expected=count;
        return matches;
    }

    // Counts include any unknown prefix. Changes consume the newest slots first.
    internal bool Change(int before,int after,T? provider)
    {
        bool matches=Sync(before);
        expected=after;
        if(after<0 || before<0){layers.Clear();return false;}
        if(after<before)
        {
            while(layers.Count>0 && layers[^1].Start>=after)layers.RemoveAt(layers.Count-1);
            if(layers.Count>0 && layers[^1].End>after)layers[^1]=layers[^1] with { End=after };
        }
        else if(after>before && provider!=null)layers.Add(new(before,after,provider));
        return matches;
    }

    // Translate zero-based local layers to the native play index for a single wrapper.
    // Snapshot at GeneratePlayCount: consuming sources later cannot change this series.
    internal void AppendTo(ReplayLayers<T> target,int offset,int limit)
    {
        foreach(var layer in layers)
        {
            if(layer.Start>=limit-offset)break;
            int end=Math.Min(limit-offset,layer.End);
            target.layers.Add(new(layer.Start+offset,end+offset,layer.Provider));
        }
    }

    internal T? At(int playIndex)
    {
        if(playIndex<=0)return null;
        foreach(var layer in layers)
            if(layer.Start<=playIndex && playIndex<layer.End)return layer.Provider;
        return null;
    }
}

// One interval follows one combat instance until its first play or another departure.
// Credits total one unit per completed flush, including when several powers shared it.
public sealed class HandRetentionReport
{
    public string RecipientId {get;set;}="";
    public DeckCardSnapshot Card {get;set;}=new();
    public string DeckInstanceId {get;set;}="";
    public int StartRound {get;set;}
    public int LastRound {get;set;}
    public int Turns {get;set;}
    public string PlayId {get;set;}="";
    public List<RetentionCredit> Credits {get;set;}=[];
}

public sealed class RetentionCredit
{
    public string PlayerId {get;set;}="";
    public string Source {get;set;}="";
    public string PlayId {get;set;}="";
    public string InstanceId {get;set;}="";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Intrinsic {get;set;}
    public decimal Amount {get;set;}
}

internal sealed class HandRetentionLog
{
    private readonly Dictionary<string,HandRetentionReport> pending=new();
    internal bool HasPending=>pending.Count!=0;
    internal void Clear()=>pending.Clear();
    internal void Left(string instance)=>pending.Remove(instance);

    internal HandRetentionReport Keep(BattleReport battle,string recipient,string instance,int round,
        Func<DeckCardSnapshot> snapshot,string deckInstance)
    {
        if(!pending.TryGetValue(instance,out var row) || row.RecipientId!=recipient)
        {
            row=new() {RecipientId=recipient,Card=snapshot(),DeckInstanceId=deckInstance,StartRound=round};
            (battle.Retentions??=[]).Add(row);
            pending[instance]=row;
        }
        row.LastRound=round;
        row.Turns++;
        return row;
    }

    internal static void Credit(HandRetentionReport row,string player,string source,string play,decimal amount,
        string instance="",bool intrinsic=false)
    {
        var credit=row.Credits.Find(c=>c.PlayerId==player && c.Source==source && c.PlayId==play &&
            c.InstanceId==instance && c.Intrinsic==intrinsic);
        if(credit==null)
        {
            credit=new() {PlayerId=player,Source=source,PlayId=play,InstanceId=instance,Intrinsic=intrinsic};
            row.Credits.Add(credit);
        }
        credit.Amount+=amount;
    }

    internal void Played(CardPlayReport play)
    {
        if(!pending.Remove(play.InstanceId,out var row) || row.RecipientId!=play.PlayerId ||
            row.Card.CardId!=play.CardId)return;
        row.PlayId=play.Id;
    }
}
