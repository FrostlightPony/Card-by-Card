using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using HarmonyLib;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;

namespace CombatStatistics.Game;

public static partial class GameCapture
{
    // The game awaits hooks, sometimes in parallel. A global "last played card" would
    // assign damage to the wrong player when another player's continuation resumes.
    internal sealed record Scope(AbstractModel Model, PlayerChoiceContext? Context, BattleLedger Ledger, Scope? Parent,
        IReadOnlyList<Contribution>? Origins=null,string? OriginPlayId=null,EnemyReactions.EnemyReaction? Reaction=null,
        CardPlay? PlayHook=null,DamageCapture.Repetitions? Repeats=null);
    internal static readonly AsyncLocal<Scope?> Active = new();
    private static int nextPlay;
    internal static readonly Dictionary<CardModel, string> CardInstances = new(ReferenceEqualityComparer.Instance);
    internal static readonly Dictionary<CardModel, string> LatestPlay = new(ReferenceEqualityComparer.Instance);
    internal static readonly Dictionary<CardPlay, string> PlayInstances = new(ReferenceEqualityComparer.Instance);
    internal static readonly AsyncLocal<CardPlay?> ExecutingPlay = new();
    internal static string Instance(CardModel card)
    {
        if (!CardInstances.TryGetValue(card, out var id))
            CardInstances[card] = id = "c" + (CardInstances.Count + 1).ToString(CultureInfo.InvariantCulture);
        return id;
    }
    internal static string PlayId(CardModel? card, CardPlay? instance = null)
    {
        if(card==null)return "";
        // An explicit delayed callback may run while the same physical card is
        // already being played again. Never borrow an unrelated previous play.
        for(var frame=Frame;frame!=null;frame=frame.Parent)
            if(ReferenceEquals(frame.Model,card) && frame.OriginPlayId!=null)return frame.OriginPlayId;
        instance??=ExecutingPlay.Value;
        return instance!=null && ReferenceEquals(instance.Card,card) && PlayInstances.TryGetValue(instance,out var id)?id:"";
    }
    internal static string Reserve(CardPlay play)
    {
        if (!PlayInstances.TryGetValue(play, out var id))
        {
            PlayInstances[play] = id = (++nextPlay).ToString(CultureInfo.InvariantCulture);
            // BeforeCardPlayed precedes history. Keep OnPlay source tracking
            // independent of the entry that confirms a play for the report.
            if (play.Card is {} card && !ResourceCapture.CardTypes.Contains(card.GetType()))
                WatchFirstPlay(card);
        }
        return id;
    }

    private static void WatchFirstPlay(CardModel card) => Observe(()=>ResourceCapture.WatchCard(card));

    private static void InstallCombatObservers() => new Harmony("frostlit.combatstatistics.observers")
        .PatchAll(typeof(GameCapture).Assembly);

    private static void ClearCombatObservers()
    {
        if(watchedHistory!=null)watchedHistory.Changed-=OnHistoryChanged;
        watchedHistory=null;
        seenHistory.Clear();
        if(awaitingHistoryPostfix.Count>0)
        {
            int starts=awaitingHistoryPostfix.Count(e=>e is CardPlayStartedEntry);
            int hits=awaitingHistoryPostfix.Count(e=>e is DamageReceivedEntry);
            int finishes=awaitingHistoryPostfix.Count-starts-hits;
            awaitingHistoryPostfix.Clear();
            Godot.GD.Print($"[CombatStatistics] History notifications seen via Changed without matching Add postfix: starts={starts}, finishes={finishes}, hits={hits}.");
        }
        Active.Value = null;
        nextPlay = 0;
        StatusTracking.ClearBattle();
        LatestPlay.Clear();
        PotionCapture.ClearBattle();
        CardInstances.Clear();
        DeckCapture.DetachGenerated();
        PlayInstances.Clear();
        EnemyReactions.ClearBattle();
        ExecutingPlay.Value = null;
        CardCapture.ClearExhaustScope();
        OrbCapture.ClearOrbObservers();
    }

    internal static Scope? Frame => Active.Value is { } frame && ReferenceEquals(frame.Ledger, Current) && state != null
        ? frame : null;

    internal static CardModel? Trigger()
    {
        if (ExecutingPlay.Value is { } active && PlayInstances.ContainsKey(active)) return active.Card;
        for (var frame = Frame; frame != null; frame = frame.Parent)
            if (frame.Model is CardModel card) return card;
        return null;
    }

