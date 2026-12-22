using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Game;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed class HudDeck(CombatReportOverlay overlay)
{
    internal readonly LiveDeck liveDeck=new();
    internal readonly Button deckWindowToggle=new() {Name="ToggleDeckWindow",ToggleMode=true,SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
    internal readonly HudFrame deckWindow=new() {Name="LiveDeckWindow",Visible=false,MouseFilter=Control.MouseFilterEnum.Pass};
    internal readonly HBoxContainer deckHeading=new() {Name="LiveDeckHeader",MouseFilter=Control.MouseFilterEnum.Stop,
        MouseDefaultCursorShape=Control.CursorShape.Move};
    internal readonly Label deckWindowTitle=new() {Name="LiveDeckTitle",
        MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly OptionButton deckPlayerPicker=ReportSortPicker.Create("DeckPlayerPicker",hud:true);
    private readonly TextureRect deckOwnerPortrait=new() {Name="DeckWindowPortrait",CustomMinimumSize=new Vector2(31,23),
        ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter=Control.MouseFilterEnum.Ignore};
    private Player? selectedDeckPlayer;
    private string deckPlayersSignature="";
    private readonly GridContainer deckWindowCards=new() {Name="LiveDeckCards",MouseFilter=Control.MouseFilterEnum.Ignore};
    internal readonly ScrollContainer deckScroll=HudWorkspace.HudContentScroll("DeckWindowScroll");
    internal readonly Button deckHide=HudWorkspace.HudClose("HideDeckWindow");
    internal OptionButton? deckOrder;
    private DeckDisplayTools deckDisplay=null!;
    private bool mergedLiveDeck;
    internal bool deckLayoutDirty=true;
    internal HudWindowPlacement deckPlacement=null!;
    private ulong nextDeckDock;
    internal void InvalidatePosition()=>nextDeckDock=0;
    private Vector2 deckDock;

    internal void InitializeDeckWindow()
    {
        overlay.layer.AddChild(deckWindow);
        deckWindow.Theme=overlay.reportTheme;
        var column=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        column.AddThemeConstantOverride("separation",3);
        deckWindow.AddChild(column);
        column.AddChild(deckHeading);
        deckHeading.AddChild(deckPlayerPicker);
        deckPlayerPicker.GetPopup().Theme=overlay.reportTheme;
        deckPlayerPicker.FocusMode=Control.FocusModeEnum.None;
        deckPlayerPicker.ClipText=true;
        deckPlayerPicker.CustomMinimumSize=new Vector2(39,31);
        deckPlayerPicker.AddThemeIconOverride("arrow",new GradientTexture2D {Width=1,Height=1,
            Gradient=new Gradient {Colors=[Colors.Transparent,Colors.Transparent]}});
        deckPlayerPicker.AddThemeConstantOverride("arrow_margin",0);
        deckPlayerPicker.AddChild(deckOwnerPortrait);
        deckOwnerPortrait.AnchorTop=deckOwnerPortrait.AnchorBottom=.5f;
        deckOwnerPortrait.OffsetLeft=4;
        deckOwnerPortrait.OffsetRight=35;
        deckOwnerPortrait.OffsetTop=-11.5f;
        deckOwnerPortrait.OffsetBottom=11.5f;
        deckPlayerPicker.ItemSelected+=index=>
        {
            if(index<0 || index>=deckPlayerPicker.ItemCount)return;
            string id=deckPlayerPicker.GetItemMetadata((int)index).AsString();
            selectedDeckPlayer=RunManager.Instance.DebugOnlyGetState()?.Players.FirstOrDefault(p=>GameCapture.PlayerId(p)==id);
            deckPlayerPicker.Text="";
            deckPlayerPicker.Icon=null;
            deckOwnerPortrait.Texture=selectedDeckPlayer?.Character.IconTexture;
            deckLayoutDirty=true;
            overlay.Hud.InvalidateRestHeader();
        };
        deckHeading.AddChild(deckWindowTitle);
        deckDisplay=new DeckDisplayTools(deckHeading,overlay.DeckLinks.SetDeckDisplay);
        deckHeading.AddChild(deckHide);
        column.AddChild(deckScroll);
        deckScroll.AddChild(deckWindowCards);
        deckWindowToggle.Toggled+=on=>overlay.Hud.ToggleCategory(HudCategory.Cards,on);
        deckHide.Pressed+=()=>SetDeckWindow(false);
        deckPlacement=overlay.Hud.BindHudWindow(HudWindow.Deck,deckWindow,deckHeading,(x,y)=>
        {
            overlay.preferences.DeckWindowLeft=x;
            overlay.preferences.DeckWindowTop=y;
            nextDeckDock=0;
            ModRuntime.SavePreferences(overlay.preferences);
        });
        overlay.BindTheme(()=>
        {
            deckWindow.RefreshStyle();
            deckWindowTitle.ThemeTypeVariation="ReportAccent";
            deckLayoutDirty=true;
        });
        UpdateDeckWindowLabels();
    }

    internal void UpdateDeckWindowLabels()
    {
        overlay.Hud.UpdatePaneSwitch(HudWindow.Deck);
        deckHide.AccessibilityName=ModText.Get("miniWindow.hideDeck");
        ReportHints.Set(deckHide,deckHide.AccessibilityName);
    }

    internal static readonly string[] DeckSorts=["","type","cost","name","copies"];
    internal static string DeckSortLabel(string key)=>key=="copies"?ModText.Get("hud.copies"):
        GameLabels.NativeTerm("gameplay_ui",key switch {"type"=>"SORT_TYPE","cost"=>"SORT_COST","name"=>"SORT_ALPHABET",_=>"SORT_OBTAINED"});
    private void SetDeckWindow(bool enabled)
    {
        overlay.Hud.ChangePaneVisibility(HudWindow.Deck,enabled);
        if(enabled)return;
        deckWindow.Hide();
        deckPlacement.Cancel();
        ClearDeckRows();
        liveDeck.Watch(null);
    }

    private void DrawDeckWindow(Vector2 viewport)
    {
        ClearDeckRows();
        deckDisplay.Update(overlay.preferences.CompactDeck,overlay.preferences.MergeDeckCards);
        IEnumerable<LiveDeck.Entry> ordered=overlay.preferences.DeckWindowSort switch
        {
            "copies"=>liveDeck.Cards.OrderByDescending(e=>e.Count),
            "type"=>liveDeck.Cards.OrderBy(e=>e.Card.Type),
            "cost"=>liveDeck.Cards.OrderBy(e=>e.Card.EnergyCost.GetResolved()),
            "name"=>liveDeck.Cards.OrderBy(e=>e.Name,StringComparer.Create(LocManager.Instance.CultureInfo,false)),
            _=>liveDeck.Cards
        };
        deckWindowTitle.Text=GameLabels.CardCount(liveDeck.Total);
        deckWindowTitle.AccessibilityName=GameLabels.Deck+" · "+deckWindowTitle.Text;
        var visible=overlay.preferences.Hud.Panes[HudWindow.Deck].Slice(ordered).ToList();
        int count=visible.Count;
        int rowsPerColumn=Math.Clamp((int)(viewport.Y*.22f/27),5,9);
        int maxColumns=Math.Max(1,(int)(viewport.X*.40f/146));
        bool compact=overlay.preferences.CompactDeck;
        bool dense=compact || count>18*maxColumns;
        int gap=dense?6:12;
        float cellMin=compact?91:dense?108:124;
        float gridWidth=Math.Max(cellMin,viewport.X*.40f-22);
        if(dense)maxColumns=Math.Max(1,(int)((gridWidth+gap)/(cellMin+gap)));
        if(compact)rowsPerColumn=12;
        int columns=Math.Clamp((count+rowsPerColumn-1)/rowsPerColumn,1,maxColumns);
        int rows=(count+columns-1)/columns;
        int size=compact || rows>20?16:rows>11?18:20;
        int artHeight=size+3;
        var font=deckWindowTitle.GetThemeFont("font");
        float longest=visible.Select(e=>font.GetStringSize(e.Name,fontSize:size).X+HudCardRow.CopiesWidth(font,e.Count,size)).DefaultIfEmpty().Max();
        float maxCell=(gridWidth-gap*(columns-1))/columns;
        float cellWidth=Math.Clamp(longest+artHeight*1.4f+5,cellMin,Math.Max(cellMin,Math.Min(compact?152:250,maxCell)));
        deckWindowCards.Columns=columns;
        deckWindowCards.AddThemeConstantOverride("h_separation",gap);
        deckWindowCards.AddThemeConstantOverride("v_separation",compact?0:2);
        foreach(var entry in visible)HudCardRow.Add(deckWindowCards,entry,cellWidth,size,PileType.Deck);
        deckWindow.ResetSize();
        deckLayoutDirty=false;
    }

    internal void UpdateDeckWindow(Vector2 viewport,ulong now,bool resized,bool languageChanged)
    {
        var owner=overlay.Hud.ShowsPane(HudWindow.Deck) && HistoryPage.HasLiveReport?DeckPlayer():null;
        bool ownerChanged=!ReferenceEquals(owner,liveDeck.Owner);
        if(owner==null && ownerChanged)ClearDeckRows();
        liveDeck.Watch(owner);
        if(owner==null || overlay.hideSpectatorWindows || NCapstoneContainer.Instance?.CurrentCapstoneScreen is NDeckViewScreen)
        {
            deckWindow.Hide();
            deckPlacement.Cancel();
            return;
        }
        bool showing=!deckWindow.Visible;
        deckWindow.Show();
        // Keep the roster check on the existing dock timer. Selection and layout
        // changes still update immediately, independently of card changes.
        if(showing || resized || ownerChanged || languageChanged || deckLayoutDirty || now>=nextDeckDock)
            UpdateDeckPlayerPicker(owner);
        bool merge=overlay.preferences.MergeDeckCards;
        if(liveDeck.Refresh(languageChanged || showing || merge!=mergedLiveDeck,merge) || showing || resized || deckLayoutDirty)
        {
            mergedLiveDeck=merge;
            DrawDeckWindow(viewport);
        }
        overlay.Hud.SizeHudWindow(HudWindow.Deck,deckWindow,deckScroll,deckWindowCards,viewport);
        var group=overlay.Hud.Group(HudWindow.Deck);
        var fit=group.Width!=null || group.Height!=null?1f:
            Math.Min(1f,Math.Min((viewport.X-8)/Math.Max(1,deckWindow.Size.X),viewport.Y*.72f/Math.Max(1,deckWindow.Size.Y)));
        HudWindowPlacement.ScaleToFit(deckWindow,viewport,fit*group.Zoom);
        if(showing || resized || now>=nextDeckDock)
        {
            nextDeckDock=now+500;
            deckDock=DefaultDeckDock(viewport);
        }
        deckPlacement.Place(viewport,deckDock,overlay.preferences.DeckWindowLeft,overlay.preferences.DeckWindowTop);
    }

    internal Player? DeckPlayer()
    {
        var players=RunManager.Instance.DebugOnlyGetState()?.Players;
        if(selectedDeckPlayer!=null && players?.Contains(selectedDeckPlayer)!=true)selectedDeckPlayer=null;
        return selectedDeckPlayer??LiveDeck.LocalPlayer();
    }

    private void UpdateDeckPlayerPicker(Player owner)
    {
        var players=RunManager.Instance.DebugOnlyGetState()?.Players;
        if(players==null || deckPlayerPicker.GetPopup().Visible)return;
        var roster=ModRuntime.Current?.Players;
        var names=players.Select(p=>
        {
            var record=roster?.Find(r=>r.Id==GameCapture.PlayerId(p));
            return record!=null?MemberName(roster!,record):p.Creature.Name;
        }).ToArray();
        var captions=names.Select((name,i)=>names.Count(n=>n==name)>1?"#"+(i+1)+" "+name:name).ToArray();
        string signature=string.Join("|",players.Select((p,i)=>GameCapture.PlayerId(p)+":"+p.Character.Id+":"+captions[i]));
        int selected=players.ToList().IndexOf(owner);
        if(signature==deckPlayersSignature && selected==deckPlayerPicker.Selected &&
            selected>=0 && deckPlayerPicker.AccessibilityName==captions[selected])return;
        if(signature!=deckPlayersSignature)
        {
            deckPlayersSignature=signature;
            deckPlayerPicker.Clear();
            for(int i=0;i<players.Count;i++)
                ReportSortPicker.AddChoice(deckPlayerPicker,GameCapture.PlayerId(players[i]),captions[i],overlay.CharacterPortrait(players[i].Character.Id.ToString()));
        }
        if(selected>=0)
        {
            deckPlayerPicker.Select(selected);
            deckPlayerPicker.Text="";
            deckPlayerPicker.Icon=null;
            deckOwnerPortrait.Texture=players[selected].Character.IconTexture;
            deckPlayerPicker.AccessibilityName=captions[selected];
            ReportHints.Set(deckPlayerPicker,captions[selected]);
        }
        deckPlayerPicker.Disabled=players.Count<2;
    }

    internal Vector2 DefaultDeckDock(Vector2 viewport)
    {
        var dock=new Vector2(12,viewport.Y*.14f);
        var ui=NRun.Instance?.GlobalUi;
        if(overlay.preferences.DeckWindowLeft!=null || ui==null)return dock;
        if(ui.TopBar?.Pause is {} pause && pause.IsVisibleInTree())
            dock.Y=(pause.GetGlobalTransformWithCanvas()*new Rect2(Vector2.Zero,pause.Size)).End.Y+9;
        if(ui.MultiplayerPlayerContainer is {} party && party.IsVisibleInTree())
        foreach(var member in party.FindChildren("*","",true,false).OfType<NMultiplayerPlayerState>())
        {
            if(!member.IsVisibleInTree())continue;
            var rect=member.GetGlobalTransformWithCanvas()*new Rect2(Vector2.Zero,member.Size);
            if(rect.End.X>0 && rect.End.X<viewport.X*.45f && rect.End.Y>dock.Y && rect.Position.Y<dock.Y+deckWindow.Size.Y)
                dock.X=Math.Max(dock.X,rect.End.X+10);
        }
        if(ui.RelicInventory is {} relics && relics.IsVisibleInTree())
        foreach(var holder in relics.GetChildren().OfType<NRelicInventoryHolder>())
        {
            if(!holder.IsVisibleInTree())continue;
            var rect=holder.GetGlobalTransformWithCanvas()*new Rect2(Vector2.Zero,holder.Size);
            if(new Rect2(dock,deckWindow.Size*deckWindow.Scale).Intersects(rect))
                dock.Y=Math.Max(dock.Y,rect.End.Y+8);
        }
        return dock;
    }

    private void ClearDeckRows()
    {
        foreach(var old in deckWindowCards.GetChildren()){deckWindowCards.RemoveChild(old);old.QueueFree();}
    }
}
