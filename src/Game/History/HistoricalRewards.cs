using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace CombatStatistics.Game;

internal static class HistoricalRewards
{
    internal static void Restore(RunArchiveData archive,RunHistory native)
    {
        int floor=0;
        var floors=archive.Route.Where(n=>!n.IsFallback).ToLookup(n=>(n.Act,n.Floor));
        for(int act=0;act<native.MapPointHistory.Count;act++)
        foreach(var point in native.MapPointHistory[act])
        {
            floor++;
            foreach(var node in floors[(act+1,floor)]) Restore(node,point);
        }
    }

    internal static void Restore(RouteNodeReport node,MapPointHistoryEntry point)
    {
        // The native history stores rewards per floor. On event combat floors, some
        // of those choices may belong to the event rather than the fight.
        if(node.Rooms.Count!=1 || point.Rooms.Count!=1 || node.MapType!=point.MapPointType.ToString())return;
        var room=node.Rooms[0];
        var nativeRoom=point.Rooms[0];
        if(room.RoomType!=nativeRoom.RoomType.ToString() ||
            room.ModelId.Length==0 || room.ModelId!=nativeRoom.ModelId?.ToString())return;
        if(room.RoomType=="Event")
        {
            foreach(var player in point.PlayerStats)
            {
                string id=player.PlayerId.ToString(CultureInfo.InvariantCulture);
                if(node.Players.Find(p=>p.PlayerId==id) is not {} saved)continue;
                AddSkipped(saved,"RelicsSkipped",player.RelicChoices);
                AddSkipped(saved,"PotionsSkipped",player.PotionChoices);
                var gained=player.CardsGained.Where(c=>c.Id!=null)
                    .GroupBy(c=>(c.Id!.ToString(),c.CurrentUpgradeLevel))
                    .ToDictionary(g=>g.Key,g=>new Queue<SerializableCard>(g));
                foreach(var result in saved.Results.Where(r=>r.Kind=="CardsGained" && r.Amount==1))
                    if(gained.TryGetValue((result.ModelId,result.UpgradeLevel),out var copies) && copies.TryDequeue(out var card) && HasVariant(card))
                        result.Card??=Face(card);
            }
            return;
        }
        if(!RunRoute.CombatRoom(room))return;

        foreach(var player in point.PlayerStats)
        {
            string id=player.PlayerId.ToString(CultureInfo.InvariantCulture);
            if(room.Rewards.ContainsKey(id))continue;
            var rewards=new List<RouteRewardReport>();
            if(player.GoldGained>0)rewards.Add(RouteRewards.Item("GoldReward","",player.GoldGained));
            var cards=player.CardChoices.Where(c=>c.Card.Id!=null).Select(c=>new RouteRewardCard(Face(c.Card),c.wasPicked)).ToList();
            // CardChoices normally includes all picked cards. Count matching copies
            // before adding standalone cards found only in the acquisitions list.
            var picked=cards.Where(c=>c.Selected).ToLookup(c=>(c.Face.CardId,c.Face.UpgradeLevel));
            foreach(var additions in player.CardsGained.Where(c=>c.Id!=null).GroupBy(c=>(c.Id!.ToString(),c.CurrentUpgradeLevel)))
                cards.AddRange(additions.Skip(picked[additions.Key].Count()).Select(c=>new RouteRewardCard(Face(c),true)));
            if(cards.Count>0)rewards.Add(RouteRewards.Cards(cards));
            AddModels("RelicReward",player.RelicChoices);
            AddModels("PotionReward",player.PotionChoices);
            if(rewards.Count>0)room.Rewards[id]=rewards;

            void AddModels(string kind,List<ModelChoiceHistoryEntry> choices)
            {
                foreach(var choice in choices)
                    if(choice.choice!=null)rewards.Add(RouteRewards.Item(kind,choice.choice.ToString(),1,choice.wasPicked));
            }
        }
    }

