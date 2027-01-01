namespace CombatStatistics.Core;

/// <summary>A function observed in combat. The same metric can be supplied by different models.</summary>
internal readonly record struct CardEffect(string Metric, EffectTiming Timing = EffectTiming.Unspecified, bool? FromSummon=null)
{
    public static readonly CardEffect SelfDamage = new("selfDamage");
    public static readonly CardEffect SelfDamageUnblocked = new("selfDamageUnblocked");
    public static readonly CardEffect Stun = new("stun");
    public static readonly CardEffect Draw = new("draw");
    public static readonly CardEffect RetrieveToHand = new("retrieve");
    public static readonly CardEffect ReturnToDraw = new("returnToDraw");
    public static readonly CardEffect Energy = new("energy");
    public static CardEffect Status(string modelId, bool debuff) => new((debuff ? "debuff:" : "buff:") + modelId);
}
