using CombatStatistics.Application.Recording;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using CombatStatistics.Game;
using CombatStatistics.UI;
using Godot;

namespace CombatStatistics.Bootstrap;

internal static class ModComposition
{
    // A second initialization can attach a replacement HUD without replacing a live recorder or archive.
    internal static readonly CombatRecordingService Recorder = new();
    internal static readonly ReportQueryService Reports = new(() => ModRuntime.Revision);
    internal static readonly RunSession Session = new(new RunArchive(ModRuntime.ScheduleHistorySave));
    internal static readonly ArchiveCatalog Catalog = new();

    internal static void Start(SceneTree tree)
    {
        ModRuntime.Initialize(Session, Catalog);
        GameCapture.Install(Recorder);
        LiveResources.Initialize();
        CombatReportOverlay.Attach(tree, Reports);
        RitsuReportSettings.RegisterIfAvailable();
    }
}