    internal static Player? PlayerOf(Creature? creature) => creature?.Player ?? creature?.PetOwner;
    internal static AbstractModel? ImmediateSource(PlayerChoiceContext context, CardModel? cardSource)
    {
        if(Frame is {OriginPlayId:not null} explicitOrigin)return explicitOrigin.Model;
        if (cardSource != null) return cardSource;
        // A relic or power may reuse a choice context whose last model is its caller.
        // A currently executing concrete hook identifies the more immediate source.
        if (Frame is { Context: null } hook) return hook.Model;
        return context.LastInvolvedModel ?? Frame?.Model;
    }
    internal static Player? Owner(AbstractModel? model) => model switch
    {
        CardModel card => card.Owner, RelicModel relic => relic.Owner, OrbModel orb => orb.Owner,
        PotionModel potion => potion.Owner, PowerModel power => PlayerOf(power.Owner),
        EnchantmentModel enchantment when enchantment.HasCard => enchantment.Card.Owner,
        _ => null
    };

    private static string Kind(AbstractModel model) => model switch
    {
        CardModel => "card", PowerModel => "power", RelicModel => "relic", OrbModel => "orb",
        PotionModel => "potion", EnchantmentModel => "enchantment", _ => "other"
    };

    internal static string SourceId(AbstractModel model) => model.Id.ToString();
    internal static string Register(Player? player, AbstractModel? model)
    {
        if (model == null) return "";
        string id = SourceId(model);
        string name = model switch
        {
            CardModel card => card.Title, PowerModel power => power.Title.GetFormattedText(),
            RelicModel relic => relic.Title.GetFormattedText(), OrbModel orb => orb.Title.GetFormattedText(), _ => GameLabels.Name(id)
        };
        Current!.SetSource(player==null?"":PlayerId(player), id, name, Kind(model),
            MegaCrit.Sts2.Core.Localization.LocManager.Instance?.Language ?? "",
            model.GetType().Assembly!=typeof(AbstractModel).Assembly);
        return id;
    }

    [HarmonyPatch(typeof(PlayerChoiceContext), nameof(PlayerChoiceContext.PushModel))]
    private static class Push
    {
        private static void Postfix(PlayerChoiceContext __instance, AbstractModel model)
        {
            if (state != null && Current != null)
                Active.Value = new Scope(model, __instance, Current, Frame,model is PowerModel power?ReadPowerOrigins(power):null);
        }
    }

    [HarmonyPatch(typeof(PlayerChoiceContext), nameof(PlayerChoiceContext.PopModel))]
    private static class Pop
    {
        private static void Postfix(PlayerChoiceContext __instance, AbstractModel model)
        {
            for (var frame = Frame; frame != null; frame = frame.Parent)
                if (ReferenceEquals(frame.Context, __instance) && ReferenceEquals(frame.Model, model))
                {
                    Active.Value = frame.Parent;
                    return;
                }
        }
    }

    // The native notification fires synchronously after insertion, before Add's
    // postfix. Compare by reference at detach so nested callbacks have finished.
    private static CombatHistory? watchedHistory;
    private static readonly HashSet<CombatHistoryEntry> seenHistory=new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<CombatHistoryEntry> awaitingHistoryPostfix=new(ReferenceEqualityComparer.Instance);

    private static void OnHistoryChanged() => Observe(() =>
    {
        if(state==null || Current==null || !ReferenceEquals(state,CombatManager.Instance.DebugOnlyGetState()))return;
        if(watchedHistory?.Entries.LastOrDefault() is {} entry)ReadEntry(entry,fromChanged:true);
    });

    [HarmonyPatch(typeof(CombatHistory), "Add")]
    private static class HistoryAdded
    {
        private static void Postfix(ICombatState combatState, CombatHistoryEntry entry)
        {
            if (ReferenceEquals(state, combatState) && Current != null)
                Observe(() =>
                {
                    awaitingHistoryPostfix.Remove(entry);
                    ReadEntry(entry);
                });
        }
    }

    internal static readonly HashSet<CardModel> RetrievedCards=new(ReferenceEqualityComparer.Instance);
    private static readonly System.Reflection.PropertyInfo? historyRound=AccessTools.Property(typeof(CombatHistoryEntry),"RoundNumber");

