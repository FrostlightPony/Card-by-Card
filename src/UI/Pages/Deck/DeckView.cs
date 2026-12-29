using CombatStatistics.Application.Reports;
using CombatStatistics.Application.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace CombatStatistics.UI;

/// <summary>Read-only native cards, created only for the visible rows and one row of overscan.</summary>
public sealed partial class DeckView : IDisposable
{
    private const int Gap = 12;
    private int CardWidth=>compact?146:203;
    private bool compact,onlyAwarded,merged=true;
    private readonly Button awardFilter;
    private readonly DeckDisplayTools displayTools;
    private readonly Label noAwards=new() {Name="NoAwardedCards",Visible=false};
    private const int FooterHeight = 34;
    private readonly record struct Variant(string Player,string Kind,string Battle,string Creator,string? Mod,
        CardIdentity.FaceKey Face,int Copy=0);
    private sealed class Cell
    {
        public required DeckContributions Stats;
        public Cell? Group;
        public DeckCardRow? Copy;
        public Cell Primary=>Group??this;
        public CardStatsVo Summary = new([], null);
        public int? Turns => Summary.EligibleTurns;
        public DeckCardRow Row=>Stats.Row;
        public (DeckCardSnapshot Face,int Count)? Generated;
        public DeckCardSnapshot Snapshot=>Generated?.Face??Row;
        public required Control Tile;
        public required Control Face;
        public required Label Placeholder;
        public required TextureRect Portrait;
        public required Label Count;
        public required Label Origin;
        public required Button Inspect;
        public Button? Award;
        public readonly (Button Button,Label Label)[] Metrics=new (Button,Label)[2];
        public NativeCardFace? Native;
        public NCard? Card;
        public string Hint="";
        public GeneratedCardOrigins? Origins;
        public string Title="";
        public bool Unavailable;
        public string? Language;
    }

