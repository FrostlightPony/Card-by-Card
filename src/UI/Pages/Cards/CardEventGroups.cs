using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;

namespace CombatStatistics.UI;

// Presentation groups are built from the archived instances. Missing evidence
// for either the play or the card variant keeps the original rows separate.
internal static class CardEventGroups
{
    internal static string Join(params string[] parts)=>string.Join("  ",parts.Where(p=>p.Length>0));
    internal static string Player(BattleReport battle,string id)=>battle.Players.Find(p=>p.Id==id) is {} who ?
        CombatReportOverlay.PlayerLabel(who):id;

    internal static string Action(BattleReport battle,string playId,string card,string owner,bool compact=false)
    {
        int at=playId.Length==0?-1:battle.Plays.FindIndex(p=>p.Id==playId);
        if(at<0)return "";
        var play=battle.Plays[at];
        string caption=ModText.Get("details.combatPlay",at+1);
        if(compact || play.CardId!=card || play.PlayerId!=owner)
            caption=Join(MetricPresentation.UtilityCardName(play.Card,play.CardId,play.UpgradeLevel),caption);
        if(play.PlayerId!=owner && play.PlayerId.Length>0)caption+="  "+Player(battle,play.PlayerId);
        return caption;
    }

    internal static string Cause(BattleReport battle,string playId,string trigger,string source,string card,string owner,string triggerOwner)
    {
        string played=playId.Length>0?battle.Plays.Find(p=>p.Id==playId)?.CardId??"":"";
        return Join(source.Length>0 && source!=card && source!=played?ReportLabels.Display([battle],owner,source):"",
            trigger.Length>0 && trigger!=played && trigger!=card && trigger!=source?
            ModText.Get("cardEvents.trigger")+ReportLabels.Display([battle],triggerOwner.Length>0?triggerOwner:owner,trigger):"");
    }

    private static object Variant(DeckCardSnapshot? card,string playId)
    {
        string variant=card?.VariantKey is {Length:>0} v?v:card?.NativeCardJson??"";
        if(card==null || variant.Length==0 || playId.Length==0)return new object();
        return (variant,card.UpgradeLevel,card.Name,card.NameLanguage,card.ExternalModel,card.DescriptionText,
            card.PortraitPath,card.PortraitHash,card.Type);
    }

    internal sealed record CardLine(BattleReport Battle,string PlayId,string Source,string SourceOwner,string Trigger,string TriggerOwner,
        string Group,string Id,int Level,DeckCardSnapshot? Face, decimal Amount,string Note);

    internal static string CommandOrigin(string? pile)
    {
        string destination=pile=="Deck"?GameLabels.Deck:GameLabels.Pile(pile??"");
        if(destination is "" or "—")return ModText.Get("origin.consoleFilter");
        string key=pile is "Hand" or "Deck"?"origin.consoleToHandOrDeck":"origin.consoleTo";
        return ModText.Get(key,GameLabels.English?destination.ToLowerInvariant():destination);
    }

    internal static string GeneratorName(BattleReport battle,GeneratedCardReport generation)
    {
        if(generation.Card?.FromConsole==true)return CommandOrigin(generation.ConsolePile);
        if(SourceIdentity.Known(generation.Source))
        {
            if(generation.Source.StartsWith("MONSTER.",StringComparison.OrdinalIgnoreCase) ||
                generation.Source.StartsWith("MONSTER:",StringComparison.OrdinalIgnoreCase))
            {
                var enemy=battle.Enemies.Find(e=>e.ModelId==generation.Source || "MONSTER."+e.ModelId==generation.Source);
                return CombatReportOverlay.ModelLabel("MONSTER",generation.Source,enemy?.Name??generation.Source);
            }
            return ReportLabels.Display([battle],generation.PlayerId,generation.Source);
        }
        if(GeneratedCardHistory.CreatorGroup(generation)=="enemy")return GameLabels.Enemies;
        if(battle.Players.Any(player=>player.Id==generation.PlayerId))return Player(battle,generation.PlayerId);
        return ModText.Get("common.unknownSource");
    }