    private static void ReadEntry(CombatHistoryEntry entry,bool recovering=false,bool fromChanged=false)
    {
        // The event, postfix and late attachment can all see the same object.
        // Distinct hits of a multi-hit card can have identical values.
        if(!seenHistory.Add(entry))return;
        if(fromChanged && entry is CardPlayStartedEntry or CardPlayFinishedEntry or DamageReceivedEntry)
            awaitingHistoryPostfix.Add(entry);
        switch (entry)
        {
            case PotionUsedEntry used when used.Potion.Owner is {} potionOwner:
                Register(potionOwner,used.Potion);
                int number=!recovering && Current!.CurrentRound is {} currentRound?currentRound:
                    historyRound?.GetValue(used) is int round?round:0;
                Current!.Report.PotionUses.Add(PotionCapture.PotionUse(used.Potion,used.Target,number));
                break;
            case CardPlayStartedEntry start:
                CardPlay play = start.CardPlay;
                var played = Current!.RecordPlay(PlayerId(play.Player), Register(play.Player, play.Card), Reserve(play));
                if(!recovering)played.Round??=Current.CurrentRound??state?.RoundNumber;
                LatestPlay[play.Card] = played.Id;
                played.InstanceId = Instance(play.Card);
                if(!recovering && RetrievedCards.Remove(play.Card))played.Retrieved=true;
                played.UpgradeLevel = play.Card.CurrentUpgradeLevel;
                var deckCard = DeckCapture.IsGenerated(play.Card) ? null : play.Card.DeckVersion;
                played.DeckInstanceId = deckCard == null ? "" : Instance(deckCard);
                played.Card = DeckCapture.SnapshotCard(deckCard ?? play.Card);
                if(!recovering && play.IsFirstInSeries)
                    CardCapture.RecordRetainedPlay(played);
                if(!recovering)
                {
                    Observe(()=>RuleContributionCapture.AttachPayment(play,played));
                    Observe(()=>CardCapture.RecordAutoPlay(play,played));
                }
                foreach(var tag in play.Card.Tags)
                {
                    string? melody=tag.ToString() switch {"Cho"=>"melodyCho","Wah"=>"melodyWah","Ki"=>"melodyKi",_=>null};
                    if(melody!=null)RecordEffect(played.PlayerId,played.CardId,"",melody,1,play:played.Id);
                }
                if(!recovering && deckCard!=null && played.Card.ExternalModel)
                    DeckCapture.RecordPlayedDefinition(deckCard,played.Card);
                ResourceCapture.WatchCard(play.Card);
                break;
            case CardPlayFinishedEntry finished:
                CardCapture.RecordResolvedReplay(finished.CardPlay);
                DeckCapture.SnapshotGenerated(finished.CardPlay.Card);
                break;
            case DamageReceivedEntry hit:
                ReadHit(hit);
                break;
            case CardGeneratedEntry created:
                ReadGenerated(created);
                break;
            case CardExhaustedEntry exhausted:
                CardCapture.ReadExhaust(exhausted);
                return;
            case CardDrawnEntry drawn:
                if(!recovering && Current!.RoundFor(PlayerId(drawn.Card.Owner)) is {} drawRound)drawRound.Drawn++;
                if(!recovering && drawn.Card.DeckVersion is {} permanent &&
                    drawn.Card.Type is CardType.Attack or CardType.Skill or CardType.Power &&
                    !drawn.Card.Keywords.Any(k=>k.ToString()=="Unplayable") &&
                    Current!.Report.Players.Find(p=>p.Id==PlayerId(drawn.Card.Owner))?.DeckTurns is {} turns &&
                    turns.TryGetValue(DeckCapture.Identity(permanent).Id,out var history))
                    history.PlayableDraws++;
                if (!drawn.FromHandDraw || CommandCapture.Provider("draw")!=null ||
                    Frame != null && !ReferenceEquals(TurnResourceCapture.DrawingOpeningHand.Value?.Player, drawn.Card.Owner))
                    ResourceCapture.Resource(drawn.Card.Owner, CardEffect.Draw.Metric, 1);
                if(!recovering && (CommandCapture.Provider("draw")!=null ||
                    !drawn.FromHandDraw && Frame?.Model is RelicModel && ReferenceEquals(CardCapture.ExchangingCards.Value,Frame)))
                    CardCapture.RecordCardChange(drawn.Card,CardEffect.Draw.Metric,0,1);
                break;
            case OrbChanneledEntry orb:
                OrbCapture.ReadOrbChannel(orb,recovering);
                break;
            case SummonedEntry summon when summon.Actor?.Player is {} summoner:
                ResourceCapture.Resource(summoner,"summon",summon.Amount);
                break;
            default:
                if(!recovering)SecondaryResourceCapture.ReadResourcePayment(entry);
                return;
        }
        ModRuntime.Touch();
    }

