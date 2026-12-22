using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.MetricPresentation;

namespace CombatStatistics.UI;

internal sealed partial class ReportInspection(CombatReportOverlay overlay)
{
    private void DrawInspection(ColorRect backdrop,InspectionPage page,Vector2 size)
    {
        var center=new CenterContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        backdrop.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        const int gap=8;
        var panels=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        panels.AddThemeConstantOverride("separation",gap);
        center.AddChild(panels);
        var frame=new PanelContainer {Name="InspectionPanel",MouseFilter=Control.MouseFilterEnum.Stop,
            SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        var face=Plate(ReportPalette.Paper,ReportPalette.GoldLine,12);
        face.SetContentMarginAll(18);
        frame.AddThemeStyleboxOverride("panel",face);
        panels.AddChild(frame);
        var box=new VBoxContainer();
        box.AddThemeConstantOverride("separation",12);
        frame.AddChild(box);
        var tools=new HBoxContainer();
        box.AddChild(tools);
        var tabOrder=new List<Button>();
        bool browse=inspectionPages.Count>1;
        var previous=ActionButton("‹",()=>ShowInspection(inspectionIndex-1));
        var next=ActionButton("›",()=>ShowInspection(inspectionIndex+1));
        void Arrow(Button button,string name,string label)
        {
            if(!browse){button.Free();return;}
            button.Name=name;
            button.CustomMinimumSize=new Vector2(44,44);
            button.AddThemeFontSizeOverride("font_size",28);
            button.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            button.AccessibilityName=label;
            button.FocusMode=Control.FocusModeEnum.Click;
            ReportHints.Set(button,label);
        }
        Arrow(previous,"InspectionPrevious",ModText.Get("inspection.previous"));
        Arrow(next,"InspectionNext",ModText.Get("inspection.next"));
        tools.AddThemeConstantOverride("separation",12);
        var title=HudRankings.HudText(ModText.Get("inspection."+page.Entry.Kind),20);
        title.Name="InspectionTitle";
        title.AddThemeStyleboxOverride("normal",Plate(ReportPalette.Header,ReportPalette.GoldLine,6));
        title.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
        title.VerticalAlignment=VerticalAlignment.Center;
        tools.AddChild(title);
        if(browse)ReportPages.Position(tools,inspectionIndex,inspectionPages.Count,index=>ShowInspection(index));
        tools.AddSpacer(false);
        var closeButton=ActionButton("",FinishInspection);
        closeButton.Name="CloseInspection";
        closeButton.CustomMinimumSize=new(42,38);
        HudWorkspace.StylePaneIcon(closeButton);
        SetActionIcon(closeButton,"close",GameLabels.NativeTerm("timeline","EPOCH_INSPECT.closeButton")+" (Esc)");
        ReportIcons.Tint(closeButton);
        tools.AddChild(closeButton);
        tabOrder.Add(closeButton);

        float maxWidth=Math.Max(210,size.X-72);
        float maxHeight=Math.Max(170,size.Y-126);
        bool wide=size.X>=880;
        var main=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        // The native face initializes its labels when it enters the tree.
        var viewport=AddInspectionScroll(box,main,"InspectionContent",maxHeight);
        main.AddThemeConstantOverride("separation",10);
        var content=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.Center};
        content.AddThemeConstantOverride("separation",10);
        main.AddChild(content);
        if(browse)content.AddChild(previous);

        var notes=new VBoxContainer {Name="InspectionNotes",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        notes.AddThemeConstantOverride("separation",gap);
        float width, tipsWidth=0;
        if(page.Model is CardModel original)
        {
            var card=NativeCardFace.Preview(original,previewUpgrade);
            AddInspectionTips(notes,card.HoverTips);
            if(wide && notes.GetChildCount()>0)tipsWidth=Math.Clamp(maxWidth*.34f,280,365);
            float controls=browse?108:0;
            float w=Math.Min(445,Math.Min(maxWidth-controls-tipsWidth-32,(maxHeight-62)*.73f));
            w=Math.Max(125,w);
            var area=new Control {Name="InspectionFace",CustomMinimumSize=new(w,w*1.37f),
                Size=new(w,w*1.37f),MouseFilter=Control.MouseFilterEnum.Ignore};
            content.AddChild(area);
            var view=NativeCardFace.Create(area,card);
            if(previewUpgrade)view.ShowUpgradePreview();
            var art=GameCard(card)?NativeCardFace.LargePortrait(card):
                page.Entry.Art??(page.Card is {} saved?RecordedCardArt(saved,saved.CardId):null);
            if(art!=null && view.GetNodeOrNull<TextureRect>("%Portrait") is {} portrait)portrait.Texture=art;
            NativeCardFace.Fit(view,area.Size);
            area.Resized+=()=>NativeCardFace.Fit(view,area.Size);
            width=w+controls+24;
            if(!wide && notes.GetChildCount()>0)width=Math.Min(maxWidth,Math.Max(width,400));
            if(original.IsUpgradable || original.IsUpgraded)
            {
                var bar=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.Center};
                main.AddChild(bar);
                var toggle=new ReportSwitch("InspectUpgrade",previewUpgrade,value=>
                {
                    previewUpgrade=value;
                    Callable.From(()=>{if(inspecting==backdrop)ShowInspection(inspectionIndex,false);}).CallDeferred();
                });
                string label=GameLabels.NativeTerm("card_selection","VIEW_UPGRADES");
                toggle.Button.AccessibilityName=label;
                bar.AddChild(toggle.Button);
                var caption=HudRankings.HudText(label,20);
                caption.VerticalAlignment=VerticalAlignment.Center;
                bar.AddChild(caption);
                tabOrder.Add(toggle.Button);
            }
        }
        else if(page.Model==null && page.Card is {} snapshot)
        {
            width=Math.Min(405,maxWidth);
            var saved=new VBoxContainer {Name="InspectionSnapshot",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            content.AddChild(saved);
            saved.AddThemeConstantOverride("separation",12);
            var heading=new ReportDetailRow(saved,UtilityCardName(snapshot,snapshot.CardId,snapshot.UpgradeLevel),null);
            heading.Caption?.AddThemeFontSizeOverride("font_size",26);
            if(snapshot.RecordedEnergyCost is {Length:>0} cost)
                CardDetails.AddMetricBadges(heading.Metrics,[("energy",ModText.Get("cardChanges.cardEnergyCost"),cost)],[],"");
            if((page.Entry.Art??RecordedCardArt(snapshot,snapshot.CardId)) is {} art)
            {
                float w=Math.Min(width-(browse?112:0),Math.Max(100,(maxHeight-120)*1.33f));
                var picture=RoomPage.RoomImage("InspectionPortrait",art,new(w,w*.75f));
                picture.SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter;
                saved.AddChild(picture);
            }
            if(RoomPage.DescriptionText(snapshot.DescriptionText) is {Length:>0} rules)
            {
                var text=Text(saved,rules);
                text.Name="InspectionDescription";
                text.AddThemeFontSizeOverride("font_size",22);
                text.AddThemeConstantOverride("line_spacing",6);
                text.HorizontalAlignment=HorizontalAlignment.Center;
            }
        }
        else
        {
            width=Math.Min(550,maxWidth);
            var identity=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            identity.AddThemeConstantOverride("separation",10);
            content.AddChild(identity);
            var (name,description)=InspectText(page);
            if((page.Entry.Art??RoomPage.ItemTexture("",page.Model!.Id.ToString())) is {} art)
            {
                var icon=RoomPage.RoomImage("InspectionIcon",art,new(86,86));
                icon.SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter;
                identity.AddChild(icon);
            }
            var caption=Text(identity,name);
            caption.HorizontalAlignment=HorizontalAlignment.Center;
            caption.AddThemeFontSizeOverride("font_size",26);
            var effect=Text(main,description);
            effect.Name="InspectionDescription";
            effect.AddThemeFontSizeOverride("font_size",21);
            effect.HorizontalAlignment=HorizontalAlignment.Center;
            effect.AddThemeConstantOverride("line_spacing",5);
        }
        if(browse)content.AddChild(next);
        float fit=Math.Min(width,maxWidth);
        if(notes.GetChildCount()==0)notes.Free();
        else if(!wide)main.AddChild(notes);
        else
        {
            // Keep the card centered when the right margin can hold the keywords.
            float room=size.X-fit-face.GetMinimumSize().X-32;
            center.OffsetLeft=Math.Clamp(room-tipsWidth-gap,0,tipsWidth+gap);
        }
        viewport.CustomMinimumSize=new(fit,viewport.CustomMinimumSize.Y);
        if(tipsWidth>0)AddInspectionScroll(panels,notes,"InspectionKeywords",size.Y-40,tipsWidth);
        foreach(var button in tabOrder)
        {
            var other=tabOrder[(tabOrder.IndexOf(button)+1)%tabOrder.Count];
            button.FocusNext=button.FocusPrevious=button.GetPathTo(other);
            button.GuiInput+=input=>
            {
                if(input is not InputEventKey {Pressed:true} key)return;
                if(key.Keycode==Key.Tab){button.AcceptEvent();other.GrabFocus();}
                else if(key.Keycode is Key.Left or Key.Right)
                {
                    button.AcceptEvent();
                    int delta=key.Keycode==Key.Left?-1:1;
                    if(browse)Callable.From(()=>{if(inspecting==backdrop)ShowInspection(inspectionIndex+delta);}).CallDeferred();
                }
            };
        }
        closeButton.GrabFocus();
    }

    private static ScrollContainer AddInspectionScroll(Container parent,VBoxContainer content,string name,float maxHeight,float width=0)
    {
        var scroll=new ScrollContainer {Name=name,HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode=ScrollContainer.ScrollMode.Auto,FollowFocus=true,MouseFilter=Control.MouseFilterEnum.Stop,
            SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,CustomMinimumSize=new(width,1)};
        parent.AddChild(scroll);
        scroll.AddChild(content);
        void Resize()
        {
            if(!scroll.IsInsideTree())return;
            float height=Math.Clamp(content.GetCombinedMinimumSize().Y+3,1,maxHeight);
            if(!Mathf.IsEqualApprox(scroll.CustomMinimumSize.Y,height))scroll.CustomMinimumSize=new(scroll.CustomMinimumSize.X,height);
        }
        content.MinimumSizeChanged+=Resize;
        Resize();
        return scroll;
    }

    private static void AddInspectionTips(VBoxContainer notes,IEnumerable<IHoverTip> tips)
    {
        foreach(var item in tips.DistinctBy(t=>t.Id))
        {
            var sheet=new PanelContainer {Name="InspectionTip"};
            var plate=Plate(ReportPalette.Paper,ReportPalette.GoldLine,8);
            plate.SetContentMarginAll(12);
            sheet.AddThemeStyleboxOverride("panel",plate);
            var content=new VBoxContainer();
            sheet.AddChild(content);
            if(item is HoverTip tip)
            {
                var title=new HBoxContainer();
                content.AddChild(title);
                if(tip.Icon!=null)title.AddChild(RoomPage.RoomImage("KeywordIcon",tip.Icon,new(28,28)));
                Text(title,RoomPage.DescriptionText(tip.Title??"")).AddThemeFontSizeOverride("font_size",21);
                Text(content,RoomPage.DescriptionText(tip.Description??"")).AddThemeFontSizeOverride("font_size",19);
            }
            else if(item is CardHoverTip nested)
            {
                Text(content,nested.Card.Title).AddThemeFontSizeOverride("font_size",21);
                Text(content,RoomPage.DescriptionText(nested.Card.GetDescriptionForPile(PileType.Deck))).AddThemeFontSizeOverride("font_size",19);
            }
            else {sheet.Free();continue;}
            notes.AddChild(sheet);
        }
    }

    private static (string Title,string Text) InspectText(InspectionPage page)
    {
        string id=page.Model!.Id.ToString();
        var potion=page.Entry.Potion;
        string title=potion is {Name.Length:>0}?potion.Name:page.Entry.Title??Name(id);
        string text=potion is {Description.Length:>0}?RoomPage.DescriptionText(potion.Description):RoomPage.ItemDescription(id);
        if(page.Model is OrbModel orb)
        {
            title=orb.Title.GetFormattedText();
            // Smart values depend on the specific combat owner. Keep the timing
            // and action from the localized template, without borrowing live stats.
            var description=orb.SmartDescription;
            string template=description.GetRawText();
            if(template.Contains("{energyPrefix",StringComparison.Ordinal))
            {
                description.Add("energyPrefix","colorless");
                template=description.GetFormattedText();
            }
            foreach(string variable in new[]{"Passive","Evoke"})
            {
                string token="[blue]{"+variable+"}[/blue]";
                template=template.Replace(" by "+token,"").Replace(token+"点","").Replace(token+" ","").Replace(token,"");
            }
            text=RoomPage.DescriptionText(template);
            if(text.Length==0)text=RoomPage.DescriptionText(orb.Description.GetFormattedText());
        }
        else if(page.Model is EnchantmentModel enchant)
        {
            title=enchant.Title.GetFormattedText();
            text=EnchantmentText(enchant,page.Entry.Amount);
        }
        return (title,text.Length>0?text:ModText.Get("follow.unknown"));
    }

    internal static string EnchantmentText(EnchantmentModel enchant,decimal? amount)
    {
        var description=enchant.DynamicDescription;
        if(description.GetRawText().Contains("{Amount",StringComparison.Ordinal))
            description.Add("Amount",amount is {} stacks?N(stacks):"—");
        return RoomPage.DescriptionText(description.GetFormattedText());
    }
}