    private static void AddSkipped(RoutePlayerReport saved,string kind,List<ModelChoiceHistoryEntry> choices)
    {
        foreach(var group in choices.Where(c=>!c.wasPicked && c.choice!=null).GroupBy(c=>c.choice!.ToString()))
        {
            int missing=group.Count()-saved.Results.Where(r=>r.Kind==kind && r.ModelId==group.Key).Sum(r=>r.Amount);
            if(missing>0)saved.Results.Add(new() {Kind=kind,ModelId=group.Key,Amount=missing});
        }
    }

    internal static void RestoreConfiguredCards(RunArchiveData archive)
    {
        foreach(var node in archive.Route)
        foreach(var room in node.Rooms.Where(r=>r.ModelId=="EVENT.TINKER_TIME"))
        foreach(var player in node.Players)
        {
            var result=player.Results.Where(r=>r.Kind=="CardsGained" && r.ModelId=="CARD.MAD_SCIENCE").Take(2).ToList();
            if(result.Count!=1 || result[0].Amount!=1)continue;
            void UseAcquiredFace(DeckCardSnapshot face)
            {
                result[0].Card=face;
                var rewards=room.Rewards.GetValueOrDefault(player.PlayerId);
                if(rewards==null)return;
                var matches=rewards.SelectMany(r=>r.Rounds).SelectMany(round=>round.Cards
                    .Select((card,index)=>(round,card,index))).Where(m=>m.card.Selected &&
                        m.card.Face.CardId==face.CardId && m.card.Face.UpgradeLevel==face.UpgradeLevel).Take(2).ToList();
                if(matches.Count!=1)return;
                var (round,card,index)=matches[0];
                round.Cards[index]=card with {Face=face};
            }
            if(result[0].Card is {} acquired && acquired.NativeCardJson is {Length:>0} json)
            {
                try
                {
                    var saved=JsonSerializer.Deserialize<SerializableCard>(json,JsonSerializationUtility.Options);
                    if(saved!=null && CardModel.FromSerializable(saved) is MadScience configured &&
                        configured.Type!=CardType.None && configured.TinkerTimeRider!=TinkerTime.RiderEffect.None)
                    {
                        UseAcquiredFace(acquired);
                        continue;
                    }
                }
                catch(Exception) { }
            }
            var chosen=room.EventPages.GetValueOrDefault(player.PlayerId)?.SelectMany(p=>p.Options).Where(o=>o.Selected)
                .Select(o=>o.OptionId.Length>0?o.OptionId:o.Title.Key)
                .Concat(player.Choices.Where(c=>c.Chosen).Select(c=>c.Key))??
                player.Choices.Where(c=>c.Chosen).Select(c=>c.Key);
            string? Pick(string phase)
            {
                string prefix="TINKER_TIME.pages."+phase+".options.";
                var keys=chosen.Where(k=>k.StartsWith(prefix,StringComparison.Ordinal))
                    .Select(k=>k[prefix.Length..].Split('.')[0]).Distinct().Take(2).ToList();
                return keys.Count==1?keys[0]:null;
            }
            if(!Enum.TryParse<CardType>(Pick("CHOOSE_CARD_TYPE"),true,out var type) ||
                type is not (CardType.Attack or CardType.Skill or CardType.Power) ||
                !Enum.TryParse<TinkerTime.RiderEffect>(Pick("CHOOSE_RIDER"),true,out var rider) ||
                rider==TinkerTime.RiderEffect.None)continue;
            var card=(MadScience)ModelDb.Card<MadScience>().ToMutable();
            card.TinkerTimeType=type;
            card.TinkerTimeRider=rider;
            var snapshot=card.ToSerializable();
            snapshot.CurrentUpgradeLevel=result[0].UpgradeLevel;
            UseAcquiredFace(Face(snapshot));
        }
    }

    internal static DeckCardSnapshot Face(SerializableCard card) =>
        new() {CardId=card.Id!.ToString(),UpgradeLevel=card.CurrentUpgradeLevel,
            NativeCardJson=HasVariant(card)?JsonSerializer.Serialize(card,JsonSerializationUtility.Options):""};

    internal static bool HasVariant(SerializableCard card)=>card.Props!=null || card.Enchantment!=null;
}
