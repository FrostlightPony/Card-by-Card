using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static partial class StatusTracking
{
    private static readonly Dictionary<PowerModel,string> InstanceKeys = new(ReferenceEqualityComparer.Instance);

    internal static void ClearBattle()
    {
        Losses.Clear();
        InstanceKeys.Clear();
    }

    internal sealed record Application(PowerModel Power, AbstractModel? Source, Creature? Applier, CardModel? Trigger,
        bool InferredCard,
        TemporaryStrengthPower? TemporaryStrength,IReadOnlyList<Contribution>? Origins)
    {
        public readonly List<RuleContributionCapture.Adjustment> Steps=new();
        public CardPlay? CreditedPlay;
        public string? Mechanism;
    }
    internal static readonly AsyncLocal<Application?> Applying = new();
    private static readonly AsyncLocal<IReadOnlyList<Creature>?> Doomed = new();
    private sealed class Loss
    {
        public required Creature Enemy;
        public required string TargetId;
        public int? Round;
        public int Remaining, HpAfter, MaxHp;
        public DamageCapture.DamagePass? Pass;
        public bool Doom;
        public (string? Issuer,string? Kind) Command;
        public CommandVisit? Action;
    }
    private static readonly List<Loss> Losses = new();
    internal static string ActorId(Creature creature) => creature.Side == CombatSide.Enemy ? EnemyId(creature) : "ally-" + creature.CombatId;
    // Match PowerCmd's stacking rules. Only the balance key needs an instance
    // suffix. The effect ID on hits, benefits and source definitions stays native.
    internal static string StatusKey(PowerModel power)
    {
        if (power.InstanceType == PowerInstanceType.Instanced)
        {
            if (!InstanceKeys.TryGetValue(power, out var key))
                InstanceKeys.Add(power, key = FormattableString.Invariant($"{SourceId(power)}#{InstanceKeys.Count + 1}"));
            return key;
        }
        return power.InstanceType == PowerInstanceType.InstancedPerApplier && power.Applier?.CombatId != null
            ? SourceId(power) + "@" + ActorId(power.Applier) : SourceId(power);
    }

    internal static IReadOnlyList<Contribution> StatusStacks(PowerModel power)
    {
        string target = ActorId(power.Owner), key = StatusKey(power);
        Current!.SyncStatus(target, key, Math.Max(0, power.Amount));
        return Current.SourceParts(target, key);
    }

    // Strangle pays the stacks present before a play. That same play may apply additional stacks.
    internal static readonly ConditionalWeakTable<CardPlay, Dictionary<StranglePower, List<Contribution>>> StrangleStacks = new();

    [HarmonyPatch(typeof(StranglePower), nameof(StranglePower.BeforeCardPlayed))]
    private static class StrangleBeforePlay
    {
        private static void Prefix(StranglePower __instance, CardPlay __0)
        {
            if (Current == null || state == null || !ReferenceEquals(__instance.Owner.CombatState,state) ||
                __instance.Owner.Side != CombatSide.Enemy || __instance.Applier?.Player != __0.Card.Owner) return;
            var stacks = StatusStacks(__instance);
            StrangleStacks.GetOrCreateValue(__0)[__instance] = BattleLedger.Allocate(stacks, __instance.Amount);
        }
    }

    [HarmonyPatch]
    private static class StatusCommand
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return typeof(PowerCmd).GetMethods().Single(m => m.Name == "Apply" && !m.IsGenericMethod &&
                m.GetParameters().Any(p => p.Name == "power"));
            yield return AccessTools.Method(typeof(PowerCmd), nameof(PowerCmd.ModifyAmount));
        }
        private static void Prefix(MethodBase __originalMethod,PlayerChoiceContext choiceContext, PowerModel power, Creature? applier, CardModel? cardSource, out Application? __state)
        {
            __state = Applying.Value;
            var source = ImmediateSource(choiceContext,cardSource);
            if(state==null)return;
            var trigger=Trigger();
            var application=new Application(power, source, applier, trigger,
                source is CardModel && cardSource==null && Frame?.OriginPlayId==null,
                power as TemporaryStrengthPower ?? __state?.TemporaryStrength ?? Frame?.Model as TemporaryStrengthPower,
                source is PowerModel parent && !ReferenceEquals(parent,power)?PowerOrigins(parent):null);
            if(source==null && trigger==null && applier?.Player!=null && ReferenceEquals(applier.CombatState,state) &&
                CommandCapture.Execution==null)
                application.Mechanism=MechanismCapture.DirectMod(typeof(PowerCmd),__originalMethod.Name);
            Applying.Value=application;
        }
        private static void Finalizer(Application? __state) => Applying.Value = __state;
    }

    [HarmonyPatch(typeof(PowerModel), nameof(PowerModel.SetAmount))]
    private static class StatusChanged
    {
        private static void Prefix(PowerModel __instance, out int __state) => __state = __instance.Amount;
        private static void Postfix(PowerModel __instance, int __state)
        {
            if (state != null && __instance.Amount != __state)
                Observe(() => RecordStatus(__instance, __instance.Amount - __state));
        }
    }

    internal static void GivenAmountChanged(AbstractModel __instance,PowerModel __0,decimal __2,decimal __result,MethodBase __originalMethod)
    {
        if(Applying.Value is not {} apply || !ReferenceEquals(apply.Power,__0))return;
        decimal next=__originalMethod.Name=="ModifyPowerAmountGivenAdditive"?__2+__result:__2*__result;
        if((int)next!=(int)__2)apply.Steps.Add(new(__instance,(int)__2,(int)next));
    }
    internal static void ReceivedAmountChanged(AbstractModel __instance,PowerModel __0,decimal __2,decimal __4,bool __result)
    {
        if(__result && (int)__4!=(int)__2 && Applying.Value is {} apply && ReferenceEquals(apply.Power,__0))
            apply.Steps.Add(new(__instance,(int)__2,(int)__4));
    }

    private static void CommandPower(PowerModel power,Creature target,int before,int after)
    {
        if(Current==null || before==after || CommandCapture.Provider("power")==null ||
            CommandCapture.Execution is not {} action)return;
        bool enemy=target.Side==CombatSide.Enemy;
        string recipient=enemy?EnemyId(target):PlayerOf(target) is {} owner?PlayerId(owner):ActorId(target);
        (Current.Report.CommandPowers??=[]).Add(new(action,SourceId(power),StatusKey(power),recipient,enemy,
            Current.CurrentRound,before,after));
        ModRuntime.Touch();
    }

    private static void RecordStatus(PowerModel power, int delta)
    {
        var target = power.Owner;
        if (target == null || !ReferenceEquals(target.CombatState, state) || !target.CombatId.HasValue) return;
        ResourceCapture.WatchModel(power);
        var context = Applying.Value;
        if (!ReferenceEquals(context?.Power,power)) context = null;
        if(context is {Steps.Count:>0})
        {
            if(context.Steps[^1].After==delta)
                foreach(var step in context.Steps)
                    RuleContributionCapture.RuleAmount(step.Model,step.After>step.Before?"powerStacksAdded":"powerStacksReduced",
                        Math.Abs(step.After-step.Before),context.Trigger,PlayerOf(target));
            context.Steps.Clear();
        }
        // The owner is available once the amount changes. An enemy applying
        // its own status cannot be attributed to a card just enclosing the call.
        bool selfApplied=target.Side==CombatSide.Enemy && context is {InferredCard:true} &&
            ReferenceEquals(context.Applier,target);
        var source = selfApplied ? null : context==null ? Frame?.Model : context.Source;
        var player = source is CardModel or PotionModel ? Owner(source) : PlayerOf(context?.Applier) ?? Owner(source);
        string targetId=ActorId(target), status=StatusKey(power);
        // A power may grow by calling SetAmount directly. Read the balance before
        // the increase, otherwise the new amount would already look unowned.
        var growth = delta>0 && power.Amount>delta && ReferenceEquals(source,power) &&
            (context?.Applier==null || ReferenceEquals(context.Applier,target) || ReferenceEquals(context.Applier,power.Applier))
            ? EffectSourceTracker.Snapshot(Current!,targetId,status,power.Amount-delta) : null;
        var trigger = selfApplied || growth!=null ? null : context==null ? Trigger() : context.Trigger;
        string id = SourceId(power);
        string sourceId = player != null && source != null ? Register(player, source) : source != null ? SourceId(source) : context?.Mechanism??id;
        if (power is StrengthPower && target.Side == CombatSide.Enemy)
        {
            // Strength is a net value. A player can prevent damage even when the
            // enemy still has positive Strength, or its Strength disappears at zero.
            var temporary = context?.TemporaryStrength;
            string loss = DamageCapture.StrengthLossPrefix + (temporary == null ? id : SourceId(temporary));
            if (delta < 0 && player != null)
                Current!.ChangeStatus(ActorId(target), loss, PlayerId(player), sourceId, -delta);
            else if (delta > 0 && temporary != null)
                Current!.ChangeStatus(ActorId(target), loss, "", "", -delta);
        }
        string triggerId = trigger == null ? "" : Register(trigger.Owner,trigger);
        string triggerOwner = trigger == null ? "" : PlayerId(trigger.Owner);
        string triggerPlay = PlayId(trigger);
        string sourcePlay = SourcePlay(source);
        var sourceInstance=SourceInstance(source,sourcePlay);
        var inherited=delta>0?growth??context?.Origins:null;
        if(source==null && trigger==null && CommandCapture.Provider("power") is {} command)
        {
            CommandPower(power,target,power.Amount-delta,power.Amount);
            if(delta>0)inherited=[new(){PlayerId=command,Source=CommandSource.Id,Amount=delta,EffectSource=id,
                CommandAction=CommandCapture.Execution}];
            else RecordEffect(command,CommandSource.Id,"","powerStacksReduced",-delta,recipient:PlayerOf(target) is {} affected?PlayerId(affected):null);
        }
        var reaction=EnemyReactions.ReactionFrom(source);
        EnemyReactions.TrackReactionStacks(power,delta,context,source);
        if(power is VulnerablePower && target.Player!=null && delta>0 && reaction!=null &&
            ReferenceEquals(context?.Applier,reaction.Power.Owner))
            inherited=reaction.Owners();
        if(power is StrengthPower && target.Side==CombatSide.Enemy && delta>0 && context?.TemporaryStrength==null)
        {
            // Keep grants independent of signed net Strength. A debuff can leave a grant
            // active even when the native power's amount is negative.
            if(reaction!=null && ReferenceEquals(reaction.Power.Owner,target) && ReferenceEquals(context?.Applier,target))
                reaction.Strength(delta);
            else if(inherited is {Count:>0})
                foreach(var origin in BattleLedger.Allocate(inherited,delta).Where(p=>p.PlayerId.Length>0 && p.Source.Length>0))
                    Current!.ChangeStatus(ActorId(target),DamageCapture.StrengthGrants,origin.PlayerId,origin.Source,origin.Amount,
                        triggerId,triggerOwner,origin.PlayId,triggerPlay,origin.SourceInstanceId);
            else if(player!=null && (source!=null || context?.Mechanism!=null))
                Current!.ChangeStatus(ActorId(target),DamageCapture.StrengthGrants,PlayerId(player),sourceId,delta,
                    triggerId,triggerOwner,sourcePlay,triggerPlay,sourceInstance);
        }
        var recipient = PlayerOf(target);
        bool friendlyBuff = recipient != null && power.TypeForCurrentAmount == PowerType.Buff;
        bool enemyDebuff = target.Side == CombatSide.Enemy && power.TypeForCurrentAmount == PowerType.Debuff;
        if (delta > 0 && power.Amount > 0 && (friendlyBuff || enemyDebuff))
        {
            var effect = CardEffect.Status(id, enemyDebuff);
            int gained = Math.Min(delta, power.Amount);
            string? recipientId=recipient==null?null:PlayerId(recipient);
            if(inherited is {Count:>0})
            {
                foreach(var origin in BattleLedger.Allocate(inherited,gained))
                    if(origin.PlayerId.Length>0)
                        RecordBenefit(EffectOrigin.From(origin,triggerOwner,triggerId,triggerPlay),effect,origin.Amount,recipientId,id);
            }
            else if(player!=null)
            {
                Register(player,power);
                RecordBenefit(new(PlayerId(player),sourceId,sourcePlay,triggerOwner,triggerId,triggerPlay,sourceInstance),
                    effect,gained,recipientId,id);
            }
        }
        if (delta > 0 && PlayerOf(target) is {} holder)
        {
            string ownerId = PlayerId(holder);
            Register(holder,power);
            var definition = Current!.Report.Sources.Find(s => s.PlayerId == ownerId && s.Id == id)!;
            if (ReferenceEquals(holder,player) && source is CardModel or RelicModel)
            {
                var origins=source is RelicModel?definition.OriginRelicIds:definition.OriginCardIds;
                if (!origins.Contains(sourceId)) origins.Add(sourceId);
            }
            else if(growth==null || growth.Any(p=>p.PlayerId.Length==0))definition.HasOtherPowerOrigin=true;
        }
        if(inherited is {Count:>0})
        {
            foreach(var origin in BattleLedger.Allocate(inherited,delta))
                Current!.ChangeStatus(targetId,status,origin.PlayerId,origin.Source,origin.Amount,
                    trigger?.Id.ToString()??origin.Trigger,trigger==null?origin.TriggerPlayerId:triggerOwner,
                    origin.PlayId,trigger==null?origin.TriggerPlayId:triggerPlay,origin.SourceInstanceId);
        }
        else Current!.ChangeStatus(targetId,status,player==null?"":PlayerId(player),sourceId,delta,
            triggerId,triggerOwner,sourcePlay,triggerPlay,sourceInstance);
        ModRuntime.Touch();
    }

    [HarmonyPatch(typeof(PowerModel), nameof(PowerModel.RemoveInternal))]
    private static class StatusRemoved
    {
        private static void Postfix(PowerModel __instance)
        {
            if (state == null) return;
            Observe(() =>
            {
                Creature target = __instance.Owner;
                if (!ReferenceEquals(target?.CombatState,state) || !target.CombatId.HasValue) return;
                // Knockdown, among others, has separately-owned simultaneous instances.
                string key = StatusKey(__instance);
                if(!target.Powers.Contains(__instance))CommandPower(__instance,target,__instance.Amount,0);
                if(EnemyReactions.IsTracked(__instance))
                    EnemyReactions.ConsumeReactionStacks(__instance,__instance.Amount,__instance.Amount,EnemyReactions.ReactionFrom(Frame?.Model));
                if (__instance is StrengthPower && __instance.Amount != 0 && target.Side == CombatSide.Enemy)
                {
                    foreach (var loss in DamageCapture.StrengthLosses(target)) loss.Parts.Clear();
                    Current!.SyncStatus(ActorId(target),DamageCapture.StrengthGrants,0);
                    foreach(var grants in EnemyReactions.ReactionGrants(ActorId(target)))grants.Parts.Clear();
                }
                Current!.SyncStatus(ActorId(target), key, target.Powers.Where(p => p.Id == __instance.Id && StatusKey(p) == key).Sum(p => (decimal)p.Amount));
            });
        }
    }

    [HarmonyPatch(typeof(PoisonPower), nameof(PoisonPower.Trigger))]
    private static class PoisonTrigger
    {
        // Poison snapshots the sum across living opponents once, before the first tick.
        private static DamageCapture.Repetitions? ExtraTicks(PoisonPower poison)
        {
            var target=poison.Owner;
            if(target.Side!=CombatSide.Enemy || poison.Amount<=1 || target.CombatState is not {} combat)return null;
            List<Contribution>? providers=null;
            foreach(var actor in combat.GetOpponentsOf(target))
            {
                if(!actor.IsAlive || actor.GetPower<AccelerantPower>() is not {Amount:>0} power)continue;
                (providers??=[]).AddRange(BattleLedger.Allocate(StatusStacks(power),power.Amount));
            }
            return providers is {Count:>0}?new(providers):null;
        }

        private static void Prefix(PoisonPower __instance, out Scope? __state)
        {
            __state = Frame;
            if (state == null || Current==null)return;
            DamageCapture.Repetitions? repeats=null;
            Observe(()=>repeats=ExtraTicks(__instance));
            Active.Value=new Scope(__instance,null,Current,Frame,ReadPowerOrigins(__instance),Repeats:repeats);
        }
        private static void Finalizer(Scope? __state) => Active.Value = __state;
    }

    [HarmonyPatch(typeof(DoomPower), nameof(DoomPower.DoomKill))]
    private static class DoomTrigger
    {
        private static void Prefix(IReadOnlyList<Creature> creatures, out IReadOnlyList<Creature>? __state)
        {
            __state = Doomed.Value;
            Doomed.Value = creatures;
        }
        private static void Finalizer(IReadOnlyList<Creature>? __state) => Doomed.Value = __state;
    }

    // Capture both directions. HP changes can precede combat history across awaits,
    // and a death callback can run while an unrelated card is still on the stack.
    internal static void HealthChanged(Creature enemy,int before,int after)
    {
        if(before==after || !enemy.CombatId.HasValue || Current==null)return;
        Losses.Add(new Loss {Enemy=enemy,TargetId=EnemyId(enemy),Round=Current.CurrentRound,
            Remaining=before-after,HpAfter=after,MaxHp=enemy.MaxHp,Pass=DamageCapture.Pass.Value,
            Command=CommandCapture.Provider("damage")==null?CommandCapture.HealthChange(before,after):default,
            Action=CommandCapture.Execution,
            Doom=after==0 && Doomed.Value?.Contains(enemy)==true});
    }

    internal static (int Hp,int MaxHp) Reconcile(Creature enemy, DamageCapture.DamagePass? pass, int amount)
    {
        var health=(enemy.CurrentHp,enemy.MaxHp);
        foreach (var loss in Losses)
        {
            if (amount <= 0) break;
            if (loss.Remaining<=0 || loss.Enemy != enemy || !ReferenceEquals(loss.Pass, pass) || loss.Doom) continue;
            int matched = Math.Min(loss.Remaining, amount);
            loss.Remaining -= matched;
            amount -= matched;
            if(loss.Remaining==0 && amount==0)health=(loss.HpAfter,loss.MaxHp);
        }
        Losses.RemoveAll(loss => loss.Remaining == 0);
        return health;
    }

    internal static void OnEnemyDied(Creature enemy) => Observe(() =>
    {
        foreach (var loss in Losses.Where(l => l.Enemy == enemy && l.Doom).ToArray())
        {
            if (enemy.GetPower<DoomPower>() is { } doom)
                Current!.SyncStatus(EnemyId(enemy), SourceId(doom), Math.Max(0,doom.Amount));
            var hit=Current!.RecordStatusHit(EnemyId(enemy), "POWER.DOOM_POWER", 0, loss.Remaining);
            (hit.TargetHpAfter,hit.TargetMaxHp)=(loss.HpAfter,loss.MaxHp);
            Losses.Remove(loss);
        }
    });

    internal static void FlushHealth()
    {
        // Only settled damage and confirmed executions create hits. A direct HP
        // assignment, a heal or a forced death has no implicit damage owner.
        if(Current!=null)
            foreach(var loss in Losses)
                (Current.Report.EnemyHpChanges??=[]).Add(new(loss.TargetId,loss.Round,
                    loss.HpAfter+loss.Remaining,loss.HpAfter,loss.MaxHp)
                    {CommandIssuer=loss.Command.Issuer,Command=loss.Command.Kind,CommandAction=loss.Command.Issuer==null?null:loss.Action});
        Losses.Clear();
    }

    internal static int RecordLossReductions(DamageResult result,DamageCapture.Calculation calc,Creature? dealer)
    {
        if(calc.Guard is {} guard && ReferenceEquals(result.Receiver,guard) && result.UnblockedDamage>0 &&
            guard.PetOwner is {} protectedPlayer && SettledRuleCapture.PetSources.TryGetValue(guard,out var provider))
        {
            RuleContributionCapture.RuleAmount(provider,"petIntercepted",result.UnblockedDamage,null,protectedPlayer);
            RuleContributionCapture.RuleAmount(provider,"petInterceptHits",1,null,protectedPlayer);
            return 0;
        }
        if(!ReferenceEquals(result.Receiver,calc.Target) || result.Receiver.Player is not {} player ||
            calc.HpLossSteps.Count==0 || Math.Min(calc.HpBefore,calc.HpLossSteps[^1].After)!=result.UnblockedDamage)return 0;
        int prevented=0;
        var seen=new HashSet<AbstractModel>();
        foreach(var step in calc.HpLossSteps)
        {
            int saved=(int)(Math.Min(calc.HpBefore,step.Before)-Math.Min(calc.HpBefore,step.After));
            if(saved<=0)continue;
            prevented+=saved;
            foreach(var part in DefenseAttribution.Split(DamageCapture.DescribeModifier(step.Model),saved))
            {
                if(part.PlayerId.Length==0)continue;
                RecordEffect(part.PlayerId,part.Source,part.Trigger,"damagePrevented",part.Amount,
                    part.TriggerPlayerId,part.PlayId,part.TriggerPlayId,recipient:PlayerId(player));
                TeamSupportCapture.RecordTeam(part.PlayerId,PlayerId(player),part.Source,"equivalentBlock",part.Amount,part.EffectSource,
                    part.PlayId,dealer?.Side==CombatSide.Enemy?EnemyId(dealer):"");
            }
            if(seen.Add(step.Model))RuleContributionCapture.RuleAmount(step.Model,"hpLossPreventedHits",1,null,player);
        }
        if(prevented>0)ModRuntime.Touch();
        return prevented;
    }

    internal static bool ObserveDefense(DamageResult result, Creature dealer, DamageCapture.Calculation calc,IReadOnlyList<DamageModifier> factors,int prevented)
    {
        var receiver = PlayerOf(result.Receiver);
        if (receiver == null) return false;
        var parts = DefenseAttribution.Shares(calc.Raw, calc.Modified, result.TotalDamage+prevented, calc.Available, factors, true);
        if (parts is not {Count:>0}) return false;
        foreach (var part in parts)
        {
            if (part.PlayerId.Length > 0)
            {
                string metric = part.EffectSource == "POWER.WEAK_POWER" ? "weakPrevented" : "damagePrevented";
                RecordEffect(part.PlayerId, part.Source, part.Trigger, metric, part.Amount,
                    part.TriggerPlayerId, part.PlayId, part.TriggerPlayId,recipient:PlayerId(receiver));
            }
            TeamSupportCapture.RecordTeam(part.PlayerId, PlayerId(receiver), part.Source, "equivalentBlock", part.Amount, part.EffectSource,
                part.PlayId,EnemyId(dealer));
        }
        return true;
    }

    internal static void ObserveExtraHpLoss(DamageResult result,Creature dealer,DamageCapture.Calculation calc,IReadOnlyList<DamageModifier> factors)
    {
        if(calc is not {HpLossChanged:false,SettledHpLoss:>0} ||
            (calc.DirectReaction==null && calc.HarmfulModifiers is not {Count:>0}) ||
            !ReferenceEquals(result.Receiver,calc.Target) ||
            result.Receiver.Player is not {} receiver || result.UnblockedDamage<=0) return;

        decimal observed=calc.SettledHpLoss.Value;
        if(observed!=Math.Min(calc.HpBefore,result.UnblockedDamage))return;
        decimal block=result.Props.HasFlag(MegaCrit.Sts2.Core.ValueProps.ValueProp.Unblockable)?0:calc.Available-calc.HpBefore;
        if(block!=result.BlockedDamage) return;
        var shares=DefenseAttribution.ExtraHpLoss(calc.Raw,calc.Modified,observed,calc.HpBefore,block,factors,calc.HarmfulModifiers??[]);
        if(shares==null)return;
        // Already attributed modifiers account for part of the very same hit.
        if(calc.DirectReaction is {} reaction)
        {
            var direct=new DamageModifier {Source=SourceId(reaction.Power),Owners=reaction.Owners()};
            shares.AddRange(DefenseAttribution.Split(direct,observed-shares.Sum(s=>s.Amount)));
        }
        foreach(var share in shares)
            TeamSupportCapture.RecordTeam(share.PlayerId,PlayerId(receiver),share.Source,TeamSupportEvent.ExtraHpLoss,share.Amount,
                share.EffectSource,share.PlayId,EnemyId(dealer),triggerPlayId:share.TriggerPlayId);
    }
}