    // A native monster move can call AddToCombatAndPreview with no creator
    // and no PlayerChoiceContext. Scope just this fallback to the async move.
    private static readonly AsyncLocal<MonsterModel?> MovingMonster=new();

    [HarmonyPatch(typeof(MonsterModel),nameof(MonsterModel.PerformMove))]
    private static class GeneratingMonster
    {
        private static void Prefix(MonsterModel __instance,out MonsterModel? __state)
        {
            __state=MovingMonster.Value;
            MovingMonster.Value=__instance;
        }
        private static void Finalizer(MonsterModel? __state)=>MovingMonster.Value=__state;
    }

    internal static AbstractModel? EffectSource(Player? creator=null) =>
        Frame?.Model ?? (creator==null && MovingMonster.Value is {IsPerformingMove:true} monster &&
            ReferenceEquals(monster.Creature?.CombatState,state) ? monster : null);

    internal static bool EnemySource(AbstractModel? source) =>
        source is MonsterModel || source is PowerModel power &&
        (power.Owner?.Side==CombatSide.Enemy || power.Applier?.Side==CombatSide.Enemy);

    private static void ReadGenerated(CardGeneratedEntry entry)
    {
        if (DeckCapture.TransformOriginals.TryGetValue(entry.Card,out _)) return;
        if(CardCapture.UnclassifiedDeliveries.TryGetValue(entry.Card,out var fallback))
        {
            Current!.Report.CardChanges.Remove(fallback);
            CardCapture.UnclassifiedDeliveries.Remove(entry.Card);
        }
        var source=EffectSource(entry.Creator);
        var player = Owner(source) ?? entry.Creator;
        bool enemy=EnemySource(source);
        var recipient=entry.Card.Owner;
        var trigger = Trigger();
        var batch=CardCapture.AddingGenerated.Value;
        string? mod=source==null && trigger==null && recipient!=null && batch!=null
            ?CardCapture.DirectGeneration(entry.Card)??MechanismCapture.Resource(recipient,"generated"):null;
        var generated=new GeneratedCardReport {
            PlayerId=enemy || player==null?"":PlayerId(player),CreatedByEnemy=enemy,
            SourceInstanceId=SourceInstance(source,SourcePlay(source)),
            Source=source==null?mod??"UNKNOWN":enemy || player==null?SourceId(source):Register(player,source),
            Trigger=trigger==null?"":Register(trigger.Owner,trigger),CardId=Register(recipient,entry.Card),
            Round=Current!.CurrentRound,Amount=1
        };
        // The history notification precedes delivery. A direct mod call only
        // earns a source on a successful result for this exact instance.
        if(mod!=null)(batch!.ModCreations??=new(ReferenceEqualityComparer.Instance))[entry.Card]=generated;
        else Current.RecordGenerated(generated);
        if(recipient==null)return;
        generated.RecipientId = PlayerId(recipient);
        if(entry.Card.RunState!=null)DeckCapture.RunCardIds.GetValue(entry.Card,DeckCapture.NewIdentity);
        generated.Card = DeckCapture.SnapshotCard(entry.Card);
        generated.InstanceId = Instance(entry.Card);
        // Read the delivered instance. A clone has its own copied base values and
        // starts a fresh growth history, even if its original was created by forging.
        if(entry.Card.CloneOf is {} original)generated.CopiedFrom=Instance(original);
        else if(entry.Card is SovereignBlade {CreatedThroughForge:true})generated.CreatedThroughForge=true;
        generated.PlayId = source is CardModel ? SourcePlay(source) : PlayId(trigger);
        DeckCapture.WatchGenerated(entry.Card,generated);
        batch?.Created.Add(entry.Card);
        CardCapture.PrepareGeneratedCost(entry.Card);
    }

