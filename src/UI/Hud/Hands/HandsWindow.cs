using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Game;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;

namespace CombatStatistics.UI;

internal sealed partial class HudRoster
{
    internal readonly HudFrame handsWindow=new() {Name="LiveHandsWindow",Visible=false};
    internal readonly HBoxContainer handsHeading=new() {Name="HandsHeader"};
    private readonly VBoxContainer handsBody=new();
    private readonly VBoxContainer handsRows=new() {Name="HandsRoster"};
    internal readonly ScrollContainer handsScroll=HudWorkspace.HudContentScroll("HandsWindowScroll");
    internal readonly Button handsHide=HudWorkspace.HudClose("HideHandsWindow");
    internal readonly Label handsTitle=HudRankings.HudText("",16),handsEmpty=HudRankings.HudText("",14);
    private readonly ReportNavigationStrip handChoices=new("HandPlayerChoices",gap:2,showScrollbar:true);
    internal readonly Control handChoicesFrame=new() {Name="HandChoicesViewport",ClipContents=true,
        MouseFilter=Control.MouseFilterEnum.Ignore,SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
    private readonly Dictionary<Player,Button> handChoiceButtons=[];
    internal HudWindowPlacement handsPlacement=null!;
    internal bool HandsAttached=>overlay.preferences.Hud.Panes[HudWindow.Status].Enabled && overlay.Hud.Group(HudWindow.Hands)==overlay.Hud.Group(HudWindow.Status);

    internal void InitializeHandsWindow()
    {
        handsWindow.Theme=overlay.reportTheme;
        overlay.layer.AddChild(handsWindow);
        var body=handsBody;
        handsWindow.AddChild(body);
        body.AddChild(handsHeading);
        handsHeading.AddChild(handsTitle);
        handsHeading.AddChild(handsHide);
        handsHide.Pressed+=()=>overlay.Hud.ChangePaneVisibility(HudWindow.Hands,false);
        body.AddChild(handsScroll);
        handsScroll.AddChild(handsRows);
        handsRows.AddThemeConstantOverride("separation",5);
        body.AddChild(handsEmpty);
        handsPlacement=overlay.Hud.BindHudWindow(HudWindow.Hands,handsWindow,handsHeading,(_,_)=>{});
        handChoicesFrame.Visible=false;
        handChoices.Root.SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin;
        handChoices.Root.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        statusTopRow.AddChild(handChoicesFrame);
        handChoicesFrame.AddChild(handChoices.Root);
        handChoices.Root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        overlay.BindTheme(()=>
        {
            handsWindow.RefreshStyle();
            if(handChoices.Root.IsInsideTree())handChoices.SetScrollbarThickness();
            handChoiceButtons.Clear();
            handChoices.ClearNodes();
            nextStatusRefresh=0;
        });
    }

    internal void DockHands()
    {
        var target=overlay.Hud.Group(HudWindow.Status);
        overlay.preferences.Hud.MoveTab(HudWindow.Hands,target);
        overlay.preferences.Hud.Panes[HudWindow.Hands].Enabled=true;
        overlay.preferences.Hud.HiddenTabs.Remove(HudWindow.Hands);
        overlay.Hud.ChangePaneVisibility(HudWindow.Status,true);
    }

    private bool ShowAllyHand(Player player)=>!overlay.preferences.HiddenAllyHands.Contains(GameCapture.PlayerId(player));
    private void SetAllyHand(Player player,bool visible)
    {
        string id=GameCapture.PlayerId(player);
        if(visible)overlay.preferences.HiddenAllyHands.Remove(id);
        else overlay.preferences.HiddenAllyHands.Add(id);
        nextStatusRefresh=0;
        ModRuntime.SavePreferences(overlay.preferences);
    }

    private void UpdateHandChoices(IReadOnlyList<Player> players,string[] captions,Player? self,bool visible)
    {
        handChoicesFrame.Visible=visible && !overlay.Hud.HudCollapsed(HandsAttached?HudWindow.Status:HudWindow.Hands);
        handChoices.Root.Show();
        if(!visible)return;
        Container host=HandsAttached?statusTopRow:handsBody;
        bool styleChanged=false;
        if(handChoicesFrame.GetParent()!=host)
        {
            handChoicesFrame.Reparent(host,false);
            host.MoveChild(handChoicesFrame,1);
            styleChanged=true;
        }
        handChoicesFrame.CustomMinimumSize=new Vector2(HandsAttached?HandWidth:0,30);
        handChoicesFrame.SizeFlagsHorizontal=HandsAttached?Control.SizeFlags.ShrinkBegin:Control.SizeFlags.ExpandFill;
        var teammates=players.Where(p=>p!=self).OrderBy(p=>overlay.Hud.PlayerOrderIndex(GameCapture.PlayerId(p))).ToArray();
        if(handChoiceButtons.Count!=teammates.Length || teammates.Any(p=>!handChoiceButtons.ContainsKey(p)))
        {
            handChoiceButtons.Clear();
            handChoices.ClearNodes();

            foreach(var teammate in teammates)
            {
                var pick=ReportPlayerBadge.Selectable("",overlay.CharacterPortrait(teammate.Character.Id.ToString()),
                    ()=>SetAllyHand(teammate,!ShowAllyHand(teammate)),10,24,subtleInactive:true);
                pick.Name="ShowAllyHand_"+GameCapture.PlayerId(teammate);
                pick.CustomMinimumSize=new Vector2(26,26);
                pick.IconAlignment=HorizontalAlignment.Center;
                pick.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
                handChoices.AddNode(pick);
                handChoiceButtons.Add(teammate,pick);
            }
            styleChanged=true;
        }
        for(int slot=0;slot<teammates.Length;slot++)
        {
            var teammate=teammates[slot];
            var pick=handChoiceButtons[teammate];
            if(pick.GetIndex()!=slot)pick.GetParent().MoveChild(pick,slot);
            int index=0;
            while(players[index]!=teammate)index++;
            string caption=captions.Count(n=>n==captions[index])>1?"#"+(index+1)+" "+captions[index]:captions[index];
            bool selected=ShowAllyHand(teammate);
            if(pick.ButtonPressed!=selected)pick.SetPressedNoSignal(selected);
            string hint=ModText.Get("hud.showAllyHand",caption);
            if(pick.AccessibilityName!=hint)
            {
                pick.AccessibilityName=hint;
                ReportHints.Set(pick,hint);
            }
            if(styleChanged)HudOpacity.ApplyButton(pick,overlay.preferences.Hud.Panes[HandsAttached?HudWindow.Status:HudWindow.Hands].Background);
        }
    }

    private void UpdateHandsWindow(Vector2 viewport)
    {
        handsWindow.Visible=overlay.Hud.ShowsPane(HudWindow.Hands) && GameCapture.InCombat && !overlay.hideSpectatorWindows;
        if(!handsWindow.Visible){handsPlacement.Cancel();return;}
        handsTitle.Text=ModText.Get("miniWindow.handsShort");
        handsEmpty.Text=ModText.Get("hud.noHands");
        handsEmpty.Visible=!handsRows.GetChildren().OfType<Control>().Any(row=>row.Visible);
        float zoom=overlay.Hud.Group(HudWindow.Hands).Zoom;
        overlay.Hud.SizeHudWindow(HudWindow.Hands,handsWindow,handsScroll,handsRows,viewport,HandWidth+22,
            Math.Max(StatusRowHeight,viewport.Y*.64f/zoom));
        HudWindowPlacement.ScaleToFit(handsWindow,viewport,zoom);
        handsPlacement.Place(viewport,statusWindow.Visible?statusWindow.GetGlobalRect().Position+new Vector2(20,20):new Vector2(12,80),null,null);
    }

    internal sealed partial class StatusPlayerRow
    {
        private readonly VBoxContainer detachedHand=new() {SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin};
        private Label detachedName=null!;

        private void InitializeDetachedHand(Container host,Texture2D? portrait,string id)
        {
            detachedHand.Name="DetachedHand_"+id;
            detachedHand.SetMeta("player_id",id);
            host.AddChild(detachedHand);
            detachedName=ReportMetricBadge.Add(detachedHand,"HandOwner",portrait,"",14);
        }

        internal void FilterDetachedHand()=>detachedHand.Visible=detachedHand.Visible && hand.Visible && hand.GetParent()==detachedHand;

    }
}
