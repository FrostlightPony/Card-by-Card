using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Game;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Runs;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class HudRoster(CombatReportOverlay overlay)
{
    internal readonly Button statusToggle=new() {Name="ToggleStatusWindow",ToggleMode=true,SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
    internal readonly PanelContainer statusWindow=new() {Name="LiveStatusWindow",Visible=false,MouseFilter=Control.MouseFilterEnum.Ignore};
    internal readonly HudFrame statusPanel=new() {Name="PartyStatusPanel",SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin,MouseFilter=Control.MouseFilterEnum.Pass};
    internal readonly VBoxContainer statusRows=new() {MouseFilter=Control.MouseFilterEnum.Ignore};
    internal const int StatusWidth=296;
    private const int StatusRowHeight=90;
    internal const int HandWidth=278;
    internal const int HandFontMin=8,HandFontMax=10;
    internal const int RosterInset=5;
    internal readonly ScrollContainer statusScroll=new() {Name="StatusRoster",HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled};
    internal readonly List<StatusPlayerRow> statusPlayers=[];
    internal Button allyHandToggle=null!;
    internal readonly HBoxContainer statusHeading=new() {Name="StatusHeader",
        SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin,MouseDefaultCursorShape=Control.CursorShape.Move};
    internal readonly HBoxContainer statusTopRow=new() {Name="StatusAndHandsHeaders",MouseFilter=Control.MouseFilterEnum.Ignore};
    private readonly Label statusTitle=HudRankings.HudText("",16);
    internal readonly Button statusHide=HudWorkspace.HudClose("HideStatusWindow");
    internal HudWindowPlacement statusPlacement=null!;
    private ulong nextStatusRefresh;
    internal void InvalidateRefresh()=>nextStatusRefresh=0;
    internal void InitializeStatusWindow()
    {
        statusWindow.Theme=overlay.reportTheme;
        overlay.layer.AddChild(statusWindow);
        // Only the member column has a backdrop. The surrounding layout also measures the external hands.
        statusWindow.AddThemeStyleboxOverride("panel",new StyleBoxEmpty());
        statusPanel.SetShape(HudFrame.Shape.Roster);
        statusWindow.AddChild(statusPanel);
        var padding=new MarginContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        padding.AddThemeConstantOverride("margin_left",RosterInset);
        padding.AddThemeConstantOverride("margin_right",RosterInset);
        padding.AddThemeConstantOverride("margin_top",2);
        padding.AddThemeConstantOverride("margin_bottom",RosterInset);
        statusWindow.AddChild(padding);
        var layout=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        layout.AddThemeConstantOverride("separation",2);
        padding.AddChild(layout);
        layout.AddChild(statusTopRow);
        statusTopRow.AddThemeConstantOverride("separation",RosterInset+7);
        statusTopRow.AddChild(statusHeading);
        layout.AddChild(statusScroll);
        statusScroll.AddChild(statusRows);
        statusRows.AddThemeConstantOverride("separation",3);
        statusHeading.AddChild(statusTitle);
        allyHandToggle=overlay.Navigation.ReportTab("ToggleAllyHands","",()=>
        {
            if(allyHandToggle.ButtonPressed)DockHands();
            else overlay.Hud.ChangePaneVisibility(HudWindow.Hands,false);
        },compact:true,iconOnly:true);
        allyHandToggle.GuiInput+=input=>overlay.Hud.TabInput(HudWindow.Hands,allyHandToggle,input);
        allyHandToggle.Icon=ReportIcons.Metric("hand");
        allyHandToggle.ExpandIcon=true;
        allyHandToggle.IconAlignment=HorizontalAlignment.Left;
        allyHandToggle.AddThemeFontSizeOverride("font_size",16);
        allyHandToggle.CustomMinimumSize=new Vector2(68,24);
        allyHandToggle.AddThemeConstantOverride("icon_max_width",18);
        statusHeading.AddChild(allyHandToggle);
        statusHeading.AddChild(statusHide);
        statusToggle.Toggled+=on=>overlay.Hud.ToggleCategory(HudCategory.Team,on);
        statusHide.Pressed+=()=>SetStatusVisible(false);
        statusPlacement=overlay.Hud.BindHudWindow(HudWindow.Status,statusWindow,statusHeading,(x,y)=>
        {
            overlay.preferences.StatusWindowLeft=x;
            overlay.preferences.StatusWindowTop=y;
            ModRuntime.SavePreferences(overlay.preferences);
        });
        overlay.BindTheme(()=>
        {
            statusPanel.RefreshStyle();
            statusTitle.ThemeTypeVariation="ReportAccent";
            ClearStatusPlayers();
        });
        UpdateStatusLabels();
    }

    internal void UpdateStatusLabels()
    {
        statusTitle.Text=ModText.Get("miniWindow.teamStatus");
        allyHandToggle.Text=ModText.Get("miniWindow.handsShort");
        allyHandToggle.AccessibilityName=ModText.Get("miniWindow.allyHands");
        ReportHints.Set(allyHandToggle,allyHandToggle.AccessibilityName);
        allyHandToggle.SetPressedNoSignal(overlay.preferences.ShowAllyHands && HandsAttached);
        overlay.Hud.UpdatePaneSwitch(HudWindow.Status);
        statusHide.AccessibilityName=ModText.Get("miniWindow.hideStatus");
        ReportHints.Set(statusHide,statusHide.AccessibilityName);
    }

    private void SetStatusVisible(bool visible)
    {
        overlay.Hud.ChangePaneVisibility(HudWindow.Status,visible);
        if(!visible)statusWindow.Hide();
    }

    private void ClearStatusPlayers()
    {
        statusPlayers.Clear();
        HudRankings.ClearHudRows(statusRows);
        HudRankings.ClearHudRows(handsRows);
    }

    internal void UpdateStatusWindow(Vector2 viewport,ulong now,bool changed)
    {
        var players=(overlay.Hud.ShowsPane(HudWindow.Status) || overlay.Hud.ShowsPane(HudWindow.Hands)) && !overlay.hideSpectatorWindows && HistoryPage.HasLiveReport
            ?RunManager.Instance.DebugOnlyGetState()?.Players:null;
        if(players==null || players.Count==0)
        {
            if(statusPlayers.Count>0)ClearStatusPlayers();
            statusWindow.Hide();
            handsWindow.Hide();
            statusPlacement.Cancel();
            handsPlacement.Cancel();
            return;
        }
        bool redraw=changed || overlay.Hud.ShowsPane(HudWindow.Status) && !statusWindow.Visible;
        statusWindow.Visible=overlay.Hud.ShowsPane(HudWindow.Status);
        float zoom=overlay.Hud.Group(HudWindow.Status).Zoom;
        if(redraw || now>=nextStatusRefresh)
        {
            nextStatusRefresh=now+250;
            var self=LiveDeck.LocalPlayer();
            bool combat=GameCapture.InCombat;
            overlay.Hud.statusPlayerOrder.Visible=players.Count>1;
            allyHandToggle.Visible=combat && self!=null && players.Count>1;
            var roster=ModRuntime.Current?.Players;
            string[] names=players.Select(p=>
            {
                var record=roster?.Find(r=>r.Id==GameCapture.PlayerId(p));
                string name=record!=null?MemberName(roster!,record):p.Creature.Name;
                return string.IsNullOrWhiteSpace(name)?p.Character.Title.GetFormattedText():name;
            }).ToArray();
            if(redraw || !statusPlayers.Select(row=>row.Player).SequenceEqual(players))
            {
                ClearStatusPlayers();
                foreach(var p in players)statusPlayers.Add(new StatusPlayerRow(statusRows,handsRows,p,overlay.CharacterPortrait(p.Character.Id.ToString())));
                overlay.Hud.ApplyPaneOpacity(HudWindow.Status);
                overlay.Hud.ApplyPaneOpacity(HudWindow.Hands);
            }
            bool handsOpen=allyHandToggle.Visible && overlay.preferences.Hud.Panes[HudWindow.Hands].Enabled &&
                (HandsAttached?overlay.Hud.ShowsPane(HudWindow.Status):overlay.Hud.ShowsPane(HudWindow.Hands));
            var shownHands=overlay.preferences.Hud.Panes[HudWindow.Hands].Slice(players.Where(p=>p!=self && ShowAllyHand(p))
                .OrderBy(p=>overlay.Hud.PlayerOrderIndex(GameCapture.PlayerId(p)))).ToHashSet();
            allyHandToggle.SetPressedNoSignal(overlay.preferences.Hud.Panes[HudWindow.Hands].Enabled && HandsAttached);
            UpdateHandChoices(players,names,self,handsOpen);
            for(int i=0;i<players.Count;i++)
            {
                string name=names.Count(n=>n==names[i])>1?"#"+(i+1)+" "+names[i]:names[i];
                statusPlayers[i].Update(name,combat,handsOpen && shownHands.Contains(players[i]),
                    overlay.preferences.ShowHandCardNames,Math.Clamp(overlay.preferences.HandFontSize,HandFontMin,HandFontMax),!HandsAttached);
            }
            overlay.Hud.OrderPlayerRows(statusRows,HudWindow.Status);
            overlay.Hud.OrderPlayerRows(handsRows,HudWindow.Hands,include:row=>row.Visible);
            foreach(var row in statusPlayers)row.FilterDetachedHand();
        }
        // The entire roster scrolls together, keeping each extension aligned with its owner.
        overlay.Hud.SizeStatusWindow(viewport,zoom);
        HudWindowPlacement.ScaleToFit(statusWindow,viewport,zoom);
        float top=viewport.Y*.40f;
        if(overlay.preferences.DamageWindowLeft==null && overlay.Hud.VisibleMember(overlay.Hud.Group(HudWindow.Damage)) is {} side &&
            overlay.Hud.panes[side] is {Placement.Dragging:false} above && above.Root.GetGlobalRect().End.X>=viewport.X-20)
            top=Math.Max(top,above.Root.GetGlobalRect().End.Y+10);
        statusPlacement.Place(viewport,new Vector2(viewport.X-statusWindow.Size.X*statusWindow.Scale.X-12,top),
            overlay.preferences.StatusWindowLeft,overlay.preferences.StatusWindowTop);
        UpdateHandsWindow(viewport);
    }

    internal sealed partial class StatusPlayerRow
    {
        private const int HandColumns=5,HandRows=2,ResourceEnergyWidth=56;
        private const float HandCellWidth=50,HandCellHeight=40,HandArtHeight=24;
        internal Player Player { get; }
        internal void SetOpacity(HudWindow pane,float value,Theme theme)
        {
            if(pane==HudWindow.Status)
            {
                main.SetOpacity(value);
                potions.SetOpacity(value);
            }
            else
            {
                hand.SetOpacity(value);
                // Attached hands keep their own opacity and contrast, even when the
                // status pane has a different background or they move between parents.
                if(hand.Theme!=theme)hand.Theme=theme;
            }
        }
        internal float MinimumMemberWidth=>main.GetMinimumSize().X;
        internal bool HasAttachedHand=>hand.Visible && hand.GetParent()==row && row.Visible;
        internal void SetMemberWidth(float width)
        {
            var size=new Vector2(width,StatusRowHeight);
            if(!main.CustomMinimumSize.IsEqualApprox(size))main.CustomMinimumSize=size;
        }
        private readonly HBoxContainer row;
        private readonly HudFrame main=new() {Name="MemberFrame",CustomMinimumSize=new Vector2(StatusWidth,StatusRowHeight),
            MouseFilter=Control.MouseFilterEnum.Ignore};
        private readonly HudFrame hand=new() {Name="HandFrame",Visible=false,
            CustomMinimumSize=new Vector2(HandWidth,StatusRowHeight),SizeFlagsVertical=Control.SizeFlags.ShrinkBegin,MouseFilter=Control.MouseFilterEnum.Pass};
        private readonly GridContainer cards=new() {Columns=HandColumns,SizeFlagsVertical=Control.SizeFlags.ShrinkBegin,
            MouseFilter=Control.MouseFilterEnum.Ignore};
        private readonly Label name;
        private readonly ReportHealthBar hp;
        private const int StatusEffectWidth=20,StatusEffectGap=2;
        private readonly Control effectsFrame=new() {Name="StatusEffects",ClipContents=true,
            SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,MouseFilter=Control.MouseFilterEnum.Ignore};
        private List<PowerModel> currentPowers=[];
        private readonly HBoxContainer effects=new() {MouseFilter=Control.MouseFilterEnum.Ignore};
        private readonly HBoxContainer pet=new() {Name="Osty",MouseFilter=Control.MouseFilterEnum.Ignore};
        private readonly HBoxContainer resources=new() {Name="StatusResources",MouseFilter=Control.MouseFilterEnum.Ignore};
        private readonly ReportNavigationStrip extraResources=new("StatusExtraResources",showScrollbar:true);
        private readonly HBoxContainer extraBadges=new() {MouseFilter=Control.MouseFilterEnum.Ignore};
        private readonly List<Label> counters=[];
        private readonly Label handCount,handEnergy,stars;
        private Font? handEnergyFont;
        private ReportHealthBar? petHp;
        private string lastPowers="";
        private readonly ReportPotionBar potions=new("StatusPotions");
        private readonly Control bodyFrame=new() {CustomMinimumSize=new Vector2(0,StatusRowHeight-8),
            MouseFilter=Control.MouseFilterEnum.Ignore};
        private readonly VBoxContainer body=new() {MouseFilter=Control.MouseFilterEnum.Ignore};
        private readonly Control heading=new() {Name="StatusHeading",CustomMinimumSize=new Vector2(0,24),
            MouseFilter=Control.MouseFilterEnum.Ignore};

        private bool previousCardNames=true;
        private int previousFontSize=10;
        private readonly List<(CardModel Card,string Title,int Upgrade,string? Enchantment)> previousCards=[];

        internal StatusPlayerRow(Container host,Container detachedHost,Player player,Texture2D? portrait)
        {
            Player=player;
            string id=GameCapture.PlayerId(player);
            row=new HBoxContainer {Name="StatusPlayer_"+id,SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin,
                MouseFilter=Control.MouseFilterEnum.Ignore};
            host.AddChild(row);
            row.SetMeta("player_id",id);
            row.AddThemeConstantOverride("separation",RosterInset+7);
            row.AddChild(main);
            row.AddChild(hand);
            InitializeDetachedHand(detachedHost,portrait,id);
            main.SetShape(HudFrame.Shape.Member);
            hand.SetShape(HudFrame.Shape.Hand);
            var handBody=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            hand.AddChild(handBody);
            handBody.AddChild(cards);
            cards.AddThemeConstantOverride("h_separation",2);
            cards.AddThemeConstantOverride("v_separation",2);
            // Keep all ten slots, including empty hands and long localized card names.
            cards.CustomMinimumSize=new Vector2(HandColumns*HandCellWidth+2*(HandColumns-1),HandRows*HandCellHeight+2*(HandRows-1));
            body.AddThemeConstantOverride("separation",0);
            main.AddChild(bodyFrame);
            bodyFrame.AddChild(body);
            bodyFrame.Resized+=FitStatusBody;
            body.MinimumSizeChanged+=FitStatusBody;
            body.AddChild(heading);
            name=ReportMetricBadge.Add(heading,"StatusName",portrait,"",18);
            var identity=name.GetParent<Control>();
            identity.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            identity.AnchorRight=.5f;
            identity.OffsetRight=-4;
            name.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            name.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
            heading.AddChild(resources);
            resources.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            resources.AnchorLeft=.5f;
            resources.OffsetLeft=4;
            resources.Alignment=BoxContainer.AlignmentMode.End;
            resources.AddThemeConstantOverride("separation",6);
            handEnergy=ReportMetricBadge.Add(resources,"HandEnergy",UtilityMetricIcon("energy",[],id,character:player.Character),"",14);
            handEnergy.GetParent<Control>().CustomMinimumSize=new Vector2(ResourceEnergyWidth,0);
            handEnergy.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            handEnergy.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
            stars=ReportMetricBadge.Add(resources,"StatusStars",UtilityMetricIcon("starsUnit",[],id),"",14);
            extraBadges.AddThemeConstantOverride("separation",6);
            extraResources.AddNode(extraBadges);
            extraResources.Root.Hide();
            resources.AddChild(extraResources.Root);
            handCount=ReportMetricBadge.Add(resources,"HandCount",null,"",14,iconControl:HandCounterIcon(player.Character));
            heading.Resized+=FitResources;
            extraBadges.MinimumSizeChanged+=FitResources;
            // A vertical parent lets the existing health component fill the entire second row.
            var vitals=new VBoxContainer {Name="StatusVitals",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
                MouseFilter=Control.MouseFilterEnum.Ignore};
            body.AddChild(vitals);
            hp=new ReportHealthBar(vitals,"Status",UiTexture(OverviewPage.HeartIcon),live:true,headerRight:pet,headerCenter:effectsFrame,railHeight:7);
            body.AddChild(potions.Root);
            effectsFrame.AddChild(effects);
            effects.AddThemeConstantOverride("separation",StatusEffectGap);
            effectsFrame.Resized+=FitStatusPowers;
        }

        internal void Update(string caption,bool combat,bool showHand,bool showCardNames,int fontSize,bool detached)
        {
            var actor=Player.Creature;
            if(name.Text!=caption)
            {
                name.Text=caption;
                ReportHints.Set(name.GetParent<Control>(),caption);
            }
            UpdateHealth(hp,actor,combat);
            UpdatePotions();
            resources.Visible=combat && Player.PlayerCombatState!=null;
            if(resources.Visible)
            {
                var state=Player.PlayerCombatState!;
                UpdateHandEnergy(state);
                UpdateHandMetric(handCount,N(state.Hand.Cards.Count),"miniWindow.currentHandCount");
                UpdateResources(LiveResources.Read(Player));
            }
            var osty=combat && Player.PlayerCombatState!=null?Player.Osty:null;
            pet.Visible=osty is {IsDead:false,MaxHp:>0};
            if(pet.Visible)
            {
                petHp??=new ReportHealthBar(pet,"Osty",UtilityMetricIcon("summon",[],""),live:true,compact:true,title:osty!.Name);
                UpdateHealth(petHp,osty!,true);
            }
            List<PowerModel> powers=combat?actor.Powers.Where(p=>p.IsVisible).OrderByDescending(p=>p.TypeForCurrentAmount==PowerType.Debuff).ToList():[];
            powers=powers.Where(p=>p is VulnerablePower or WeakPower or FrailPower)
                .OrderBy(p=>p is VulnerablePower?0:p is WeakPower?1:2).ToList();
            effects.Visible=powers.Count>0;
            currentPowers=powers;
            string signature=string.Join("|",powers.Select(p=>p.Id+"="+p.DisplayAmount));
            if(signature!=lastPowers)
            {
                lastPowers=signature;
                DrawStatusPowers(effects,powers);
                FitStatusPowers();
            }
            detachedName.Text=caption;
            var handParent=detached?(Container)detachedHand:row;
            if(hand.GetParent()!=handParent)hand.Reparent(handParent,false);
            detachedHand.Visible=detached && showHand;
            UpdateHand(showHand,showCardNames,fontSize);
            FitStatusBody();
        }

        private void UpdateResources(IReadOnlyList<LiveResourceInfo> values)
        {
            int used=0;
            LiveResourceInfo? star=null;
            foreach(var value in values)
            {
                if(value.Id==VanillaResources.Stars){star=value;continue;}
                if(used==counters.Count)
                    counters.Add(ReportMetricBadge.Add(extraBadges,"StatusResource"+used,null,"",14));
                var label=counters[used++];
                var pair=label.GetParent<Control>();
                pair.Show();
                string number=N(value.Amount);
                string hint=value.Name+" "+number+(value.Maximum is {} max?"/"+N(max):"");
                string text=number;
                if(value.Icon==null)
                {
                    var title=new System.Globalization.StringInfo(value.Name);
                    text=(title.LengthInTextElements>4?title.SubstringByTextElements(0,4)+"…":value.Name)+" "+number;
                }
                if(pair.AccessibilityName!=hint || label.Text!=text)ReportMetricBadge.SetValue(label,text,hint);
                if(pair.GetChild<TextureRect>(0).Texture!=value.Icon)ReportMetricBadge.SetIcon(label,value.Icon);
            }
            for(int i=used;i<counters.Count;i++)counters[i].GetParent<Control>().Hide();
            extraResources.Root.Visible=used>0;
            stars.GetParent<Control>().Visible=star!=null;
            UpdateHandMetric(stars,N(star?.Amount??0),"miniWindow.currentStars");
            FitResources();
        }

        private void FitResources()
        {
            if(heading.Size.X<=0)return;
            // Keep energy and hand count in view. Only the extra badges scroll.
            float space=heading.Size.X-90-ResourceEnergyWidth-handCount.GetParent<Control>().GetCombinedMinimumSize().X-12;
            if(stars.GetParent<Control>().Visible)space-=stars.GetParent<Control>().GetCombinedMinimumSize().X+6;
            extraResources.Root.CustomMinimumSize=new(Math.Min(extraBadges.GetCombinedMinimumSize().X,Math.Max(32,space)),0);
            float split=Math.Min(4,heading.Size.X/2-resources.GetCombinedMinimumSize().X);
            resources.OffsetLeft=split;
            name.GetParent<Control>().OffsetRight=split-8;
        }

        private void FitStatusBody()
        {
            if(bodyFrame.Size.X<=0)return;
            body.Size=new Vector2(bodyFrame.Size.X,StatusRowHeight-8);
        }

        private void FitStatusPowers()
        {
            int shown=Math.Clamp((int)((effectsFrame.Size.X+StatusEffectGap)/(StatusEffectWidth+StatusEffectGap)),0,currentPowers.Count);
            for(int i=0;i<effects.GetChildCount();i++)effects.GetChild<Control>(i).Visible=i<shown;
            effects.Size=new Vector2(Math.Max(0,shown*(StatusEffectWidth+StatusEffectGap)-StatusEffectGap),20);
            effects.Position=new Vector2(Math.Max(0,(effectsFrame.Size.X-effects.Size.X)/2),
                Math.Max(0,(effectsFrame.Size.Y-20)/2));
        }

        private void UpdatePotions()=>potions.SetLive(Player.PotionSlots,Player.MaxPotionCount);

        private static void UpdateHealth(ReportHealthBar bar,Creature actor,bool combat)
        {
            int doom=combat?actor.GetPowerAmount<DoomPower>():0;
            int poison=doom>0?actor.GetPower<PoisonPower>()?.CalculateTotalDamageNextTurn()??0:0;
            bar.Show(actor.CurrentHp,actor.MaxHp,combat?actor.Block:0,doom,poison);
        }

        private void UpdateHand(bool show,bool showCardNames,int fontSize)
        {
            var combat=Player.PlayerCombatState;
            hand.Visible=show && combat!=null;
            if(!show || combat==null)
            {
                if(cards.GetChildCount()>0){previousCards.Clear();HudRankings.ClearHudRows(cards);}
                return;
            }
            var current=combat.Hand.Cards
                .Select(c=>(Card:c,Title:c.Title,Upgrade:c.CurrentUpgradeLevel,Enchantment:c.Enchantment?.Id.ToString())).ToList();
            if(previousCardNames==showCardNames && previousFontSize==fontSize && previousCards.SequenceEqual(current))return;
            previousCardNames=showCardNames;
            previousFontSize=fontSize;
            previousCards.Clear();
            previousCards.AddRange(current);
            HudRankings.ClearHudRows(cards);
            foreach(var entry in current)
                AddHandCard(cards,new LiveDeck.Entry(entry.Card,entry.Title,1),showCardNames,fontSize);
            for(int i=current.Count;i<HandColumns*HandRows;i++)
                cards.AddChild(new Control {Name="EmptyHandSlot",MouseFilter=Control.MouseFilterEnum.Ignore,
                    CustomMinimumSize=new Vector2(HandCellWidth,HandCellHeight)});
        }

        internal static void AddHandCard(Container parent,LiveDeck.Entry entry,bool showCardNames,int fontSize)=>
            HudCardRow.Add(parent,entry,HandCellWidth,fontSize,PileType.Hand,tile:true,showTitle:showCardNames,
                tileHeight:HandCellHeight,tileArtHeight:showCardNames?HandArtHeight:HandCellWidth/1.4f);

        private void UpdateHandEnergy(PlayerCombatState combat)
        {
            string text=N(combat.Energy)+"/"+N(combat.MaxEnergy);
            var font=handEnergy.GetThemeFont("font");
            if(handEnergy.Text==text && handEnergyFont==font)return;
            handEnergyFont=font;
            var pair=handEnergy.GetParent<Control>();
            float width=ResourceEnergyWidth-pair.GetChild<Control>(0).GetCombinedMinimumSize().X-pair.GetThemeConstant("separation");
            int size=14;
            while(size>6 && font.GetStringSize(text,fontSize:size).X>width)size--;
            handEnergy.AddThemeFontSizeOverride("font_size",size);
            UpdateHandMetric(handEnergy,text,"miniWindow.currentEnergy",refreshHint:true);
        }

        private static void UpdateHandMetric(Label badge,string text,string hintKey,bool refreshHint=false)
        {
            if(badge.Text==text && !refreshHint)return;
            badge.Text=text;
            var pair=badge.GetParent<Control>();
            pair.AccessibilityName=hintKey switch
            {
                "miniWindow.currentStars"=>ModText.Get(hintKey,text,GameLabels.Stars),
                "miniWindow.currentEnergy"=>ModText.Get(hintKey,text,GameLabels.Energy),
                _=>ModText.Get(hintKey,text)
            };
            ReportHints.Set(pair,pair.AccessibilityName);
        }

        private static Control HandCounterIcon(CharacterModel character)
        {
            var icon=new Control {MouseFilter=Control.MouseFilterEnum.Ignore};
            var card=GD.Load<PackedScene>("res://scenes/cards/tiny_card.tscn").Instantiate<NTinyCard>();
            card.MouseFilter=Control.MouseFilterEnum.Ignore;
            card.FocusMode=Control.FocusModeEnum.None;
            card.Ready+=()=>
            {
                card.Set(character.CardPool,CardType.Attack,CardRarity.Common);
                card.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
                card.Size=new Vector2(32,32);
                card.Position=Vector2.Zero;
                card.Scale=Vector2.One*(14f/32);
            };
            icon.AddChild(card);
            return icon;
        }
    }

    private static string StatusPowerHint(PowerModel p)=>p.StackType==PowerStackType.Single?GameLabels.Name(p.Id.ToString()):GameLabels.Name(p.Id.ToString())+" "+N(p.DisplayAmount);

    private static void DrawStatusPowers(Container icons,List<PowerModel> powers)
    {
        HudRankings.ClearHudRows(icons);
        foreach(var power in powers)
        {
            var cell=new Control {CustomMinimumSize=new Vector2(20,20),ClipContents=true,MouseFilter=Control.MouseFilterEnum.Pass};
            icons.AddChild(cell);
            var art=new TextureRect {Texture=UtilityArt([],new("",power.Id.ToString())),
                ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter=Control.MouseFilterEnum.Ignore};
            cell.AddChild(art);art.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var amount=HudRankings.HudText(N(power.DisplayAmount),10);
            amount.MouseFilter=Control.MouseFilterEnum.Ignore;
            amount.HorizontalAlignment=HorizontalAlignment.Right;
            amount.VerticalAlignment=VerticalAlignment.Bottom;
            amount.AddThemeConstantOverride("outline_size",2);
            amount.AddThemeColorOverride("font_outline_color",Colors.Black);
            amount.AddThemeColorOverride("font_color",Colors.White);
            cell.AddChild(amount);amount.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            ReportHints.Set(cell,StatusPowerHint(power));
        }
    }
}
