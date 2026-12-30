using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class HistoryPage(CombatReportOverlay overlay)
{
    internal readonly HBoxContainer archiveBanner=new() {Name="ArchiveBanner"};
    private readonly Label archiveCaption=new() {Name="ArchiveCaption",
        SizeFlagsVertical=Control.SizeFlags.ShrinkCenter,TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis};
    private readonly Button returnToLive=new() {Name="ReturnToLive"};
    internal List<ArchivedRunInfo>? archiveIndex;
    private const int ArchivesPerPage=12;
    internal int archivePage;
    private ModRuntime.ArchiveQuery? archiveQuery;
    internal Task<List<ArchivedRunInfo>>? archiveLoad;
    private CancellationTokenSource? archiveCancel;
    private bool checkDeletedArchive;
    internal RunArchiveData? viewedArchive;
    internal ArchivedRunInfo? viewedInfo;
    internal IReadOnlyList<RouteNodeReport>? viewedRoute;
    private (string RunKey,string? PlayerId)? liveGlobalView;
    private int historyProfile=int.MinValue;
    private bool archiveReadFailed;
    internal Control? nativeHistoryFocus;

    internal bool BrowsingHistory => overlay.page==Page.History || viewedArchive!=null;
    internal static bool HasLiveReport => ModRuntime.Current!=null ||
        (GodotObject.IsInstanceValid(NRun.Instance) && NRun.Instance!.IsInsideTree());
    internal string ViewedSeed
    {
        get
        {
            if(overlay.page==Page.History)return "";
            if(viewedArchive==null)return ModRuntime.CurrentSeed;
            return viewedArchive.Seed.Length>0 ? viewedArchive.Seed : viewedInfo?.Seed ?? "";
        }
    }

    internal void InitializeArchiveBanner(Container header)
    {
        archiveBanner.AddThemeConstantOverride("separation",12);
        overlay.BindTheme(()=>archiveCaption.AddThemeColorOverride("font_color",ReportPalette.Accent));
        archiveCaption.AddThemeFontSizeOverride("font_size",17);
        returnToLive.Pressed+=()=>ReturnFromHistory(Page.Overview);
        archiveBanner.AddChild(returnToLive);
        archiveBanner.AddChild(archiveCaption);
        header.AddChild(archiveBanner);
        archiveBanner.Visible=false;
    }

    internal void CheckHistoryProfile()
    {
        int profile=ModRuntime.ProfileId;
        if(historyProfile==profile)return;
        bool wasBrowsing=BrowsingHistory;
        historyProfile=profile;
        liveGlobalView=null;
        ClearArchive();
        if(wasBrowsing)ShowArchiveList();
    }

    private void ClearArchive()
    {
        ResetArchiveManagement();
        ResetArchiveIndex();
        archivePage=0;
        overlay.Navigation.historyPositions.Clear();
        if(overlay.Navigation.renderedView is {Page:Page.History})overlay.Navigation.renderedView=null;
        checkDeletedArchive=false;
        viewedArchive=null;
        viewedInfo=null;
        viewedRoute=null;
        archiveReadFailed=false;
    }

    internal void ShowArchiveList()
    {
        if(!BrowsingHistory)
            liveGlobalView=HasLiveReport && overlay.scope==Scope.Run?(ModRuntime.SelectedRunKey,overlay.selectedPlayer):null;
        ResetArchiveIndex();
        ResetArchiveManagement();
        archiveReadFailed=false;
        overlay.page=Page.History;
        overlay.viewingRoom=false;
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    internal void OpenHistoryAtMenu()
    {
        CheckHistoryProfile();
        if(viewedArchive==null)ShowArchiveList();
    }

    internal void OpenNativeHistory(NRunHistory screen)
    {
        var focus=overlay.tree.Root.GuiGetFocusOwner();
        nativeHistoryFocus=focus!=null && screen.IsAncestorOf(focus)?focus:null;
        CheckHistoryProfile();
        ClearArchive();
        ShowArchiveList();
        if(Game.NativeHistorySelection.Read(screen) is {} history && ModRuntime.FindNativeArchive(history) is {} run)
            OpenArchive(run);
    }

    internal bool selectLatestFight;
    internal string? requestedFightPlayer;

    internal void ReturnFromHistory(Page destination,string? playerId=null,bool wholeRun=false)
    {
        if(destination==Page.Overview)overlay.Overview.ExpandOverviewStatistics();
        if(HasLiveReport)
        {
            var global=liveGlobalView;
            bool restoreGlobal=playerId==null && global?.RunKey==ModRuntime.SelectedRunKey;
            liveGlobalView=null;
            ClearArchive();
            overlay.scope=wholeRun || restoreGlobal?Scope.Run:Scope.Floor;
            overlay.displayedHistory=null;
            selectLatestFight=true;
            requestedFightPlayer=restoreGlobal?global?.PlayerId:playerId;
        }
        else if(viewedArchive==null)return;
        else if(overlay.scope==Scope.Floor && overlay.Route.stops.LastOrDefault(s=>overlay.Route.pinnedStop==null || s.Id==overlay.Route.pinnedStop)?.BattleId=="")
            overlay.scope=Scope.Run;
        overlay.page=destination;
        ResetArchiveManagement();
        overlay.viewingRoom=false;
        overlay.resetScroll=overlay.refreshRequested=true;
    }

    private static string HistoryDate(ArchivedRunInfo run) => run.UpdatedUtc==default
        ? ModText.Get("history.timeUnavailable")
        : GameLabels.HistoryTime(run.UpdatedUtc);

    private static string HistorySeed(string seed) => string.IsNullOrEmpty(seed)
        ? ModText.Get("history.seedUnavailable") : GameLabels.SeedText(seed);

    internal void UpdateArchiveBanner()
    {
        bool list=overlay.page==Page.History;
        archiveBanner.Visible=!list && viewedInfo!=null;
        returnToLive.Visible=HasLiveReport;
        returnToLive.Text=ModText.Get("history.returnToCurrentRun");
        if(!archiveBanner.Visible)return;
        string full=ModText.Get("history.archivedReport")+"    "+HistoryDate(viewedInfo!)+"    "+HistorySeed(ViewedSeed);
        archiveCaption.Text=overlay.ReportWidth>=1570?full:overlay.ReportWidth<1100?ModText.Get("history.archivedReport"):
            ModText.Get("history.archivedReport")+"    "+HistorySeed(ViewedSeed);
        float width=archiveCaption.GetThemeFont("font").GetStringSize(archiveCaption.Text,fontSize:17).X;
        archiveCaption.CustomMinimumSize=new(Math.Min(Mathf.Ceil(width)+4,overlay.ReportWidth*.28f),0);
        ReportHints.Set(archiveCaption,archiveCaption.Text==full?"":full);
        ReportHints.WhenClipped(archiveCaption);
    }

    internal void ResetArchiveIndex()
    {
        archiveCancel?.Cancel();
        archiveCancel?.Dispose();
        archiveCancel=null;
        archiveQuery=null;
        archiveLoad=null;
        archiveIndex=null;
    }

    private bool ArchiveIndexReady()
    {
        if(archiveIndex!=null)return true;
        if(archiveLoad==null)
        {
            var query=archiveQuery=new ModRuntime.ArchiveQuery();
            archiveCancel=new CancellationTokenSource();
            var token=archiveCancel.Token;
            archiveLoad=Task.Run(()=>query.Read(token),token);
        }
        if(!archiveLoad.IsCompleted)
        {
            Text(overlay.content,ModText.Get("history.loading"),true);
            return false;
        }
        if(!archiveLoad.IsCompletedSuccessfully)
        {
            GD.PushWarning("[CombatStatistics] History list: "+archiveLoad.Exception?.GetBaseException().Message);
            ResetArchiveIndex();
            Text(overlay.content,ModText.Get("history.loadFailed"),true);
            return false;
        }
        archiveIndex=archiveLoad.Result;
        archiveLoad=null;
        archiveCancel!.Dispose();
        archiveCancel=null;
        if(checkDeletedArchive && viewedInfo is {} previous && !archiveIndex.Any(r=>r.Key==previous.Key))
        {
            viewedInfo=null;
            viewedArchive=null;
            viewedRoute=null;
        }
        checkDeletedArchive=false;
        archivePage=Math.Clamp(archivePage,0,Math.Max(0,archiveIndex.Count-1)/ArchivesPerPage);
        return true;
    }

    private void ArchivePages(HFlowContainer menu,int count)
    {
        if(count<=ArchivesPerPage)return;
        int pages=(count-1)/ArchivesPerPage+1;
        void Go(int index)
        {
            archivePage=index;
            overlay.refreshRequested=true;
        }
        var controls=new HBoxContainer {Name="ArchivePages"};
        menu.AddChild(controls);
        void Arrow(string name,string text,string hint,int index)
        {
            var button=ActionButton(text,()=>Go(index),clipText:false);
            button.Name=name;
            button.CustomMinimumSize=new(40,38);
            button.Disabled=index<0 || index>=pages;
            button.AccessibilityName=ModText.Get(hint);
            ReportHints.Set(button,button.AccessibilityName);
            controls.AddChild(button);
        }
        Arrow("ArchivePrevious","‹","history.previous",archivePage-1);
        var picker=ReportSortPicker.Create("ArchivePage");
        picker.AccessibilityName=ModText.Get("history.jump");
        picker.FitToLongestItem=true;
        for(int i=0;i<pages;i++)
            picker.AddItem($"{i*ArchivesPerPage+1}–{Math.Min(count,(i+1)*ArchivesPerPage)} / {count}");
        picker.Select(archivePage);
        picker.ItemSelected+=i=>Go((int)i);
        controls.AddChild(picker);
        Arrow("ArchiveNext","›","history.next",archivePage+1);
    }

    internal void DrawArchivedRuns()
    {
        if(ModRuntime.ProfileId<0)
        {
            Text(overlay.content,ModText.Get("history.selectAGameProfile"),true);
            return;
        }
        if(!ArchiveIndexReady() || archiveIndex==null)return;
        if(archiveReadFailed)
            Text(overlay.content,ModText.Get("history.unableToReadThisReport"),true);
        DrawArchiveManagement(archiveIndex);
        if(archiveIndex.Count==0)
        {
            Text(overlay.content,ModText.Get("history.noArchivedRunsForThisProfile"),true);
            return;
        }
        var list=new VBoxContainer {Name="ArchivedRuns",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        list.AddThemeConstantOverride("separation",10);
        overlay.content.AddChild(list);
        int start=archivePage*ArchivesPerPage;
        archiveQuery!.Complete(archiveIndex,start,ArchivesPerPage);
        foreach(var run in archiveIndex.Skip(start).Take(ArchivesPerPage))
        {
            var title=HistoryDate(run)+"    "+HistorySeed(run.Seed);
            var stats=RouteNavigation.FloorText(run.Floors)+"    "+ModText.Get(run.Battles == 1 ? "common.battleCount.one" : "common.battleCount.other", N(run.Battles));

            var entry=new ReportSelectionRow(title,managingArchives,selectedArchives.Contains(run.Key),()=>
            {
                if(managingArchives)ToggleArchiveSelection(run);
                else OpenArchive(run);
            },"ArchiveSelectRun");
            entry.Action.SetMeta("archive_key",run.Key);
            list.AddChild(entry.Root);

            var lines=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            lines.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
            lines.AddThemeConstantOverride("separation",3);
            entry.Content.AddChild(lines);
            var heading=new Label {Text=title,AutowrapMode=TextServer.AutowrapMode.WordSmart,
                MouseFilter=Control.MouseFilterEnum.Ignore};
            heading.AddThemeFontSizeOverride("font_size",24);
            lines.AddChild(heading);
            Text(lines,stats,true);
            var description=new List<string> {title,stats};
            if(run.Players.Count>0)
            {
                var roster=new HFlowContainer {Name="ArchivePlayers",MouseFilter=Control.MouseFilterEnum.Ignore};
                roster.AddThemeConstantOverride("h_separation",24);
                lines.AddChild(roster);
                foreach(var player in run.Players)
                {
                    string name=MemberName(run.Players,player);
                    var row=new ReportDetailRow(roster,name,overlay.CharacterPortrait(player.CharacterId),compact:true,titleLimit:200);
                    if(player.Vitals is {} vitals)
                    {
                        new OverviewPage.VitalBadges(row.Metrics,"Archive",passive:true).Show(vitals);
                        description.Add(name+"  "+OverviewPage.FormatVitals(vitals));
                    }
                    else description.Add(name);
                }
            }
            if(managingArchives && !run.CanDelete)Text(lines,ModText.Get("history.protected"),true);

            var metadata=new VBoxContainer {MouseFilter=Control.MouseFilterEnum.Ignore};
            entry.Content.AddChild(metadata);
            var status=ReportRunStatus.Create(run.Outcome);
            status.Name="ArchiveStatus";
            var outcomeRow=new HBoxContainer {Name="ArchiveOutcome",MouseFilter=Control.MouseFilterEnum.Ignore};
            outcomeRow.AddThemeConstantOverride("separation",12);metadata.AddChild(outcomeRow);
            if(run.RunMode.Length>0 || run.Ascension.HasValue)
            {
                string caption=run.RunMode.Length>0?GameLabels.TryNativeTerm("run_history","GAME_MODE."+run.RunMode)??run.RunMode:"";
                if(run.Ascension is {} ascension)caption+=(caption.Length>0?" ":"")+"A"+ascension;
                var mode=new Label {Name="ArchiveMode",Text=caption,VerticalAlignment=VerticalAlignment.Center,
                    MouseFilter=Control.MouseFilterEnum.Ignore};
                mode.AddThemeColorOverride("font_color",ReportPalette.Muted);
                outcomeRow.AddChild(mode);description.Add(caption);
            }
            outcomeRow.AddChild(status);
            description.Add(status.Text);
            entry.Action.AccessibilityName=string.Join(" · ",description);
            if(!managingArchives)continue;
            var size=new Label {Name="ArchiveSize",Text=ArchiveSize(run.Bytes),
                HorizontalAlignment=HorizontalAlignment.Right,MouseFilter=Control.MouseFilterEnum.Ignore};
            size.AddThemeColorOverride("font_color",ReportPalette.Muted);
            metadata.AddChild(size);
        }
    }

    private void OpenArchive(ArchivedRunInfo run)
    {
        var data=ModRuntime.ReadArchivedRun(run.Key);
        if(data==null)
        {
            archiveReadFailed=true;
            ResetArchiveIndex();
            overlay.refreshRequested=true;
            return;
        }
        viewedInfo=run;
        viewedArchive=data;
        viewedRoute=RunRoute.WithBattles(data.Route,data.Battles);
        archiveReadFailed=false;
        overlay.page=Page.Overview;
        overlay.Overview.ExpandOverviewStatistics();
        overlay.scope=data.Battles.Count>0?Scope.Run:Scope.Floor;
        overlay.displayedHistory=null;
        overlay.viewingRoom=false;
        overlay.resetScroll=overlay.refreshRequested=true;
        overlay.Sharing.RefreshShareButtons();
    }
}