    public VBoxContainer Root { get; } = new() {Name="DeckView",SizeFlagsVertical=Control.SizeFlags.ExpandFill,
        SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
    private readonly HFlowContainer counts = new() {Name="TypeCounts"};
    private List<BattleReport> metricBattles=[];
    private string metricPlayer="";
    private readonly ScrollContainer scroll = new() {Name="DeckScroll",SizeFlagsVertical=Control.SizeFlags.ExpandFill,
        HorizontalScrollMode=ScrollContainer.ScrollMode.ShowNever};
    internal readonly VBoxContainer RoomDetails=new();
    private readonly GridContainer grid = new() {Name="CardGrid",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
    private readonly GridContainer generatedGrid = new() {Name="GeneratedGrid",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
    private readonly GridContainer enemyGeneratedGrid = new() {Name="EnemyGeneratedGrid",SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
    private readonly ReportFoldout generatedFold,commonGeneratedFold,enemyGeneratedFold;
    private readonly OptionButton sortPicker = new() {Name="DeckSort"};
    private int sortMode;
    internal bool SortOpen => sortPicker.GetPopup().Visible;
    private readonly Dictionary<Variant,Cell> cells = new();
    private List<Cell> ordered = new();
    private readonly Action<DeckContributions,string?,DeckCardRow?> select;
    internal Func<DeckCardRow,List<Accolade>>? Awards;
    internal Func<List<Accolade>,Action,int,Button>? AwardBadge;
    private readonly HashSet<Cell> compared=new();
    private readonly Button compare,openComparison;
    private readonly MarginContainer confirmSlot=new() {Name="ComparisonSlot",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
    internal readonly VBoxContainer ComparisonBody=new() {Name="DeckComparison",Visible=false,SizeFlagsVertical=Control.SizeFlags.ExpandFill};
    private bool choosing,viewing;
    internal bool ViewingComparison=>viewing;
    internal List<DeckCardRow>? SelectedComparison=>choosing && compared.Count>=2
        ?ordered.Where(compared.Contains).Select(c=>c.Row).ToList():null;

    private void SelectCell(Cell cell,string? metric)
    {
        if(metricBattles.Count==0)return;
        if(!choosing){select(cell.Stats,metric,metric==null?cell.Copy:null);return;}
        if(!compared.Add(cell.Primary))compared.Remove(cell.Primary);
        UpdateComparison();
    }

    internal void ResetReport()
    {
        ResetComparison();
        ClearAwardFilter();
        sortMode=0;
        ScrollPosition=0;
    }

    internal void ResetComparison()
    {
        choosing=viewing=false;
        compared.Clear();
    }

    private void UpdateComparison()
    {
        if(compared.Count<2)viewing=false;
        DeckDisplayTools.Configure(compare,choosing?"close":"compare","compare.choose",choosing?"deck.exitCompare":"deck.compare",choosing);
        scroll.Visible=!viewing;
        ComparisonBody.Visible=viewing;
        openComparison.Visible=choosing;
        string edit=ModText.Get("deck.editSelection");
        openComparison.Text=viewing?edit:ModText.Get("compare.open",compared.Count);
        var font=openComparison.GetThemeFont("font");
        int size=openComparison.GetThemeFontSize("font_size");
        float width=Math.Max(font.GetStringSize(ModText.Get("compare.open",Math.Max(99,ordered.Count)),fontSize:size).X,
            font.GetStringSize(edit,fontSize:size).X);
        confirmSlot.CustomMinimumSize=new(MathF.Ceiling(width)+34,38);
        openComparison.Disabled=compared.Count<2;
        ReportHints.Set(openComparison,openComparison.Disabled?ModText.Get("deck.minCompare"):"");
        foreach(var cell in ordered)
        {
            bool active=choosing && compared.Contains(cell.Primary);
            cell.Inspect.SetPressedNoSignal(active);
            cell.Inspect.Text=active?"✓":"";
        }
    }
    private readonly StyleBoxEmpty plain=new();
    private SceneTree? tree;
    private float layoutWidth = -1;
    private int tileHeight;
    private int previousScroll=-1;
    private float previousHeight=-1;
    private bool updateFaces=true;
    private bool themeDirty;
    private bool disposed;

    private readonly IReportQuery reports;

    internal DeckView(Action<DeckContributions,string?,DeckCardRow?> selectCard, IReportQuery reports, Action refresh,Action<bool,bool> setDisplay)
    {
        select=selectCard;
        this.reports = reports;
        var header=new HFlowContainer {Alignment=FlowContainer.AlignmentMode.End};
        counts.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;
        header.AddChild(counts);
        var controls=new HBoxContainer {Name="DeckTools",SizeFlagsVertical=Control.SizeFlags.ShrinkCenter};
        header.AddChild(controls);
        openComparison=CombatReportOverlay.ActionButton("",()=>
        {
            if(SelectedComparison==null)return;
            viewing=!viewing;
            refresh();
        },clipText:false);
        openComparison.Name="CompareCards";
        confirmSlot.AddChild(openComparison);
        controls.AddChild(confirmSlot);
        controls.AddChild(sortPicker);
        displayTools=new DeckDisplayTools(controls,setDisplay);
        awardFilter=DeckDisplayTools.Tool(controls,"AwardedCardsOnly",()=>
        {
            onlyAwarded=!onlyAwarded;
            ScrollPosition=0;
            refresh();
        });
        compare=DeckDisplayTools.Tool(controls,"ChooseCards",()=>
        {
            bool wasViewing=viewing;
            if(choosing)ResetComparison();else choosing=true;
            UpdateComparison();
            if(wasViewing)refresh();
        });
        Root.AddChild(header);
        Root.AddChild(noAwards);
        Root.AddChild(ComparisonBody);
        sortPicker.ItemSelected+=index=>{sortMode=(int)index;refresh();};
        Root.AddChild(scroll);
        var groups=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        groups.AddThemeConstantOverride("separation",Gap);
        scroll.AddChild(groups);
        groups.AddChild(grid);
        groups.AddChild(RoomDetails);
        generatedFold=CreateFold(groups,"GeneratedFold");
        commonGeneratedFold=CreateFold(generatedFold.Content!,"CommonGeneratedFold");
        enemyGeneratedFold=CreateFold(generatedFold.Content!,"EnemyGeneratedFold");
        commonGeneratedFold.Content!.AddChild(generatedGrid);
        enemyGeneratedFold.Content!.AddChild(enemyGeneratedGrid);
        foreach(var group in new[]{grid,generatedGrid,enemyGeneratedGrid})
        {
            group.AddThemeConstantOverride("h_separation",Gap);
            group.AddThemeConstantOverride("v_separation",Gap);
        }
        Root.TreeEntered+=EnterTree;
        Root.TreeExiting+=ExitTree;
        Root.VisibilityChanged+=OnVisibilityChanged;
    }


    private ReportFoldout CreateFold(VBoxContainer host,string name)
    {
        var fold=new ReportFoldout(host,"",expanded:true,_=>updateFaces=true,headerRight:null,keepContent:true);
        fold.Toggle.Name=name;
        fold.Root.Hide();
        return fold;
    }

    private static bool GeneratedByEnemy(DeckCardRow row)=>row.GeneratedCreator=="enemy";

    private void UpdateGeneratedFolds(List<DeckCardRow> rows)
    {
        var generated=rows.Where(row=>row.Origin=="generated").ToList();
        int enemy=generated.Where(GeneratedByEnemy).Sum(row=>row.Count);
        int total=generated.Sum(row=>row.Count);
        Set(generatedFold,ModText.Get("deck.cardsCreatedDuringCombat"),total);
        Set(commonGeneratedFold,ModText.Get("deck.commonGeneratedCards"),total-enemy);
        Set(enemyGeneratedFold,ModText.Get("deck.generatedBy",GameLabels.Enemies),enemy);

        static void Set(ReportFoldout fold,string title,int count)
        {
            fold.Root.Visible=count>0;
            fold.SetTitle(title+"  "+GameLabels.CardCount(count));
        }
    }

    private int? pendingScroll;
    internal int ScrollPosition {get=>pendingScroll??scroll.ScrollVertical;set=>pendingScroll=value;}
    internal void ClearAwardFilter()=>onlyAwarded=false;

    public void Update(IReadOnlyList<BattleReport> range,string playerId,
        bool showRates=false,bool incompleteRange=false,RoomEntryDeck? entryDeck=null,bool compactDeck=false,bool mergeCards=true)
    {
        if(disposed)return;
        this.showRates=showRates;
        if(compact!=compactDeck){compact=compactDeck;layoutWidth=-1;}
        merged=mergeCards;
        displayTools.Update(compact,merged);
        awardFilter.Visible=entryDeck==null && Awards!=null;
        DeckDisplayTools.Configure(awardFilter,"medal","deck.onlyAwarded",onlyAwarded?"deck.all":"deck.onlyAwarded",onlyAwarded);
        bool filter=awardFilter.Visible && onlyAwarded;
        if(metricPlayer!=playerId || entryDeck!=null || !metricBattles.Select(b=>b.Id).SequenceEqual(range.Select(b=>b.Id)))ResetComparison();
        compare.Visible=confirmSlot.Visible=entryDeck==null && range.Count>0;
        metricBattles=range.ToList();
        metricPlayer=playerId;
        sortPicker.Clear();
        foreach(var key in entryDeck==null?new[]{"sort.default","sort.name","sort.damage","sort.plays"}:new[]{"sort.default","sort.name"})
            sortPicker.AddItem(ModText.Get(key));
        int order=sortMode<sortPicker.ItemCount?sortMode:0;
        sortPicker.Select(order);
        var sourceCards=entryDeck==null?reports.Contributions(range,playerId,visibleDeckOnly:true):entryDeck.Cards.Select(card=>
        {
            var row=DeckCardRow.FromFace(card.Face);
            row.Origin="deck";
            row.Count=card.Count;
            return new DeckContributions(row);
        }).ToList();
        var next=new List<Cell>(sourceCards.Count);
        var active=new HashSet<Variant>();
        foreach(var stats in sourceCards)
        {
            var row=stats.Row;
            var key=new Variant(playerId,row.Origin,row.BattleId,row.GeneratedCreator,row.SourceMod,CardIdentity.Definition(row));
            var awards=awardFilter.Visible?Awards!(row):[];
            if(!filter)awards.RemoveAll(a=>a.Attendance);
            if(filter && awards.Count==0)continue;
            var summary=CardStatsVo.From(stats,showRates && !incompleteRange?reports.CardTurns(range,playerId,[row]):null);
            // A saved face may only carry a group count. Layout copies share one
            // source, one comparison selection and one set of contribution badges.
            var generated=stats.GeneratedCostVariants(merged);
            int copies=generated?.Count??(merged || !row.CountKnown?1:Math.Max(1,row.Count));
            var individuals=copies>1 && row.Origin=="deck" && stats.PermanentDetails(playerId) is {ByCopy:true} details
                ?details.Parts.Where(p=>!p.Row.FamilyOnly).Select(p=>p.Row).ToList():null;
            Cell? primary=null;
            for(int copy=0;copy<copies;copy++)
            {
                var snapshot=generated?[copy].Face??row;
                var slot=key with {Copy=copy};
                if(!active.Add(slot))continue;
                if(!cells.TryGetValue(slot,out var cell))
                {
                    cell=NewCell(stats);
                    cells.Add(slot,cell);
                    var destination=row.Origin!="generated"?grid:
                        GeneratedByEnemy(row)?enemyGeneratedGrid:generatedGrid;
                    destination.AddChild(cell.Tile);
                }
                else if(row.ExternalModel && (cell.Snapshot.RecordedEnergyCost!=snapshot.RecordedEnergyCost ||
                    !CardIdentity.SameFace(cell.Snapshot,snapshot)))Release(cell);
                cell.Generated=generated?[copy];
                cell.Group=primary;
                cell.Copy=individuals?.Count==copies?individuals[copy]:null;
                primary??=cell;
                cell.Stats=stats;
                if(cell.Award!=null)
                {
                    cell.Tile.RemoveChild(cell.Award);
                    cell.Award.QueueFree();
                }
                cell.Award=copy==0 && awards.Count>0?AwardBadge!(awards,()=>SelectCell(cell,null),CardWidth-6):null;
                if(cell.Award!=null)cell.Tile.AddChild(cell.Award);
                cell.Inspect.MouseDefaultCursorShape=entryDeck==null?Control.CursorShape.PointingHand:Control.CursorShape.Arrow;
                cell.Summary=summary;
                next.Add(cell);
                SetText(cell,range);
            }
        }
        foreach(var key in cells.Keys.Where(k=>!active.Contains(k)).ToArray())
        {
            var cell=cells[key];
            Release(cell);
            cell.Tile.GetParent().RemoveChild(cell.Tile);
            cell.Tile.QueueFree();
            cells.Remove(key);
        }
        decimal? SortDamage(Cell c)
        {
            decimal amount=c.Stats.TotalDamage;
            return showRates && !incompleteRange ? c.Turns is >0 ? amount/c.Turns.Value : null : amount;
        }
        next=order switch {
            1=>next.OrderBy(c=>c.Title,StringComparer.CurrentCulture).ToList(),
            2=>next.OrderByDescending(SortDamage).ToList(),
            3=>next.OrderByDescending(c=>c.Row.Plays).ToList(),
            _=>next
        };
        if(entryDeck==null)next=next.OrderBy(cell=>ContributionPage.SpecialContributionType(cell.Row.CardId,cell.Row)!=null).ToList();
        if(!ordered.SequenceEqual(next))
        {
            foreach(var cell in next)cell.Tile.Name="DeckCell_"+cell.Tile.GetInstanceId();
            foreach(var group in next.GroupBy(c=>c.Tile.GetParent()))
            {
                int i=0;
                foreach(var cell in group)
                {
                    var tile=cell.Tile;
                    tile.Name="Tile_"+i;
                    if(tile.GetIndex()!=i)group.Key.MoveChild(tile,i);
                    i++;
                }
            }
            ordered=next;
            layoutWidth=-1;
        }
        compared.RemoveWhere(c=>!ordered.Contains(c));
        UpdateComparison();
        var rows=next.Where(c=>c.Group==null).Select(c=>c.Row).ToList();
        noAwards.Visible=filter && rows.Count==0;
        noAwards.Text=ModText.Get("accolade.emptyCards");
        var permanent=rows.Where(r=>r.Origin=="deck").ToList();
        foreach(var child in counts.GetChildren())
        {
            counts.RemoveChild(child);
            child.QueueFree();
        }
        counts.AddThemeConstantOverride("h_separation",16);
        var latestPlayer=range.SelectMany(b=>b.Players).LastOrDefault(p=>p.Id==playerId);
        if(entryDeck!=null || latestPlayer?.Deck!=null)
        {
            if(entryDeck!=null)
            {
                var moment=new Label {Text=ModText.Get("deck.onRoomEntry")};
                moment.AddThemeFontSizeOverride("font_size",18);
                counts.AddChild(moment);
            }
            int total=permanent.Sum(r=>r.Count);
            AddCount("generated",GameLabels.Deck,total);
            foreach(var type in permanent.GroupBy(r=>r.Type))
            {
                string kind=Enum.TryParse<CardType>(type.Key,true,out var native)?"type"+native:"generated";
                AddCount(kind,TypeLabel(type.Key),type.Sum(r=>r.Count));
            }
        }
        else counts.AddChild(new Label {Text=ModText.Get("deck.noPermanentDeckRecorded")});

        void AddCount(string kind,string name,int count)
        {
            var badge=ReportMetricBadge.Add(counts,"DeckTypeCount",MetricPresentation.UtilityMetricIcon(kind,metricBattles,metricPlayer),
                count.ToString(),20,name+" · "+GameLabels.CardCount(count));
            badge.AddThemeColorOverride("font_color",ReportPalette.Accent);
        }
        UpdateGeneratedFolds(rows);
        updateFaces=true;
    }

    internal static string TypeLabel(string type)
    {
        if(LocManager.Instance!=null && Enum.TryParse<CardType>(type,true,out var native) &&
            native!=CardType.None && Enum.IsDefined(native))
            return native.ToLocString().GetFormattedText();
        return string.IsNullOrEmpty(type) || type.Equals("None",StringComparison.OrdinalIgnoreCase)?GameLabels.NativeTerm("card_library", "RARITY_OTHER"):type;
    }

    private static StyleBoxFlat Tag(Color background)
    {
        var style=new StyleBoxFlat{BgColor=background,BorderColor=ReportPalette.Rule,
            ContentMarginLeft=5,ContentMarginRight=5};
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(3);
        return style;
    }

    public void RefreshTheme()
    {
        themeDirty=true;
        if(Root.IsVisibleInTree())ApplyTheme();
    }

    private void ApplyTheme()
    {
        if(!themeDirty)return;
        themeDirty=false;
        generatedFold.RefreshTheme();
        commonGeneratedFold.RefreshTheme();
        enemyGeneratedFold.RefreshTheme();
        foreach(var cell in cells.Values)
        {
            StyleCell(cell);
            RefreshMetricColors(cell);
        }
    }

    private void StyleCell(Cell cell)
    {
        cell.Count.AddThemeStyleboxOverride("normal",Tag(ReportPalette.Paper));
        cell.Origin.AddThemeColorOverride("font_color",ReportPalette.Muted);
        cell.Origin.AddThemeStyleboxOverride("normal",Tag(ReportPalette.Hover));
        var hover=Tag(ReportPalette.Hover);
        hover.BorderColor=ReportPalette.GoldLine;
        var active=Tag(ReportPalette.Selected);
        active.BorderColor=ReportPalette.GoldLine;
        var focus=Tag(Colors.Transparent);
        focus.BorderColor=ReportPalette.GoldLine;
        focus.SetBorderWidthAll(2);
        var chosen=Tag(new Color(ReportPalette.Selected,.18f));
        chosen.BorderColor=ReportPalette.GoldLine;
        chosen.SetBorderWidthAll(4);
        cell.Inspect.AddThemeFontSizeOverride("font_size",28);
        cell.Inspect.AddThemeStyleboxOverride("hover",focus);
        cell.Inspect.AddThemeStyleboxOverride("focus",focus);
        cell.Inspect.AddThemeStyleboxOverride("pressed",chosen);
        cell.Inspect.AddThemeStyleboxOverride("hover_pressed",chosen);
        foreach(var (button,_) in cell.Metrics)
        {
            button.AddThemeStyleboxOverride("hover",hover);
            button.AddThemeStyleboxOverride("pressed",active);
            button.AddThemeStyleboxOverride("hover_pressed",active);
            button.AddThemeStyleboxOverride("focus",focus);
        }
    }

    private Cell NewCell(DeckContributions stats)
    {
        var row=stats.Row;
        var tile=new Control { MouseFilter=Control.MouseFilterEnum.Ignore };
        tile.SetMeta("card_id",row.CardId);
        var face=new Control{Name="Face",ClipContents=true,MouseFilter=Control.MouseFilterEnum.Ignore};
        var placeholder=new Label{Name="SnapshotFace",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            AutowrapMode=TextServer.AutowrapMode.WordSmart,MouseFilter=Control.MouseFilterEnum.Ignore};
        var portrait=new TextureRect {Name="HistoricalPortrait",Visible=false,ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered,MouseFilter=Control.MouseFilterEnum.Ignore};
        tile.AddChild(face);
        face.AddChild(portrait);
        portrait.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        portrait.AnchorBottom=.45f;
        face.AddChild(placeholder);
        placeholder.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var count=new Label{Name="CountBadge",HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,MouseFilter=Control.MouseFilterEnum.Ignore};

        count.AddThemeFontSizeOverride("font_size",15);
        tile.AddChild(count);
        var origin=new Label{Name="Origin",MouseFilter=Control.MouseFilterEnum.Ignore};
        origin.AddThemeFontSizeOverride("font_size",12);
        tile.AddChild(origin);
        var inspect=new Button{Name="Inspect",ToggleMode=true,Alignment=HorizontalAlignment.Right,FocusMode=Control.FocusModeEnum.All,
            MouseDefaultCursorShape=Control.CursorShape.PointingHand};
        // The card is a preview; only this transparent control accepts interaction.
        var blank=new StyleBoxEmpty();
        foreach(string state in new[]{"normal","pressed","hover","hover_pressed","disabled"})inspect.AddThemeStyleboxOverride(state,blank);
        tile.AddChild(inspect);
        
        var cell=new Cell{Stats=stats,Tile=tile,Face=face,Placeholder=placeholder,Portrait=portrait,
            Count=count,Origin=origin,Inspect=inspect};
        inspect.Pressed+=()=>{inspect.SetPressedNoSignal(false);SelectCell(cell,null);};
        ReportInspection.BindCardInspection(inspect,tile,()=>cell.Native,()=>cell.Snapshot);
        AddMetricButtons(cell);
        StyleCell(cell);
        tile.MoveChild(origin,-1);
        return cell;
    }

    private void SetText(Cell cell,IReadOnlyList<BattleReport> range)
    {
        var row=cell.Row;
        string? language=LocManager.Instance?.Language;
        if(cell.Language!=language)
        {
            Release(cell);
            cell.Unavailable=false;
            cell.Language=language;
        }
        var face=cell.Snapshot;
        string name=GameLabels.Name(face.CardId);
        if(face.Name.Length>0 && (face.ExternalModel || name.Length==0 || face.CardId.EndsWith("."+name,StringComparison.Ordinal)))
            name=face.Name;
        else if(face.UpgradeLevel>0)name+=face.UpgradeLevel==1?"+":"+"+face.UpgradeLevel;
        cell.Title=cell.Card?.Model?.Title ?? name;
        cell.Placeholder.Text=name+"\n"+TypeLabel(face.Type);
        if(face.ExternalModel && RoomPage.CardDescriptionText(face.DescriptionText) is {Length:>0} rules)
            cell.Placeholder.Text+="\n\n"+rules;
        bool individual=(!merged || cell.Generated!=null) && row.CountKnown && row.Count>1;
        bool shared=!merged && individual && cell.Group==null && range.Count>0 &&
            (cell.Summary.Metrics.Count>0 || cell.Award!=null || row.Plays>0);
        int shown=cell.Generated?.Count??(individual?1:row.Count);
        cell.Count.Text=shared?ModText.Get("deck.shared",row.Count):row.CountKnown?"×"+shown:"×?";
        cell.Count.Visible=shared || !row.CountKnown || shown!=1;
        string floor=row.BattleId.Length>0 && range.FirstOrDefault(b=>b.Id==row.BattleId) is {} battle?GameLabels.Floor(battle.Floor):"";
        cell.Origin.Text=floor;
        cell.Origin.Visible=row.Origin=="generated" && range.Count>1 && floor.Length>0;
        cell.Origins=GeneratedCardOrigins.For(row,cell.Generated?.Face);
        cell.Hint="";
        if(cell.Copy is {} copy)
        {
            if(copy.FloorAddedToDeck is >0 and var acquired)cell.Hint+="\n"+ModText.Get("origin.acquired",acquired);
            cell.Hint+="\n"+ModText.Get("origin.plays",copy.Plays);
        }
        else if(individual && range.Count>0)cell.Hint+="\n"+ModText.Get("deck.sharedHint",row.Count);
        string summary=cell.Group==null && cell.Copy==null?FullSummary(cell):"";
        if(cell.Award!=null)cell.Hint+="\n"+cell.Award.AccessibilityName;
        if(summary.Length>0)cell.Hint+="\n"+summary;
        if(cell.Group==null && cell.Copy==null && row.Plays>0)cell.Hint+="\n"+ModText.Get("deck.timesPlayed")+row.Plays;
        if(row.UpgradeLevel<0)cell.Hint+="\n"+ModText.Get("deck.upgradeUnknown");
        if(row.ExternalModel && row.Name.Length>0 && row.NameLanguage.Length>0 && row.NameLanguage!=language)
            cell.Hint+="\n"+ModText.Get("deck.recordedTitle")+row.Name;
        SetMetrics(cell);
        PositionFooter(cell);
        SetHint(cell);
    }

    private void EnterTree()
    {
        tree=Root.GetTree();
        tree.ProcessFrame+=Tick;
        updateFaces=true;
    }

    private void ExitTree()
    {
        if(tree!=null)tree.ProcessFrame-=Tick;
        tree=null;
        foreach(var cell in ordered)Release(cell);
    }

    private void OnVisibilityChanged()
    {
        if(!Root.IsVisibleInTree())foreach(var cell in ordered)Release(cell);
        else ApplyTheme();
        updateFaces=true;
    }

    private void Tick()
    {
        if(disposed||!scroll.IsVisibleInTree()||scroll.Size.X<50)return;
        float width=Math.Max(80,scroll.Size.X-16);
        if(Math.Abs(layoutWidth-width)>.5f)
        {
            enemyGeneratedGrid.Columns=generatedGrid.Columns=grid.Columns=Math.Max(1,(int)((width+Gap)/(CardWidth+Gap)));
            float w=MathF.Floor((width-(grid.Columns-1)*Gap)/grid.Columns);
            float h=MathF.Floor(w*1.39f);
            tileHeight=(int)h+2*FooterHeight;
            foreach(var cell in ordered)
            {

                cell.Face.Size=new Vector2(w,h);
                PositionFooter(cell);
                if(cell.Card!=null)NativeCardFace.Fit(cell.Card,cell.Face.Size);
            }
            layoutWidth=width;
            updateFaces=true;
        }
        else if(pendingScroll is {} destination)
        {
            scroll.ScrollVertical=destination;
            pendingScroll=null;
            updateFaces=true;
        }
        if(!updateFaces && scroll.ScrollVertical==previousScroll && scroll.Size.Y==previousHeight)return;
        previousScroll=scroll.ScrollVertical;
        previousHeight=scroll.Size.Y;
        updateFaces=false;
        int budget=5;
        foreach(var cell in ordered)
        {
            float y=cell.Tile.GlobalPosition.Y-scroll.GlobalPosition.Y;
            if(!cell.Tile.IsVisibleInTree() || y < -2*tileHeight-Gap || y>scroll.Size.Y+tileHeight+Gap){Release(cell);continue;}
            if(cell.Card!=null||cell.Unavailable)continue;
            if(budget--<=0){updateFaces=true;continue;}
            LoadFace(cell);
        }
    }

    private static void PositionFooter(Cell cell)
    {
        float width=cell.Face.Size.X;
        if(width<=0)return;
        float top=cell.Face.Size.Y;
        float badgeWidth=Math.Max(29,cell.Count.GetCombinedMinimumSize().X);
        cell.Count.Position=new Vector2(width-badgeWidth-1,2);
        cell.Count.Size=new Vector2(badgeWidth,22);
        cell.Origin.Position=new Vector2(width-(cell.Count.Visible?badgeWidth+4:1)-cell.Origin.GetCombinedMinimumSize().X,2);
        cell.Inspect.Size=cell.Face.Size;
        var visible=cell.Metrics.Where(m=>m.Button.Visible).ToArray();
        if(cell.Award is {} award)
        {
            var size=award.GetCombinedMinimumSize();
            award.Size=size;
            award.Position=new((width-size.X)/2,top+1);
            top+=size.Y+3;
        }
        cell.Tile.CustomMinimumSize=new(width,top+(visible.Length>0?FooterHeight:0));
        for(int i=0;i<visible.Length;i++)
        {
            var (button,label)=visible[i];
            float span=width/visible.Length;
            button.Position=new Vector2(i*span,top);
            button.Size=new Vector2(span,FooterHeight);
            var badge=label.GetParent<Control>();
            var size=badge.GetCombinedMinimumSize();
            float scale=Math.Min(1,(span-6)/Math.Max(1,size.X));
            badge.Size=size;
            badge.Scale=Vector2.One*scale;
            badge.Position=new Vector2(i*span+(span-size.X*scale)/2,top+(FooterHeight-size.Y*scale)/2);
        }
    }

    private void LoadFace(Cell cell)
    {
        try
        {
            var row=cell.Snapshot;
            cell.Native=NativeCardFace.Restore(row);
            cell.Card=cell.Native?.Create(cell.Face);
            if(cell.Card==null){ShowArchivedFace(cell);return;}
            cell.Title=cell.Card.Model?.Title??row.Name;
            SetHint(cell);
            cell.Placeholder.Visible=false;
        }
        catch(Exception e)
        {
            GD.PushWarning("[CombatStatistics] Cannot preview "+cell.Row.CardId+": "+e.Message);
            Release(cell);
            ShowArchivedFace(cell);
        }
    }

    private static void ShowArchivedFace(Cell cell)
    {
        cell.Unavailable=true;
        cell.Placeholder.Visible=true;
        var image=MetricPresentation.RecordedCardArt(cell.Snapshot,cell.Snapshot.CardId);
        cell.Portrait.Texture=image;
        cell.Portrait.Visible=image!=null;
        cell.Placeholder.AnchorTop=image==null?0:.45f;
        cell.Placeholder.AddThemeFontSizeOverride("font_size",16);
        SetHint(cell);
    }

    private static void SetHint(Cell cell)
    {
        cell.Inspect.AccessibilityName=cell.Title+cell.Hint;
        string action=cell.Row.UpgradeLevel>=0 && (cell.Card!=null || cell.Row.Name.Length>0)?
            ModText.Get("common.inspectCard"):"";
        if(cell.Origins is {} origins)
        {
            origins.SetHint(cell.Inspect,cell.Generated!=null?action+cell.Hint:action);
            return;
        }
        if(cell.Snapshot.ConsoleCommand is {} command)action+="\n"+ModText.Get("origin.cardCommand")+"  "+command;
        string details=cell.Unavailable && cell.Snapshot.DescriptionText.Length>0
            ? "\n"+RoomPage.CardDescriptionText(cell.Snapshot.DescriptionText) : "";
        ReportHints.Set(cell.Inspect,(action+cell.Hint+details).Trim());
    }

    private static void Release(Cell cell)
    {
        cell.Native=null;
        if(cell.Unavailable)
        {
            cell.Portrait.Texture=null;
            cell.Portrait.Visible=false;
            cell.Placeholder.AnchorTop=0;
            cell.Unavailable=false;
        }
        if(cell.Card==null)return;
        if(GodotObject.IsInstanceValid(cell.Card))
        {
            cell.Card.Name="RetiredCard";
            cell.Card.Visible=false;
            cell.Card.QueueFree();
        }
        cell.Card=null;
        if(GodotObject.IsInstanceValid(cell.Placeholder))cell.Placeholder.Visible=true;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        ExitTree();
        if(GodotObject.IsInstanceValid(Root))Root.QueueFree();
        cells.Clear();
        ordered.Clear();
    }
}
