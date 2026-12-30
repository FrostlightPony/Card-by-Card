using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using CombatStatistics.Core;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using static CombatStatistics.Game.GameCapture;

namespace CombatStatistics.Game;

internal static class DeckCapture
{
    internal static void WatchPlayer(Player player,PlayerReport report)=>DeckObservers.Add(new DeckObserver(player,report));

    internal static void RefreshDeck(CardModel card)
    {
        foreach(var observer in DeckObservers)
            if(observer.Owns(card))observer.Snapshot();
    }

    internal static void RefreshTurnDefinitions()
    {
        foreach(var observer in DeckObservers)observer.RecordTurn(refreshDefinitions:true);
    }

    internal static void RecordPlayedDefinition(CardModel card,DeckCardSnapshot face)
    {
        foreach(var observer in DeckObservers)observer.RecordPlayedDefinition(card,face);
    }

    internal static void SnapshotBattleEnd()
    {
        foreach(var observer in DeckObservers)observer.Snapshot();
        foreach(var (card,generated) in LiveGenerated)SnapshotGenerated(card,generated);
    }

    internal static void SnapshotGenerated(CardModel card)
    {
        if(LiveGenerated.TryGetValue(card,out var generated))SnapshotGenerated(card,generated);
    }

    internal static bool IsGenerated(CardModel card)=>LiveGenerated.ContainsKey(card);
    internal static GeneratedCardReport? Generated(CardModel card)=>LiveGenerated.GetValueOrDefault(card);

    internal static void DetachPlayers()
    {
        foreach(var observer in DeckObservers)observer.Detach();
        DeckObservers.Clear();
    }

    internal static void DetachGenerated()
    {
        foreach(var card in LiveGenerated.Keys)UnwatchGenerated(card);
        LiveGenerated.Clear();
    }

    private static readonly List<DeckObserver> DeckObservers = new();
    internal sealed record RunCardIdentity(string Id)
    {
        internal string? ConsoleCommand { get; set; }
        internal CommandVisit? CommandAction {get;set;}
    }
    private static readonly ConditionalWeakTable<object,RunCardIdentity> CaptureSessions = new();
    internal static readonly ConditionalWeakTable<CardModel,RunCardIdentity> RunCardIds = new();
    internal static readonly ConditionalWeakTable<CardModel,CardModel> TransformOriginals = new();
    private static readonly Dictionary<CardModel,GeneratedCardReport> LiveGenerated = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<CardModel,Action> GeneratedUpdates = new(ReferenceEqualityComparer.Instance);

    internal static RunCardIdentity NewIdentity(CardModel model)
    {
        string key=Guid.NewGuid().ToString("N");
        return model.RunState is {} run
            ? new RunCardIdentity(CaptureSessions.GetValue(run,_=>new RunCardIdentity(Guid.NewGuid().ToString("N"))).Id+":"+key)
            : new RunCardIdentity(key);
    }

    internal static RunCardIdentity Identity(CardModel card)
    {
        if(RunCardIds.TryGetValue(card,out var exact))return exact;
        var original=card.Pile?.Type==PileType.Deck ? card : card.DeckVersion??card;
        return RunCardIds.GetValue(original,NewIdentity);
    }

