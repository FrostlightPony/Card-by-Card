using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Core;

public sealed class OrbCause
{
    public string PlayerId { get; set; } = "";
    public string Source { get; set; } = "";
    public string PlayId { get; set; } = "";
    public DeckCardSnapshot? Card { get; set; }
    public string Trigger { get; set; } = "";
    public string TriggerPlayerId { get; set; } = "";
    public string TriggerPlayId { get; set; } = "";
    public List<Contribution>? Origins { get; set; }
}

public sealed class OrbInstanceReport
{
    public int Id { get; set; }
    public string PlayerId { get; set; } = "";
    public string ModelId { get; set; } = "";
    public int Round { get; set; }
    public bool ChannelObserved { get; set; }
    // One-based position in the queue, when recorded.
    public int? ChannelSlot { get; set; }
    public OrbCause? Generator { get; set; }
}

public sealed class OrbActivationReport
{
    public int Id { get; set; }
    public int OrbId { get; set; }
    public int Round { get; set; }
    public int? Slot { get; set; }
    public string Kind { get; set; } = "";
    public string Reason { get; set; } = "unknown";
    // An evoke can resolve while the same orb remains in its slot (e.g. Dualcast).
    public bool? RemovedFromQueue { get; set; }
    public OrbCause? Trigger { get; set; }
    public bool Completed { get; set; }
    public decimal BlockGained { get; set; }
    public decimal BlockAbsorbed { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int,decimal>? AbsorbedByRound { get; set; }
    public decimal Energy { get; set; }
    public decimal Charge { get; set; }
    public decimal? ChargeBefore { get; set; }
    public decimal? ChargeAfter { get; set; }
}

public sealed class OrbSlotChangeReport
{
    public string PlayerId { get; set; } = "";
    public int Before { get; set; }
    public int After { get; set; }
    public int Round { get; set; }
    public OrbCause? Cause { get; set; }
}

public sealed record OrbSettlement(OrbInstanceReport Orb, OrbActivationReport Activation, IReadOnlyList<HitReport> Hits);

public static class OrbHistory
{
    public const int Version=1;
    public const string Passive="passive", Evoke="evoke";

    public static IEnumerable<OrbSettlement> Settlements(BattleReport battle)
    {
        if(battle.OrbActivations.Count==0)yield break;
        var orbs=battle.Orbs.ToDictionary(o=>o.Id);
        var hits=battle.Hits.Where(h=>h.OrbActivationId>0).ToLookup(h=>h.OrbActivationId);
        foreach(var activation in battle.OrbActivations)
            if(orbs.TryGetValue(activation.OrbId,out var orb))
                yield return new(orb,activation,hits[activation.Id].ToArray());
    }

    internal static OrbActivationReport? Activation(BattleReport battle,int id)
    {
        if(id<=0)return null;
        var activations=battle.OrbActivations;
        if(id<=activations.Count && activations[id-1].Id==id)return activations[id-1];
        return activations.Find(a=>a.Id==id);
    }

}

public sealed partial class BattleLedger
{
    // Both identifiers are local to the attempt; archived references need no runtime object.
    public OrbInstanceReport ObserveOrb(string ownerId,string modelId,int round,OrbCause? generator=null,bool channelObserved=true)
    {
        var orbs=Report.Orbs;
        var orb=new OrbInstanceReport { Id=orbs.Count==0?1:orbs[^1].Id+1, PlayerId=ownerId, ModelId=modelId,
            Round=round, ChannelObserved=channelObserved, Generator=generator };
        orbs.Add(orb);
        return orb;
    }

    public OrbActivationReport BeginOrbActivation(OrbInstanceReport orb,string kind,int round,OrbCause? trigger=null)
    {
        var activations=Report.OrbActivations;
        var activation=new OrbActivationReport {Id=activations.Count==0?1:activations[^1].Id+1,
            OrbId=orb.Id, Kind=kind, Round=round, Trigger=trigger};
        activations.Add(activation);
        return activation;
    }
}