    private static void ReadHit(DamageReceivedEntry hit)
    {
        var pass = DamageCapture.Pass.Value;
        var calc = pass?.CalculationFor(hit.Result);
        if (hit.Receiver.Side != CombatSide.Enemy)
        {
            ReadFriendlyHit(hit.Result,hit.Dealer,hit.CardSource,pass,calc);
            return;
        }
        ReadEnemyHit(hit.Result,hit.Dealer,hit.CardSource,pass,calc);
    }

    private static void ReadFriendlyHit(DamageResult result,Creature? dealer,CardModel? cardSource,DamageCapture.DamagePass? pass,DamageCapture.Calculation? calc,
        bool fromHook=false)
    {
        // Card evidence is independent of the enemy's damage calculation.
        SelfHpLossCapture.RecordHarmfulCardDamage(result,cardSource,pass);
        if(pass==null || calc==null || !pass.Observed.Add(result))return;
        int prevented=StatusTracking.RecordLossReductions(result,calc,dealer);
        if(dealer?.Side!=CombatSide.Enemy || !calc.Complete)return;
        if(pass.ReactionHit!=null && ReferenceEquals(dealer,pass.ReactionHit.Power.Owner))
            calc.DirectReaction=pass.ReactionHit;
        if(calc.DirectReaction==null && calc.Modifiers.Count==0 && calc.DefensiveCaps.Count==0)return;
        var factors=calc.DefensiveCaps.Count==0 ? calc.Modifiers : calc.Modifiers.Concat(calc.DefensiveCaps).ToList();
        if(StatusTracking.ObserveDefense(result,dealer,calc,factors,prevented) && fromHook)ModRuntime.Touch();
        StatusTracking.ObserveExtraHpLoss(result,dealer,calc,factors);
    }

