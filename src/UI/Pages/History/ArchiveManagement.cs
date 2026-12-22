using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class HistoryPage
{
    private readonly HashSet<string> selectedArchives=new(StringComparer.Ordinal);
    private readonly HashSet<string> approvedProtectedArchives=new(StringComparer.Ordinal);
    internal readonly HFlowContainer archiveActions=new() {Name="ArchiveActions",Visible=false};
    internal readonly HFlowContainer archiveMenu=new() {Name="ArchiveManagement",Visible=false};
    private readonly Label archiveSelection=new() {Name="ArchiveSelection",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
    internal readonly ConfirmationDialog archiveDeleteDialog=new() {Name="ArchiveDeleteConfirmation"};
    private readonly ConfirmationDialog archiveProtectedDialog=new() {Name="ArchiveProtectedConfirmation"};
    private readonly AcceptDialog archiveImportResultDialog=new() {Name="ArchiveImportResult"};
    private readonly FileDialog archiveTransferDialog=new() {Name="ArchiveTransferDialog",
        Access=FileDialog.AccessEnum.Filesystem,UseNativeDialog=true};
    private Button deleteArchives=null!;
    private Button exportArchives=null!;
    private Button importArchives=null!;
    internal bool managingArchives;
    private string archiveManagementResult="";
    internal (int Profile,List<ArchivedRunInfo> Rows)? pendingArchiveDeletion;
    private (int Profile,List<ArchivedRunInfo>? Rows)? pendingArchiveTransfer;
    private (int Profile,List<string> Keys)? pendingProtectedSelection;

    internal void InitializeArchiveManagement()
    {
        archiveActions.AddThemeConstantOverride("h_separation",12);
        overlay.body.AddChild(archiveActions);
        archiveActions.AddChild(archiveSelection);
        importArchives=ActionButton("",()=>ChooseArchiveFile(import:true));
        importArchives.Name="ArchiveImport";
        importArchives.ClipText=false;
        archiveActions.AddChild(importArchives);
        exportArchives=ActionButton("",()=>ChooseArchiveFile(import:false));
        exportArchives.Name="ArchiveExportSelected";
        exportArchives.ClipText=false;
        archiveActions.AddChild(exportArchives);
        deleteArchives=ActionButton("",ConfirmArchiveDeletion);
        deleteArchives.Name="ArchiveDeleteSelected";
        deleteArchives.ClipText=false;
        archiveActions.AddChild(deleteArchives);
        archiveDeleteDialog.Theme=overlay.reportTheme;
        overlay.layer.AddChild(archiveDeleteDialog);
        archiveDeleteDialog.Canceled+=()=>pendingArchiveDeletion=null;
        archiveDeleteDialog.Confirmed+=DeleteSelectedArchives;
        archiveProtectedDialog.Theme=archiveImportResultDialog.Theme=overlay.reportTheme;
        overlay.layer.AddChild(archiveProtectedDialog);
        overlay.layer.AddChild(archiveImportResultDialog);
        archiveProtectedDialog.Canceled+=()=>pendingProtectedSelection=null;
        archiveProtectedDialog.Confirmed+=ConfirmProtectedSelection;
        archiveTransferDialog.Theme=overlay.reportTheme;
        archiveTransferDialog.AddFilter("*.zip","ZIP");
        overlay.layer.AddChild(archiveTransferDialog);
        archiveTransferDialog.Canceled+=()=>pendingArchiveTransfer=null;
        archiveTransferDialog.FileSelected+=TransferSelectedArchives;
    }

    private void ResetArchiveManagement()
    {
        managingArchives=false;
        selectedArchives.Clear();
        approvedProtectedArchives.Clear();
        archiveManagementResult="";
        pendingArchiveDeletion=null;
        archiveDeleteDialog.Hide();
        pendingArchiveTransfer=null;
        archiveTransferDialog.Hide();
        pendingProtectedSelection=null;
        archiveProtectedDialog.Hide();
        archiveImportResultDialog.Hide();
    }

    internal void ConfigureArchiveDialogTheme()
    {
        var panel=Plate(ReportPalette.Paper,ReportPalette.Rule,6);
        overlay.reportTheme.SetStylebox("panel","AcceptDialog",panel);
        var title=Plate(ReportPalette.DialogTitleFace,ReportPalette.Rule,6);
        title.ExpandMarginTop=32;
        overlay.reportTheme.SetStylebox("embedded_border","Window",title);
        overlay.reportTheme.SetStylebox("embedded_unfocused_border","Window",title);
        overlay.reportTheme.SetColor("title_color","Window",ReportPalette.DialogTitleInk);
        overlay.reportTheme.SetConstant("title_height","Window",32);
    }

    private void DrawArchiveManagement(List<ArchivedRunInfo> runs)
    {
        var allowed=runs.Select(r=>r.Key).ToHashSet(StringComparer.Ordinal);
        selectedArchives.IntersectWith(allowed);
        approvedProtectedArchives.IntersectWith(selectedArchives);
        if(archiveManagementResult.Length>0)Text(overlay.content,archiveManagementResult);
        var menu=archiveMenu;
        menu.Visible=true;
        var manage=ActionButton(managingArchives?ModText.Get("archive.done"):ModText.Get("archive.manage"),()=>
        {
            managingArchives=!managingArchives;
            selectedArchives.Clear();
            approvedProtectedArchives.Clear();
            archiveManagementResult="";
            overlay.refreshRequested=true;
        });
        manage.Name="ArchiveManage";
        manage.ClipText=false;
        menu.AddChild(manage);
        ArchivePages(menu,runs.Count);
        if(!managingArchives)return;
        bool all=allowed.Count>0 && selectedArchives.Count==allowed.Count;
        var selectAll=ActionButton(all?ModText.Get("archive.clearSelection"):ModText.Get("archive.selectAll"),()=>
        {
            if(all)
            {
                selectedArchives.Clear();
                approvedProtectedArchives.Clear();
            }
            else SelectArchiveRows(runs);
            overlay.refreshRequested=true;
        });
        selectAll.Name="ArchiveSelectAll";
        selectAll.ClipText=false;
        selectAll.Disabled=allowed.Count==0;
        menu.AddChild(selectAll);
        archiveActions.Visible=true;
        string size=ArchiveSize(runs.Where(r=>selectedArchives.Contains(r.Key)).Sum(r=>r.Bytes));
        archiveSelection.Text=ModText.Get("archive.selectedCountAndSize", selectedArchives.Count, size);
        importArchives.Text=ModText.Get("archive.import");
        exportArchives.Text=ModText.Get("archive.exportSelected");
        exportArchives.Disabled=selectedArchives.Count==0;
        deleteArchives.Text=ModText.Get("archive.deleteSelected");
        deleteArchives.Disabled=!runs.Any(r=>selectedArchives.Contains(r.Key) && CanDeleteSelected(r));
    }

    private void ToggleArchiveSelection(ArchivedRunInfo run)
    {
        if(!managingArchives)return;
        if(selectedArchives.Remove(run.Key))approvedProtectedArchives.Remove(run.Key);
        else SelectArchiveRows([run]);
        overlay.refreshRequested=true;
    }

    private void SelectArchiveRows(IEnumerable<ArchivedRunInfo> rows)
    {
        var added=rows.Where(r=>!selectedArchives.Contains(r.Key)).ToList();
        selectedArchives.UnionWith(added.Where(r=>r.CanDelete).Select(r=>r.Key));
        var protectedKeys=added.Where(r=>!r.CanDelete).Select(r=>r.Key).ToList();
        if(protectedKeys.Count==0)return;
        pendingProtectedSelection=(ModRuntime.ProfileId,protectedKeys);
        archiveProtectedDialog.Title=ModText.Get("history.protected");
        archiveProtectedDialog.DialogText=ModText.Get("archive.confirmProtectedSelection",protectedKeys.Count);
        archiveProtectedDialog.OkButtonText=ModText.Get("archive.selectProtected");
        SetArchiveCancel(archiveProtectedDialog);
        archiveProtectedDialog.PopupCentered();
        archiveProtectedDialog.GetCancelButton().GrabFocus();
    }

    private void ConfirmProtectedSelection()
    {
        if(pendingProtectedSelection is not {} pending)return;
        pendingProtectedSelection=null;
        if(overlay.page!=Page.History || !managingArchives || pending.Profile!=ModRuntime.ProfileId)return;
        selectedArchives.UnionWith(pending.Keys);
        approvedProtectedArchives.UnionWith(pending.Keys);
        overlay.refreshRequested=true;
    }

    private bool CanDeleteSelected(ArchivedRunInfo run)
        => run.CanDelete || approvedProtectedArchives.Contains(run.Key);

    private static void SetArchiveCancel(ConfirmationDialog dialog)
    {
        if(GameLabels.TryNativeTerm("main_menu_ui", "PROFILE_SCREEN.DELETE_CONFIRM_POPUP.cancel") is {} cancel)
            dialog.CancelButtonText=cancel;
    }

    private void ConfirmArchiveDeletion()
    {
        if(overlay.page!=Page.History || !managingArchives || archiveIndex==null)return;
        var rows=SelectedArchiveRows().Where(CanDeleteSelected).ToList();
        if(rows.Count==0)return;
        pendingArchiveDeletion=(ModRuntime.ProfileId,rows);
        string size=ArchiveSize(rows.Sum(r=>r.Bytes));
        archiveDeleteDialog.Title=ModText.Get("archive.deleteArchivedReports");
        archiveDeleteDialog.DialogText=ModText.Get("archive.confirmDeletion", rows.Count, size);
        if(GameLabels.TryNativeTerm("main_menu_ui", "PROFILE_SCREEN.DELETE_CONFIRM_POPUP.delete") is {} delete)
            archiveDeleteDialog.OkButtonText=delete;
        SetArchiveCancel(archiveDeleteDialog);
        archiveDeleteDialog.PopupCentered();
        archiveDeleteDialog.GetCancelButton().GrabFocus();
    }

    private List<ArchivedRunInfo> SelectedArchiveRows()
        => archiveIndex?.Where(r=>selectedArchives.Contains(r.Key)).Select(r=>r with {}).ToList() ?? [];

    internal void ChooseArchiveFile(bool import)
    {
        if(overlay.page!=Page.History || !managingArchives || ModRuntime.ProfileId<0 || pendingArchiveTransfer!=null)return;
        if(!import && archiveIndex!=null)
            for(int i=0;i<archiveIndex.Count;i++)
                if(selectedArchives.Contains(archiveIndex[i].Key))archiveQuery?.Complete(archiveIndex,i,1);
        var rows=import?null:SelectedArchiveRows();
        if(rows is {Count:0})return;
        pendingArchiveTransfer=(ModRuntime.ProfileId,rows);
        archiveTransferDialog.FileMode=import?FileDialog.FileModeEnum.OpenFile:FileDialog.FileModeEnum.SaveFile;
        archiveTransferDialog.Title=ModText.Get(import?"archive.import":"archive.exportSelected");
        archiveTransferDialog.CurrentFile=import?"":overlay.Sharing.ArchiveExportName(rows!);
        archiveTransferDialog.PopupCentered();
    }

    private void TransferSelectedArchives(string path)
    {
        if(pendingArchiveTransfer is not {} batch)return;
        pendingArchiveTransfer=null;
        if(overlay.page!=Page.History || !managingArchives || batch.Profile!=ModRuntime.ProfileId)return;
        bool importing=batch.Rows==null;
        var result=batch.Rows is {} rows?ModRuntime.ExportArchivedRuns(batch.Profile,rows,path):
            ModRuntime.ImportArchivedRuns(batch.Profile,path);
        if(importing)ResetArchiveIndex();
        archiveManagementResult=result==null?
            ModText.Get(importing?"archive.importFailed":"archive.exportFailed"):
            ModText.Get(importing?"archive.importResult":"archive.exportResult",result.Written,result.Skipped,result.Failed);
        if(importing)
        {
            archiveImportResultDialog.Title=ModText.Get("archive.import");
            archiveImportResultDialog.DialogText=archiveManagementResult;
            archiveImportResultDialog.PopupCentered();
        }
        overlay.refreshRequested=true;
    }

    private void DeleteSelectedArchives()
    {
        if(pendingArchiveDeletion is not {} batch)return;
        pendingArchiveDeletion=null;
        if(overlay.page!=Page.History || !managingArchives)return;
        var outcome=ModRuntime.DeleteArchivedRuns(batch.Profile,batch.Rows,approvedProtectedArchives);
        selectedArchives.ExceptWith(batch.Rows.Select(r=>r.Key));
        approvedProtectedArchives.ExceptWith(batch.Rows.Select(r=>r.Key));
        ResetArchiveIndex();
        checkDeletedArchive=outcome.Removed>0 && viewedInfo is {} previous && batch.Rows.Any(r=>r.Key==previous.Key);
        archiveManagementResult=ModText.Get("archive.deletedCount", outcome.Removed);
        if(outcome.Failed>0)
            archiveManagementResult+=" "+ModText.Get("archive.deletionFailedCount", outcome.Failed);
        if(outcome.CleanupPending>0)
            archiveManagementResult+=" "+ModText.Get("archive.someFilesStillOccupyDiskSpace");
        overlay.refreshRequested=true;
    }

    private static string ArchiveSize(long bytes) =>
        bytes>=1048576?N(Math.Round(bytes/1048576m,1))+" MiB":bytes>=1024?
            N(Math.Round(bytes/1024m,1))+" KiB":bytes+" B";
}
