using System;
using System.Collections.Generic;
using CombatStatistics.Application.Reports;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace CombatStatistics.UI;

// Live and archived inventories share slot lifetime, square sizing and overflow.
internal sealed class ReportPotionBar
{
    private readonly ReportNavigationStrip strip;
    private readonly List<ReportPotionSlot> slots=[];
    private readonly bool fillHeight;
    private readonly bool inspectable;
    private int minimumVisibleSlots;
    private float opacity=1;
    internal PanelContainer Root=>strip.Root;

    internal ReportPotionBar(string name,bool fillHeight=false,bool inspectable=false)
    {
        this.fillHeight=fillHeight;
        this.inspectable=inspectable;
        strip=new(name,gap:4,showScrollbar:true);
        Root.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        if(fillHeight)
        {
            // Let the parent row determine height, rather than letting the slot
            // minimum size feed back into that row's height on the next layout.
            strip.Scroll.VerticalScrollMode=ScrollContainer.ScrollMode.ShowNever;
            strip.Scroll.GetHScrollBar().VisibilityChanged+=SizeSlots;
        }
        strip.Scroll.Resized+=SizeSlots;
    }

    internal void SetLive(IReadOnlyList<PotionModel?> potions,int capacity)
    {
        Resize(capacity);
        for(int i=0;i<slots.Count;i++)slots[i].SetPotion(i<potions.Count?potions[i]:null,i+1);
    }

    internal void SetRecorded(IReadOnlyList<PotionProjection.Slot> potions,string? context=null,
        string? usedContext=null,string? acquiredContext=null,int visibleSlots=9)
    {
        minimumVisibleSlots=Math.Min(visibleSlots,potions.Count);
        // When all slots fit, let their minimum width drive the header. An automatic
        // scrollbar would repeatedly change both the slot height and the requested width.
        if(fillHeight)strip.Scroll.HorizontalScrollMode=potions.Count<=visibleSlots
            ?ScrollContainer.ScrollMode.Disabled:ScrollContainer.ScrollMode.Auto;
        Resize(potions.Count);
        for(int i=0;i<slots.Count;i++)
        {
            var slot=potions[i];
            string? hint=slot.Used?usedContext:context;
            if(slot.UsedRounds is {Length:>0} rounds)
                hint=rounds[0]<=0?ModText.Get("potions.usedInCombat"):
                    rounds.Length==1?ModText.Get("potions.usedInRound",rounds[0]):
                    ModText.Get("potions.usedInTurns",string.Join(", ",rounds));
            if(slot.Acquired && acquiredContext!=null)hint=string.IsNullOrEmpty(hint)?acquiredContext:hint+"\n"+acquiredContext;
            if(inspectable && slot.Potion?.CommandIssuer!=null)
                hint=CardEventGroups.Join(hint??"",ModText.Get("origin.console"));
            slots[i].SetRecordedPotion(slot.Potion,i+1,hint,slot.Used,slot.Count,slot.Acquired);
            if(inspectable)ReportInspection.SetPotionInspection(slots[i],slot.Potion);
        }
    }

    internal void SetOpacity(float value)
    {
        opacity=value;
        foreach(var slot in slots)slot.SetOpacity(value);
    }

    internal void RefreshStyle()
    {
        foreach(var slot in slots)slot.RefreshStyle();
        strip.SetScrollbarThickness();
    }

    private void Resize(int count)
    {
        while(slots.Count>count)
        {
            var slot=slots[^1];slot.GetParent().RemoveChild(slot);slot.QueueFree();slots.RemoveAt(slots.Count-1);
        }
        while(slots.Count<count)
        {
            var slot=new ReportPotionSlot {Name="PotionSlot_"+slots.Count};
            if(inspectable)ReportInspection.BindInspectionInput(slot,slot);
            slot.SetOpacity(opacity);strip.AddNode(slot);slots.Add(slot);
        }
        Root.Visible=count>0;
        SizeSlots();
    }

    private void SizeSlots()
    {
        var scrollbar=strip.Scroll.GetHScrollBar();
        float side=fillHeight
            ?Math.Max(20,strip.Scroll.Size.Y-(scrollbar.Visible?scrollbar.GetCombinedMinimumSize().Y:0))
            :Math.Clamp((strip.Scroll.Size.X-8*4)/9,20,24);
        side=ReportPotionSlot.PixelSide(side);
        foreach(var slot in slots)slot.SetSide(side);
        if(fillHeight)Root.CustomMinimumSize=minimumVisibleSlots<slots.Count
            ?new Vector2(minimumVisibleSlots*side+(minimumVisibleSlots-1)*4,0):Vector2.Zero;
    }
}
