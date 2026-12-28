using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace CombatStatistics.Game;

internal static class NativeHistorySelection
{
    private const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
    private static readonly FieldInfo? History=typeof(NRunHistory).GetField("_history",Fields);
    private static readonly FieldInfo? OutOfDate=typeof(NRunHistory).GetField("_outOfDateVisual",Fields);

    internal static NRunHistory? CurrentScreen => ActiveScreenContext.Instance.GetCurrentScreen() as NRunHistory;
    internal static string? CurrentSeed => CurrentScreen is {} screen && screen.IsVisibleInTree() ? Read(screen)?.Seed : null;

    // The game keeps the previous _history when the newly selected file cannot be displayed.
    internal static RunHistory? Read(NRunHistory screen) =>
        OutOfDate?.GetValue(screen) is CanvasItem {Visible:false} ? History?.GetValue(screen) as RunHistory : null;
}
