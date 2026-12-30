using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace CombatStatistics.Core;

public sealed class ExhaustReport
{
    public int Sequence { get; set; }
    public string PlayerId { get; set; } = "";
    public string CardId { get; set; } = "";
    public string InstanceId { get; set; } = "";
    public string DeckInstanceId { get; set; } = "";
    public DeckCardSnapshot? Card { get; set; }
    public int UpgradeLevel { get; set; }
    public int Round { get; set; }
    public string Side { get; set; } = "";
    public string FromPile { get; set; } = "";
    public string Reason { get; set; } = "unknown";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public bool? GrantedEthereal { get; set; }
    internal bool Self=>Reason=="self" || Reason=="ethereal" && GrantedEthereal!=true;
    public string Source { get; set; } = "UNKNOWN";
    public string SourcePlayerId { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string TriggerPlayerId { get; set; } = "";
    public string PlayId { get; set; } = "";
    public string Origin { get; set; } = "unknown";
    public string GeneratedBy { get; set; } = "";
    public string GeneratedByPlayerId { get; set; } = "";

    // A recorded move is the evidence of an exhaust. A keyword change alone
    // must never add an exhaust, and a later grant cannot change a live result.
    internal ExhaustReport Resolve(BattleReport battle,bool live=false)
    {
        if(Reason!="ethereal" || GrantedEthereal.HasValue || InstanceId.Length==0 || Round<=0 ||
            Source!=CardId || SourcePlayerId!=PlayerId || PlayId.Length>0)return this;
        if(live)GrantedEthereal=false;
        var grant=KeywordOrigin.Active(battle,PlayerId,CardId,InstanceId,Round,"Ethereal",historical:!live);
        if(grant==null)return this;
        var result=live?this:(ExhaustReport)MemberwiseClone();
        result.GrantedEthereal=true;
        result.Source=grant.Source;
        result.SourcePlayerId=grant.PlayerId;
        result.Trigger=grant.Trigger;
        result.TriggerPlayerId=grant.TriggerPlayerId;
        result.PlayId=grant.SourcePlayId.Length>0?grant.SourcePlayId:
            grant.Trigger==grant.Source && grant.TriggerPlayerId==grant.PlayerId?grant.PlayId:
            battle.Plays.Exists(p=>p.PlayerId==grant.PlayerId && p.CardId==grant.Source && p.Id==grant.PlayId)?grant.PlayId:"";
        return result;
    }
}

internal static class KeywordOrigin
{
    internal static CardChangeReport? Active(BattleReport battle,string player,string card,string instance,int round,
        string keyword,bool historical=false)
    {
        if(instance.Length==0 || player.Length==0)return null;
        string add="keyword:"+keyword,remove="removedKeyword:"+keyword,temporary="turnKeyword:"+keyword;
        CardChangeReport? found=null;
        for(int i=battle.CardChanges.Count-1;i>=0;i--)
        {
            var change=battle.CardChanges[i];
            if(change.Round>round || change.Card?.InstanceId!=instance ||
                change.Metric!=add && change.Metric!=remove && !(change.Metric==temporary && change.Round==round))continue;
            // In older archives two transitions in the exhaust round have no
            // shared ordering with the move. Neither can prove its provider.
            if(found!=null)
            {
                if(change.Round==round)return null;
                break;
            }
            if(change.Round<=0 || change.RecipientId!=player || change.Card.CardId!=card || change.Metric==remove ||
                change.Before!=0 || change.After<=0 || change.PlayerId.Length==0 || !SourceIdentity.Known(change.Source))return null;
            found=change;
            if(!historical || change.Round!=round)break;
        }
        return found;
    }
}

public static class ExhaustProjection
{
    private static IEnumerable<(BattleReport Battle, ExhaustReport Event)> Events(IReadOnlyList<BattleReport> battles) =>
        battles.SelectMany(b => b.Exhausts.Select(e => (b, e.Resolve(b))));

    public static IReadOnlyList<(BattleReport Battle, ExhaustReport Event)> For(IReadOnlyList<BattleReport> battles, string playerId) =>
        Events(battles).Where(p => p.Event.PlayerId == playerId).ToList();

    public static IReadOnlyList<(BattleReport Battle, ExhaustReport Event)> BySource(IReadOnlyList<BattleReport> battles, string playerId) =>
        Events(battles).Where(p => p.Event.SourcePlayerId == playerId ||
            (p.Event.SourcePlayerId.Length == 0 && p.Event.PlayerId == playerId)).ToList();
}

public sealed partial class BattleLedger
{
    public bool RecordExhaust(ExhaustReport item, bool succeeded, string destination)
    {
        if (!succeeded || destination != "Exhaust" || item.FromPile == destination ||
            item.Sequence <= 0 || Report.Exhausts.Exists(e => e.Sequence == item.Sequence)) return false;
        // Instance IDs span the whole battle, also when the physical card is passed to another player.
        var created = item.InstanceId.Length == 0 ? null : Report.GeneratedCards.FindLast(g => g.InstanceId == item.InstanceId);
        if (created != null)
        {
            item.Origin = "generated";
            item.GeneratedBy = created.Source;
            item.GeneratedByPlayerId = created.PlayerId;
        }
        else if (item.DeckInstanceId.Length > 0) item.Origin = "deck";
        item.Resolve(Report,live:true);
        Report.Exhausts.Add(item);
        Add(item.PlayerId, item.CardId, "", "exhausted", 1);
        if (item.SourcePlayerId.Length > 0)
            Add(item.SourcePlayerId, item.Source, item.Trigger, "exhaust", 1, item.TriggerPlayerId,item.PlayId);
        return true;
    }
}