    private static string GenerationNote(BattleReport battle,ExhaustReport item,string owner)
    {
        if(item.Card?.FromConsole==true)return ModText.Get("origin.console");
        if(item.Origin!="generated")return "";
        if(SourceIdentity.Known(item.GeneratedBy))
        {
            string creator=ReportLabels.Display([battle],item.GeneratedByPlayerId,item.GeneratedBy);
            if(item.GeneratedByPlayerId.Length>0 && item.GeneratedByPlayerId!=owner)
                creator=Player(battle,item.GeneratedByPlayerId)+"  "+creator;
            return ModText.Get("cardEvents.createdByFormat", creator);
        }
        if(item.InstanceId.Length==0)return ModText.Get("cardEvents.generatorUnrecorded");
        var matches=battle.GeneratedCards.Where(g=>g.InstanceId==item.InstanceId).Take(2).ToArray();
        if(matches.Length!=1 || !SourceIdentity.Known(matches[0].Trigger))return ModText.Get("cardEvents.generatorUnrecorded");
        var generation=matches[0];
        var play=battle.Plays.Find(p=>p.Id==generation.PlayId && p.CardId==generation.Trigger);
        string trigger=ReportLabels.Display([battle],play?.PlayerId??"",generation.Trigger);
        if(play!=null && play.PlayerId!=owner)trigger=Player(battle,play.PlayerId)+"  "+trigger;
        return Join(ModText.Get("cardChanges.triggeredBy", trigger),ModText.Get("cardEvents.generatorUnrecorded"));
    }

    internal static IEnumerable<CardLine> Exhaust(IEnumerable<(BattleReport Battle,ExhaustReport Event)> events,string owner)
    {
        foreach(var batch in events.GroupBy(x=>new {x.Battle,x.Event.PlayId,x.Event.Round,x.Event.Side,x.Event.FromPile,
            x.Event.Source,x.Event.SourcePlayerId,x.Event.Trigger,x.Event.TriggerPlayerId,x.Event.PlayerId}))
        {
            var key=batch.Key;
            string turn=key.Round>0?GameLabels.Turn(key.Round):"";
            string pile=key.FromPile.Length>0?GameLabels.Pile(key.FromPile):"";
            string people=key.SourcePlayerId.Length>0 && key.PlayerId.Length>0 && key.SourcePlayerId!=key.PlayerId?
                Player(key.Battle,key.SourcePlayerId)+" → "+Player(key.Battle,key.PlayerId):"";
            foreach(var copies in batch.GroupBy(x=>new {x.Event.CardId,x.Event.UpgradeLevel,x.Event.Reason,x.Event.Origin,
                x.Event.GeneratedBy,x.Event.GeneratedByPlayerId,Generated=GenerationNote(x.Battle,x.Event,owner),
                Face=Variant(x.Event.Card,x.Event.PlayId)}))
            {
                var e=copies.First().Event;
                string reason=e.Reason=="ethereal"?GameLabels.Ethereal:e.Reason=="self"?ModText.Get("cardEvents.selfExhaust"):"";
                yield return new(key.Battle,key.PlayId,key.Source,key.SourcePlayerId,key.Trigger,key.TriggerPlayerId,Join(turn,pile,people),
                    e.CardId,e.UpgradeLevel,e.Card,copies.Count(),Join(reason,copies.Key.Generated));
            }
        }
    }

    internal static IEnumerable<CardLine> Generated(IEnumerable<(BattleReport Battle,GeneratedCardReport Event)> events,string owner) =>
        Generated(events.Select(x=>(x.Battle,x.Event,x.Event.Amount)),owner);

    internal static IEnumerable<CardLine> Generated(IEnumerable<(BattleReport Battle,GeneratedCardReport Event,decimal Amount)> events,string owner)
    {
        foreach(var batch in events.GroupBy(x=>new {x.Battle,x.Event.PlayId,x.Event.Source,x.Event.Trigger,
            x.Event.PlayerId,x.Event.RecipientId}))
        {
            var key=batch.Key;
            string recipient=key.RecipientId.Length>0 && key.RecipientId!=owner?
                ModText.Get("cardEvents.givenTo")+Player(key.Battle,key.RecipientId):"";
            foreach(var copies in batch.GroupBy(x=>new{x.Event.CardId,Face=Variant(x.Event.Card,x.Event.PlayId)}))
            {
                var e=copies.First().Event;
                yield return new(key.Battle,key.PlayId,key.Source,key.PlayerId,key.Trigger,key.PlayerId,recipient,e.CardId,e.Card?.UpgradeLevel??0,
                    e.Card,copies.Sum(c=>c.Amount),"");
            }
        }
    }
}
