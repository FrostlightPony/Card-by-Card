using System;
using System.Linq;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;

namespace CombatStatistics.UI;

internal static class RitsuReportSettings
{
    private const string ModId = "CombatStatistics";
    private static Type? settingsMenu;

    // RitsuLib reports its overlay to the game's active screen even outside the native submenu stacks.
    internal static bool MenuIsOpen() =>
        settingsMenu != null && settingsMenu.IsInstanceOfType(ActiveScreenContext.Instance.GetCurrentScreen());

    // ModComposition starts on the game thread after the game's mod initializers finish.
    internal static void RegisterIfAvailable()
    {
        if (settingsMenu != null) return;
        try
        {
            if (!ModManager.GetLoadedMods().Any(mod => mod.manifest?.id == "STS2-RitsuLib")) return;
            var settings = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(
                assembly => assembly.GetName().Name == "STS2-RitsuLib.Settings");
            if (settings == null) return;
            var menu = settings.GetType("STS2RitsuLib.Settings.RitsuModSettingsSubmenu", throwOnError: true);
            Register(settings);
            settingsMenu = menu;
        }
        catch (Exception error)
        {
            GD.PushWarning("[CombatStatistics] RitsuLib settings registration failed: " + error.GetBaseException().Message);
        }
    }

    // Resolve the optional public settings API only when RitsuLib is active.
    private static void Register(Assembly settings)
    {
        Type SettingsType(string name) => settings.GetType("STS2RitsuLib.Settings." + name, throwOnError: true)!;
        var text = SettingsType("ModSettingsText");
        var dynamicText = text.GetMethod("DynamicFullRefreshOnly", [typeof(Func<string>)])!;
        object Label(Func<string> read) => dynamicText.Invoke(null, [read])!;

        var valueType = typeof(ReportButtonVisibility);
        object Bind<T>(string key,Func<T> get,Action<T> set)
        {
            var bindingType=SettingsType("ModSettingsCallbackValueBinding`1").MakeGenericType(typeof(T));
            var constructor=bindingType.GetConstructors().Single(c=>c.GetParameters().Length==6);
            var scope=Enum.Parse(constructor.GetParameters()[2].ParameterType,"Global");
            return constructor.Invoke([ModId,key,scope,get,set,(Action)(()=>{})]); // CBC's setter saves the shared preference.
        }
        var binding=Bind<ReportButtonVisibility>("button",CombatReportOverlay.GetReportButtonVisibility,
            CombatReportOverlay.SetReportButtonVisibility);

        var optionType = SettingsType("ModSettingsChoiceOption`1").MakeGenericType(valueType);
        var modes = Enum.GetValues<ReportButtonVisibility>();
        var options = Array.CreateInstance(optionType, modes.Length);
        for (int index = 0; index < modes.Length; index++)
        {
            var mode = modes[index];
            var label = Label(() => ReportShortcutSettings.VisibilityLabel(mode));
            options.SetValue(Activator.CreateInstance(optionType, mode, label), index);
        }
        var stepper = Enum.Parse(SettingsType("ModSettingsChoicePresentation"), "Stepper");
        var toggle=settings.GetType("STS2RitsuLib.Settings.ModSettingsSectionBuilder")?.GetMethods()
            .FirstOrDefault(m=>m.Name=="AddToggle" && m.GetParameters().Length==5);
        void ConfigureSection(object section)
        {
            var builder = section.GetType();
            builder.GetMethod("WithTitle", [text])!.Invoke(section, [Label(() => GameLabels.NativeTerm("settings_ui", "TAB_INPUT"))]);
            builder.GetMethod("AddChoice")!.MakeGenericMethod(valueType).Invoke(section,
                ["button", Label(() => ModText.Get("shortcut.reportButtonVisibility")), binding, options, Type.Missing, stepper]);
        }
        void ConfigurePage(object page)
        {
            var builder = page.GetType();
            var title = text.GetMethod("Literal", [typeof(string)])!.Invoke(null, ["Card by Card"]);
            builder.GetMethod("WithTitle", [text])!.Invoke(page, [title]);
            builder.GetMethod("WithModDisplayName", [text])!.Invoke(page, [title]);
            builder.GetMethod("AddSection")!.Invoke(page, ["controls", (Action<object>)ConfigureSection]);
            if(toggle!=null)builder.GetMethod("AddSection")!.Invoke(page, ["windows", (Action<object>)ConfigureWindows]);
        }

        void ConfigureWindows(object section)
        {
            var builder=section.GetType();
            builder.GetMethod("WithTitle",[text])!.Invoke(section,[Label(()=>ModText.Get("miniWindow.windows"))]);
            foreach(var window in Enum.GetValues<HudWindow>())
            {
                string key=char.ToLowerInvariant(window.ToString()[0])+window.ToString()[1..]+"Window";
                toggle!.Invoke(section,[key,Label(()=>HudWorkspace.PaneName(window)),
                    Bind<bool>(key,()=>CombatReportOverlay.GetWindowVisible(window),on=>CombatReportOverlay.SetWindowVisible(window,on)),
                    Type.Missing,Type.Missing]);
            }
        }

        var configure = typeof(Action<>).MakeGenericType(SettingsType("ModSettingsPageBuilder"));
        var register = SettingsType("ModSettingsRegistry").GetMethod("Register", [typeof(string), configure, typeof(string)])!;
        register.Invoke(null, [ModId, (Action<object>)ConfigurePage, "report"]);
    }
}
