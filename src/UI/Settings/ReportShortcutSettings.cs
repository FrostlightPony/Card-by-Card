using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;

namespace CombatStatistics.UI;

internal static class ReportShortcutSettings
{
    private static readonly List<BindingRow> rows=[];
    private static BindingRow? listening;
    private static Key handledKey;

    internal static bool BlocksReportShortcut => rows.Any(row=>row.Screen?.IsVisibleInTree()==true);

    internal static void AddBindings(VBoxContainer parent)
    {
        _=new BindingRow(parent);
        _=new BindingRow(parent,hud:true);
    }

    internal static string VisibilityLabel(ReportButtonVisibility mode) => ModText.Get(mode switch
    {
        ReportButtonVisibility.MainMenuAndRun => "shortcut.mainMenuAndRun",
        ReportButtonVisibility.RunOnly => "shortcut.runOnly",
        ReportButtonVisibility.Hidden => "shortcut.hidden",
        _ => throw new System.ArgumentOutOfRangeException(nameof(mode))
    });

    internal static bool Capture(InputEventKey input)
    {
        if(!input.Pressed && input.Keycode!=Key.None && input.Keycode==handledKey)
        {
            handledKey=Key.None;
            return true;
        }
        if(listening is not {} row || !row.IsVisible)return false;
        if(!input.Pressed || input.Echo)return true;
        handledKey=input.Keycode;
        if(input.Keycode==Key.Escape)
        {
            row.Cancel();
            return true;
        }
        var key=input.GetKeycodeWithModifiers();
        if(row.Hud && input.Keycode is Key.Ctrl or Key.Shift or Key.Alt or Key.Meta)return true;
        if(!CombatReportOverlay.IsBindableShortcut(key,row.Hud))
            row.ShowHint(ModText.Get("shortcut.chooseASingleKeyEscCancels"));
        else if(CombatReportOverlay.IsGameShortcut(key) || input.IsActionPressed("ui_copy",exactMatch:true))
            row.ShowHint(ModText.Get("shortcut.thisKeyIsInUseChooseAnother"));
        else
            row.Assign(key);
        return true;
    }


    [HarmonyPatch(typeof(NInputSettingsPanel),nameof(NInputSettingsPanel._Input))]
    private static class CaptureBinding
    {
        private static bool Prefix(NInputSettingsPanel __instance,InputEvent __0)
        {
            if(__0 is not InputEventKey key || !Capture(key))return true;
            __instance.GetViewport().SetInputAsHandled();
            return false;
        }
    }

    // The report controls share the native panel's scroll area. The game keeps
    // its own per-device bindings, and the report stores its preferences separately.
    [HarmonyPatch(typeof(NInputSettingsPanel),nameof(NInputSettingsPanel._Ready))]
    private static class ControlsReady
    {
        private static void Postfix(NInputSettingsPanel __instance)
        {
            var content=__instance.GetNodeOrNull<VBoxContainer>("VBoxContainer");
            var first=content?.GetChildren().OfType<NInputSettingsEntry>().FirstOrDefault();
            if(content==null || first==null || content.HasNode("ReportShortcutSetting"))return;
            for(Node? parent=__instance.GetParent();parent!=null;parent=parent.GetParent())
            {
                if(parent is not NSettingsScreen screen)continue;
                var row=new BindingRow(screen,__instance,content,first);
                rows.Add(row);
                return;
            }
        }
    }

    private sealed class BindingRow
    {
        internal NSettingsScreen? Screen {get;}
        internal bool Hud {get;}
        private readonly VBoxContainer group=new();
        private readonly Label title=new() {CustomMinimumSize=new Vector2(215,44),SizeFlagsVertical=Control.SizeFlags.ShrinkBegin,
            VerticalAlignment=VerticalAlignment.Center,AutowrapMode=TextServer.AutowrapMode.WordSmart};
        private readonly Button binding=new() {CustomMinimumSize=new Vector2(180,0),ToggleMode=true,ClipText=true};
        private readonly Button reset=new();
        private readonly Label hint=new() {AutowrapMode=TextServer.AutowrapMode.WordSmart};
        internal bool IsVisible=>group.IsVisibleInTree();

