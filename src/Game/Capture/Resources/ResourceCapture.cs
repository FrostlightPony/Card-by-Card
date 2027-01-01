using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CombatStatistics.Core;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class ResourceCapture
{
    internal static readonly Harmony ModelObservers = new("frostlit.combatstatistics.models");
    internal static readonly HashSet<Type> WatchedTypes = new();
    private static readonly HashSet<MethodInfo> WatchedMethods = new();
    internal static readonly HashSet<Type> CardTypes = new();

    // Harmony requires the MethodInfo on the class that actually implements
    // the method; generated slots often inherit their shared implementation.
    internal static MethodInfo Declaration(MethodInfo method) =>
        method.ReflectedType==method.DeclaringType ? method :
        (MethodInfo)MethodBase.GetMethodFromHandle(method.MethodHandle,method.DeclaringType!.TypeHandle)!;

    internal static void WatchCard(CardModel card)
    {
        if (card.Enchantment is {} enchantment) WatchModel(enchantment);
        if (!CardTypes.Add(card.GetType())) return;
        WatchPlay(card.GetType());
        WatchModel(card);
    }

    // Cards and their enchantments receive the same CardPlay in separate callbacks.
    private static void WatchPlay(Type type)
    {
        var method = AccessTools.Method(type, "OnPlay", [typeof(PlayerChoiceContext),typeof(CardPlay)]);
        if (method!=null) method=Declaration(method);
        if (method != null && !method.IsAbstract && WatchedMethods.Add(method))
        {
            Observe(() => ModelObservers.Patch(method, prefix: new HarmonyMethod(typeof(ResourceCapture),nameof(CardBegin)),
                finalizer: new HarmonyMethod(typeof(ResourceCapture),nameof(CardReturn))));
            Observe(()=>CardCapture.WatchDamageOperations(method));
        }
    }

    private static void CardBegin(AbstractModel __instance,PlayerChoiceContext __0, CardPlay __1, out (CardPlay? Play, Scope? Frame) __state)
    {
        __state = (ExecutingPlay.Value, Frame);
        if (state == null || Current == null) return;
        ExecutingPlay.Value = __1;
        // Generation history only carries the creator player. Keep the actual OnPlay body
        // in the same async source stack as nested relic, power and enchantment hooks.
        Active.Value = new Scope(__instance, __0, Current, Frame);
    }
    private static void CardReturn((CardPlay? Play, Scope? Frame) __state)
    {
        ExecutingPlay.Value = __state.Play;
        Active.Value = __state.Frame;
    }

    [HarmonyPatch]
    private static class PlayNotifications
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Hook), nameof(Hook.BeforeCardPlayed));
            yield return AccessTools.Method(typeof(Hook), nameof(Hook.AfterCardPlayed));
        }
        private static void Prefix(ICombatState combatState, CardPlay cardPlay, out CardPlay? __state)
        {
            __state = ExecutingPlay.Value;
            if (state == null || !ReferenceEquals(state,combatState)) return;
            Reserve(cardPlay);
            ExecutingPlay.Value = cardPlay;
        }
        private static void Finalizer(CardPlay? __state) => ExecutingPlay.Value = __state;
    }

    // Some native hooks (e.g. BeforeCardPlayed for Danse Macabre) do not get a
    // PlayerChoiceContext. Capture the owner while its actual override executes,
    // including external models. Merely calling a hook never counts as an activation.
    internal static void WatchModel(AbstractModel model)
    {
        Type type = model.GetType();
        if (!WatchedTypes.Add(type)) return;
        if(model is EnchantmentModel)WatchPlay(type);
        foreach (var reflected in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var method=Declaration(reflected);
            RuleContributionCapture.WatchRule(method,model);
            var declaring = method.DeclaringType;
            if(declaring==type && !method.IsSpecialName && !method.IsAbstract &&
                (method.ReturnType==typeof(void) && method.GetParameters().Any(p=>p.ParameterType==typeof(decimal)) ||
                 method.GetBaseDefinition().DeclaringType==typeof(AbstractModel) && typeof(Task).IsAssignableFrom(method.ReturnType)))
                Observe(()=>CardCapture.WatchDamageOperations(method));
            // OnPlay has its own play identity. A drawn, exhausted or retained card can act before its first play.
            if (model is CardModel && (declaring==typeof(CardModel) ||
                !(method.Name.StartsWith("After",StringComparison.Ordinal) || method.Name.StartsWith("Before",StringComparison.Ordinal) ||
                  method.Name is "OnTurnEndInHand" or "OnChosen" or "OnQuestComplete"))) continue;
            bool deckOffer=model is RelicModel && method.Name is
                "TryModifyCardBeingAddedToDeck" or "TryModifyCardRewardOptions" or "TryModifyCardRewardOptionsLate" or "ModifyMerchantCardCreationResults";
            if ((!method.IsVirtual && !(model is CardModel && method.Name=="OnQuestComplete")) || method.ContainsGenericParameters || method.IsAbstract ||
                declaring == typeof(AbstractModel) || declaring == typeof(PowerModel) || declaring == typeof(RelicModel) ||
                declaring == typeof(OrbModel) || declaring == typeof(PotionModel) ||
                (!deckOffer && !typeof(Task).IsAssignableFrom(method.ReturnType)) || !WatchedMethods.Add(method)) continue;
            bool reaction=model is PowerModel && method.ReturnType==typeof(Task) &&
                method.Name is "BeforeCardPlayed" or "AfterCardPlayed" or "AfterCardPlayedLate" or "AfterPowerAmountChanged";
            Observe(() => ModelObservers.Patch(method,
                prefix: new HarmonyMethod(typeof(ModelScope), reaction?nameof(ModelScope.BeginReaction):nameof(ModelScope.Begin)),
                postfix: reaction?new HarmonyMethod(typeof(ModelScope),nameof(ModelScope.FinishReaction)):null,
                finalizer: new HarmonyMethod(typeof(ModelScope), nameof(ModelScope.End))));
        }
    }

    internal static readonly AsyncLocal<AbstractModel?> RoomEffectSource=new();

    private static class ModelScope
    {
        internal static void Begin(AbstractModel __instance, out (Scope? Combat,AbstractModel? Room) __state)
        {
            __state = (Frame,RoomEffectSource.Value);
            RoomEffectSource.Value=__instance;
            if(state==null || Current==null)return;
            var origins=__state.Combat is {} outer && ReferenceEquals(outer.Model,__instance)?outer.Origins:
                __instance is PowerModel power?ReadPowerOrigins(power):null;
            Active.Value=new Scope(__instance,null,Current,__state.Combat,origins);
        }
        internal static void BeginReaction(PowerModel __instance,MethodBase __originalMethod,object[] __args,
            out (Scope? Combat,AbstractModel? Room) __state)
        {
            Begin(__instance,out __state);
            if(Frame is not {} frame)return;
            // Only a callback explicitly handed this play proves the power
            // fired on it. Other callbacks may run inside the same play.
            if(__originalMethod.Name!="AfterPowerAmountChanged" && ExecutingPlay.Value is {} play &&
                PlayInstances.ContainsKey(play) && __args.Any(arg=>ReferenceEquals(arg,play)))
                Active.Value=frame=frame with {PlayHook=play};
            if(__instance.Owner?.Side!=CombatSide.Enemy)return;
            Observe(()=>
            {
                if(EnemyReactions.BeginEnemyReaction(__instance,__originalMethod.Name,__args) is {} reaction)
                    Active.Value=frame with {Reaction=reaction};
            });
        }

        internal static void FinishReaction(ref Task __result)
        {
            if(Frame?.Reaction is not {} reaction)return;
            if(__result.IsCompletedSuccessfully)Observe(reaction.Finish);
            else if(!__result.IsCompleted)__result=FinishAfter(__result,reaction);
        }

        private static async Task FinishAfter(Task task,EnemyReactions.EnemyReaction reaction)
        {
            await task;
            Observe(reaction.Finish);
        }

        internal static void End((Scope? Combat,AbstractModel? Room) __state)
        {
            Active.Value=__state.Combat;
            RoomEffectSource.Value=__state.Room;
        }
    }

    internal static void Resource(Player recipient, string metric, int amount,AbstractModel? explicitSource=null,string? mechanism=null,
        bool? fromSummon=null)
    {
        if (amount <= 0) return;
        var trigger = Trigger();
        var source = explicitSource ?? Frame?.Model ?? trigger;
        if(metric=="energy" && OrbCapture.CurrentOrbActivation(source) is {} activation)activation.Energy+=amount;
        var owner = Owner(source) ?? recipient;
        string id=source!=null?Register(owner,source):mechanism??MechanismCapture.Resource(recipient,metric)??"UNKNOWN";
        string triggerId = trigger == null ? "" : Register(trigger.Owner,trigger);
        string triggerOwner = trigger == null ? "" : PlayerId(trigger.Owner);
        string triggerPlay = PlayId(trigger);
        string recipientId = PlayerId(recipient);
        var timing = TurnResourceCapture.OpeningTurn.Value != null ? EffectTiming.TurnStart :
            Frame?.OriginPlayId != null ? EffectTiming.Deferred :
            ExecutingPlay.Value != null ? EffectTiming.OnPlay : EffectTiming.Unspecified;
        var effect=new CardEffect(metric,timing,fromSummon);
        if(source==null && CommandCapture.Provider(metric=="petHeal"?"heal":metric) is {} command)
            RecordBenefit(new(command,CommandSource.Id,"","","",""),effect,amount,recipientId);
        else if(source is PowerModel power && PowerOrigins(power) is {Count:>0} parts)
        {
            foreach(var share in BattleLedger.Allocate(parts,amount))
            {
                // The power itself just settled the resource change. An enemy
                // power can have no player to credit, even with its identity known.
                var origin=EffectOrigin.From(share,triggerOwner,triggerId,triggerPlay);
                if(origin.PlayerId.Length==0 || !SourceIdentity.Known(origin.Source))
                    origin=origin with {PlayerId=recipientId,Source=id,PlayId=""};
                RecordBenefit(origin,effect,share.Amount,recipientId,id);
            }
        }
        else
        {
            var play=SourcePlay(source);
            RecordBenefit(new(PlayerId(owner),id,play,triggerOwner,triggerId,triggerPlay,SourceInstance(source,play)),
                effect,amount,recipientId,source is PowerModel?id:"");
        }
        ModRuntime.Touch();
    }

    // Bone Shards and Sacrifice both kill a living Osty through this command.
    // Combat damage already removes HP before it requests death resolution.
    private sealed record OstySacrifice(BattleLedger Ledger,Creature Target,Player Giver,AbstractModel Source,
        CardModel? TriggerCard,int Before);
    private static readonly AsyncLocal<OstySacrifice?> SacrificingOsty=new();

    [HarmonyPatch(typeof(CreatureCmd),"KillWithoutCheckingWinCondition")]
    private static class BeginOstySacrifice
    {
        private static void Prefix(Creature __0,object[] __args,out OstySacrifice? __state)
        {
            __state=SacrificingOsty.Value;
            SacrificingOsty.Value=null;
            if(state==null || !ReferenceEquals(__0.CombatState,state) || __0.CurrentHp<=0 ||
                __0.PetOwner is not {} petOwner || !ReferenceEquals(petOwner.Osty,__0))return;
            var trigger=Trigger();
            // 0.111 passes force immediately after the creature. The card or relic
            // is still identifiable through its executing OnPlay or model hook.
            var nativeCard=__args.Length>1 ? __args[1] as CardModel : null;
            AbstractModel? source=(AbstractModel?)nativeCard??Frame?.Model??trigger;
            if(source!=null && Owner(source) is {} owner)
                SacrificingOsty.Value=new(Current!,__0,owner,source,trigger,__0.CurrentHp);
        }
        private static void Finalizer(OstySacrifice? __state)=>SacrificingOsty.Value=__state;
    }

    [HarmonyPatch(typeof(Creature),nameof(Creature.InvokeDiedEvent))]
    private static class OstySacrificed
    {
        private static void Prefix(Creature __instance)
        {
            if(SacrificingOsty.Value is not {} action || !ReferenceEquals(__instance,action.Target) ||
                !ReferenceEquals(action.Ledger,Current) || !__instance.IsDead)return;
            SacrificingOsty.Value=null;
            Observe(()=>
            {
                var trigger=action.TriggerCard;
                var play=PlayId(trigger);
                RecordEffect(PlayerId(action.Giver),Register(action.Giver,action.Source),
                    trigger==null?"":Register(trigger.Owner,trigger),"summonLost",action.Before,
                    trigger==null?"":PlayerId(trigger.Owner),ReferenceEquals(trigger,action.Source)?play:"",play);
                ModRuntime.Touch();
            });
        }
    }

    [HarmonyPatch(typeof(PlayerCombatState), nameof(PlayerCombatState.Stars), MethodType.Setter)]
    private static class StarsChanged
    {
        private static void Prefix(PlayerCombatState __instance,out int __state) => __state=__instance.Stars;
        private static void Postfix(PlayerCombatState __instance, Player ____player,int __state)
        {
            if (state!=null && __instance.Stars>__state && ReferenceEquals(____player.Creature.CombatState,state))
                Observe(()=>Resource(____player,"stars",__instance.Stars-__state));
        }
    }

    // Observe the gain after the game applies it. Natural turn refill goes
    // through separate methods, and the small Energy setter can be inlined.
    [HarmonyPatch(typeof(PlayerCombatState), nameof(PlayerCombatState.GainEnergy))]
    private static class EnergyGained
    {
        private static void Prefix(PlayerCombatState __instance, out int __state) => __state = __instance.Energy;
        private static void Postfix(PlayerCombatState __instance, Player ____player, int __state)
        {
            if (state != null && __instance.Energy > __state &&
                ReferenceEquals(____player.Creature.CombatState,state))
                Observe(() => Resource(____player, "energy", __instance.Energy - __state));
        }
    }

    [HarmonyPatch(typeof(RelicModel), nameof(RelicModel.Flash), [typeof(IEnumerable<Creature>)])]
    internal static class RelicFlashed
    {
        private static readonly Dictionary<RelicModel,int> Watched = new(ReferenceEqualityComparer.Instance);

        internal static void Watch(RelicModel relic)
        {
            if(Watched.TryAdd(relic,0))relic.Flashed+=Changed;
        }

        internal static void Detach()
        {
            foreach(var relic in Watched.Keys)relic.Flashed-=Changed;
            Watched.Clear();
        }

        private static void Changed(RelicModel relic,IEnumerable<Creature> targets)
        {
            if (!Watched.TryGetValue(relic,out int revision)) return;
            Watched[relic] = revision+1;
            Record(relic);
        }

        private static void Prefix(RelicModel __instance,out int __state) =>
            __state = Watched.GetValueOrDefault(__instance);

        // Keep direct calls on unregistered relics and modded implementations
        // that complete without raising the native notification.
        private static void Postfix(RelicModel __instance,int __state)
        {
            if (Watched.GetValueOrDefault(__instance)==__state) Record(__instance);
        }

        private static void Record(RelicModel relic)
        {
            if (state == null) return;
            Observe(() =>
            {
                var owner = relic.Owner;
                if (owner == null || !ReferenceEquals(owner.Creature.CombatState, state)) return;
                var card = Trigger();
                RecordEffect(PlayerId(owner), Register(owner,relic),
                    card == null ? "" : Register(card.Owner,card), "relicFlashes", 1);
                ModRuntime.Touch();
            });
        }
    }

    // DamageBlockInternal calls the same setter as block removal/turn cleanup.
    // Only a drop inside this specific engine command is an actual absorption.
    [ThreadStatic] private static (Creature? Target,int Before) absorbing;
    [HarmonyPatch(typeof(Creature), nameof(Creature.DamageBlockInternal))]
    private static class Absorption
    {
        private static void Prefix(Creature __instance, out (Creature?,int) __state)
        {
            __state = absorbing;
            absorbing = (__instance,__instance.Block);
        }
        private static void Finalizer((Creature?,int) __state) => absorbing = __state;
    }

    private static readonly Dictionary<Creature,BlockObserver> BlockObservers = new(ReferenceEqualityComparer.Instance);

    private sealed class BlockObserver(Creature creature, BattleLedger ledger)
    {
        public int Revision { get; private set; }

        public void Changed(int before, int after)
        {
            Revision++;
            ObserveBlockChange(creature,before,after,ledger);
        }
    }

    internal static void WatchBlock(Creature creature)
    {
        if (BlockObservers.ContainsKey(creature)) return;
        var observer = new BlockObserver(creature,Current!);
        BlockObservers.Add(creature,observer);
        creature.BlockChanged += observer.Changed;
    }

    internal static void ClearBlockObservers()
    {
        foreach (var (creature, observer) in BlockObservers) creature.BlockChanged -= observer.Changed;
        BlockObservers.Clear();
    }

    private static void ObserveBlockChange(Creature creature, int before, int after, BattleLedger? ledger)
    {
        if (state == null || ledger == null || !ReferenceEquals(ledger,Current) ||
            !ReferenceEquals(creature.CombatState,state) || !creature.CombatId.HasValue || after == before) return;
        Observe(() =>
        {
            if(creature.Side==CombatSide.Enemy)
            {
                if(after>before)EnemyReactions.RecordEnemyBenefit(creature,"enemyBlock",after-before);
                return;
            }
            string target = StatusTracking.ActorId(creature);
            ledger.SyncBlock(target,before);
            int delta = after - before;
            if (delta > 0)
            {
                if(PlayerOf(creature) is {} owner && ledger.RoundFor(PlayerId(owner)) is {} round)round.Block+=delta;
                BlockModifiers.GrantedBlock(creature,delta,after);
            }
            else if (ReferenceEquals(absorbing.Target,creature) && absorbing.Before==before)
            {
                absorbing = default;
                if(PlayerOf(creature) is {} protectedPlayer && ledger.RoundFor(PlayerId(protectedPlayer)) is {} totals)
                    totals.Absorbed-=delta;
                var used = ledger.RecordBlockAbsorb(target,-delta,PlayerOf(creature) is {} shielded?PlayerId(shielded):null);
                if (DamageCapture.Pass.Value?.Dealer?.Side == CombatSide.Enemy && PlayerOf(creature) is {} recipient)
                    foreach (var share in used)
                        TeamSupportCapture.RecordTeam(share.PlayerId,PlayerId(recipient),share.Source,"prevented",share.Amount,share.EffectSource,share.PlayId);
            }
            else ledger.SyncBlock(target,after);
            ModRuntime.Touch();
        });
    }

    [HarmonyPatch(typeof(Creature), nameof(Creature.Block), MethodType.Setter)]
    private static class BlockChanged
    {
        private static void Prefix(Creature __instance, out (BlockObserver? Observer,int Revision,int Before,BattleLedger? Ledger) __state)
        {
            __state = default;
            if (state == null || (__instance.Side == CombatSide.Enemy && Frame?.Reaction==null)) return;
            BlockObservers.TryGetValue(__instance,out var observer);
            __state = (observer,observer?.Revision??0,__instance.Block,Current);
        }

        private static void Postfix(Creature __instance, (BlockObserver? Observer,int Revision,int Before,BattleLedger? Ledger) __state)
        {
            // Each native notification carries its own before/after pair. Only
            // sample the setter if no notification arrived during this write.
            if (__state.Ledger == null || __instance.Block == __state.Before) return;
            if (__state.Observer is {} observer)
            {
                if (observer.Revision == __state.Revision) observer.Changed(__state.Before,__instance.Block);
            }
            else ObserveBlockChange(__instance,__state.Before,__instance.Block,__state.Ledger);
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterPreventingBlockClear))]
    private static class BlockRetained
    {
        private static void Postfix(ICombatState combatState, AbstractModel preventer, Creature creature, ref Task __result)
        {
            if (!ReferenceEquals(state, combatState) || creature.Side == CombatSide.Enemy || !creature.CombatId.HasValue) return;
            if (__result.IsCompletedSuccessfully) Credit(combatState, preventer, creature);
            else __result = CreditAfter(__result, combatState, preventer, creature);
        }

        // Sturdy Clamp removes the excess inside this awaited hook. Sample what survived
        // before play resumes, including when another mod changes or delays that removal.
        private static async Task CreditAfter(Task original, ICombatState combat, AbstractModel preventer, Creature creature)
        {
            await original;
            Credit(combat, preventer, creature);
        }

        private static void Credit(ICombatState combat, AbstractModel preventer, Creature creature)
        {
            if (!ReferenceEquals(state, combat)) return;
            Observe(() =>
            {
                var owner = Owner(preventer) ?? PlayerOf(creature);
                if (owner == null) return;
                Current!.RecordBlockRetention(StatusTracking.ActorId(creature), PlayerId(owner), Register(owner,preventer), creature.Block);
                ModRuntime.Touch();
            });
        }
    }

    [HarmonyPatch(typeof(CombatManager), nameof(CombatManager.Reset))]
    private static class CombatReset
    {
        private static void Prefix() { if (state != null) Observe(Abort); }
    }
}
