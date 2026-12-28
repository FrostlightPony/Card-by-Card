using System;
using System.IO;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class ReportSharing(CombatReportOverlay overlay)
{
    internal readonly Button copySeed=new(){Name="CopySeed"};
    internal readonly Button exportImage=new(){Name="ExportImage"};
    internal readonly Button shareNotice=new(){Name="ShareNotice",Visible=false};
    private bool exporting;
    private int noticeRevision;
    private string? exportFolder;

    internal void InitializeSharing(HBoxContainer header)
    {
        foreach(var button in new[]{copySeed,exportImage})
        {
            button.SizeFlagsVertical=Control.SizeFlags.ShrinkCenter;
            header.AddChild(button);
        }
        copySeed.Pressed+=()=>WriteSelectedSeed(CopySeed);
        exportImage.Pressed+=ExportViewedImage;
        overlay.layer.AddChild(shareNotice);
        shareNotice.Theme=overlay.reportTheme;
        shareNotice.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop);
        shareNotice.Pressed+=()=>
        {
            if(exportFolder is {} folder) CopyToClipboard(folder,"share.folderCopied");
            else shareNotice.Hide();
        };
    }

    internal void RefreshShareButtons()
    {
        copySeed.Visible=exportImage.Visible=overlay.page is not (Page.History or Page.Settings);
        SetActionIcon(copySeed,"copy",ModText.Get("share.copySeed"));
        SetActionIcon(exportImage,"image",ModText.Get("share.exportImage"));
        copySeed.Disabled=string.IsNullOrEmpty(overlay.History.ViewedSeed);
        ReportHints.Set(copySeed,copySeed.Disabled ? ModText.Get("share.noShareableSeedForThisSelection") : copySeed.AccessibilityName+"\n"+overlay.History.ViewedSeed);
        exportImage.Disabled=exporting || overlay.page==Page.History;
    }

    internal bool TryCopyNativeHistorySeed()
    {
        if(overlay.opened || Game.NativeHistorySelection.CurrentSeed is not {Length:>0} seed ||
            overlay.ReportDialogBlocksInput())return false;
        CopySeed(seed);
        return true;
    }

    private void CopySeed(string seed)=>CopyToClipboard(seed,"share.seedCopied");

    private void CopyToClipboard(string value,string successKey)
    {
        if(!DisplayServer.HasFeature(DisplayServer.Feature.Clipboard))
        {
            Notice(ModText.Get("share.clipboardUnavailable"));
            return;
        }
        DisplayServer.ClipboardSet(value);
        Notice(ModText.Get(DisplayServer.ClipboardGet()==value?successKey:"share.copyFailed"));
    }

    internal void WriteSelectedSeed(Action<string> write)
    {
        if(overlay.History.ViewedSeed is {Length:>0} seed) write(seed);
    }

    private async void ExportViewedImage()
    {
        if(exporting || !overlay.opened || overlay.page==Page.History) return;
        exporting=true;
        var selection=(overlay.page,overlay.scope,overlay.Route.pinnedStop,overlay.Route.rangeAnchor,overlay.Route.browsedFilterAct,overlay.Route.selectedEncounterGroup,overlay.selectedPlayer,overlay.History.viewedArchive);
        shareNotice.Hide();
        try
        {
            // Wait for the selected page and any virtualized native card faces to draw.
            await overlay.tree.ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
            if(!overlay.opened || selection!=(overlay.page,overlay.scope,overlay.Route.pinnedStop,overlay.Route.rangeAnchor,overlay.Route.browsedFilterAct,overlay.Route.selectedEncounterGroup,overlay.selectedPlayer,overlay.History.viewedArchive)) return;
            using var image=overlay.tree.Root.GetTexture().GetImage();
            string folder=ProjectSettings.GlobalizePath("user://CombatStatistics/exports");
            Directory.CreateDirectory(folder);
            if(image==null || image.IsEmpty())
                throw new IOException("Could not save report PNG");
            SaveExportImage(folder,ViewedImageName(),image.SavePngToBuffer());
            Notice(ModText.Get("share.savedCopyFolder",folder),folder);
        }
        catch(Exception ex)
        {
            GD.PushWarning("[CombatStatistics] Export image: "+ex.Message);
            Notice(ModText.Get("share.couldNotSaveReportImage"));
        }
        finally { exporting=false; RefreshShareButtons(); }
    }

    private void Notice(string message,string? folder=null)
    {
        exportFolder=folder;
        shareNotice.Text=message;
        ReportHints.Set(shareNotice,folder??"");
        shareNotice.Show();
        shareNotice.ResetSize();
        shareNotice.Position=new Vector2((overlay.tree.Root.GetVisibleRect().Size.X-shareNotice.Size.X)/2,80);
        int revision=++noticeRevision;
        overlay.tree.CreateTimer(folder==null?2:5).Timeout+=()=>
        {
            if(revision==noticeRevision && GodotObject.IsInstanceValid(shareNotice)) shareNotice.Hide();
        };
    }
}
