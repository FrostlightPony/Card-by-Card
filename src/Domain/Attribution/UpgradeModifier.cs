using System.Linq;

namespace CombatStatistics.Core;

// Only a proven write to this instance may turn part of a card's input into
// a modifier. A copied card starts with its own input, including any upgrades.
internal static class UpgradeModifier
{
    internal const int CaptureVersion=4;

    private static CardChangeReport? Change(BattleReport battle,CardPlayReport? play)
    {
        if(play is not {UpgradeLevel:>0,InstanceId.Length:>0,Id.Length:>0})return null;
        CardChangeReport? found=null;
        foreach(var c in battle.CardChanges)
        {
            if(c.Metric!="cardUpgraded" || c.Card.InstanceId!=play.InstanceId || c.Card.CardId!=play.CardId ||
                c.After!=play.UpgradeLevel || c.After<=c.Before)continue;
            if(found!=null || !SourceIdentity.Known(c.Source) || c.PlayerId.Length==0 || c.PlaysAtUpgrade is not int start ||
                start<0 || start>=battle.Plays.Count || battle.Plays.IndexOf(play)<start)return null;
            found=c;
        }
        if(found is {PlayId.Length:>0} && battle.CardChanges.Exists(c=>c.Metric=="cardTransformed" &&
            c.PlayId==found.PlayId && c.Card.InstanceId==play.InstanceId))return null;
        return found;
    }

    private static DamageModifier Factor(CardChangeReport c,decimal delta)=>new()
    {
        Source=c.Source,PlayerId=c.PlayerId,Additive=delta,
        Owners=[new(){PlayerId=c.PlayerId,Source=c.Source,PlayId=c.PlayId,Amount=delta,CommandAction=c.CommandAction}]
    };

    internal static DamageModifier? Block(BattleReport battle,CardPlayReport play,decimal basis)
    {
        if(Change(battle,play) is not {UpgradeStats:{} stats} change ||
            stats.Find(s=>s.Field=="Block") is not {} stat || stat.After!=basis ||
            stat.Before<0 || stat.Before>=basis)return null;
        return Factor(change,basis-stat.Before);
    }

    internal static DamageModifier? Damage(BattleReport battle,CardPlayReport? play,decimal basis,
        ref DamageModifier? growth)
    {
        if(Change(battle,play) is not {} c)return null;
        decimal delta=c.UpgradeDamage is {Before:>=0} d && d.Before<basis && d.After==basis?basis-d.Before:0;
        // Each growth write has its own owners. Remove only the part of that
        // write supplied by the upgrade, keeping earlier holders' shares intact.
        if(c.UpgradeStats!=null && growth is {GrowthWrites:{} writes,Owners:{} owners})
        {
            decimal extra=0;
            var prior=owners.ToArray();
            foreach(var write in writes)
            {
                if(c.UpgradeStats.Find(s=>s.Field==write.Field) is not {Before:>=0} stat ||
                    stat.After!=write.Amount || stat.After<=stat.Before)continue;
                var shares=prior[write.Start..(write.Start+write.Count)];
                if(shares.Sum(p=>p.Amount)!=stat.After)continue;
                var scaled=BattleLedger.Allocate(shares,stat.Before);
                for(int i=0;i<write.Count;i++)prior[write.Start+i]=scaled.Count>0?scaled[i]:new();
                extra+=stat.After-stat.Before;
            }
            if(extra>0 && extra<=growth.Additive)
            {
                growth=extra==growth.Additive?null:new(){Additive=growth.Additive-extra,Owners=prior.Where(p=>p.Amount>0).ToArray()};
                delta+=extra;
            }
        }
        return delta>0?Factor(c,delta):null;
    }
}
