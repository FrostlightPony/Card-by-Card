using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Charts;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class OverviewPage
{
    internal (string Battle,string Attempt,string Enemy,int Form)? enemyLossFocus;
    private bool showEnemyLossBars=true;

    private void DrawEnemies(VBoxContainer host,BattleReport battle)
    {
        var total=EnemyHealth.ForBattle(battle);
        var selected=total;
        var rows=battle.Enemies.SelectMany(enemy=>EnemyHealth.Forms(battle,enemy)
            .Select((health,index)=>(Enemy:enemy,Health:health,Index:index))).ToList();
        bool multiple=rows.Count>1;
        var focus=enemyLossFocus;
        bool focused=multiple && focus is {} f && f.Battle==battle.Id && f.Attempt==battle.AttemptId &&
            rows.Any(r=>r.Enemy.Id==f.Enemy && r.Index==f.Form);

        if(multiple)
            AddEnemyLossRow(host,ModText.Get("enemy.totalHealth"),total,!focused,()=>Select(null,0),showBar:false);
        foreach(var row in rows)
        {
            string name=EnemyVitalsText.Name(battle,row.Enemy);
            if(row.Enemy.ModelId==EnemyReport.TestSubject && rows.Count(r=>r.Enemy==row.Enemy)>1)
                name=ModText.Get("enemy.form",name,row.Index+1);
            bool active=focused && focus!.Value.Enemy==row.Enemy.Id && focus.Value.Form==row.Index;
            if(active)selected=row.Health;
            AddEnemyLossRow(host,name,row.Health,active,multiple?()=>Select(active?null:row.Enemy.Id,row.Index):null,showBar:true);
        }

        if(battle.Players.Count>1 || focused)
            DrawEnemyLossPlayers(host,battle.Players,selected.LossByPlayer(),wholeFight:!focused);

        if(battle.EnemyHpChanges is {Count:>0} changes)
            overlay.Section(host,"enemyHealthChanges",ModText.Get("enemy.healthChanges"),body=>
            {
                foreach(var change in changes)
                {
                    var enemy=battle.Enemies.Find(e=>e.Id==change.TargetId);
                    string name=EnemyVitalsText.Name(battle,enemy);
                    if(enemy!=null && EnemyHealth.NewForm(EnemyHealth.Forms(battle,enemy),change) is int form)
                        name=ModText.Get("enemy.form",name,form);
                    if(change.Round is >0)name=GameLabels.Turn(change.Round.Value)+"  "+name;
                    var row=new ReportDetailRow(body,name,null);
                    if(change.CommandIssuer is {} issuer)
                        overlay.Contribution.CommandLink(row.Metrics,battle,issuer,change.Command,showPlayer:true);
                    ReportMetricBadge.Add(row.Metrics,"HealthChange",RoomPage.HealthIcon(),
                        $"{change.Before} → {change.After}",18,ModText.Get("enemy.healthChanges"));
                }
            },defaultOpen:false,viewState:overlay.Navigation.RoomFolds());

        void Select(string? enemy,int form)
        {
            enemyLossFocus=enemy==null?null:(battle.Id,battle.AttemptId,enemy,form);
            overlay.refreshRequested=true;
        }
    }

    private void DrawEncounterLoss(VBoxContainer host,IReadOnlyList<(RouteNavigation.RouteStop? Stop,BattleReport? Battle)> rooms)
    {
        var battles=rooms.Select(r=>r.Battle).OfType<BattleReport>().ToList();
        var players=battles.SelectMany(b=>b.Players).DistinctBy(p=>p.Id).ToList();
        var losses=battles.Where(b=>b.Enemies.Count>0).Select(EnemyHealth.ForBattle).ToList();
        string title=ModText.Get("enemy.totalLost");
        var amounts=losses.SelectMany(h=>h.LossByPlayer()).GroupBy(p=>p.Key)
            .ToDictionary(g=>g.Key,g=>g.Sum(p=>p.Value));
        var total=amounts.Values.Sum();
        if(players.Count==1 && total>0 && amounts.Count==1 && amounts.ContainsKey(players[0].Id))
        {
            var row=new ReportDetailRow(host,title,null);
            AddTotal(row.Metrics);
            Missing(host);
            return;
        }
        var summary=amounts.Count>0?new HBoxContainer():null;
        if(summary!=null)
        {
            if(losses.Count<rooms.Count)summary.AddChild(ReportNote(ModText.Get("overview.partialTotal")));
            AddTotal(summary);
        }
        overlay.Section(host,"combatEnemies",title,body=>
        {
            if(losses.Count==0){Text(body,ModText.Get("overview.battleDetailsUnavailable"),true);return;}
            DrawEnemyLossPlayers(body,players,amounts);
            Missing(body);
        },viewState:overlay.Navigation.RoomFolds(),headerRight:summary);

        void AddTotal(Control parent)=>ReportMetricBadge.Add(parent,"TotalEnemyHpLoss",ReportIcons.Health("loss"),N(total),22,title);
        void Missing(VBoxContainer parent)
        {
            if(losses.Count<rooms.Count)Text(parent,ModText.Get("overview.missingCombatCount",rooms.Count-losses.Count),true);
        }
    }

    private void AddEnemyLossRow(VBoxContainer host,string name,EnemyHealth health,bool active,Action? select,bool showBar)
    {
        var body=host;
        if(select!=null)
        {
            var row=new ReportSelectionRow(name,false,active,select);
            row.SetSelected(active);
            host.AddChild(row.Root);
            body=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,MouseFilter=Control.MouseFilterEnum.Ignore};
            row.Content.AddChild(body);
        }
        var detail=new ReportDetailRow(body,name,null);
        string hp=health.Maximum>0?$"{health.Current}/{health.Maximum}":ModText.Get("enemy.hpNotRecorded");
        ReportMetricBadge.Add(detail.Metrics,"EnemyHP",RoomPage.HealthIcon(),hp,18);
        if(showBar && health.Maximum>0)
            ReportMeter.Add(body,"EnemyHealthBar",health.Current,health.Maximum,ReportPalette.RouteHealth);
    }

    private void DrawEnemyLossPlayers(VBoxContainer host,List<PlayerReport> players,Dictionary<string,decimal> amounts,bool wholeFight=true)
    {
        var members=players.ToDictionary(player=>player.Id);
        var points=amounts.Where(p=>p.Value>0)
            .GroupBy(p=>CommandSource.IsAccount(p.Key)?CommandSource.Id:members.ContainsKey(p.Key) || p.Key==EnemyHealth.EnemyEffect?p.Key:"")
            .Select(g=>(Key:g.Key,Value:g.Sum(p=>p.Value)))
            .OrderByDescending(p=>members.ContainsKey(p.Key)).ThenByDescending(p=>p.Value).ThenBy(p=>p.Key,StringComparer.Ordinal)
            .Select(p=>new ChartPoint(p.Key,members.GetValueOrDefault(p.Key) is {} member
                ?MemberName(players,member):ModText.Get(p.Key==CommandSource.Id?"origin.console":p.Key==EnemyHealth.EnemyEffect?
                    "overview.enemyEffectDamage":"overview.unattributedDamage"),p.Value)).ToList();
        if(points.Count==0){Text(host,ModText.Get("common.noDamageRecorded"),true);return;}
        var menu=RoomPage.RoomMenu(host,"EnemyLossViews");
        RoomPage.RoomMenuButton(menu,"EnemyLossBars",ModText.Get("enemy.damageRanking"),showEnemyLossBars,()=>SelectBars(true));
        RoomPage.RoomMenuButton(menu,"EnemyLossPie",ModText.Get("enemy.damageShare"),!showEnemyLossBars,()=>SelectBars(false));
        if(showEnemyLossBars)
        {
            decimal total=points.Sum(p=>p.Value.GetValueOrDefault());
            foreach(var point in points)
            {
                var member=members.GetValueOrDefault(point.Key);
                var badge=member==null || !wholeFight?null:
                    overlay.Accolades.PlayerBadge(member.Id,overlay.ReportWidth<1180?32:155,'O');
                var art=member!=null?overlay.CharacterPortrait(member.CharacterId):
                    point.Key==EnemyHealth.EnemyEffect?null:ReportIcons.Metric(point.Key==CommandSource.Id?"command":"unknownSource");
                var row=new ReportDetailRow(host,point.Label,art,
                    compact:badge!=null,titleLimit:badge==null?0:Math.Clamp((int)(overlay.ReportWidth/3)-350,86,295),afterTitle:badge);
                if(badge!=null && row.Caption is {} caption)ReportHints.WhenClipped(caption);
                decimal amount=point.Value.GetValueOrDefault();
                ReportMetricBadge.Add(row.Metrics,"EnemyHpLoss",ReportIcons.Health("loss"),$"{N(amount)}  ({N(100*amount/total)}%)",18,
                    ModText.Get("enemy.hpLoss"));
                if(member!=null)ReportMeter.Add(host,"PlayerHpLossBar",amount,total,overlay.ReportPlayerColor(point.Key));
            }
            return;
        }
        ChartPanel.AddPie(host,new(points),new ChartCanvas {
            FormatValue=N,Ink=ReportPalette.Ink,PrimaryName=ModText.Get("enemy.hpLoss"),
            CategoryColor=overlay.ReportPlayerColor
        });
        void SelectBars(bool bars)
        {
            showEnemyLossBars=bars;
            overlay.refreshRequested=true;
        }
    }
}
