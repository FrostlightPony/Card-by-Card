using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Models;

namespace CombatStatistics.UI;

public sealed partial class CombatReportOverlay
{
    internal sealed record HeaderMember(string Id,string Name,string Character,Accolade? Title,bool Aggregate);
    private readonly List<Button> playerButtons=new();
    private readonly List<(Button Badge,float Width)> playerTitles=new();
    internal List<HeaderMember> headerMembers=[];
    private readonly Control playerSlot=new() {Name="HeaderPlayerSlot",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
        ClipContents=true,MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly Control rosterWrap=new() {Name="HeaderPlayersWrap",Visible=false,ClipContents=true,
        CustomMinimumSize=new Vector2(0,46),MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly HFlowContainer actionsWrap=new() {Name="HeaderActionsWrap",Visible=false,Alignment=FlowContainer.AlignmentMode.End};
    private readonly CenterContainer headerPlayers=new() {Name="HeaderPlayers",Visible=false,MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly HBoxContainer avatars=new() {Name="PlayerAvatars"};
    private readonly ButtonGroup avatarSelection=new() {AllowUnpress=false};
    private readonly OptionButton playerPicker=new() {Name="PlayerPicker",FitToLongestItem=false,ClipText=true,
        ExpandIcon=true,TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis};
    private bool? previousNarrow;

    private void InitializePlayerHeader(HBoxContainer header,VBoxContainer rows)
    {
        header.AddChild(playerSlot);
        rows.AddChild(actionsWrap);
        rows.AddChild(rosterWrap);
        playerSlot.AddChild(headerPlayers);
        headerPlayers.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        headerPlayers.AddChild(avatars);
        avatars.AddThemeConstantOverride("separation",7);
        headerPlayers.AddChild(playerPicker);
        ReportHints.WhenClipped(playerPicker);
        playerPicker.AddThemeConstantOverride("icon_max_width",32);
        playerPicker.ItemSelected+=index=>
        {
            if(index>=0 && index<headerMembers.Count)Navigation.SelectPlayer(headerMembers[(int)index].Id);
        };
        playerSlot.Resized+=()=>Callable.From(FitPlayerHeader).CallDeferred();
    }

    internal Texture2D? CharacterPortrait(string id)
    {
        if(id.Length==0)return null;
        var key="character:"+id;
        if(artwork.TryGetValue(key,out var previous) && (previous==null || GodotObject.IsInstanceValid(previous)))return previous;
        try
        {
            int separator=id.IndexOfAny(['.',':']);
            var modelId=separator<0?new ModelId("CHARACTER",id):new ModelId(id[..separator],id[(separator+1)..]);
            var texture=ModelDb.GetByIdOrNull<CharacterModel>(modelId)?.IconTexture;
            return artwork[key]=GodotObject.IsInstanceValid(texture)?texture:null;
        }
        catch(Exception e){GD.PushWarning("[CombatStatistics] Character portrait "+id+": "+e.Message);return artwork[key]=null;}
    }

    internal void UpdatePlayerHeader(List<PlayerReport> players)
    {
        List<HeaderMember> members=players.Count>1?
            players.Select(p=>new HeaderMember(p.Id,MemberName(players,p),p.CharacterId,Accolades.PlayerSignature(p.Id),Route.AggregateRange)).ToList():[];
        if(!members.SequenceEqual(headerMembers))
        {
            headerMembers=members;
            playerButtons.Clear();
            playerTitles.Clear();
            foreach(var old in avatars.GetChildren()){avatars.RemoveChild(old);old.QueueFree();}
            playerPicker.Clear();
            for(int i=0;i<members.Count;i++)
            {
                var member=members[i];
                var icon=CharacterPortrait(member.Character);
                var pick=ReportPlayerBadge.Selectable(member.Name,icon,()=>{if(selectedPlayer!=member.Id)Navigation.SelectPlayer(member.Id);});
                pick.Name="HeaderPlayer_"+i;
                pick.SetMeta("player_id",member.Id);
                pick.ButtonGroup=avatarSelection;
                avatars.AddChild(pick);
                playerButtons.Add(pick);
                if(member.Title is {} title)
                {
                    var badge=Accolades.SignatureButton(member.Id,title,145);
                    playerTitles.Add((badge,badge.CustomMinimumSize.X));
                    avatars.AddChild(badge);
                }
                ReportSortPicker.AddChoice(playerPicker,member.Id,member.Name,icon);
            }
        }
        int selected=members.FindIndex(m=>m.Id==selectedPlayer);
        for(int i=0;i<members.Count;i++)playerButtons[i].SetPressedNoSignal(i==selected);
        if(selected>=0)
        {
            playerPicker.Select(selected);
            if(members[selected].Title is {} title)Accolades.AwardHint(playerPicker,title,Route.AggregateRange,members[selected].Name);
            else ReportHints.Set(playerPicker,"");
        }
        headerPlayers.Visible=members.Count>1;
        FitPlayerHeader();
    }

    internal void FitPlayerHeader()
    {
        if(!opened || !GodotObject.IsInstanceValid(playerSlot) || !playerSlot.IsInsideTree())return;
        var header=playerSlot.GetParent<HBoxContainer>();
        var margin=header.GetParent().GetParent<MarginContainer>();
        float width=ReportWidth;
        bool narrow=width<950;
        int inset=narrow?12:36, gap=narrow?8:12;
        if(previousNarrow!=narrow)
        {
            previousNarrow=narrow;
            margin.AddThemeConstantOverride("margin_left",inset);
            margin.AddThemeConstantOverride("margin_right",inset);
            header.AddThemeConstantOverride("separation",gap);
            heading.AddThemeFontSizeOverride("font_size",narrow?26:36);
        }
        Control[] facts=[heading,floorValue.GetParent<Control>(),headerTotals];
        Control[] tools=[History.archiveBanner,Sharing.copySeed,Sharing.exportImage,themeToggle,close];
        float required=facts.Where(c=>c.Visible).Sum(c=>c.GetCombinedMinimumSize().X+gap);
        float toolsWidth=tools.Where(c=>c.Visible).Sum(c=>c.GetCombinedMinimumSize().X+gap);
        float room=width-2*inset-required;
        // Keep enough room for the selected name even when host and guest have
        // the same character portrait and their nicknames share a prefix.
        float needed=0,compactWidth=100;
        foreach(var button in playerButtons)
        {
            int size=button.GetThemeFontSize("font_size");
            float nameWidth=button.GetThemeFont("font").GetStringSize(button.Text,fontSize:size).X;
            float target=Math.Clamp(nameWidth+(button.Icon!=null?64:28),76,205);
            button.CustomMinimumSize=new Vector2(target,44);
            needed+=target;
            compactWidth=Math.Max(compactWidth,target+18);
        }
        needed+=7*Math.Max(headerMembers.Count-1,0);
        bool separateActions=room<toolsWidth;
        Container toolsParent=separateActions?actionsWrap:header;
        foreach(var tool in tools)if(tool.GetParent()!=toolsParent)tool.Reparent(toolsParent,false);
        actionsWrap.Visible=separateActions;
        if(!separateActions)room-=toolsWidth;
        // In the wrapped layout keep the picker below the actions. Opening its
        // popup must not cover Copy, Export or Close.
        bool wrap=headerPlayers.Visible && (separateActions || room<compactWidth);
        rosterWrap.Visible=wrap;
        playerSlot.CustomMinimumSize=new Vector2(0,headerPlayers.Visible && !wrap?44:0);
        var slot=wrap?rosterWrap:playerSlot;
        if(headerPlayers.GetParent()!=slot)
        {
            headerPlayers.Reparent(slot,false);
            headerPlayers.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        if(!headerPlayers.Visible)return;
        float available=wrap?width-2*inset:room;
        avatars.Visible=!narrow && !separateActions && needed<=available;
        bool namesFit=needed+playerTitles.Sum(t=>t.Width+7)<=available;
        bool iconsFit=needed+playerTitles.Count*39<=available;
        foreach(var (badge,original) in playerTitles)
        {
            badge.Visible=namesFit || iconsFit;
            badge.Text=namesFit?badge.AccessibilityName:"";
            badge.CustomMinimumSize=new(namesFit?original:32,28);
            badge.IconAlignment=namesFit?HorizontalAlignment.Left:HorizontalAlignment.Center;
        }
        for(int i=0;i<headerMembers.Count;i++)
        {
            var member=headerMembers[i];
            if(!iconsFit && member.Title is {} title)Accolades.AwardHint(playerButtons[i],title,member.Aggregate,member.Name);
            else ReportHints.Set(playerButtons[i],"");
        }
        playerPicker.Visible=!avatars.Visible;
        if(playerPicker.Visible)playerPicker.CustomMinimumSize=new Vector2(Math.Clamp(available-4,64,245),44);
    }
}
