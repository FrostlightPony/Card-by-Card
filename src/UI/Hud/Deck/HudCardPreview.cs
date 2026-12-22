using System;
using CombatStatistics.Game;
using CombatStatistics.Core;
using MegaCrit.Sts2.Core.Localization;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;

namespace CombatStatistics.UI;

internal sealed class HudCardPreview
{
    private readonly Control panel=new() {Name="DeckWindowPreview",Visible=false,ZIndex=1,
        MouseBehaviorRecursive=Control.MouseBehaviorRecursiveEnum.Disabled};
    private Control? hovered;
    private ulong since;

    internal HudCardPreview(CanvasLayer layer,Theme theme)
    {
        panel.Theme=theme;
        layer.AddChild(panel);
    }

    private void Hide()
    {
        hovered=null;
        if(!panel.Visible)return;
        panel.Hide();
        foreach(var child in panel.GetChildren()){panel.RemoveChild(child);child.QueueFree();}
    }

    internal void Update(Control? row,Rect2 owner,Vector2 viewport,ulong now,DeckCardRow? ranked=null)
    {
        if(row==null || !row.IsVisibleInTree()){Hide();return;}
        if(row!=hovered)
        {
            Hide();
            hovered=row;
            since=now;
        }
        if(panel.Visible || now-since<450)return;
        float width=Math.Min(228,Math.Min(viewport.X*.36f,viewport.Y*.44f));
        var size=new Vector2(width,width*1.42f);
        float x=owner.End.X+6+width<=viewport.X?owner.End.X+6:owner.Position.X-width-6;
        panel.Position=new Vector2(x,row.GetGlobalRect().Position.Y-18)
            .Clamp(Vector2.Zero,(viewport-size).Max(Vector2.Zero));
        panel.Size=size;
        panel.Show();
        if(ranked!=null)
        {
            try
            {
                if(NativeCardFace.FromRecord(panel,ranked,LocManager.Instance?.Language)!=null)return;
            }
            catch(Exception) { /* The recorded model may be unavailable in this session. */ }
            var fallback=new HudFrame();
            panel.AddChild(fallback);
            fallback.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var body=new VBoxContainer();
            fallback.AddChild(body);
            if(GameLabels.ArchivedPortrait(ranked) is {} art)
                body.AddChild(new TextureRect {Texture=art,CustomMinimumSize=new(0,size.Y*.38f),
                    ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered});
            body.AddChild(new Label {Text=ranked.Name+"\n"+StringHelper.StripBbCode(ranked.DescriptionText),
                AutowrapMode=TextServer.AutowrapMode.WordSmart});
            return;
        }
        var live=(HudCardRow)row;
        var entry=live.Entry;
        var card=entry.Card;
        try
        {
            // Previewing an isolated model leaves the card in its original pile.
            var preview=NativeCardFace.Create(panel,CardModel.FromSerializable(card.ToSerializable()));
            if(preview.GetNodeOrNull<TextureRect>("%Portrait") is {} picture && LiveDeck.Portrait(card) is {} art)
                picture.Texture=art;
        }
        catch(Exception)
        {
            var frame=new HudFrame();
            panel.AddChild(frame);
            frame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            string title=entry.Name;
            try {title+="\n"+StringHelper.StripBbCode(card.GetDescriptionForPile(live.Pile));}
            catch(Exception) { /* Some community cards only supply a title outside combat. */ }
            frame.AddChild(new Label {Text=title,AutowrapMode=TextServer.AutowrapMode.WordSmart});
        }
    }

}
