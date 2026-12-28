using System;
using Godot;

namespace CombatStatistics.UI;

// Damage previews and shields overlay the live rail without changing its HP fraction.
internal sealed class ReportHealthBar
{
    private readonly VBoxContainer root=new() {MouseFilter=Control.MouseFilterEnum.Ignore,
        SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
    private readonly Label hp;
    private readonly ProgressBar meter;
    private readonly ProgressBar? doomMeter;
    private readonly ProgressBar? blockMeter,blockHpMeter;
    private readonly StyleBoxFlat track=new(),fill=new();
    private readonly Func<string,Color> color;
    private readonly bool previewPalette;
    private StyleBoxFlat? doomFill,guardStyle,flashStyle,blockFill,blockHpFill;
    private readonly bool passive,live;
    private readonly string? title;
    private readonly Panel? guardOutline,flash;
    private readonly Label? blockLabel;
    private Tween? pulse;
    private int previousBlock=-1;

    internal ReportHealthBar(Container parent,string prefix,Texture2D? icon,bool passive=false,bool live=false,
        bool compact=false,string? title=null,Func<string,Color>? palette=null,Control? headerRight=null,Control? headerCenter=null,int railHeight=15)
    {
        color=palette??ReportPalette.Get;
        previewPalette=palette!=null;
        this.title=title;
        this.live=live;
        this.passive=passive;
        root.CustomMinimumSize=new Vector2(compact?48:live?94:76,0);
        root.AddThemeConstantOverride("separation",compact?0:1);
        parent.AddChild(root);
        var values=new HBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
        root.AddChild(values);
        hp=ReportMetricBadge.Add(values,prefix+"Health",icon,"",compact?15:18);
        if(live)
        {
            blockLabel=ReportMetricBadge.Add(values,prefix+"Block",CombatReportOverlay.UiTexture(OverviewPage.ShieldIcon),"",compact?14:16);
            blockLabel.GetParent<Control>().Hide();
        }
        if(headerCenter!=null || headerRight!=null)
        {
            values.AddChild(headerCenter??new Control {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
                MouseFilter=Control.MouseFilterEnum.Ignore});
            if(headerRight!=null)values.AddChild(headerRight);
        }
        meter=ReportMeter.Create(prefix+"HealthBar",compact?3:live?5:6);
        meter.AddThemeStyleboxOverride("background",track);
        meter.AddThemeStyleboxOverride("fill",fill);
        if(live)
        {
            blockMeter=ReportMeter.Create("BlockOverlay",0);
            blockMeter.Visible=false;
            blockFill=new StyleBoxFlat {BgColor=new Color(color("BlockFill"),.28f)};
            blockFill.SetCornerRadiusAll(compact?1:2);
            blockMeter.AddThemeStyleboxOverride("background",new StyleBoxEmpty());
            blockMeter.AddThemeStyleboxOverride("fill",blockFill);
            meter.AddChild(blockMeter);
            blockMeter.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            blockHpMeter=ReportMeter.Create("BlockHpOverlay",0);
            blockHpMeter.Visible=false;
            blockHpFill=new StyleBoxFlat {BgColor=color("BlockFill")};
            blockHpFill.SetCornerRadiusAll(compact?1:2);
            blockHpMeter.AddThemeStyleboxOverride("background",new StyleBoxEmpty());
            blockHpMeter.AddThemeStyleboxOverride("fill",blockHpFill);
            meter.AddChild(blockHpMeter);
            blockHpMeter.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            doomMeter=ReportMeter.Create("DoomOverlay",0);
            doomMeter.Visible=false;
            var purple=doomFill=new StyleBoxFlat {BgColor=color("EffectiveDoom")};
            purple.SetCornerRadiusAll(compact?1:2);
            doomMeter.AddThemeStyleboxOverride("background",new StyleBoxEmpty());
            doomMeter.AddThemeStyleboxOverride("fill",purple);
            meter.AddChild(doomMeter);
            doomMeter.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        if(!live || compact){root.AddChild(meter);return;}

        track.SetCornerRadiusAll(2);
        fill.SetCornerRadiusAll(2);
        var rail=new Control {CustomMinimumSize=new Vector2(0,railHeight),MouseFilter=Control.MouseFilterEnum.Ignore};
        root.AddChild(rail);
        rail.AddChild(meter);
        meter.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        meter.OffsetTop=(railHeight-5)*.5f;
        meter.OffsetBottom=-(railHeight-5)*.5f;
        Panel Outline(string name,string tone,int shadow,out StyleBoxFlat style)
        {
            var outline=new Panel {Name=name,Visible=false,MouseFilter=Control.MouseFilterEnum.Ignore};
            style=new StyleBoxFlat {DrawCenter=false,BorderColor=color(tone),ShadowColor=color("BlockShadow"),ShadowSize=shadow};
            style.SetBorderWidthAll(1);
            style.SetCornerRadiusAll(2);
            outline.AddThemeStyleboxOverride("panel",style);
            meter.AddChild(outline);
            outline.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            return outline;
        }
        guardOutline=Outline("BlockOutline","BlockOutline",1,out guardStyle);
        flash=Outline("BlockFlash","BlockFlash",3,out flashStyle);
    }

    internal void ShowUnknown(string hint)
    {
        root.Show();
        meter.Hide();
        hp.Text="—";
        hp.ThemeTypeVariation="";
        hp.AccessibilityName=hint;
        if(blockLabel!=null)blockLabel.GetParent<Control>().Hide();
        ReportHints.Set(root,hint,passive:passive);
    }

    internal void Show(int current,int maximum,int block=0,int doom=0,int poisonDamage=0)
    {
        root.Visible=maximum>0;
        if(!root.Visible)return;
        meter.Show();
        bool low=live && (long)current*4<=maximum;
        track.BgColor=color("Track");
        fill.BgColor=color(live && !low?"Sale":"Harm");
        if(previewPalette && doomFill!=null)doomFill.BgColor=color("EffectiveDoom");
        if(previewPalette && guardStyle!=null)
        {
            guardStyle.BorderColor=color("BlockOutline");
            flashStyle!.BorderColor=color("BlockFlash");
            guardStyle.ShadowColor=flashStyle.ShadowColor=color("BlockShadow");
        }
        ReportMeter.SetAmount(meter,current,maximum);
        if(blockMeter!=null)
        {
            blockMeter.Visible=block>0;
            blockHpMeter!.Visible=block>0 && current>0;
            blockFill!.BgColor=new Color(color("BlockFill"),.28f);
            blockHpFill!.BgColor=color("BlockFill");
            if(blockMeter.Visible)ReportMeter.SetAmount(blockMeter,block,maximum);
            if(blockHpMeter.Visible)ReportMeter.SetAmount(blockHpMeter,Math.Min(block,current),maximum);
        }
        if(doomMeter!=null)
        {
            // Native Doom starts at zero HP and ends before the portion claimed by poison.
            int threatened=Math.Clamp(doom,0,Math.Max(0,current-Math.Max(0,poisonDamage)));
            doomMeter.Visible=threatened>0;
            if(doomMeter.Visible)ReportMeter.SetAmount(doomMeter,threatened,maximum);
        }
        string value=current+"/"+maximum;
        string caption=title??GameLabels.Health;
        hp.Text=(hp.GetParent().GetChild<TextureRect>(0).Visible?"":caption+"  ")+value+(low?" !":"");
        string tone=low?"ReportWarning":"";
        if(hp.ThemeTypeVariation!=tone)hp.ThemeTypeVariation=tone;
        string hint=caption+"  "+value+(low?" · "+ModText.Get("miniWindow.lowHealth",current,maximum):"");
        if(block>0)hint+="\n"+GameLabels.Block+"  "+block;
        if(doom>0)hint+="\n"+GameLabels.Name("POWER.DOOM_POWER")+"  "+doom;
        hp.AccessibilityName=hint;
        ReportHints.Set(root,hint,passive:passive);
        if(blockLabel==null)return;
        blockLabel.Text=block.ToString();
        blockLabel.GetParent<Control>().Visible=block>0;
        if(guardOutline==null)return;
        guardOutline.Visible=block>0;
        if(previousBlock>=0 && block>previousBlock)
        {
            pulse?.Kill();
            flash!.Modulate=Colors.White;
            flash.Show();
            pulse=flash.CreateTween();
            pulse.TweenProperty(flash,"modulate:a",0f,.38);
        }
        if(block==0)flash!.Hide();
        previousBlock=block;
    }
}
