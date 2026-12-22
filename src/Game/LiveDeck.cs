using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace CombatStatistics.Game;

// The audience sees the selected player's permanent deck, including changes made between battles.
internal sealed class LiveDeck
{
    internal sealed record Entry(CardModel Card,string Name,int Count);
    internal Player? Owner { get; private set; }
    internal List<Entry> Cards { get; private set; }=[];
    internal int Total=>watched.Count;
    private List<CardModel> watched=[];
    private bool dirty;

    internal static Player? LocalPlayer()
    {
        var players=RunManager.Instance.DebugOnlyGetState()?.Players;
        return players?.Count==1?players[0]:players?.FirstOrDefault(p=>p.NetId==LocalContext.NetId);
    }

    internal void Watch(Player? player)
    {
        if(ReferenceEquals(player,Owner))return;
        if(Owner!=null)Owner.Deck.ContentsChanged-=Rebind;
        Owner=player;
        if(Owner!=null)Owner.Deck.ContentsChanged+=Rebind;
        Rebind();
    }

    private void Changed()=>dirty=true;

    private void Rebind()
    {
        foreach(var card in watched)
        {
            card.Upgraded-=Changed;
            card.EnchantmentChanged-=Changed;
            card.EnergyCostChanged-=Changed;
            card.StarCostChanged-=Changed;
            card.KeywordsChanged-=Changed;
            card.AfflictionChanged-=Changed;
            card.ReplayCountChanged-=Changed;
            card.Forged-=Changed;
        }
        watched=Owner?.Deck.Cards.ToList()??[];
        foreach(var card in watched)
        {
            card.Upgraded+=Changed;
            card.EnchantmentChanged+=Changed;
            card.EnergyCostChanged+=Changed;
            card.StarCostChanged+=Changed;
            card.KeywordsChanged+=Changed;
            card.AfflictionChanged+=Changed;
            card.ReplayCountChanged+=Changed;
            card.Forged+=Changed;
        }
        if(Owner==null)Cards.Clear();
        Changed();
    }

    internal bool Refresh(bool force,bool merge=true)
    {
        if(!force && !dirty)return false;
        dirty=false;
        var faces=watched.Select(card=>(Card:card,Face:DeckCapture.PreviewDeckCard(card)));
        Cards=merge?faces.GroupBy(pair=>CardIdentity.Definition(pair.Face))
            .Select(group=>new Entry(group.First().Card,group.First().Face.Name,group.Count())).ToList():
            faces.Select(pair=>new Entry(pair.Card,pair.Face.Name,1)).ToList();
        return true;
    }

    internal static Texture2D? Portrait(CardModel card)
    {
        try {return CommunityCardHistory.ActualPortrait(card);}
        catch(Exception) {return null;}
    }
}