        internal BindingRow(NSettingsScreen screen,NInputSettingsPanel panel,VBoxContainer content,NInputSettingsEntry first)
            :this(content)
        {
            Screen=screen;
            var hudRow=new BindingRow(content,hud:true);
            var visibilityTitle=new Label {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
            var visibility=new OptionButton {Name="ReportButtonVisibilitySetting",CustomMinimumSize=new Vector2(0,44)};
            var sample=first.GetNode<Label>("%InputLabel");
            var font=sample.GetThemeFont("font");
            int fontSize=sample.GetThemeFontSize("font_size");
            foreach(Control item in new Control[]{title,binding,reset,hint,hudRow.title,hudRow.binding,hudRow.reset,hudRow.hint,visibilityTitle,visibility})
            {
                item.AddThemeFontOverride("font",font);
                item.AddThemeFontSizeOverride("font_size",fontSize);
            }
            var visibilityRow=new HBoxContainer();
            visibilityRow.AddThemeConstantOverride("separation",12);
            visibilityRow.AddChild(visibilityTitle);
            visibilityRow.AddChild(visibility);
            group.AddChild(visibilityRow);
            group.MoveChild(visibilityRow,0);
            foreach(var mode in System.Enum.GetValues<ReportButtonVisibility>())
                visibility.AddItem("",(int)mode);
            var popupTheme=new Theme();
            popupTheme.SetFont("font","PopupMenu",font);
            popupTheme.SetFontSize("font_size","PopupMenu",fontSize);
            visibility.GetPopup().Theme=popupTheme;
            visibility.ItemSelected+=index=>CombatReportOverlay.SetReportButtonVisibility(
                (ReportButtonVisibility)visibility.GetItemId((int)index));
            content.MoveChild(group,first.GetIndex());
            content.MoveChild(hudRow.group,group.GetIndex()+1);
            var nativeReset=panel.GetNodeOrNull<NResetToDefaultControlsButton>("%ResetToDefaultButton");
            if(nativeReset!=null)nativeReset.Released+=_=>{hudRow.RestoreDefault();RestoreDefault();};
            var nativePrompt=panel.GetNodeOrNull<Control>("%ListeningPrompt");
            if(nativePrompt!=null)nativePrompt.VisibilityChanged+=()=>{if(nativePrompt.Visible)listening?.Cancel();};
            void RefreshVisibility()
            {
                if(!IsVisible)return;
                visibility.AccessibilityName=visibilityTitle.Text=ModText.Get("shortcut.reportButtonVisibility");
                for(int i=0;i<visibility.ItemCount;i++)
                    visibility.SetItemText(i,VisibilityLabel((ReportButtonVisibility)visibility.GetItemId(i)));
                visibility.Select((int)CombatReportOverlay.GetReportButtonVisibility());
            }
            group.VisibilityChanged+=RefreshVisibility;
            RefreshVisibility();
        }

        internal BindingRow(VBoxContainer content,bool hud=false)
        {
            Hud=hud;
            string prefix=hud?"HudShortcut":"ReportShortcut";
            group.Name=prefix+"Setting";
            binding.Name=prefix+"Key";
            binding.MouseEntered+=()=>binding.TooltipText=listening==this?"":ReportHints.ClippedTitle(binding);
            reset.Name=prefix+"Reset";
            hint.Name=prefix+"Hint";
            var line=new HBoxContainer {Name=prefix+"Row",SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin};
            line.AddThemeConstantOverride("separation",12);
            line.AddChild(title);
            var controls=new VBoxContainer();
            SettingsButtonRow.Add(controls,binding,reset);
            controls.AddChild(hint);
            line.AddChild(controls);
            group.AddChild(line);
            content.AddChild(group);
            binding.GuiInput+=input=>
            {
                if(input is InputEventKey key && Capture(key))binding.AcceptEvent();
            };
            binding.Pressed+=()=>
            {
                if(listening==this){Cancel();return;}
                listening?.Cancel();
                listening=this;
                ShowHint("");
                Refresh();
            };
            void OnFocusExited()=>Callable.From(()=>
            {
                if(listening==this && !binding.HasFocus() && !reset.HasFocus())Cancel();
            }).CallDeferred();
            binding.FocusExited+=OnFocusExited;
            reset.FocusExited+=OnFocusExited;
            reset.Pressed+=()=>{if(listening==this)Cancel();else RestoreDefault();};
            var inputManager=NInputManager.Instance;
            var controller=NControllerManager.Instance;
            if(inputManager!=null)inputManager.InputRebound+=Refresh;
            if(controller!=null)
            {
                controller.MouseDetected+=Refresh;
                controller.ControllerDetected+=Refresh;
            }
            group.VisibilityChanged+=Cancel;
            group.TreeExiting+=()=>
            {
                if(listening==this)listening=null;
                rows.Remove(this);
                if(inputManager!=null && GodotObject.IsInstanceValid(inputManager))inputManager.InputRebound-=Refresh;
                if(controller!=null && GodotObject.IsInstanceValid(controller))
                {
                    controller.MouseDetected-=Refresh;
                    controller.ControllerDetected-=Refresh;
                }
            };
            Refresh();
        }

        private void RestoreDefault()=>Assign(Hud?CombatReportOverlay.DefaultHudShortcut:CombatReportOverlay.DefaultShortcut);

        internal void Assign(Key key)
        {
            if(key==(Hud?CombatReportOverlay.ShortcutKey:CombatReportOverlay.HudShortcutKey))
            {
                ShowHint(ModText.Get("shortcut.otherBindingInUse"));
                return;
            }
            CombatReportOverlay.SetShortcutKey(key,Hud);
            Cancel();
        }

        internal void Cancel()
        {
            if(listening==this)listening=null;
            Refresh();
        }

        private void Refresh()
        {
            if(!group.IsInsideTree() || !group.IsVisibleInTree())return;
            title.Text=ModText.Get(Hud?"shortcut.toggleHud":"shortcut.toggleCombatReport");
            bool waiting=listening==this;
            reset.Text=waiting?ModText.Get("shortcut.cancelBinding"):GameLabels.NativeTerm("settings_ui", "INPUT_SETTINGS.RESET_TO_DEFAULT");
            var key=Hud?CombatReportOverlay.HudShortcutKey:CombatReportOverlay.ShortcutKey;
            binding.Text=waiting?ModText.Get("shortcut.pressNewKey"):OS.GetKeycodeString(key);
            binding.TooltipText="";
            binding.SetPressedNoSignal(waiting);
            if(!waiting)ShowHint(CombatReportOverlay.IsGameShortcut(key)
                ?ModText.Get("shortcut.thisKeyIsInUseInThe"):"");
        }

        internal void ShowHint(string text)
        {
            hint.Text=text;
            hint.Visible=text.Length>0;
        }
    }
}