    // A lethal hit can end history recording. Also cover ordinary hits missed by
    // history, using the same settled result and the same per-pass identity check.
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook),nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterDamageGiven))]
    private static class ResolvedDamage
    {
        private static void Prefix(ICombatState __1,Creature? __2,DamageResult __3,Creature __5,CardModel? __6)
        {
            if(!ReferenceEquals(__1,state))return;
            if(__3.Receiver.Side!=CombatSide.Enemy)
            {
                if(DamageCapture.Pass.Value is {} ownPass)Observe(()=>ReadFriendlyHit(__3,__2,__6,ownPass,
                    ownPass.CalculationFor(__3)??ownPass.Targets.GetValueOrDefault(__5),fromHook:true));
                return;
            }
            if(DamageCapture.Pass.Value is not {} pass || __3.TotalDamage<=0 || pass.Observed.Contains(__3))return;
            Observe(()=>
            {
                var calc=pass.CalculationFor(__3)??pass.Targets.GetValueOrDefault(__5);
                ReadEnemyHit(__3,__2,__6,pass,calc);
                ModRuntime.Touch();
            });
        }
    }

    private static void ReadEnemyHit(DamageResult result,Creature? dealer,CardModel? cardSource,DamageCapture.DamagePass? pass,DamageCapture.Calculation? calc)
    {
        var enemy=result.Receiver;
        if(!enemy.CombatId.HasValue || pass!=null && !pass.Observed.Add(result)) return;
        var health=StatusTracking.Reconcile(enemy,pass,result.UnblockedDamage);
        if(calc is {HpLossSteps.Count:>0} && ReferenceEquals(enemy,calc.Target) &&
            Math.Min(calc.HpBefore,calc.HpLossSteps[^1].After)==Math.Min(calc.HpBefore,result.UnblockedDamage))
            foreach(var step in calc.HpLossSteps)
            {
                decimal increase=Math.Min(calc.HpBefore,step.After)-Math.Min(calc.HpBefore,step.Before);
                if(increase>0)RuleContributionCapture.RuleAmount(step.Model,"hpLossBonus",increase,cardSource);
            }
        var trigger = pass?.Trigger ?? Trigger();
        AbstractModel? source = pass?.Source ?? (AbstractModel?)cardSource ?? Frame?.Model;
        var player = source is CardModel card?card.Owner:PlayerOf(dealer) ?? Owner(source);
        var origins=source is PowerModel effect?pass?.Origins??PowerOrigins(effect):null;
        bool nativePayout=source is PoisonPower or StranglePower or DemisePower &&
            ReferenceEquals(((PowerModel)source).Owner,enemy);
        // The carrier of a status is not necessarily its author. Resolve recorded
        // stack ownership first and never charge an enemy action to the open play.
        bool enemyEffect=player==null && !nativePayout && origins is not {Count:>0} &&
            (dealer?.Side==CombatSide.Enemy || source is PowerModel {Applier.Side:CombatSide.Enemy});
        if(enemyEffect)trigger=null;
        string triggerId = trigger == null ? "" : Register(trigger.Owner, trigger);
        string triggerOwner = trigger == null ? "" : PlayerId(trigger.Owner);
        string triggerPlay=PlayId(trigger,pass?.Play);
        if (source is PowerModel status && (nativePayout || origins is {Count:>0}))
        {
            var stacks=origins;
            if(nativePayout)
                stacks=status is StranglePower strangle && pass?.Play is {} play &&
                    StatusTracking.StrangleStacks.TryGetValue(play,out var snapshot) && snapshot.TryGetValue(strangle,out var beforePlay)
                    ? beforePlay : StatusTracking.StatusStacks(status);
            var tick = Current!.RecordStatusHit(EnemyId(enemy), SourceId(status), result.BlockedDamage,
                result.UnblockedDamage, trigger:triggerId, triggerPlayerId:triggerOwner, paidStacks:stacks,
                triggeredByCurrentPlay:pass?.FromPlayHook==true,triggerPlayId:triggerPlay,showStacks:nativePayout);
            if(nativePayout && pass?.ExtraTriggers is {} triggers)
                BattleLedger.CreditExtraTriggers(tick,triggers);
            (tick.TargetHpAfter,tick.TargetMaxHp)=health;
            if (calc != null)
            {
                tick.Raw = calc.Raw;
                tick.Modified = calc.Modified;
                tick.Formula = calc.Formula;
                tick.Steps.AddRange(calc.StructuredSteps);
            }
            return;
        }
        string sourceId = player!=null || enemyEffect && source is PowerModel
            ? Register(player,source) : (source==null?"":SourceId(source));
        if(sourceId.Length==0)
            sourceId=enemyEffect && dealer?.Monster is {} attacker?SourceId(attacker):dealer?.PetOwner!=null?"PET":"UNKNOWN";
        var input=pass?.CardInput;
        if(input?.Amount!=calc?.Raw)input=null;
        string owner=player==null?"":PlayerId(player);
        if(source==null && trigger==null && CommandCapture.Provider("damage") is {} command)
        {
            owner=command;
            sourceId=CommandSource.Id;
            enemyEffect=false;
        }
        else if(source==null && trigger==null && !enemyEffect && pass?.Mechanism is {} mod &&
            ReferenceEquals(dealer,pass.Dealer) && player!=null)sourceId=mod;
        string sourcePlay=source is CardModel sourceCard?PlayId(sourceCard,pass?.Play):"";
        var growth=input?.Growth;
        var upgrade=input is {Primary:true} && (calc?.Modifiers.Count??12)+(growth==null?0:1)<12
            ?UpgradeModifier.Damage(Current!.Report,Current.FindPlay(owner,sourcePlay),
                input.Amount-(growth?.Additive??0),ref growth):null;
        var record = Current!.RecordHit(owner, EnemyId(enemy), sourceId, triggerId,
            result.BlockedDamage, result.UnblockedDamage, calc?.Raw, calc?.Modified, calc?.Formula ?? "",
            calc?.Complete == true ? calc.Modifiers : null, calc?.Cap, calc?.AvailableFor(result), triggerOwner,
            sourcePlay,triggerPlay,growth,upgrade,SourceInstance(source,sourcePlay));
        if(input is {Primary:true})
        {
            record.CardDamageBase=input.Amount-(input.Growth?.Additive??0);
            record.GrowthSteps=input.Steps;
        }
        record.EnemyEffect=enemyEffect;
        record.Round??=state?.RoundNumber;
        record.OrbActivationId=OrbCapture.CurrentOrbActivation(pass?.Source??source)?.Id??0;
        (record.TargetHpAfter,record.TargetMaxHp)=health;
        if (calc != null) record.Steps.AddRange(calc.StructuredSteps);
        foreach (var share in record.Contributions)
            TeamSupportCapture.RecordTeam(share.PlayerId, record.PlayerId, share.Source, "bonusDamage", share.Amount, share.EffectSource,
                share.PlayId,record.TargetId,Current.Report.Hits.Count);
    }
}
