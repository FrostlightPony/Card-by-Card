using System;
using CombatStatistics.Bootstrap;
using Godot;
using MegaCrit.Sts2.Core.Modding;

namespace CombatStatistics;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public static void Initialize()
    {
        Callable.From(() =>
        {
            try
            {
                if (Engine.GetMainLoop() is not SceneTree tree) return;
                ModComposition.Start(tree);
                GD.Print("[CombatStatistics] ready");
            }
            catch (Exception error) { GD.PushError("[CombatStatistics] Initialization failed: " + error); }
        }).CallDeferred();
    }
}
