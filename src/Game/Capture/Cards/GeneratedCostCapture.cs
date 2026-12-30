using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class CardCapture
{
    internal sealed record CostOrigin(BattleLedger Ledger,AbstractModel Model,CardPlay? Play,int Round);
    internal sealed class CostCandidate(List<CostAdjustment<CostOrigin>> steps)
    {
        internal readonly List<CostAdjustment<CostOrigin>> Steps=steps;
        internal DeckCardSnapshot? Inserted;
    }
    internal sealed class GeneratedCostBatch
    {
        internal readonly HashSet<CardModel> Created=new(ReferenceEqualityComparer.Instance);
        internal readonly Dictionary<CardModel,CostCandidate> Candidates=new(ReferenceEqualityComparer.Instance);
        internal Dictionary<CardModel,GeneratedCardReport>? ModCreations;
    }
    private static readonly ConditionalWeakTable<CardModel,List<CostAdjustment<CostOrigin>>> UnplacedCosts=new();
    internal static readonly AsyncLocal<GeneratedCostBatch?> AddingGenerated=new();

    private static void StageGeneratedCost(CardModel card,int before,int after)
    {
        if(Current==null || state==null || Frame?.Model is not {} source || Owner(source)==null)return;
        var steps=AddingGenerated.Value?.Candidates.TryGetValue(card,out var candidate)==true
            ?candidate.Steps:UnplacedCosts.GetOrCreateValue(card);
        if(steps.Count>0 && !ReferenceEquals(steps[^1].Source.Ledger,Current))steps.Clear();
        CostAdjustment<CostOrigin>.Add(steps,new(Current,source,ExecutingPlay.Value,state.RoundNumber),before,after);
    }

    internal static void PrepareGeneratedCost(CardModel card)
    {
        if(AddingGenerated.Value is not {} batch || !UnplacedCosts.TryGetValue(card,out var steps))return;
        UnplacedCosts.Remove(card);
        if(steps.Count==0 || !ReferenceEquals(steps[^1].Source.Ledger,Current) || card.EnergyCost.CostsX ||
            steps[^1].After!=card.EnergyCost.GetWithModifiers(CostModifiers.Local))return;
        batch.Candidates[card]=new(steps);
    }

    internal static void ConfirmInsertedCost(CardPile pile,CardModel card)
    {
        if(AddingGenerated.Value?.Candidates.TryGetValue(card,out var candidate)==true && candidate.Steps.Count>0 &&
            pile.IsCombatPile && pile.Cards.Contains(card) && !card.EnergyCost.CostsX &&
            card.EnergyCost.GetWithModifiers(CostModifiers.Local)==candidate.Steps[^1].After)
            candidate.Inserted=DeckCapture.SnapshotCard(card);
    }

    internal static void CommitGeneratedCost(GeneratedCostBatch? batch,CardModel actual)
    {
        if(batch==null || !batch.Candidates.Remove(actual,out var candidate) || candidate.Inserted is not {} face)return;
        foreach(var step in candidate.Steps)
        {
            var origin=step.Source;
            if(!ReferenceEquals(Current,origin.Ledger) || Owner(origin.Model) is not {} owner)continue;
            string playId=origin.Play!=null && PlayInstances.TryGetValue(origin.Play,out var id)?id:"";
            origin.Ledger.Report.CardChanges.Add(new CardChangeReport {
                PlayerId=PlayerId(owner),Source=Register(owner,origin.Model),SourceCard=origin.Model is CardModel source?DeckCapture.SnapshotCard(source):null,
                PlayId=playId,Round=origin.Round,Trigger=origin.Play?.Card.Id.ToString()??"",
                TriggerPlayerId=origin.Play!=null?PlayerId(origin.Play.Player):"",RecipientId=PlayerId(actual.Owner),
                Metric=step.After<step.Before?"cardCostDecrease":"cardCostIncrease",Before=step.Before,After=step.After,
                Origin="generated",Card=face });
        }
        ModRuntime.Touch();
    }
}
