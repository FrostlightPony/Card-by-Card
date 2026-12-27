using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    internal static void RecordRetainedPlay(CardPlayReport play)=>retainedHand.Played(play);

    internal static void ClearCardHistory()
    {
        replayLayers.Clear();
        Growth.Clear();
        Attacking.Value=null;
        retainedHand.Clear();
        FlushPreventers.Clear();
    }

    private static readonly HandRetentionLog retainedHand=new();
    private static readonly Dictionary<Player,AbstractModel> FlushPreventers=new();

    [HarmonyPatch(typeof(Hook),nameof(Hook.ShouldFlush))]
    private static class CheckingFlush
    {
        private static void Prefix(Player __1)=>FlushPreventers.Remove(__1);
    }

    // The native loop stops at the first veto. Credit only cards that subsequently stay in hand.
    internal static void HandPreserved(AbstractModel __instance,Player __0,bool __result)
    {
        if(!__result && state!=null && ReferenceEquals(__0.Creature.CombatState,state))
            FlushPreventers[__0]=__instance;
    }
    private static readonly System.Reflection.PropertyInfo? canonicalRetentionCard=
        AccessTools.Property(typeof(CardModel),"CanonicalInstance");

    [HarmonyPatch(typeof(Hook),nameof(Hook.AfterFlush))]
    private static class RetainedHand
    {
        private static void Prefix(ICombatState __0,Player __1,IReadOnlyCollection<CardModel> __4)
        {
            FlushPreventers.Remove(__1,out var preventer);
            if(Current is {} ledger && state!=null && ReferenceEquals(__0,state) && __4.Count>0)
                Observe(()=>
                {
                    try { RecordRetainedHand(__1,__4,preventer); }
                    catch { ledger.Report.RetentionCaptureVersion=0; throw; }
                });
        }
    }

    private static void RecordRetainedHand(Player player,IReadOnlyCollection<CardModel> retained,AbstractModel? preventer)
    {
        string recipient=PlayerId(player);
        var report=Current!.Report;
        var changes=report.CardChanges;
        var retainedByPower=new List<CardModel>();
        var seen=new HashSet<CardModel>(ReferenceEqualityComparer.Instance);
        bool recorded=false;
        HandRetentionReport Keep(CardModel card)
        {
            var deck=DeckCapture.IsGenerated(card)?null:card.DeckVersion;
            return retainedHand.Keep(report,recipient,Instance(card),state!.RoundNumber,
                ()=>DeckCapture.SnapshotCard(card),deck==null?"":Instance(deck));
        }
        foreach(var card in retained.Where(c=>ReferenceEquals(c.Owner,player) && c.Pile?.Type==PileType.Hand && seen.Add(c)))
        {
            if(!card.ShouldRetainThisTurn)
            {
                retainedByPower.Add(card);
                continue;
            }
            var instance=Instance(card);
            var change=changes.FindLast(c=>c.RecipientId==recipient && c.Card?.InstanceId==instance &&
                (c.Metric is "keyword:Retain" or "removedKeyword:Retain" ||
                 c.Metric=="turnKeyword:Retain" && c.Round==state!.RoundNumber));
            if(change is not {Metric:"keyword:Retain" or "turnKeyword:Retain"})
            {
                // An inherent keyword is evidence for the retained card itself, not for a teammate's hand buff.
                if(card.Keywords.Contains(CardKeyword.Retain) &&
                    (card.DeckVersion?.Keywords.Contains(CardKeyword.Retain)==true ||
                     canonicalRetentionCard?.GetValue(card) is CardModel original && original.Keywords.Contains(CardKeyword.Retain)))
                {
                    HandRetentionLog.Credit(Keep(card),recipient,card.Id.ToString(),"",1,instance,intrinsic:true);
                    recorded=true;
                }
                // Leave this boundary unassigned if its source is missing. A prior or
                // subsequent credited turn in the same interval must stay unresolved.
                else Keep(card);
                continue;
            }
            RecordEffect(change.PlayerId,change.Source,change.Trigger,"cardRetained",1,
                change.TriggerPlayerId,change.PlayId,change.PlayId,EffectTiming.Deferred,recipient,change.SourceCard?.InstanceId);
            HandRetentionLog.Credit(Keep(card),change.PlayerId,change.Source,change.PlayId,1,change.SourceCard?.InstanceId??"");
            recorded=true;
        }
        // A card that already has Retain would survive an ordinary flush on its own.
        if(retainedByPower.Count>0 && (preventer??player.Creature.GetPower<RetainHandPower>()) is {} power)
        {
            var shares=DefenseAttribution.Split(DamageCapture.DescribeModifier(power),retainedByPower.Count);
            foreach(var share in shares)
            {
                RecordEffect(share.PlayerId,share.Source,share.Trigger,"cardRetained",share.Amount,
                    share.TriggerPlayerId,share.PlayId,share.TriggerPlayId,EffectTiming.Deferred,recipient);
                recorded=true;
            }
            foreach(var card in retainedByPower)
            {
                var interval=Keep(card);
                foreach(var share in shares)
                    HandRetentionLog.Credit(interval,share.PlayerId,share.Source,share.PlayId,share.Amount/retainedByPower.Count);
            }
        }
        else foreach(var card in retainedByPower)Keep(card);
        if(recorded)ModRuntime.Touch();
    }
}
