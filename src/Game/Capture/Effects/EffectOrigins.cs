using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Models;

namespace CombatStatistics.Game;

public static partial class GameCapture
{
    internal sealed record EffectProvider(string Owner,string Source,string Effect,string SourcePlay,
        DeckCardSnapshot? Face,List<Contribution>? Origins);

    internal static string SourcePlay(AbstractModel? model)=>PlayId(model as CardModel);

    // An explicit source can act without being played. In that case identify
    // the exact combat copy or the permanent card bound by the deck snapshot.
    internal static string? SourceInstance(AbstractModel? source,string play)=>
        play.Length==0 && source is CardModel {IsCanonical:false} card?Instance(card.DeckVersion??card):null;

    // Capture the provider before a price/replay rule consumes its power.
    // Multiple plays may prove one provider but no unique applying play.
    internal static EffectProvider? ResolveProvider(AbstractModel model)
    {
        if(Owner(model) is not {} owner || Current==null)return null;
        string effect=Register(owner,model),source=effect,player=PlayerId(owner),play=SourcePlay(model);
        DeckCardSnapshot? face=model is CardModel card?DeckCapture.SnapshotCard(card):null;
        var origins=model is PowerModel power?PowerOrigins(power)?.ToList():null;
        if(EffectSourceTracker.SingleProvider(origins) is {} provider)
        {
            (player,source,play)=provider;
            if(play.Length>0 && Current.FindPlay(player,play) is {} applied && applied.CardId==source)
                face=applied.Card;
        }
        return new(player,source,effect,play,face,origins);
    }

    // Copy the evidence before a callback consumes its power or enters an async command.
    internal static List<Contribution>? ReadPowerOrigins(PowerModel power)
    {
        if(Current==null || power.Owner is not {CombatId:not null} holder ||
            !ReferenceEquals(holder.CombatState,state))return null;
        return EffectSourceTracker.Snapshot(Current, StatusTracking.ActorId(holder), StatusTracking.StatusKey(power), power.Amount);
    }

    internal static IReadOnlyList<Contribution>? PowerOrigins(PowerModel power)
    {
        for(var frame=Frame;frame!=null;frame=frame.Parent)
            if(ReferenceEquals(frame.Model,power) && frame.Origins is {Count:>0})return frame.Origins;
        return ReadPowerOrigins(power);
    }

    /// <summary>Capture during the source card's play. Invoke the returned scope around its later effect.</summary>
    public static Func<IDisposable> CaptureEffectSource(CardModel card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var ledger=Current;
        var active=ExecutingPlay.Value;
        string play=active!=null && ReferenceEquals(active.Card,card)?PlayId(card,active):"";
        return ()=>new EffectScope(ledger,card,play);
    }

    private sealed class EffectScope : IDisposable
    {
        private readonly Scope? previous, active;

        internal EffectScope(BattleLedger? ledger,CardModel source,string play)
        {
            if(ledger==null || !ReferenceEquals(ledger,Current) || !InCombat)return;
            previous=Frame;
            active=new Scope(source,null,ledger,previous,OriginPlayId:play);
            Active.Value=active;
        }

        public void Dispose()
        {
            if(active!=null && ReferenceEquals(Active.Value,active))Active.Value=previous;
        }
    }
}
