using System;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace CombatStatistics.UI;

public sealed partial class CombatReportOverlay
{
    internal const Key DefaultShortcut=Key.F;
    internal const Key DefaultHudShortcut=(Key)KeyModifierMask.MaskShift|Key.F;
    private const Key Modifiers=(Key)(KeyModifierMask.MaskShift|KeyModifierMask.MaskCtrl|KeyModifierMask.MaskAlt|KeyModifierMask.MaskMeta);
    internal static Key HudShortcutKey=>instance?.preferences.HudShortcut??DefaultHudShortcut;
    internal static string HudShortcutHint=>ModText.Get("shortcut.keyAndAction",OS.GetKeycodeString(HudShortcutKey),ModText.Get("shortcut.toggleHud"));
    private Key consumedShortcut;
    internal static Key ShortcutKey => instance?.preferences.ReportShortcut ?? DefaultShortcut;

    internal static bool IsBindableShortcut(Key key,bool allowModifiers=false)
    {
        if(allowModifiers)key&=~Modifiers;
        return Enum.IsDefined(key) && key is not (Key.None or Key.Unknown or Key.Escape or Key.Shift or Key.Ctrl or Key.Alt or Key.Meta);
    }

    internal static bool IsGameShortcut(Key key)
    {
        var manager=NInputManager.Instance;
        if(manager?.ControllerManager==null)return false;
        return NativeActions.Names.Any(action=>manager.GetCurrentHotkey(action)==(key & ~Modifiers));
    }

    private static class NativeActions
    {
        internal static readonly StringName[] Names=NInputManager.remappableMKbInputs
            .Concat(NInputManager.remappableKbOnlyInputs).Distinct().ToArray();
    }

    internal static void SetShortcutKey(Key key,bool hud)
    {
        if(instance==null || !IsBindableShortcut(key,hud))return;
        if(hud)instance.preferences.HudShortcut=key;
        else instance.preferences.ReportShortcut=key;
        ModRuntime.SavePreferences(instance.preferences);
        instance.UpdateHeader();
    }

    [HarmonyPatch(typeof(NInputManager),nameof(NInputManager._UnhandledKeyInput))]
    private static class ReportHotkey
    {
        private static bool Prefix(NInputManager __instance, InputEvent __0)
        {
            if(__0 is not InputEventKey key || instance?.HandleReportShortcut(key)!=true)return true;
            __instance.GetViewport().SetInputAsHandled();
            return false;
        }
    }
}
