using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class ReportSharing
{
    internal IReadOnlyList<PlayerReport> exportRoster=[];

    private static DateTime RunLocalTime(string key,DateTime fallback)
    {
        var parts=key.Split('-');
        if(parts.Length>=3 && long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out long seconds)
            && seconds is >0 and <=253402300799)
            return DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
        return fallback;
    }

    private static string PartyName(IReadOnlyList<PlayerReport> players,string? selected=null)
    {
        if(players.Count>1 && selected==null)return ModText.Get("transfer.players",players.Count);
        var member=players.FirstOrDefault(p=>p.Id==selected)??players.FirstOrDefault();
        return member==null?"":ModelLabel("CHARACTER",member.CharacterId,"");
    }

    private const string DefaultImageName="{date}_{time}_{party}_{ascension}_{scope}_{page}";
    private const string DefaultArchiveName="{date}_{time}_{party}_{ascension}_{result}";
    private const string DefaultBatchName="{date}_{batch}_{runs}";

    private static string FormatName(string? template,string standard,DateTime when,string party="",int? ascension=null,
        string scope="",string page="",string result="",int count=0,List<(int Start,int Length)>? spans=null)
    {
        var pattern=string.IsNullOrWhiteSpace(template)?standard:template;
        string Expand(string part)=>Regex.Replace(part,@"\{([a-z]+|text:[^{}]*)\}",match=>match.Groups[1].Value switch
        {
            "date"=>when.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
            "time"=>when.ToString("HHmm",CultureInfo.InvariantCulture),
            "party"=>party, "ascension"=>ascension.HasValue?"A"+ascension:"",
            "scope"=>scope, "page"=>page, "result"=>result,
            "batch"=>count>0?ModText.Get("transfer.batch"):"",
            "runs"=>count>0?ModText.Get("transfer.runs",count):"",
            string token when token.StartsWith("text:",StringComparison.Ordinal)=>Uri.UnescapeDataString(token[5..]),
            _=>match.Value
        });
        string name="";
        foreach(var part in pattern.Split('_',StringSplitOptions.RemoveEmptyEntries))
        {
            string value=Regex.Replace(Expand(part).Trim(),"""[\s<>:"/\\|?*\p{Cc}]+""","-").Trim('_','-','.');
            int start=name.Length;
            if(value.Length>0 && start<150)
            {
                if(start>0)start++;
                int length=Math.Min(value.Length,150-start);
                if(length>0 && char.IsHighSurrogate(value[length-1]))length--;
                if(length>0)name+=(name.Length>0?"_":"")+value[..length];
            }
            spans?.Add((Math.Min(start,name.Length),Math.Max(0,name.Length-start)));
        }
        return name.Length>0?name:when.ToString("yyyy-MM-dd_HHmm",CultureInfo.InvariantCulture);
    }

    private string ViewedImageName()
    {
        var stop=overlay.Route.stops.Find(s=>s.Id==overlay.Route.pinnedStop)??overlay.Route.stops.LastOrDefault();
        string range=overlay.page==Page.Acts?ModText.Get("transfer.fullRun"):overlay.scope switch
        {
            Scope.Run=>ModText.Get("transfer.fullRun"),
            Scope.Act when overlay.Route.selectedEncounterGroup is {} group=>RouteNavigation.ActText(group.Act)+" "+group.Caption,
            Scope.Act=>RouteNavigation.ActText(overlay.Route.shownFilterAct),
            Scope.Rooms when overlay.Route.scopedStops.Count>0=>overlay.Route.RangeCaption,
            _=>stop!=null?RouteNavigation.FloorText(stop.Node.Floor):overlay.floorValue.Text.Trim('—')
        };
        var fallback=overlay.History.viewedInfo is {UpdatedUtc:var updated} && updated!=default?updated.ToLocalTime():DateTime.Now;
        var time=RunLocalTime(overlay.History.viewedArchive?.RunKey??ModRuntime.SelectedRunKey,fallback);
        string title=overlay.viewingRoom && stop!=null && overlay.page is not (Page.Deck or Page.Relics or Page.Potions or Page.Accolades)
            ? RouteNavigation.RoomTitle(stop):overlay.Navigation.PageName(overlay.page);
        string party=PartyName(exportRoster,overlay.page is Page.TeamSupport or Page.Overview || overlay.page==Page.Acts && !overlay.Acts.compareCardActs?null:overlay.selectedPlayer);
        return FormatName(overlay.preferences.ImageNameTemplate,DefaultImageName,time,party,overlay.History.viewedArchive==null?ModRuntime.CurrentAscension:overlay.History.viewedArchive.Ascension??overlay.History.viewedInfo?.Ascension,range,title);
    }

    internal string ArchiveExportName(IReadOnlyList<ArchivedRunInfo> rows)
    {
        if(rows.Count!=1)
            return FormatName(overlay.preferences.BatchNameTemplate,DefaultBatchName,DateTime.Now,count:rows.Count)+"_CardByCard.zip";
        var row=rows[0];
        var time=RunLocalTime(row.Key,row.UpdatedUtc==default?DateTime.Now:row.UpdatedUtc.ToLocalTime());
        string result=row.Outcome switch
        {
            RunOutcome.Victory=>ModText.Get("history.victory"),
            RunOutcome.Defeat=>ModText.Get("history.defeat"),
            _=>row.InProgress?ModText.Get("history.inProgress"):""
        };
        return FormatName(overlay.preferences.ArchiveNameTemplate,DefaultArchiveName,time,PartyName(row.Players),row.Ascension,result:result)+"_CardByCard.zip";
    }

    private static void SaveExportImage(string folder,string stem,byte[] png)
    {
        if(png.Length==0)throw new IOException("Empty PNG");
        for(int copy=1;;copy++)
        {
            string suffix=copy==1?"":"_"+copy.ToString("D2",CultureInfo.InvariantCulture);
            string path=Path.Combine(folder,stem+suffix+"_CardByCard.png");
            FileStream output;
            try { output=new FileStream(path,FileMode.CreateNew,System.IO.FileAccess.Write,FileShare.None); }
            catch(IOException) when(File.Exists(path)) { continue; }
            try { using(output)output.Write(png); }
            catch { File.Delete(path); throw; }
            return;
        }
    }

    private string exportNameKind="Image";

    internal void DrawTransferSettings(VBoxContainer parent)
    {
        parent.AddThemeConstantOverride("separation",12);
        var actions=new HFlowContainer();
        SettingsPage.SettingField(parent,ModText.Get("transfer.archives")).AddChild(actions);
        foreach(bool import in new[]{true,false})
        {
            var button=ActionButton(ModText.Get(import?"transfer.import":"transfer.export"),()=>
            {
                overlay.Navigation.SetPage(Page.History);
                overlay.History.managingArchives=true;
                if(import)overlay.History.ChooseArchiveFile(true);
            });
            button.Name=import?"SettingsImportZip":"SettingsExportRuns";
            button.Disabled=ModRuntime.ProfileId<0;
            button.ClipText=false;
            actions.AddChild(button);
        }

        var tabs=new HFlowContainer();
        parent.AddChild(tabs);
        foreach(string kind in new[]{"Image","Archive","Batch"})
        {
            var tab=overlay.Navigation.ReportTab("ConfigureName"+kind,ModText.Get("transfer.name"+kind),()=>
            {exportNameKind=kind;overlay.refreshRequested=true;},compact:true,persistent:false);
            tab.SetPressedNoSignal(exportNameKind==kind);
            tabs.AddChild(tab);
        }
        var when=DateTime.Today.AddHours(19.5);
        string party=ModelLabel("CHARACTER","CHARACTER.IRONCLAD","");
        switch(exportNameKind)
        {
            case "Archive":
                DrawNameEditor(parent,overlay.preferences.ArchiveNameTemplate,DefaultArchiveName,".zip",
                    value=>overlay.preferences.ArchiveNameTemplate=value,
                    (value,spans)=>FormatName(value,DefaultArchiveName,when,party,10,result:ModText.Get("history.victory"),spans:spans));
                break;
            case "Batch":
                DrawNameEditor(parent,overlay.preferences.BatchNameTemplate,DefaultBatchName,".zip",
                    value=>overlay.preferences.BatchNameTemplate=value,
                    (value,spans)=>FormatName(value,DefaultBatchName,when,count:2,spans:spans));
                break;
            default:
                DrawNameEditor(parent,overlay.preferences.ImageNameTemplate,DefaultImageName,".png",
                    value=>overlay.preferences.ImageNameTemplate=value,
                    (value,spans)=>FormatName(value,DefaultImageName,when,party,10,RouteNavigation.FloorText(18),overlay.Navigation.PageName(Page.Overview),spans:spans));
                break;
        }
    }

    private void DrawNameEditor(VBoxContainer parent,string? saved,string standard,string extension,
        Action<string> update,Func<string,List<(int Start,int Length)>,string> format)
    {
        var parts=(string.IsNullOrWhiteSpace(saved)?standard:saved).Split('_',StringSplitOptions.RemoveEmptyEntries).ToList();
        if(parts.Count==0)parts.AddRange(standard.Split('_'));
        var available=standard.Split('_').ToList();
        if(exportNameKind=="Batch")available.Insert(1,"{time}");
        string LabelFor(string part)=>Regex.Replace(part,@"\{([a-z]+|text:[^{}]*)\}",m=>
            m.Groups[1].Value.StartsWith("text:",StringComparison.Ordinal)?Uri.UnescapeDataString(m.Groups[1].Value[5..]):
            available.Contains(m.Value)?ModText.Get("transfer.field."+m.Groups[1].Value):m.Value);

        int selected=0;
        var order=new HFlowContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        SettingsPage.SettingField(parent,ModText.Get("transfer.order")).AddChild(order);
        var editor=new HBoxContainer {Visible=false};
        parent.AddChild(editor);
        var input=new LineEdit {Name="NameText",MaxLength=150,PlaceholderText=ModText.Get("transfer.text"),
            CustomMinimumSize=new Vector2(200,0),AccessibilityName=ModText.Get("transfer.text")};
        var confirm=ActionButton("",clipText:false);
        confirm.Name="ConfirmNameText";
        var cancel=ActionButton(ModText.Get("transfer.cancel"),()=>editor.Hide(),clipText:false);
        foreach(Control item in new Control[]{input,confirm,cancel})editor.AddChild(item);

        var preview=new RichTextLabel {Name="ExportNamePreview",FitContent=true,ScrollActive=false,
            SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        SettingsPage.SettingField(parent,ModText.Get("transfer.preview")).AddChild(preview);
        var reset=ActionButton(ModText.Get("transfer.reset"),clipText:false);
        reset.SizeFlagsHorizontal=Control.SizeFlags.ShrinkEnd;
        parent.AddChild(reset);
        bool editing=false;
        input.TextChanged+=value=>confirm.Disabled=string.IsNullOrWhiteSpace(value);
        input.TextSubmitted+=_=>CommitText();
        confirm.Pressed+=CommitText;
        reset.Pressed+=()=>{parts=standard.Split('_').ToList();selected=0;Refresh(true);};
        Refresh(false);

        void RemoveSelected()
        {
            if(parts.Count<=1)return;
            parts.RemoveAt(selected);
            selected=Math.Min(selected,parts.Count-1);
            Refresh(true);
        }

        void Move(int from,int to)
        {
            if(to<0 || to>=parts.Count)return;
            string part=parts[from];
            parts.RemoveAt(from);
            parts.Insert(to,part);
            selected=to;
            Refresh(from!=to);
            order.GetChild<Button>(to).GrabFocus();
        }

        void OpenText()
        {
            editing=false;
            input.Clear();
            confirm.Text=ModText.Get("transfer.add");
            confirm.Disabled=string.IsNullOrWhiteSpace(input.Text);
            editor.Show();input.GrabFocus();input.SelectAll();
        }
        void CommitText()
        {
            if(!editor.Visible || string.IsNullOrWhiteSpace(input.Text))return;
            string value="{text:"+Uri.EscapeDataString(input.Text.Trim()).Replace("_","%5F")+"}";
            if(editing){parts[selected]=value;Refresh(true);}
            else Append(value);
        }
        void Append(string value)
        {
            parts.Add(value);
            selected=parts.Count-1;
            Refresh(true);
        }
        void Refresh(bool save)
        {
            editor.Hide();
            string pattern=string.Join("_",parts);
            if(save)
            {
                update(pattern==standard?"":pattern);
                ModRuntime.SavePreferences(overlay.preferences);
            }
            foreach(var child in order.GetChildren()){order.RemoveChild(child);child.QueueFree();}
            var reorder=new ReportTabReorder(overlay.reportTheme,Move);
            for(int i=0;i<parts.Count;i++)
            {
                int index=i;
                var tab=overlay.Navigation.ReportTab("NamePart"+i,LabelFor(parts[i]),()=>{selected=index;Refresh(false);},
                    compact:true,persistent:false);
                tab.CustomMinimumSize=new Vector2(0,36);
                tab.SetPressedNoSignal(selected==i);
                order.AddChild(tab);
                reorder.Attach(tab);
            }
            var add=ReportSortPicker.CreateMenu("AddNamePart","+ "+ModText.Get("transfer.add"));
            var remove=ActionButton(ModText.Get("transfer.remove"),RemoveSelected,clipText:false);
            remove.Name="RemoveNamePart";
            remove.SizeFlagsVertical=add.SizeFlagsVertical;
            remove.AddThemeFontSizeOverride("font_size",add.GetThemeFontSize("font_size"));
            SettingsButtonRow.Add(order,new Vector2(0,36),add,remove);
            var choices=add.GetPopup();
            for(int i=0;i<available.Count;i++)choices.AddItem(LabelFor(available[i]),i);
            choices.AddSeparator();
            choices.AddItem(ModText.Get("transfer.text")+"…",available.Count);
            choices.IdPressed+=id=>{if(id==available.Count)OpenText();else Append(available[(int)id]);};

            var spans=new List<(int Start,int Length)>();
            string stem=format(pattern,spans);
            var (start,length)=spans[selected];
            preview.Clear();
            preview.AddText(stem[..start]);
            preview.PushColor(ReportPalette.Accent);
            preview.PushUnderline();
            preview.AddText(stem.Substring(start,length));
            preview.Pop();preview.Pop();
            preview.AddText(stem[(start+length)..]+"_CardByCard"+extension);
            remove.Disabled=parts.Count<=1;
            reset.Disabled=pattern==standard;
            if(!available.Contains(parts[selected]))
            {
                editing=true;
                input.Text=LabelFor(parts[selected]);
                confirm.Text=ModText.Get("transfer.save");
                confirm.Disabled=string.IsNullOrWhiteSpace(input.Text);
                editor.Show();
            }
        }
    }
}
