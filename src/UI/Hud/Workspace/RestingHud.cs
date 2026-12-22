using System;
using Godot;

namespace CombatStatistics.UI;

internal sealed partial class HudWorkspace
{
    internal bool hudHeadersOnly;
    private ulong nextRestHeaderRefresh;
    internal void InvalidateRestHeader()=>nextRestHeaderRefresh=0;

    internal bool SetHudHeaderMode(bool collapsed)
    {
        if(hudHeadersOnly==collapsed)return false;
        hudHeadersOnly=collapsed;
        foreach(var group in overlay.preferences.Hud.Groups)
            if(group.FollowCombat==true)group.Collapsed=collapsed;
        ModRuntime.SavePreferences(overlay.preferences);
        InvalidateHud();
        overlay.Roster.InvalidateRefresh();
        nextRestHeaderRefresh=0;
        return true;
    }

    internal void UpdateRestingHud(Vector2 viewport,ulong now,bool changed)
    {
        if(changed || hudTabsDirty || now>=nextRestHeaderRefresh)
        {
            nextRestHeaderRefresh=now+250;
            var owner=overlay.LiveCards.DeckPlayer();
            overlay.LiveCards.deckWindowTitle.Text=owner==null?GameLabels.Deck:GameLabels.CardCount(owner.Deck.Cards.Count);
            overlay.LiveCards.deckWindowTitle.AccessibilityName=GameLabels.Deck+" · "+overlay.LiveCards.deckWindowTitle.Text;
            overlay.Roster.handsTitle.Text=ModText.Get("miniWindow.handsShort");
            overlay.Roster.UpdateStatusLabels();
            overlay.Roster.allyHandToggle.Visible=hudMultiplayer;
            statusPlayerOrder.Visible=hudMultiplayer;
            foreach(var (id,picker) in overlay.Rankings.roundPickers)
                if(hudBattle==null)picker.Text=ModText.Get("hud.battle");
        }
        foreach(var (id,pane) in panes)
        {
            // The deck updater also hides its window while the native deck is open.
            if(id==HudWindow.Deck || !HudCollapsed(id) && pane.Root.Visible)continue;
            pane.Root.Visible=ShowsPane(id) && !overlay.hideSpectatorWindows;
            if(!pane.Root.Visible){pane.Placement.Cancel();continue;}
            var group=Group(id);
            SizeCollapsedHud(id,viewport);
            float width=pane.Root.Size.X;
            HudWindowPlacement.ScaleToFit(pane.Root,viewport,group.Zoom);
            var initial=pane.Placement.LastPosition??(id switch
            {
                HudWindow.Deck=>overlay.LiveCards.DefaultDeckDock(viewport),
                HudWindow.Status=>new Vector2(viewport.X-width*group.Zoom-12,viewport.Y*.40f),
                HudWindow.Hands=>new Vector2(12,80),
                HudWindow.Block=>new Vector2(viewport.X*.52f,viewport.Y*.22f),
                HudWindow.Draw=>new Vector2(viewport.X*.52f,viewport.Y*.43f),
                _=>new Vector2(viewport.X-width*group.Zoom-12,Math.Max(80,overlay.launcher.Position.Y+overlay.launcher.Size.Y+8))
            });
            float? left=id switch {HudWindow.Deck=>overlay.preferences.DeckWindowLeft,HudWindow.Status=>overlay.preferences.StatusWindowLeft,
                HudWindow.Damage or HudWindow.Assists or HudWindow.Cards=>overlay.preferences.DamageWindowLeft,_=>null};
            float? top=id switch {HudWindow.Deck=>overlay.preferences.DeckWindowTop,HudWindow.Status=>overlay.preferences.StatusWindowTop,
                HudWindow.Damage or HudWindow.Assists or HudWindow.Cards=>overlay.preferences.DamageWindowTop,_=>null};
            pane.Placement.Place(viewport,initial,left,top);
        }
    }
}
