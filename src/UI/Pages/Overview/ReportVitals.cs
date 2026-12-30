using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class OverviewPage
{
    internal const string HeartIcon="images/atlases/ui_atlas.sprites/top_bar/top_bar_heart.tres";
    internal const string StarIcon="images/packed/sprite_fonts/star_icon.png";
    internal const string FloorIcon="images/atlases/ui_atlas.sprites/top_bar/top_bar_floor.tres";
    internal const string ShieldIcon="images/ui/combat/block.png";
    internal const string GoldIcon="images/atlases/ui_atlas.sprites/top_bar/top_bar_gold.tres";
    internal readonly HBoxContainer vitalsLine=new() {Name="PlayerVitals",MouseFilter=Control.MouseFilterEnum.Ignore};
    private VitalBadges currentVitals=null!;
    private readonly Label vitalsFloor=new();

    internal static Label GameStat(Container parent,string name,string image,string caption,int size=20) =>
        GameStat(parent,name,UiTexture(image),caption,size);

    internal static Label GameStat(Container parent,string name,Texture2D? icon,string caption,int size=20,string? hint=null) =>
        ReportMetricBadge.Add(parent,name,icon,caption,size,hint);

    internal void InitializeVitals(Container host)
    {
        vitalsLine.AddThemeConstantOverride("separation",14);
        overlay.RoundHistory.InitializeRoundHistory(host);
        host.AddChild(vitalsLine);
        vitalsLine.AddChild(vitalsFloor);
        vitalsFloor.AddThemeFontSizeOverride("font_size",18);
        overlay.BindTheme(()=>vitalsFloor.AddThemeColorOverride("font_color",ReportPalette.Muted));
        currentVitals=new VitalBadges(vitalsLine,"Player");
    }

    internal void ShowVitals(PlayerVitals? value,string floor="")
    {
        vitalsLine.Show();
        vitalsFloor.Text=floor;
        vitalsFloor.Visible=floor.Length>0;
        currentVitals.Show(value);
    }

    internal static string FormatVitals(PlayerVitals value) =>
        (value.MaxHp>0?GameLabels.Health+"  "+value.Hp+"/"+value.MaxHp+"   ·   ":"")+GameLabels.Gold+"  "+N(value.Gold);

    internal sealed class VitalBadges
    {
        private readonly ReportHealthBar health;
        private readonly Label gold;
        private readonly bool passive;

        internal VitalBadges(Container parent,string prefix,bool passive=false)
        {
            this.passive=passive;
            health=new(parent,prefix,UiTexture(HeartIcon),passive:passive);
            gold=GameStat(parent,prefix+"Gold",GoldIcon,"",18);
        }

        internal void Show(PlayerVitals? value)
        {
            if(value==null)
            {
                string hint=ModText.Get("roundState.unrecorded");
                health.ShowUnknown(GameLabels.Health+" · "+hint);
                ShowVital(gold,gold.GetParent<Control>(),GameLabels.Gold,"—",passive);
                gold.AccessibilityName=GameLabels.Gold+" · "+hint;
                ReportHints.Set(gold.GetParent<Control>(),gold.AccessibilityName,passive:passive);
                return;
            }
            health.Show(value.Hp,value.MaxHp);
            ShowVital(gold,gold.GetParent<Control>(),GameLabels.Gold,N(value.Gold),passive);
        }
    }

    private static void ShowVital(Label label,Control target,string title,string number,bool passive)
    {
        var text=title+"  "+number;
        label.Text=label.GetParent().GetChild<TextureRect>(0).Visible?number:text;
        label.AccessibilityName=text;
        ReportHints.Set(target,label.Text==number?title:"",passive:passive);
    }

    private static PlayerVitals? RecordedFloorVitals(RouteNodeReport node,string owner) =>
        node.Players.Find(p=>p.PlayerId==owner) is {MaxHp:>0} player
            ?new(player.CurrentHp,player.MaxHp,player.CurrentGold):null;

    internal void UpdateVitalsLine(RouteNavigation.RouteStop? stop,List<BattleReport> range)
    {
        var last=range.LastOrDefault();
        if(overlay.scope is Scope.Run or Scope.Rooms || overlay.Route.ActSelected) stop=overlay.Route.scopedStops.LastOrDefault();
        else if(overlay.Route.GroupSelected && last!=null) stop=overlay.Route.stops.LastOrDefault(s=>s.BattleId==last.Id);
        var battle=stop==null?last:range.LastOrDefault(b=>b.Id==stop.BattleId);
        overlay.RoundHistory.UpdateRoundHistory(overlay.Route.AggregateRange?null:battle,
            overlay.Route.AggregateRange?null:stop?.Room);
        if(!overlay.Route.AggregateRange && battle!=null && overlay.selectedPlayer!=null)return;
        PlayerVitals? value=battle?.Players.Find(p=>p.Id==overlay.selectedPlayer)?.Vitals;
        if(value==null && stop!=null && overlay.selectedPlayer!=null)
        {
            value=stop.Room.PlayerVitals.GetValueOrDefault(overlay.selectedPlayer);
            // Older native history records only one end-of-floor balance for a multi-room point.
            if(value==null && stop.Node.Rooms.LastOrDefault()==stop.Room)
                value=RecordedFloorVitals(stop.Node,overlay.selectedPlayer);
        }
        vitalsLine.Visible=value!=null;
        if(value==null)return;
        ShowVitals(value,overlay.Route.AggregateRange?RouteNavigation.FloorText(stop?.Node.Floor??last?.Floor??0):"");
    }
}
