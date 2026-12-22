using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;

namespace CombatStatistics.UI;

internal sealed partial class ReportInspection
{
    // The grid may recycle its cells. Resolve the snapshot only on right click.
    private sealed record Inspectable(string Kind,Func<AbstractModel?> Resolve,Texture2D? Art=null,
        string? Title=null,decimal? Amount=null,PotionSnapshot? Potion=null,
        Func<DeckCardSnapshot?>? Snapshot=null,IEnumerable<DeckCardSnapshot>? Versions=null);
    private static readonly ConditionalWeakTable<Control,Inspectable> inspectionTargets=new();
    private sealed record InspectionPage(AbstractModel? Model,Inspectable Entry,DeckCardSnapshot? Card);
    internal ColorRect? inspecting;
    private Control? inspectionFocus;
    private readonly List<(Inspectable Entry,DeckCardSnapshot? Card)> inspectionPages=[];
    private InspectionPage? currentPage;
    private int inspectionIndex;
    private bool previewUpgrade;
    private Vector2 inspectionSize;

    internal static string InspectHint(Control tile)=>inspectionTargets.TryGetValue(tile,out var entry)?
        ModText.Get(entry.Kind=="CARD"?"common.inspectCard":"common.inspectItem"):"";

    internal static void BindCardInspection(Control target,Control tile,Func<CardModel?> model,Func<DeckCardSnapshot?> snapshot)=>
        BindInspection(target,tile,new("CARD",model,Snapshot:snapshot));

    internal static void BindSourceInspection(Control target,string id,DeckCardSnapshot? card=null,
        Control? tile=null,Texture2D? art=null,string? title=null,decimal? amount=null,
        IEnumerable<DeckCardSnapshot>? versions=null)
    {
        int split=id.IndexOfAny(['.',':']);
        if(split<=0)return;
        string kind=id[..split];
        if(kind=="CARD")
        {
            if(card==null || card.UpgradeLevel<0 || card.CardId!=id)return;
            BindInspection(target,tile??target,new(kind,()=>null,art,Snapshot:()=>card,Versions:versions));
        }
        else if(kind is "RELIC" or "POTION" or "ORB" or "ENCHANTMENT")
            BindInspection(target,tile??target,new(kind,()=>RoomPage.RoomModel(id),art,title,amount));
        else return;
        if(target.MouseFilter==Control.MouseFilterEnum.Ignore)target.MouseFilter=Control.MouseFilterEnum.Pass;
        if(target is Button {ToggleMode:true} button)
            button.Toggled+=_=>ReportHints.AppendAction(target,InspectHint(tile??target));
        ReportHints.AppendAction(target,InspectHint(tile??target));
    }

    // The same slot can be empty, filled, or a used potion on the next turn.
    // Register its input handler once and replace only the current snapshot.
    internal static void SetPotionInspection(ReportPotionSlot slot,PotionSnapshot? potion)
    {
        if(potion==null || potion.Id.Length==0)
        {
            inspectionTargets.Remove(slot);
            if(slot.HasMeta("inspect_kind"))slot.RemoveMeta("inspect_kind");
            return;
        }
        if(!inspectionTargets.TryGetValue(slot,out var entry) || entry.Potion!=potion)
        {
            inspectionTargets.AddOrUpdate(slot,new("POTION",()=>RoomPage.RoomModel(potion.Id),Potion:potion));
            slot.SetMeta("inspect_kind","POTION");
        }
        ReportHints.AppendAction(slot,InspectHint(slot));
    }

    private static void BindInspection(Control target,Control tile,Inspectable binding)
    {
        inspectionTargets.Add(tile,binding);
        target.SetMeta("inspect_kind",binding.Kind);
        BindInspectionInput(target,tile);
    }

    internal static void BindInspectionInput(Control target,Control tile)
    {
        target.GuiInput+=input=>
        {
            if(input is not InputEventMouseButton {ButtonIndex:MouseButton.Right} click ||
                !inspectionTargets.TryGetValue(tile,out _))return;
            target.AcceptEvent();
            if(!click.Pressed && new Rect2(Vector2.Zero,target.Size).HasPoint(click.Position))
                CombatReportOverlay.Current?.Inspection.InspectObject(tile);
        };
    }

