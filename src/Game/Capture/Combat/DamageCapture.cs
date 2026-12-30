using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.ValueProps;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class DamageCapture
{
    // Advance at command entry, even if a command deals zero or is observed by two hooks.
    internal sealed class Repetitions(IReadOnlyList<Contribution> providers)
    {
        private int index;
        internal IReadOnlyList<Contribution>? Next()=>index++==0?null:providers;
    }

    internal sealed class DamagePass
    {
        private static readonly Func<DamageResult,Creature>? OriginalTarget =
            typeof(DamageResult).GetProperty("OriginalTarget")?.GetMethod?.CreateDelegate<Func<DamageResult,Creature>>();
        internal readonly Dictionary<Creature, Calculation> Targets = new();
        internal readonly HashSet<DamageResult> Observed = new(ReferenceEqualityComparer.Instance);
        internal HashSet<DamageResult>? ObservedHarmfulCards;
        internal AbstractModel? Source;
        internal string? Mechanism;
        internal AbstractModel? SelfDamageSource;
        internal EnemyReactions.EnemyReaction? ReactionHit;
        internal Creature? MaxHpClampTarget;
        internal CardModel? Trigger;
        internal CardPlay? Play;
        internal bool FromPlayHook;
        internal IReadOnlyList<Contribution>? Origins;
        internal IReadOnlyList<Contribution>? ExtraTriggers;
        internal Creature? Dealer;
        internal decimal Raw;
        internal OrbCapture.OrbValueSample? OrbValue;
        internal CardCapture.AttackInput? CardInput;
        internal Creature? RedirectFrom, RedirectTo;

        internal static Creature OriginalEnemy(DamageResult result)=>OriginalTarget?.Invoke(result)??result.Receiver;

        internal Calculation? CalculationFor(DamageResult result)
        {
            var target=OriginalTarget?.Invoke(result) ??
                (ReferenceEquals(result.Receiver,RedirectTo) ? RedirectFrom : null) ?? result.Receiver;
            return Targets.GetValueOrDefault(target);
        }
    }

    internal sealed class Calculation
    {
        internal Creature? Target;
        internal decimal Raw, Modified, Available, HpBefore;
        internal int? SettledHpLoss;
        internal EnemyReactions.EnemyReaction? DirectReaction;
        internal bool HpLossChanged;
        internal decimal? HpLossLimit;
        internal decimal AvailableFor(DamageResult result) =>
            HpLossLimit is {} limit && result.UnblockedDamage==limit && ReferenceEquals(result.Receiver,Target)
                ? Math.Min(Available,result.BlockedDamage+limit) : Available;
        internal readonly List<RuleContributionCapture.Adjustment> HpLossSteps=new();
        internal Creature? Guard;
        internal decimal? Cap;
        internal DamageModifier? EnemyStrengthBasis;
        internal List<DamageModifier>? HarmfulModifiers;
        internal List<DamageModifier> Modifiers = new();
        internal List<DamageModifier> DefensiveCaps = new();
        internal List<string> Steps = new();
        internal List<FormulaStep> StructuredSteps = new();
        internal bool Complete = true;
        internal List<(AbstractModel model, decimal previous, decimal next)> Components = new();
        internal string Formula => string.Join(" ", Steps);
    }

    internal static readonly AsyncLocal<DamagePass?> Pass = new();
    [ThreadStatic] private static Calculation? calculating;

    [HarmonyPatch]
    private static class DamageCommand
    {
        private static MethodBase TargetMethod()
        {
            // Both engines funnel all overloads through a single async command. v0.113
            // wraps each target with hit/miss data and passes the modifier flags there.
            Type? item=typeof(Creature).Assembly.GetType("MegaCrit.Sts2.Core.Entities.Creatures.DamageTargetData");
            var signature=new List<Type> {typeof(PlayerChoiceContext),typeof(IEnumerable<>).MakeGenericType(item??typeof(Creature)),
                typeof(decimal),typeof(ValueProp),typeof(Creature),typeof(CardModel),typeof(CardPlay)};
            if(item!=null)signature.Add(typeof(ModifyDamageHookType));
            return AccessTools.DeclaredMethod(typeof(CreatureCmd),nameof(CreatureCmd.Damage),signature.ToArray());
        }
        private static void Prefix(PlayerChoiceContext choiceContext, decimal amount, Creature? dealer, CardModel? cardSource,
            CardPlay? cardPlay, out DamagePass? __state)
        {
            __state = Pass.Value;
            if (state == null) return;
            var source = ImmediateSource(choiceContext,cardSource)??cardPlay?.Card;
            var trigger = cardPlay?.Card ?? Trigger();
            Pass.Value = new DamagePass { Source = source, ReactionHit=EnemyReactions.ReactionFrom(source),
                SelfDamageSource = Frame?.Model is EnchantmentModel { HasCard:true } enchant && ReferenceEquals(enchant.Card,cardSource) ? enchant : source,
                MaxHpClampTarget = SelfHpLossCapture.MaxHpChange.Value is {} change && ReferenceEquals(change.Parent,__state) ? change.Target : null,
                Trigger = trigger, Play = cardPlay ?? ExecutingPlay.Value, Dealer = dealer, Raw = amount,
                Mechanism = source==null && trigger==null && CommandCapture.Execution==null && dealer?.Player!=null &&
                    ReferenceEquals(dealer.CombatState,state)?MechanismCapture.DirectMod(typeof(CreatureCmd),nameof(CreatureCmd.Damage)):null,
                FromPlayHook=Frame is {PlayHook:{} hook} frame && ReferenceEquals(frame.Model,source) &&
                    ReferenceEquals(hook,cardPlay??ExecutingPlay.Value),
                Origins=source is PowerModel power?PowerOrigins(power):null,
                ExtraTriggers=Frame is {Repeats:{} repeats} batch && ReferenceEquals(batch.Model,source)
                    ?repeats.Next():null,
                OrbValue=OrbCapture.OrbValueFor(source,amount),
                CardInput=CardCapture.InputFor(source,cardPlay,amount) };
        }
        // The game's async method has already captured the child execution context.
        private static void Finalizer(DamagePass? __state) => Pass.Value = __state;
    }

    // v0.111 records only the actual receiver in damage history. The native redirect
    // hook settles once per target before its results are written, including split hits.
    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyUnblockedDamageTarget))]
    private static class DamageRedirect
    {
        private static bool Prepare()=>typeof(DamageResult).GetProperty("OriginalTarget")==null;
        private static void Postfix(ICombatState __0,Creature __1,Creature __result)
        {
            if(ReferenceEquals(__0,state) && Pass.Value is {} pass)
                (pass.RedirectFrom,pass.RedirectTo)=(__1,__result);
        }
    }

    internal static void HpLossStep(AbstractModel __instance,Creature __0,decimal __1,decimal __result)
    {
        if((int)__1!=(int)__result && (__0.Side==CombatSide.Enemy || __0.Player!=null) &&
            Pass.Value?.Targets.GetValueOrDefault(__0) is {} calc && !PreviewingLoss)
            calc.HpLossSteps.Add(new(__instance,(int)__1,(int)__result));
    }

    [ThreadStatic] private static bool PreviewingLoss;

    // Earlier versions have no pre-block redirect. The guard must match both the target
    // returned by the native hook and the creature that actually paid HP.
    [HarmonyPatch]
    private static class GuardTarget
    {
        private static bool Prepare()=>AccessTools.Method(typeof(Hook),"ModifyPreBlockDamageTarget")!=null;
        private static MethodBase TargetMethod()=>AccessTools.Method(typeof(Hook),"ModifyPreBlockDamageTarget");
        private static void Postfix(Creature __1,Creature? __result)
        {
            if(Pass.Value?.Targets.GetValueOrDefault(__1) is {} calc)
                calc.Guard=__result?.PetOwner is {} owner && ReferenceEquals(owner.Creature,__1)?__result:null;
        }
    }

    // Count the native counter crossing its limit, including an exact hit, once per reset.
    [HarmonyPatch(typeof(BeatingRemnant),"set_DamageReceivedThisTurn")]
    private static class LossLimit
    {
        private static void Prefix(BeatingRemnant __instance,decimal __0,decimal ____damageReceivedThisTurn)
        {
            if(state==null || __0<=____damageReceivedThisTurn)return;
            Observe(()=>
            {
                decimal limit=__instance.DynamicVars["MaxHpLoss"].BaseValue;
                if(____damageReceivedThisTurn<limit && __0>=limit && ReferenceEquals(__instance.Owner.Creature.CombatState,state))
                    RuleContributionCapture.RuleAmount(__instance,"hpLossLimitTurn",1,null,__instance.Owner);
            });
        }
    }

    // Older builds have no timing argument. Keep the common hook bound by phase name.
    [HarmonyPatch(typeof(Hook),nameof(Hook.ModifyHpLost))]
    private static class LossPreview
    {
        private static bool Prepare()=>AccessTools.Method(typeof(Hook),nameof(Hook.ModifyHpLost))
            .GetParameters().Any(p=>p.Name=="timing");
        [HarmonyPriority(Priority.First)]
        private static void Prefix(object timing,out bool __state)
        {
            __state=PreviewingLoss;
            PreviewingLoss=Convert.ToInt32(timing)!=0;
        }
        private static void Finalizer(bool __state)=>PreviewingLoss=__state;
    }

    [HarmonyPatch(typeof(Hook),nameof(Hook.ModifyHpLost))]
    private static class HpLossModified
    {
        // The enum bits differ between game versions. Resolve the native phase at runtime.
        private static readonly HpLossHookPhase AfterOsty=Enum.Parse<HpLossHookPhase>("AfterOsty");
        private static void Prefix(Creature __2,HpLossHookPhase phases)
        {
            // The engine may calculate a hit again after BeforeDamageReceived.
            // Only the final chain for this target can explain the applied result.
            if(!PreviewingLoss && (phases&AfterOsty)!=0 && Pass.Value?.Targets.GetValueOrDefault(__2) is {} calc)
                calc.HpLossSteps.Clear();
        }
        private static void Postfix(Creature __2,decimal __3,decimal __result,IEnumerable<AbstractModel>? modifiers)
        {
            if(!PreviewingLoss && __result!=__3 && Pass.Value?.Targets.GetValueOrDefault(__2) is {} calc)
            {
                // Newer engines apply Hard to Kill to HP loss after block. Use
                // only a sole native clamp. The game can evaluate it twice.
                calc.HpLossLimit=(!calc.HpLossChanged || calc.HpLossLimit==__result) &&
                    __2.Side==CombatSide.Enemy && __result<__3 &&
                    modifiers?.FirstOrDefault() is HardToKillPower power && ReferenceEquals(power.Owner,__2) &&
                    __result==power.Amount && !modifiers.Skip(1).Any() ? __result : null;
                calc.HpLossChanged=true;
            }
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
    private static class CalculationScope
    {
        private static void Prefix(ICombatState? combatState, Creature? target, Creature? dealer, decimal damage,
            CardPreviewMode previewMode, out Calculation? __state)
        {
            __state = calculating;
            calculating = null;
            var pass = Pass.Value;
            if (!ReferenceEquals(state, combatState) || pass == null || target == null || previewMode != CardPreviewMode.None ||
                !ReferenceEquals(dealer,pass.Dealer) || pass.Raw != damage || pass.Targets.ContainsKey(target)) return;
            var calc = new Calculation { Target = target, Raw = pass.OrbValue?.Raw ?? damage, HpBefore=target.CurrentHp,
                Available = (decimal)target.CurrentHp + target.Block };
            calculating = calc;
            calc.Steps.Add(calc.Raw.ToString("0.##"));
            if (pass.OrbValue is {} orbValue)
                foreach (var modifier in orbValue.Factors)
                {
                    calc.Modifiers.Add(modifier);
                    calc.StructuredSteps.Add(new FormulaStep { Source = modifier.Source, Operation = "+", Value = modifier.Additive });
                    calc.Steps.Add("+ " + modifier.Additive.ToString("0.##") + " [" + GameLabels.Name(modifier.Source) + "]");
                }
            pass.Targets[target] = calc;
        }

        private static void Postfix(decimal __result)
        {
            if (calculating != null)
            {
                calculating.Modified = __result;
                calculating.Steps.Add("= " + __result.ToString("0.##"));
            }
        }
        private static void Finalizer(Calculation? __state) => calculating = __state;

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Callvirt && instruction.operand is MethodInfo method &&
                    method.DeclaringType == typeof(EnchantmentModel))
                {
                    var wrapper = method.Name switch
                    {
                        nameof(EnchantmentModel.EnchantDamageAdditive) => nameof(EnchantAdd),
                        nameof(EnchantmentModel.EnchantDamageMultiplicative) => nameof(EnchantMultiply),
                        _ => null
                    };
                    if (wrapper != null)
                    {
                        instruction.opcode = OpCodes.Call;
                        instruction.operand = AccessTools.Method(typeof(CalculationScope),wrapper);
                    }
                }
                yield return instruction;
            }
        }
        private static decimal EnchantAdd(EnchantmentModel model, decimal originalDamage, ValueProp props)
        {
            var result = model.EnchantDamageAdditive(originalDamage,props);
            if (calculating != null && result != 0) Observe(() => Factor(model,result,false));
            return result;
        }
        private static decimal EnchantMultiply(EnchantmentModel model, decimal originalDamage, ValueProp props)
        {
            var result = model.EnchantDamageMultiplicative(originalDamage,props);
            if (calculating != null && result != 1) Observe(() => Factor(model,result,true));
            return result;
        }
    }

    // Observe each actual virtual return from the game's modifier loop. The original
    // virtual call (including overrides installed by other mods) executes exactly once.
    [HarmonyPatch(typeof(Hook), "ModifyDamageInternal")]
    private static class ModifierLoop
    {
        private delegate decimal MultiplyDamage(AbstractModel model,Creature? target,decimal amount,ValueProp props,
            Creature? dealer,CardModel? card,CardPlay? play);
        private static readonly MultiplyDamage? NativeLateMultiplier=typeof(AbstractModel)
            .GetMethod("ModifyDamageMultiplicativeLate")?.CreateDelegate<MultiplyDamage>();
        private static void Prefix(Creature? __3, ValueProp __5, ModifyDamageHookType __8)
        {
            if (calculating?.Target?.Side == CombatSide.Player && __3?.Side == CombatSide.Enemy &&
                __5.IsPoweredAttack() && __8.HasFlag(ModifyDamageHookType.Additive))
                Observe(() =>
                {
                    AddEnemyStrengthLosses(calculating,__3);
                    // The native power may disappear at zero after offsetting grants and losses.
                    if((__3.GetPower<StrengthPower>()?.Amount??0)==0)AddEnemyStrengthGains(calculating,__3);
                });
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Callvirt && instruction.operand is MethodInfo method &&
                    method.DeclaringType == typeof(AbstractModel))
                {
                    var wrapper = method.Name switch
                    {
                        "ModifyDamageAdditive" => nameof(Additive), "ModifyDamageMultiplicative" => nameof(Multiply),
                        "ModifyDamageMultiplicativeLate" => nameof(MultiplyLate), "ModifyDamageCap" => nameof(Limit),
                        _ => null
                    };
                    if (wrapper != null)
                    {
                        instruction.opcode = OpCodes.Call;
                        instruction.operand = AccessTools.Method(typeof(ModifierLoop), wrapper);
                    }
                }
                yield return instruction;
            }
        }

        private static decimal Additive(AbstractModel model, Creature? target, decimal amount, ValueProp props,
            Creature? dealer, CardModel? card, CardPlay? play)
        {
            decimal result = model.ModifyDamageAdditive(target, amount, props, dealer, card, play);
            if (calculating != null && result != 0) Observe(() => Factor(model, result, false));
            return result;
        }
        private static decimal Multiply(AbstractModel model, Creature? target, decimal amount, ValueProp props,
            Creature? dealer, CardModel? card, CardPlay? play)
        {
            calculating?.Components.Clear();
            decimal result = model.ModifyDamageMultiplicative(target, amount, props, dealer, card, play);
            if (calculating != null && result != 1) Observe(() => Factor(model, result, true));
            return result;
        }
        private static decimal MultiplyLate(AbstractModel model, Creature? target, decimal amount, ValueProp props,
            Creature? dealer, CardModel? card, CardPlay? play)
        {
            calculating?.Components.Clear();
            // The old modifier loop has no late pass, so its transpiler never emits this wrapper.
            decimal result = NativeLateMultiplier!(model, target, amount, props, dealer, card, play);
            if (calculating != null && result != 1) Observe(() => Factor(model, result, true));
            return result;
        }
        private static decimal Limit(AbstractModel model, Creature? target, ValueProp props, Creature? dealer, CardModel? card, CardPlay? play)
        {
            decimal cap = model.ModifyDamageCap(target, props, dealer, card, play);
            if (calculating != null && cap < decimal.MaxValue)
                Observe(() =>
                {
                    if (calculating.Target?.Side == CombatSide.Player)
                    {
                        var factor = DescribeModifier(model);
                        factor.Ceiling = cap;
                        calculating.DefensiveCaps.Add(factor);
                    }
                    if (cap >= (calculating.Cap ?? decimal.MaxValue)) return;
                    calculating.Cap = cap;
                    calculating.StructuredSteps.Add(new FormulaStep { Source = SourceId(model), Operation = "min", Value = cap });
                    calculating.Steps.Add("min " + cap + " [" + GameLabels.Name(SourceId(model)) + "]");
                });
            return cap;
        }
    }

    [HarmonyPatch]
    private static class NestedVulnerability
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var type in new[] { typeof(CrueltyPower), typeof(PaperPhrog), typeof(DebilitatePower) })
                yield return AccessTools.Method(type, "ModifyVulnerableMultiplier");
            foreach (var type in new[] { typeof(PaperKrane), typeof(DebilitatePower) })
                yield return AccessTools.Method(type, "ModifyWeakMultiplier");
        }
        private static void Postfix(AbstractModel __instance, decimal amount, decimal __result)
        {
            if (calculating != null && amount != __result) calculating.Components.Add((__instance, amount, __result));
        }
    }

    private static void Factor(AbstractModel model, decimal value, bool product)
    {
        var calc = calculating!;
        if (product && model is VulnerablePower vulnerable)
        {
            decimal observedChanges = calc.Components.Sum(c => c.next - c.previous);
            if (vulnerable.DynamicVars["DamageIncrease"].BaseValue + observedChanges != value)
                calc.Complete = false;
        }
        if (product && model is WeakPower appliedWeak && appliedWeak.DynamicVars["DamageDecrease"].BaseValue +
            calc.Components.Sum(c => c.next - c.previous) != value) calc.Complete = false;
        if (product && model is VulnerablePower or WeakPower && calc.Components.Count > 0)
        {
            // The inner hooks change the same factor in percentage points.
            decimal change = calc.Components.Sum(c => c.next - c.previous);
            string group = SourceId(model) + "-" + calc.Modifiers.Count;
            int vulnerability = calc.Modifiers.Count;
            AddFactor(calc, model, value - change, true, group);
            foreach (var component in calc.Components)
            {
                AddFactor(calc, component.model, 1 + component.next - component.previous, true, group);
                calc.Modifiers[^1].RequiresIndex = vulnerability;
                // Debilitate doubles the deviation already present when its native hook
                // runs. Removing an earlier Paper Phrog, Paper Krane or Cruelty therefore
                // also changes the amount Debilitate can amplify on that particular hit.
                if(component.model is DebilitatePower)
                {
                    if(component.next!=1+2*(component.previous-1))calc.Complete=false;
                    calc.Modifiers[^1].MultiplierDeltaScale=2;
                }
            }
        }
        else if (product && model is TrackingPower && calc.Target?.GetPower<WeakPower>() is { } weak)
        {
            int condition = calc.Modifiers.Count;
            AddFactor(calc, weak, 1, true, "");
            AddFactor(calc, model, value, true, "");
            calc.Modifiers[^1].RequiresIndex = condition;
        }
        else AddFactor(calc, model, value, product, "");
        calc.StructuredSteps.Add(new FormulaStep { Source = SourceId(model), Operation = product ? "×" : "+", Value = value });
        calc.Steps.Add((product ? "×" : "+") + value.ToString("0.##") + " [" + GameLabels.Name(SourceId(model)) + "]");
    }

    private static void AddFactor(Calculation calc, AbstractModel model, decimal value, bool product, string group)
    {
        if (model is StrengthPower strength && !product && calc.Target?.Side==CombatSide.Player &&
            strength.Owner?.Side==CombatSide.Enemy && ReferenceEquals(strength.Owner,Pass.Value?.Dealer))
        {
            if(value==strength.Amount) AddEnemyStrengthGains(calc,strength.Owner);
            if(calc.EnemyStrengthBasis!=null)
            {
                calc.EnemyStrengthBasis.Additive+=value;
                return;
            }
        }
        var mod = DescribeModifier(model);
        mod.Additive = product ? 0 : value;
        mod.Multiplier = product ? value : 1;
        mod.MultiplierGroup = group;
        calc.Modifiers.Add(mod);
        // A custom enemy multiplier can be removed as a whole only if every
        // current stack came from a known play. Never scale an opaque formula.
        if(product && value>1 && model is PowerModel power && power.Owner.Side==CombatSide.Enemy &&
            ReferenceEquals(power.Owner,Pass.Value?.Dealer) && calc.Target?.Player!=null &&
            EnemyReactions.OwnersOf(power) is {Count:>0} parts &&
            parts.All(p=>p.PlayerId.Length>0))
        {
            mod.Owners=parts;
            (calc.HarmfulModifiers??=new()).Add(mod);
        }
        // Vulnerable is active as long as any source still supplies it.
        else if (product && value > 1 && model is VulnerablePower && calc.Target?.Player != null &&
            Pass.Value?.Dealer?.Side == CombatSide.Enemy && mod.Owners is {Count:>0} owners &&
            owners.All(owner => owner.Source.Length > 0 && state!.Players.Any(player => PlayerId(player) == owner.PlayerId)))
            (calc.HarmfulModifiers ??= new()).Add(mod);
    }

    internal const string StrengthLossPrefix = "strengthLoss:";
    internal const string StrengthGrants = "enemyStrengthGrants";

    private static void AddEnemyStrengthGains(Calculation calc,Creature dealer)
    {
        decimal added=0;
        void Add(string effect,decimal amount,IReadOnlyList<Contribution> owners)
        {
            var gain=new DamageModifier {Source=effect,Additive=amount,Owners=owners,FixedForDefense=true};
            calc.Modifiers.Add(gain);
            (calc.HarmfulModifiers??=new()).Add(gain);
            added+=amount;
        }
        string id=EnemyId(dealer);
        foreach(var origin in Current!.SourceParts(id,StrengthGrants))
            Add("POWER.STRENGTH_POWER",origin.Amount,[origin]);
        // One modifier per ability, split its payout by the actual grants.
        foreach(var grants in EnemyReactions.ReactionGrants(id))
        {
            string effect=grants.Effect[EnemyReactions.ReactionGrantPrefix.Length..];
            Add(effect=="enrage"?"POWER.ENRAGE_POWER":effect,grants.Parts.Sum(s=>s.Amount),grants.Parts.ToArray());
        }
        // Cancel the extra factors when replaying the real hit or existing mitigation.
        // Only the harm calculation can toggle the attributable gains.
        if(added>0)calc.Modifiers.Add(new DamageModifier {Additive=-added,FixedForDefense=true});
    }
    internal static IEnumerable<EffectBalance> StrengthLosses(Creature enemy)
    {
        string target = EnemyId(enemy);
        return Current!.Report.Balances.Where(b => b.Target == target && b.Parts.Count > 0 &&
            b.Effect.StartsWith(StrengthLossPrefix, StringComparison.Ordinal));
    }

    private static void AddEnemyStrengthLosses(Calculation calc, Creature dealer)
    {
        // Split the native net Strength into its unweakened value and the actual
        // player-inflicted losses. All factors together still replay the original hit.
        foreach (var loss in StrengthLosses(dealer))
        {
            if (calc.EnemyStrengthBasis == null)
            {
                calc.EnemyStrengthBasis = new DamageModifier { Source = SourceId(ModelDb.Power<StrengthPower>()) };
                calc.Modifiers.Add(calc.EnemyStrengthBasis);
            }
            decimal amount = loss.Parts.Sum(p => p.Amount);
            calc.EnemyStrengthBasis.Additive += amount;
            calc.Modifiers.Add(new DamageModifier { Source = loss.Effect[StrengthLossPrefix.Length..],
                Additive = -amount, Owners = loss.Parts.ToArray() });
        }
    }

    internal static DamageModifier DescribeModifier(AbstractModel model)
    {
        var owner = Owner(model);
        var mod = new DamageModifier { PlayerId = owner != null ? PlayerId(owner) : "", Source = SourceId(model) };
        if (model is PowerModel power && power.Owner.CombatId.HasValue)
        {
            mod.Owners = PowerOrigins(power);
        }
        return mod;
    }
}
