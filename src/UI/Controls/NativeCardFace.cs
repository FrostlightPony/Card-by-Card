using System;
using System.Collections.Generic;
using System.Text.Json;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace CombatStatistics.UI;

internal sealed class NativeCardFace(CardModel? model,Texture2D? portrait=null,DeckCardSnapshot? recorded=null)
{
    private static PackedScene? scene;
    // Earlier game builds only supply the normal portrait in UpdateVisuals.
    private static readonly System.Reflection.PropertyInfo? BigPortrait=typeof(CardModel).GetProperty("BigPortrait");

    internal bool HasKnownPortrait=>portrait!=null || model!=null && MetricPresentation.GameCard(model);

    // Only a matching model can supply upgrade previews and keyword explanations.
    private CardModel? Previewable=>recorded==null?model:null;
    internal bool IsUpgraded=>Previewable?.IsUpgraded==true;
    internal bool CanPreviewUpgrade=>Previewable is {IsUpgradable:true} or {IsUpgraded:true};
    internal IEnumerable<IHoverTip> HoverTips=>Previewable?.HoverTips??[];
    private bool ShowUpgrade {get;init;}

    internal NativeCardFace Preview(bool upgraded,Texture2D? art)
    {
        if(model==null)return this;
        if(recorded!=null)return new((CardModel)model.MutableClone(),portrait,recorded);
        var card=PreviewModel(model,upgraded);
        var image=MetricPresentation.GameCard(card)?BigPortrait?.GetValue(card) as Texture2D:art??portrait;
        return new(card,image){ShowUpgrade=upgraded};
    }

    private static CardModel PreviewModel(CardModel original,bool upgraded)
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

    internal static NativeCardFace? Restore(DeckCardSnapshot row)
    {
        var art=row.ExternalModel?MetricPresentation.RecordedCardArt(row,row.CardId):null;
        // A translation cannot tell us whether a generated card's values changed.
        if(row.ExternalModel && row.Name.Length>0 && row.DescriptionText.Length>0 &&
            !string.Equals(row.NameLanguage,LocManager.Instance?.Language,StringComparison.OrdinalIgnoreCase))
            return new(null,art,row);
        try
        {
            if(RestoreModel(row,art) is {} face)return face;
        }
        catch(Exception error) when(row.ExternalModel)
        {
            GD.PushWarning("[CombatStatistics] Using archived card "+row.CardId+": "+error.Message);
        }
        return row.ExternalModel && row.Name.Length>0?new(null,art,row):null;
    }

    private static NativeCardFace? RestoreModel(DeckCardSnapshot row,Texture2D? art)
    {
        if(row.CardId.Length==0 || row.CardId=="CARD.MAD_SCIENCE" && row.NativeCardJson.Length==0)return null;
        int separator=row.CardId.IndexOfAny(['.',':']);
        var id=new ModelId("CARD",row.CardId[(separator+1)..]);
        if(ModelDb.GetByIdOrNull<CardModel>(id)==null)return null;
        SerializableCard? snapshot=row.NativeCardJson.Length==0?null:
            JsonSerializer.Deserialize<SerializableCard>(row.NativeCardJson,JsonSerializationUtility.Options);
        if(snapshot!=null && snapshot.Id!=id)return null;
        var model=CardModel.FromSerializable(snapshot??new SerializableCard {Id=id,CurrentUpgradeLevel=Math.Max(0,row.UpgradeLevel)});
        if(model is Wither wither && row.DisplayLevel is >0 and <=100)
            for(int i=Game.DeckCapture.DisplayLevel(wither);i<row.DisplayLevel;i++)wither.FakeUpgrade();
        if(model is MadScience science && (science.Type==CardType.None || science.TinkerTimeRider==TinkerTime.RiderEffect.None))return null;
        if(!row.ExternalModel)return new(model);
        var language=LocManager.Instance?.Language;
        var title=model.Title;
        if(row.HasTitleConflict(language,title) || GameLabels.HasPortraitConflict(row,model.Portrait) ||
            row.SourceMod is {Length:>0} mod && mod!=model.GetType().Assembly.GetName().Name ||
            row.DefinitionId is {Length:>0} definition && definition!=Game.CardDefinitionFingerprint.Read(model,row.VariantKey))return null;
        bool costChanged=row.RecordedEnergyCost is {Length:>0} cost &&
            cost!=(model.EnergyCost.CostsX?"X":model.EnergyCost.GetWithModifiers(CostModifiers.Local).ToString());
        if(!costChanged && !row.HasFaceConflict(language,title,model.GetDescriptionForPile(PileType.Deck)))return new(model,art);

        // Combat modifiers can change a generated card's text without changing its
        // SerializableCard. Only borrow the frame when the saved identity still matches.
        if(art==null || row.Name.Length==0 || row.Name!=title || !string.Equals(language,row.NameLanguage,StringComparison.OrdinalIgnoreCase) ||
            row.Type!=model.Type.ToString() || row.UpgradeLevel!=model.CurrentUpgradeLevel)return null;
        return new(model,art,row);
    }