    // The native save preserves deck order but has no per-copy identifier. Only
    // reattach slots to an exact checkpoint, never to a card with a similar name.
    private static string Fingerprint(List<SerializableCard> cards)=>Convert.ToHexString(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cards,JsonSerializationUtility.Options)));

    internal static void SaveConsoleDeck(IRunState run,SerializableRun save)
    {
        List<ConsoleDeckCard>? slots=null;
        foreach(var player in run.Players)
        {
            var cards=player.Deck.Cards;
            string? fingerprint=null;
            for(int i=0;i<cards.Count;i++)
            {
                if(!RunCardIds.TryGetValue(cards[i],out var id) || id.ConsoleCommand is not {} command)continue;
                var deck=save.Players.FirstOrDefault(p=>p.NetId==player.NetId)?.Deck;
                if(deck==null || deck.Count!=cards.Count)break;
                fingerprint??=Fingerprint(deck);
                (slots??=[]).Add(new(PlayerId(player),fingerprint,i,command){Action=id.CommandAction});
            }
        }
        var items=CommandInventory.Save(run,save);
        if(slots!=null || items!=null || ModRuntime.ConsoleDeck!=null || ModRuntime.ConsoleItems!=null)
            ModRuntime.SetConsoleDeck(slots,items);
    }

    internal static void RestoreConsoleDeck(IRunState run)
    {
        if(ModRuntime.ConsoleItems is {Count:>0} items)CommandInventory.Restore(run,items);
        if(ModRuntime.ConsoleDeck is not {Count:>0} slots)return;
        foreach(var player in run.Players)
        {
            var cards=player.Deck.Cards;
            var owner=PlayerId(player);
            string? fingerprint=null;
            foreach(var entry in slots)
            {
                if(entry.PlayerId!=owner || entry.Slot<0 || entry.Slot>=cards.Count)continue;
                fingerprint??=Fingerprint(cards.Select(c=>c.ToSerializable()).ToList());
                if(fingerprint!=entry.DeckFingerprint)continue;
                var identity=Identity(cards[entry.Slot]);
                identity.ConsoleCommand=entry.Command;
                identity.CommandAction=entry.Action;
            }
        }
    }

    [HarmonyPatch(typeof(CardConsoleCmd),nameof(CardConsoleCmd.Process))]
    private static class ConsoleAddition
    {
        private static void Postfix(Player __0,string[] __1,CmdResult __result)
        {
            if(__result.success && __result.task is Task<CardPileAddResult> addition && __1.Length>0)
                Record(addition,Current,CommandCapture.Action(__0,"card",__1,2));
        }

        private static async void Record(Task<CardPileAddResult> addition,BattleLedger? battle,CommandVisit action)
        {
            CardPileAddResult result;
            try { result=await addition; }
            catch { return; }
            if(!result.success || result.cardAdded is not {} card)return;
            Observe(()=>
            {
                // Use the actual delivered instance, including any native replacement.
                var identity=RunCardIds.GetValue(card,NewIdentity);
                identity.ConsoleCommand=action.Command;
                identity.CommandAction=action;
                if(result.targetPile==PileType.Deck)
                {
                    var face=SnapshotCard(card,identity.Id);
                    var added=new CardChangeReport {PlayerId=CommandSource.Account(action.Issuer),CommandAction=action,
                        Source=CommandSource.Id,RecipientId=PlayerId(card.Owner),Card=face,Origin="deck",Metric="deckAdded",
                        After=1,DeckInstanceId=identity.Id};
                    if(battle!=null && Current==battle && !battle.Report.Completed && state!=null)
                    {
                        added.Round=battle.CurrentRound??0;
                        battle.Report.CardChanges.Add(added);
                        ModRuntime.Touch();
                    }
                    else if(card.RunState is {} run)RoomCapture.SaveRoomEffect(run,r=>r.CardChanges.Add(added));
                    // ContentsChanged can have run before the command completed.
                    foreach(var observer in DeckObservers)observer.Snapshot();
                    return;
                }
                if(battle==null || battle!=Current || card.Owner is not {} player)return;
                var delivery=Generated(card);
                if(delivery==null)
                {
                    // Track the temporary card's lifetime without crediting a player's generation metric.
                    var face=SnapshotCard(card);
                    delivery=new GeneratedCardReport { RecipientId=PlayerId(player),CardId=Register(player,card),
                        InstanceId=face.InstanceId,Card=face,Amount=1,Round=battle.CurrentRound };
                    battle.Report.GeneratedCards.Add(delivery);
                    WatchGenerated(card,delivery);
                }
                else if(delivery.Card!=null)
                {
                    delivery.Card.ConsoleCommand=action.Command;
                    delivery.Card.CommandAction=action;
                }
                // The command can omit the default pile. Record the actual destination before later moves.
                delivery.ConsolePile=result.targetPile.ToString();
                ModRuntime.Touch();
            });
        }
    }

    // The game records a temporary replacement as CardGenerated before it notifies the
    // original card. Carry the identity across before the deck or history observes it.
    [HarmonyPatch(typeof(CardTransformation),nameof(CardTransformation.GetReplacement))]
    private static class TransformIdentity
    {
        private static void Postfix(CardTransformation __instance, CardModel? __result)
        {
            if (__result == null || ReferenceEquals(__instance.Original,__result)) return;
            var original = __instance.Original;
            var replacement = __result;
            Observe(() =>
            {
                if (original.RunState == null) return;
                RunCardIds.AddOrUpdate(replacement,Identity(original));
                TransformOriginals.AddOrUpdate(replacement,original);
                CardCapture.CaptureTransformBefore(original,replacement);
            });
        }
    }

    [HarmonyPatch]
    private static class TransformedCardFace
    {
        // Both notifications run on the replacement after native pile insertion.
        // The older notification omits the original, already captured at selection.
        private static MethodBase TargetMethod() =>
            AccessTools.DeclaredMethod(typeof(CardModel),"AfterThisWasTransformedFrom",[typeof(CardModel)]) ??
            AccessTools.DeclaredMethod(typeof(CardModel),"AfterTransformedTo",Type.EmptyTypes);

        private static void Postfix(CardModel __instance,object[] __args) => Observe(() =>
        {
            var replacement=__instance;
            var original=__args.Length>0 ? __args[0] as CardModel : null;
            if(original==null && !TransformOriginals.TryGetValue(replacement,out original))return;
            TransformOriginals.Remove(replacement);
            CardCapture.CaptureTransformAfter(original,replacement);
            if(original.RunState!=null && !ReferenceEquals(original,replacement))
            {
                var id=Identity(original);
                if(!RunCardIds.TryGetValue(replacement,out var existing) || existing!=id)
                {
                    RunCardIds.AddOrUpdate(replacement,id);
                    if(replacement.Pile?.Type==PileType.Deck)
                        foreach(var observer in DeckObservers)observer.Snapshot();
                }
            }
            if (!LiveGenerated.Remove(original,out var generated)) return;
            UnwatchGenerated(original);
            WatchGenerated(replacement,generated);
            SnapshotGenerated(replacement,generated);
        });
    }

    internal static void WatchGenerated(CardModel card,GeneratedCardReport generated)
    {
        LiveGenerated[card]=generated;
        if(GeneratedUpdates.ContainsKey(card))return;
        void Changed()=>Observe(()=>SnapshotGenerated(card,generated));
        GeneratedUpdates.Add(card,Changed);
        card.Upgraded+=Changed;
        card.EnchantmentChanged+=Changed;
    }

    private static void UnwatchGenerated(CardModel card)
    {
        if(!GeneratedUpdates.Remove(card,out var changed))return;
        card.Upgraded-=changed;
        card.EnchantmentChanged-=changed;
    }

    private static void SnapshotGenerated(CardModel card,GeneratedCardReport generated)
    {
        var face = SnapshotCard(card);
        var initial = generated.Card;
        generated.FinalCard = initial != null && CardIdentity.SameFace(initial,face) && initial.InstanceId==face.InstanceId
            ? null : face;
        ModRuntime.Touch();
    }

    internal static DeckCardSnapshot SnapshotCard(CardModel card) => SnapshotCard(card,Instance(card));

    internal static DeckCardSnapshot PreviewDeckCard(CardModel card) => SnapshotCard(card,"",captureArt:false);

    internal static DeckCardSnapshot SnapshotCard(CardModel card,string instanceId,bool captureArt=true)
    {
        var identity=instanceId.Length>0 && card.RunState!=null?Identity(card):null;
        var face = new DeckCardSnapshot { CardId = card.Id.ToString(), InstanceId = instanceId,
            RunInstanceId = identity?.Id??"", ConsoleCommand=identity?.ConsoleCommand, CommandAction=identity?.CommandAction,
            FloorAddedToDeck = card.FloorAddedToDeck,
            NameLanguage = LocManager.Instance?.Language ?? "", ExternalModel = card.GetType().Assembly != typeof(CardModel).Assembly,
            Type = card.Type.ToString(), UpgradeLevel = card.CurrentUpgradeLevel };
        // Visual stage only. This is not a smith or a normal upgrade.
        face.DisplayLevel=DisplayLevel(card);
        try { face.Name = card.Title; }
        catch (Exception ex) { GD.PushWarning($"[CombatStatistics] Card title {face.CardId}: {ex.Message}"); }
        if (face.ExternalModel)
        {
            face.SourceMod=card.GetType().Assembly.GetName().Name;
            try
            {
                if(card.EnergyCost.CostsX)face.RecordedEnergyCost="X";
                else if(card.EnergyCost.GetWithModifiers(CostModifiers.Local) is >=0 and var cost)
                    face.RecordedEnergyCost=cost.ToString();
            }
            catch(Exception e) { GD.PushWarning($"[CombatStatistics] Card cost {face.CardId}: {e.Message}"); }
            // Some community cards share a model ID across seeded definitions.
            // Capture their rendered rules while that run's definition is active.
            try { face.DescriptionText = card.GetDescriptionForPile(PileType.Deck); }
            catch (Exception ex) { GD.PushWarning($"[CombatStatistics] Card description {face.CardId}: {ex.Message}"); }
            if(captureArt)CaptureCardArt(card,face);
        }
        try
        {
            var native = card.ToSerializable();
            face.NativeCardJson = JsonSerializer.Serialize(native, JsonSerializationUtility.Options);
            // The acquisition floor belongs to the instance. Identical card faces
            // from distinct floors should still share a thumbnail and copy count.
            if (native.FloorAddedToDeck == null) face.VariantKey = face.NativeCardJson;
            else
            {
                native.FloorAddedToDeck = null;
                face.VariantKey = JsonSerializer.Serialize(native, JsonSerializationUtility.Options);
            }
            if(face.DisplayLevel>0 && captureArt)face.PortraitPath=card.Portrait?.ResourcePath??"";
            if(face.ExternalModel)face.DefinitionId=CardDefinitionFingerprint.Read(card,face.VariantKey);
        }
        catch (Exception ex) { GD.PushWarning($"[CombatStatistics] Card snapshot {face.CardId}: {ex.Message}"); }
        return face;
    }

    private static readonly PropertyInfo? WitherLevel=AccessTools.Property(typeof(MegaCrit.Sts2.Core.Models.Cards.Wither),"FakeUpgradeLevel");
    internal static int DisplayLevel(CardModel card)=>card is MegaCrit.Sts2.Core.Models.Cards.Wither &&
        WitherLevel?.GetValue(card) is int level?level:0;

    private static void CaptureCardArt(CardModel card,DeckCardSnapshot face)
    {
        try { GameLabels.SavePortrait(face,CommunityCardHistory.ActualPortrait(card)); }
        catch (Exception ex) { GD.PushWarning($"[CombatStatistics] Card portrait {face.CardId}: {ex.Message}"); }
    }

    private sealed class DeckObserver
    {
        private readonly Player player;
        private readonly PlayerReport report;
        private bool down;
        private List<CardModel> watched = new();
        private readonly Dictionary<string,DeckCardSnapshot> turnFaces=new();
        internal bool Owns(CardModel card)=>ReferenceEquals(player,card.Owner);

        public DeckObserver(Player player, PlayerReport report)
        {
            this.player = player;
            this.report = report;
            report.EligibleTurns??=[];
            player.GoldChanged += ReadVitals;
            if(Current?.Report.JoinedMidCombat==false)report.Life??=new();
            player.Creature.Died += Died;
            player.Creature.CurrentHpChanged += HealthChanged;
            player.Creature.MaxHpChanged += MaxHealthChanged;
            ReadVitals();
            player.Deck.ContentsChanged += Rebind;
            Rebind();
            report.StartingDeck = report.Deck;
        }

        private void Rebind()
        {
            UnwatchCards();
            watched = player.Deck.Cards.ToList();
            foreach (var card in watched)
            {
                card.Upgraded += Snapshot;
                card.EnchantmentChanged += Snapshot;
            }
            Snapshot();
        }

        public void Snapshot() => Observe(() =>
        {
            var next=player.Deck.Cards.Select(SnapshotCard).ToList();
            if(report.DeckTurns!=null && report.Deck!=null)
            {
                var remaining=next.Select(c=>c.RunInstanceId).ToHashSet();
                foreach(var card in report.Deck)
                    if(!remaining.Contains(card.RunInstanceId) && report.DeckTurns.TryGetValue(card.RunInstanceId,out var history))
                        history.RemovedFace=card;
            }
            report.Deck=next;
            turnFaces.Clear();
            foreach(var face in next.Where(face=>face.ExternalModel && face.RunInstanceId.Length>0))
                turnFaces[face.RunInstanceId]=face;
            RecordTurn();
            ModRuntime.Touch();
        });

        private bool Eligible => Current!=null && recordingPlayerRound && state?.CurrentSide==CombatSide.Player &&
            player.Creature.IsAlive && (extraTurnPlayers==null || extraTurnPlayers.Contains(player));

        public bool RecordTurn(bool refreshDefinitions=false)
        {
            if(!Eligible)return false;
            bool changed=TurnSpan.Include(Current!.Report.TeamTurns??=[],observedPlayerRound);
            changed|=TurnSpan.Include(report.EligibleTurns!,observedPlayerRound);
            foreach(var card in player.Deck.Cards)
            {
                string id=Identity(card).Id;
                var history=TurnHistory(id);
                changed|=TurnSpan.Include(history.Turns,observedPlayerRound);
                if(card.GetType().Assembly==typeof(CardModel).Assembly)continue;
                turnFaces.TryGetValue(id,out var face);
                if(refreshDefinitions || face==null)
                {
                    var next=SnapshotCard(card,Instance(card),captureArt:false);
                    if(face==null || (CardIdentity.Definition(face) with {Art=""})!=(CardIdentity.Definition(next) with {Art=""}))
                    {
                        CaptureCardArt(card,next);
                        turnFaces[id]=face=next;
                    }
                }
                changed|=history.RecordDefinition(face!,observedPlayerRound);
            }
            return changed;
        }

        private CardTurnHistory TurnHistory(string id)
        {
            report.DeckTurns??=new();
            if(!report.DeckTurns.TryGetValue(id,out var history))report.DeckTurns.Add(id,history=new());
            return history;
        }

        public void RecordPlayedDefinition(CardModel card,DeckCardSnapshot face)
        {
            if(!Eligible || !ReferenceEquals(card.Owner,player) || !player.Deck.Cards.Contains(card))return;
            string id=Identity(card).Id;
            turnFaces[id]=face;
            var history=TurnHistory(id);
            TurnSpan.Include(history.Turns,observedPlayerRound);
            history.RecordDefinition(face,observedPlayerRound);
        }

        private void Died(Creature creature) => down=true;
        private void MaxHealthChanged(int before,int after) => ReadVitals();
        private void HealthChanged(int before,int after) => Observe(() =>
        {
            if(Current is {Report.Completed:false} ledger && report.Life is {} life)
            {
                life.Lost+=Math.Max(0,before-Math.Max(0,after));
                if(CommandCapture.HealthChange(before,after) is ({} issuer,{} kind) && kind!="heal")
                    (life.Commands??=[]).Add(new(issuer,kind,ledger.CurrentRound,before,after){CommandAction=CommandCapture.Execution});
                if(down && before<=0 && after>0)
                {
                    down=false;
                    if(CombatManager.Instance is {IsInProgress:true,IsEnding:false})
                        life.RevivedRounds.Add(ledger.CurrentRound??0);
                }
            }
            if(before<=0 && after>0)RecordTurn();
            ReadVitals();
        });

        private void ReadVitals() => Observe(() =>
        {
            report.Vitals=RoundStateCapture.ReadPlayerVitals(player);
            RoundStateCapture.CaptureRoundVitals(PlayerId(player),report.Vitals);
            ModRuntime.Touch();
        });

        private void UnwatchCards()
        {
            foreach (var card in watched)
            {
                card.Upgraded -= Snapshot;
                card.EnchantmentChanged -= Snapshot;
            }
        }

        public void Detach()
        {
            player.GoldChanged -= ReadVitals;
            player.Creature.Died -= Died;
            player.Creature.CurrentHpChanged -= HealthChanged;
            player.Creature.MaxHpChanged -= MaxHealthChanged;
            player.Deck.ContentsChanged -= Rebind;
            UnwatchCards();
        }
    }
}
