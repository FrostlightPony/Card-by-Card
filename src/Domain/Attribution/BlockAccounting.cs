using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

public sealed partial class BattleLedger
{
    // The ability activation and a teammate who provided its enabling buff can differ.
    // Preserve the original trigger for utility details and the giver for team support.
    private const string BlockPool = "core:block";
    private const string SupportBlockPool = "core:block-givers";
    private const string RetentionPool = "core:retention";
    private const string BlockBonusPool = "core:block-bonuses";

    public void RecordBlockGain(string target, string playerId, string source, string trigger, decimal gained,
        IReadOnlyList<Contribution>? portions = null,string playId="", string triggerPlayId="", string triggerPlayerId="",
        IReadOnlyList<Contribution>? bonuses=null,int orbActivationId=0) =>
        RecordBlockGain(target,playerId,source,trigger,gained,portions,playId,triggerPlayId,triggerPlayerId,
            bonuses,orbActivationId,null,EffectTiming.Unspecified,null);

    internal void RecordBlockGain(string target,string playerId,string source,string trigger,decimal gained,
        IReadOnlyList<Contribution>? portions,string playId,string triggerPlayId,string triggerPlayerId,
        IReadOnlyList<Contribution>? bonuses,int orbActivationId,IReadOnlyList<Contribution>? powerOrigins,EffectTiming timing,
        string? recipient=null,string? sourceInstanceId=null)
    {
        if (gained <= 0) return;
        var bonusPool=Balance(target,BlockBonusPool);
        decimal baseBlock=gained;
        if(bonuses!=null)
            foreach(var part in bonuses)
            {
                baseBlock-=part.Amount;
                AddPart(bonusPool,part.PlayerId,part.Source,part.Amount,trigger,triggerPlayerId,part.EffectSource,
                    part.PlayId,triggerPlayId,command:part.CommandAction);
                Add(part.PlayerId,part.Source,trigger,"blockBonus",part.Amount,triggerPlayerId,part.PlayId,triggerPlayId,recipient:recipient,command:part.CommandAction);
            }
        AddPart(bonusPool,"","",baseBlock);
        var activation=OrbHistory.Activation(Report,orbActivationId);
        if(activation!=null)activation.BlockGained+=gained;
        var shield=Balance(target,BlockPool);
        void Credit(string giver,string origin,decimal amount,string originPlay,string cause,string causeOwner,string causePlay,string? instance,CommandVisit? command=null)
        {
            AddPart(shield,giver,origin,amount,cause,causeOwner,playId:originPlay,triggerPlayId:causePlay,
                orbActivationId:activation?.Id??0,command:command,sourceInstanceId:instance);
            Add(giver,origin,cause,"blockGained",amount,causeOwner,originPlay,causePlay,timing,recipient,instance,command);
        }
        if(powerOrigins is {Count:>0} && powerOrigins.Any(part=>part.Amount>0))
        {
            foreach(var part in Allocate(powerOrigins,gained))
            {
                bool known=part.PlayerId.Length>0 && part.Source.Length>0;
                Credit(known?part.PlayerId:playerId,known?part.Source:source,part.Amount,known?part.PlayId:playId,
                    trigger.Length>0?trigger:part.Trigger,trigger.Length>0?triggerPlayerId:part.TriggerPlayerId,
                    trigger.Length>0?triggerPlayId:part.TriggerPlayId,known?part.SourceInstanceId:sourceInstanceId,part.CommandAction);
            }
        }
        else Credit(playerId,source,gained,playId,trigger,triggerPlayerId,triggerPlayId,sourceInstanceId);
        var pool = Balance(target, SupportBlockPool);
        if (portions == null) AddPart(pool, playerId, source, gained, trigger,playId:playId);
        else foreach (var part in portions)
            AddPart(pool, part.PlayerId, part.Source, part.Amount, part.Trigger, part.TriggerPlayerId, part.EffectSource,
                part.Source==source && part.PlayerId==playerId ? playId:part.PlayId,command:part.CommandAction);
        AddPart(Balance(target, RetentionPool), "", "", gained);
    }

    public IReadOnlyList<Contribution> RecordBlockAbsorb(string target, decimal absorbed) =>
        RecordBlockAbsorb(target,absorbed,null);

    internal IReadOnlyList<Contribution> RecordBlockAbsorb(string target, decimal absorbed,string? recipient)
    {
        if (absorbed <= 0) return Array.Empty<Contribution>();
        var shield = Balance(target, BlockPool);
        decimal tracked = shield.Sum(c => c.Amount);
        decimal missing=EffectMetrics.Uncovered(absorbed,tracked);
        decimal taken=missing>0?tracked:absorbed;
        var used = Allocate(Balance(target, SupportBlockPool), taken);
        foreach(var part in Allocate(Balance(target,BlockBonusPool),taken))
            if(part.Source.Length>0)
                Add(part.PlayerId,part.Source,part.Trigger,"blockBonusAbsorbed",part.Amount,part.TriggerPlayerId,
                    part.PlayId,part.TriggerPlayId,recipient:recipient);
        foreach (var share in Allocate(shield, taken))
        {
            Add(share.PlayerId, share.Source, share.Trigger, "blockAbsorbed", share.Amount, share.TriggerPlayerId,share.PlayId,share.TriggerPlayId,recipient:recipient,sourceInstanceId:share.SourceInstanceId,command:share.CommandAction);
            if(OrbHistory.Activation(Report,share.OrbActivationId) is {} activation)
            {
                activation.BlockAbsorbed+=share.Amount;
                if(CurrentRound is int round)
                {
                    var absorbedByRound=activation.AbsorbedByRound??=new();
                    absorbedByRound[round]=absorbedByRound.GetValueOrDefault(round)+share.Amount;
                }
            }
        }
        if (missing>0)
            Add("", "", "", "blockAbsorbed", missing);
        foreach (var share in Allocate(Balance(target, RetentionPool), taken))
            if (share.Source.Length > 0)
                Add(share.PlayerId, share.Source, "", "retainedAbsorbed", share.Amount);
        SyncBlock(target,Math.Max(0,EffectMetrics.Uncovered(tracked,taken)));
        return used;
    }

    public void SyncBlock(string target, decimal current)
    {
        SyncStatus(target, BlockPool, current);
        SyncStatus(target, SupportBlockPool, current);
        SyncStatus(target, RetentionPool, current);
        SyncStatus(target, BlockBonusPool, current);
    }

    public void RecordBlockRetention(string target, string playerId, string source, decimal current)
    {
        SyncBlock(target, current);
        var marks = Balance(target, RetentionPool);
        marks.Clear();
        if (current <= 0) return;
        AddPart(marks, playerId, source, current);
        Add(playerId, source, "", "blockRetained", current);
    }

    public void RecordWeakReduction(string playerId, string source, string trigger, decimal withoutWeak, decimal withWeak)
        => Add(playerId, source, trigger, "weakPrevented", Math.Max(0, withoutWeak - withWeak));
}