    // The scene can show a snapshot without subscribing to a missing or reused card ID.
    // The archive has a type, but no reliable card pool or rarity.
    private static void SetArchivedFrame(NCard card,DeckCardSnapshot row)
    {
        var pool=ModelDb.CardPool<ColorlessCardPool>();
        string shape=row.Type switch { nameof(CardType.Attack)=>"attack", nameof(CardType.Power)=>"power", _=>"skill" };
        const string folder="res://images/atlases/ui_atlas.sprites/card/";
        var frame=card.GetNode<TextureRect>("%Frame");
        frame.Texture=GD.Load<Texture2D>(folder+"card_frame_"+shape+"_s.tres");
        frame.Material=pool.FrameMaterial;
        frame.Show();
        var border=card.GetNode<TextureRect>("%PortraitBorder");
        border.Texture=GD.Load<Texture2D>(folder+"card_portrait_border_"+shape+"_s.tres");
        border.Show();
        var banner=GD.Load<Material>("res://materials/cards/banners/card_banner_common_mat.tres");
        border.Material=banner;
        card.GetNode<TextureRect>("%TitleBanner").Material=banner;
        card.GetNode<Control>("%TypePlaque").Material=banner;
        card.GetNode<Control>("%AncientBanner").Hide();
        card.GetNode<Control>("%StarIcon").Hide();
        card.GetNode<TextureRect>("%EnergyIcon").Texture=GD.Load<Texture2D>(pool.EnergyIconPath);
        var cost=card.GetNode<MegaLabel>("%EnergyLabel");
        cost.AddThemeColorOverride("font_color",StsColors.cream);
        cost.AddThemeColorOverride("font_outline_color",pool.EnergyOutlineColor);
        card.GetNode<MegaLabel>("%TitleLabel").SetTextAutoSize(row.Name);
        card.GetNode<MegaLabel>("%TypeLabel").SetTextAutoSize(DeckView.TypeLabel(row.Type));
    }

    internal NCard Create(Control parent)
    {
        // Gameplay's shared pool can retain a previous locale's font overrides.
        scene??=GD.Load<PackedScene>("res://scenes/cards/card.tscn");
        var card=scene.Instantiate<NCard>();
        try
        {
            card.Name="NativeCard";
            card.MouseBehaviorRecursive=Control.MouseBehaviorRecursiveEnum.Disabled;
            parent.AddChild(card);
            card.Visibility=ModelVisibility.Visible;
            if(model==null)SetArchivedFrame(card,recorded!);
            else
            {
                card.Model=model;
                card.UpdateVisuals(PileType.Deck,CardPreviewMode.None);
                if(ShowUpgrade)card.ShowUpgradePreview();
            }
            if(model==null || portrait!=null)
                card.GetNode<TextureRect>("%Portrait").Texture=portrait??CombatReportOverlay.UiTexture("images/atlases/card_atlas.sprites/beta.tres");
            if(recorded!=null)
            {
                // Never pass arbitrary BBCode from an imported archive to the native label.
                if(model==null || recorded.DescriptionText.Length>0)
                {
                    var text=RoomPage.CardDescriptionText(recorded.DescriptionText).Replace("[","[lb]");
                    card.GetNode<MegaRichTextLabel>("%DescriptionLabel").SetTextAutoSize("[center]"+text+"[/center]");
                }
                var energy=card.GetNode<TextureRect>("%EnergyIcon");
                energy.Visible=recorded.RecordedEnergyCost is {Length:>0};
                if(energy.Visible)card.GetNode<MegaLabel>("%EnergyLabel").SetTextAutoSize(recorded.RecordedEnergyCost!);
            }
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
            // A missing cost must not enlarge the archived card beside its neighbors.
            if(cost!=null && (cost.Visible || card.Model==null) && cost.Size.X>0 && cost.Size.Y>0)
                rect=rect.Merge((local*cost.GetGlobalTransform())*new Rect2(Vector2.Zero,cost.Size));
        }
        if(rect.Size.X<=0 || rect.Size.Y<=0)return;
        card.Scale=Vector2.One*(.95f*Math.Min(area.X/rect.Size.X,area.Y/rect.Size.Y));
        card.Position+=area/2-card.GetTransform()*rect.GetCenter();
    }
}