    private void InspectObject(Control selected)
    {
        if(!overlay.opened || inspecting!=null || overlay.PickerIsOpen() || overlay.Settings.iconStyleDialog!=null ||
            NGame.Instance?.InspectCardScreen?.Visible==true || !overlay.panel.IsAncestorOf(selected) ||
            !inspectionTargets.TryGetValue(selected,out var original))return;

        inspectionPages.Clear();
        int index=-1;
        if(original.Versions!=null)
        {
            var group=original with {Art=null,Versions=null,Snapshot=null};
            foreach(var card in original.Versions.Where(c=>c.UpgradeLevel>=0).DistinctBy(c=>(CardIdentity.Face(c),c.RecordedEnergyCost)))
                inspectionPages.Add((group,card));
            if(inspectionPages.Count>0)index=0;
        }
        else foreach(var child in selected.GetParent().GetChildren())
        {
            if(child is not Control tile || !tile.IsVisibleInTree() || !inspectionTargets.TryGetValue(tile,out var entry) ||
                entry.Kind!=original.Kind || entry.Versions!=null)continue;
            if(tile==selected)index=inspectionPages.Count;
            inspectionPages.Add((entry,entry.Snapshot?.Invoke()));
        }
        if(index<0){inspectionPages.Clear();return;}
        inspectionFocus=overlay.tree.Root.GuiGetFocusOwner();
        overlay.hints.Tick(overlay.tree.Root,suppressed:true);
        var backdrop=inspecting=new ColorRect {Name="ReportViewer",MouseFilter=Control.MouseFilterEnum.Stop,
            Color=ReportPalette.WithOpacity(ReportPalette.TooltipShadow,.62f),Theme=overlay.reportTheme};
        overlay.layer.AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        backdrop.GuiInput+=ev=>
        {
            if(ev is InputEventMouseButton {Pressed:true,ButtonIndex:MouseButton.Left or MouseButton.Right})
            {
                backdrop.AcceptEvent();
                FinishInspection();
            }
        };
        ShowInspection(index);
    }

    // Only the visible face needs a game object. A generated family can contain
    // a distinct serialized model for every play in the run.
    private static InspectionPage? ResolvePage(Inspectable entry,DeckCardSnapshot? card)
    {
        AbstractModel? model=null;
        try
        {
            model=entry.Resolve();
            if(model==null && card is {UpgradeLevel:>=0})
                model=NativeCardFace.Restore(card,LocManager.Instance?.Language);
        }
        catch(Exception error)
        {
            GD.PushWarning("[CombatStatistics] Cannot restore inspection target: "+error.Message);
        }
        if(model==null && (card==null || card.UpgradeLevel<0 ||
            card.Name.Length==0 && card.DescriptionText.Length==0 && card.PortraitHash.Length==0))return null;
        return new(model,entry,card);
    }

    private void ShowInspection(int index,bool reset=true)
    {
        if(inspecting==null)return;
        try
        {
            inspectionIndex=(index+inspectionPages.Count)%inspectionPages.Count;
            var (entry,card)=inspectionPages[inspectionIndex];
            if(reset)currentPage=ResolvePage(entry,card);
            if(currentPage is not {} page){FinishInspection();return;}
            if(reset)previewUpgrade=page.Model is CardModel {IsUpgraded:true};
            inspectionSize=overlay.tree.Root.GetVisibleRect().Size;
            HudRankings.ClearHudRows(inspecting);
            try { DrawInspection(inspecting,page,inspectionSize); }
            catch(Exception error) when(page.Model is CardModel && page.Card!=null)
            {
                GD.PushWarning("[CombatStatistics] Using recorded card face: "+error.Message);
                HudRankings.ClearHudRows(inspecting);
                previewUpgrade=false;
                currentPage=page with {Model=null};
                DrawInspection(inspecting,currentPage,inspectionSize);
            }
        }
        catch(Exception error)
        {
            GD.PushWarning("[CombatStatistics] Cannot inspect object: "+error);
            FinishInspection();
        }
    }

    internal bool HandleInspectionKey(Key key)
    {
        if(key==Key.Escape){FinishInspection();return true;}
        if(overlay.tree.Root.GuiGetFocusOwner() is LineEdit)return false;
        if(key is not (Key.Left or Key.Right))return false;
        if(inspectionPages.Count>1)ShowInspection(inspectionIndex+(key==Key.Left?-1:1));
        return true;
    }

    internal bool InspectionActive()
    {
        if(inspecting==null)return false;
        if(!overlay.opened || !GodotObject.IsInstanceValid(inspecting)){FinishInspection();return false;}
        if(overlay.tree.Root.GetVisibleRect().Size!=inspectionSize)ShowInspection(inspectionIndex,false);
        var hovered=overlay.tree.Root.GuiGetHoveredControl();
        overlay.hints.Tick(overlay.tree.Root,suppressed:hovered==null || inspecting==null || !inspecting.IsAncestorOf(hovered));
        return true;
    }

    private void FinishInspection()
    {
        if(inspecting is {} modal && GodotObject.IsInstanceValid(modal))
        {
            modal.Hide();
            modal.QueueFree();
        }
        overlay.hints.Tick(overlay.tree.Root,suppressed:true);
        inspecting=null;
        currentPage=null;
        inspectionPages.Clear();
        if(GodotObject.IsInstanceValid(inspectionFocus) && inspectionFocus!.IsVisibleInTree())inspectionFocus.GrabFocus();
        inspectionFocus=null;
    }
}
