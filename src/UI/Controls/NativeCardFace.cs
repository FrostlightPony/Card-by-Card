using System;
using System.Text.Json;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace CombatStatistics.UI;

internal static class NativeCardFace
{
    private static PackedScene? scene;
    // Earlier game builds only supply the normal portrait in UpdateVisuals.
    private static readonly System.Reflection.PropertyInfo? BigPortrait=typeof(CardModel).GetProperty("BigPortrait");

    internal static Texture2D? LargePortrait(CardModel model)=>BigPortrait?.GetValue(model) as Texture2D;

    internal static CardModel Preview(CardModel original,bool upgraded)
    {
        if(!upgraded && original.IsUpgraded)
        {
            var record=original.ToSerializable();
            record.CurrentUpgradeLevel=0;
            return CardModel.FromSerializable(record);
        }
        var card=(CardModel)original.MutableClone();
        if(upgraded && !card.IsUpgraded && card.IsUpgradable)
        {
            card.UpgradePreviewType=CardUpgradePreviewType.Deck;
            // v0.115 added an optional flag to UpgradeInternal. Honor the game's default.
            var upgrade=typeof(CardModel).GetMethod(nameof(CardModel.UpgradeInternal))!;
            upgrade.Invoke(card,upgrade.GetParameters().Length==0?null:[Type.Missing]);
        }
        return card;
    }

    internal static CardModel? Restore(DeckCardSnapshot row,string? language)
    {
        if(row.CardId.Length==0 || row.CardId=="CARD.MAD_SCIENCE" && row.NativeCardJson.Length==0)return null;
        int separator=row.CardId.IndexOfAny(['.',':']);
        var id=new ModelId("CARD",row.CardId[(separator+1)..]);
        if(ModelDb.GetByIdOrNull<CardModel>(id)==null)return null;
        SerializableCard? snapshot=row.NativeCardJson.Length==0?null:
            JsonSerializer.Deserialize<SerializableCard>(row.NativeCardJson,JsonSerializationUtility.Options);
        if(snapshot!=null && snapshot.Id!=id)return null;
        var model=CardModel.FromSerializable(snapshot??new SerializableCard {Id=id,CurrentUpgradeLevel=Math.Max(0,row.UpgradeLevel)});
        if(model is MadScience science && (science.Type==CardType.None || science.TinkerTimeRider==TinkerTime.RiderEffect.None))return null;
        if(row.ExternalModel && (row.HasFaceConflict(language,model.Title,model.GetDescriptionForPile(PileType.Deck)) ||
            GameLabels.HasPortraitConflict(row,model.Portrait)))return null;
        return model;
    }

    internal static NCard? FromRecord(Control parent,DeckCardRow row,string? language)
    {
        if(Restore(row,language) is not {} model)return null;
        var card=Create(parent,model);
        if(row.ExternalModel && GameLabels.ArchivedPortrait(row) is {} captured &&
            card.GetNodeOrNull<TextureRect>("%Portrait") is {} nativeArt)nativeArt.Texture=captured;
        return card;
    }

    public static NCard Create(Control parent,CardModel model)
    {
        // Gameplay's shared pool can retain a previous locale's font overrides.
        scene??=GD.Load<PackedScene>("res://scenes/cards/card.tscn");
        var card=scene.Instantiate<NCard>();
        try
        {
            card.Name="NativeCard";
            card.MouseBehaviorRecursive=Control.MouseBehaviorRecursiveEnum.Disabled;
            parent.AddChild(card);
            card.Model=model;
            card.Visibility=ModelVisibility.Visible;
            card.UpdateVisuals(PileType.Deck,CardPreviewMode.None);
            Fit(card,parent.Size);
            return card;
        }
        catch
        {
            card.QueueFree();
            throw;
        }
    }

    public static void Fit(NCard card,Vector2 area)
    {
        card.Scale=Vector2.One;
        card.Position=Vector2.Zero;
        var rect=new Rect2(-card.GetCurrentSize()/2,card.GetCurrentSize());
        var local=card.GetGlobalTransform().AffineInverse();
        var frame=card.GetNodeOrNull<Control>("%Frame");
        if(frame!=null && frame.Size.X>0 && frame.Size.Y>0)
        {
            rect=(local*frame.GetGlobalTransform())*new Rect2(Vector2.Zero,frame.Size);
            var cost=card.GetNodeOrNull<Control>("%EnergyIcon");
            if(cost!=null && cost.Visible && cost.Size.X>0 && cost.Size.Y>0)
                rect=rect.Merge((local*cost.GetGlobalTransform())*new Rect2(Vector2.Zero,cost.Size));
        }
        if(rect.Size.X<=0 || rect.Size.Y<=0)return;
        card.Scale=Vector2.One*(.95f*Math.Min(area.X/rect.Size.X,area.Y/rect.Size.Y));
        card.Position+=area/2-card.GetTransform()*rect.GetCenter();
    }
}
