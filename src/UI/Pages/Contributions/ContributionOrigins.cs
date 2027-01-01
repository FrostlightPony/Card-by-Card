using System;
using System.Collections.Generic;
using System.Linq;
using CombatStatistics.Application.Reports;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.MetricPresentation;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal sealed partial class ContributionPage
{
    private Control? ObjectSubtitle(List<BattleReport> battles,ContributionSource row,Button pick,bool relic)
    {
        var source=row.Source;
        string owner=source.Owner,id=source.Id;
        if(!SourceIdentity.Known(id) && row.ReceivedBy==null)return null;
        var matches=battles.SelectMany(b=>b.Sources).Where(s=>s.PlayerId==owner && s.Id==id).ToList();
        int split=id.IndexOfAny(['.',':']);
        string kind=relic?"relic":matches.FirstOrDefault(s=>s.Kind.Length>0 && s.Kind!="other")?.Kind ??
            (split>0?id[..split].ToLowerInvariant():"");
        string type=id switch
        {
            SourceResults.NaturalDraw=>ModText.Get("source.rule"),
            CommandSource.Id=>ModText.Get("origin.console"),
            "MONSTER.OSTY" or "OSTY"=>ModText.Get("overview.summon"),
            _ when SourceIdentity.ModId(id)!=null || IsCapabilitySource(id)=>ModText.Get("common.modEffect"),
            _=>kind switch
            {
                "card"=>ModText.Get("common.unknownSource"),
                "relic" or "potion" or "orb" or "enchantment"=>ModText.Get("inspection."+kind.ToUpperInvariant()),
                "power"=>ModText.Get("source.power"),
                "pet" or "summon"=>ModText.Get("overview.summon"),
                "monster"=>GameLabels.Enemies,
                _=>ModText.Get(matches.Any(s=>s.ExternalModel)?"common.modEffect":"common.unknownSource")
            }
        };
        var lines=new List<ReportHints.Detail>();
        string label=type;
        if(relic || kind is "potion" or "relic")
        {
            bool isRelic=relic || kind=="relic";
            var route=overlay.History.viewedRoute??ModRuntime.Route;
            var history=(overlay.History.viewedArchive?.Battles??ModRuntime.History).Concat(battles).Distinct();
            var acquired=ItemOrigins.Acquisitions(route,source,isRelic,battles.Max(b=>(int?)b.Floor)??int.MaxValue);
            var names=new List<string>();
            void AddOrigin(ItemOrigins.Origin gain)
            {
                bool supplied=SourceIdentity.Known(gain.Source);
                var provider=new UtilitySource(gain.Provider.Length>0?gain.Provider:owner,gain.Source);
                string caption=supplied?Display(battles,provider.Owner,provider.Id):gain.Kind switch
                {
                    "combat"=>ModText.Get("rewards.combatRewards"),
                    "console"=>ModText.Get("origin.console"),
                    "created" or ""=>"",
                    _=>RouteNavigation.RoomName(gain.Kind)
                };
                if(caption.Length>0)names.Add(caption);
                if(gain.Floor<=0)return;
                string where=CardEventGroups.Join(ModText.Get("origin.acquired",gain.Floor),caption);
                lines.Add(new(where,UtilityArt(battles,supplied?provider:source),gain.Round>0?GameLabels.Turn(gain.Round):""));
            }
            int uses=0;
            if(isRelic)
            {
                foreach(var gain in acquired)AddOrigin(gain);
            }
            else
                foreach(var battle in battles)
                    foreach(var use in battle.PotionUses.Where(p=>p.PlayerId==owner && p.PotionId==id))
                    {
                        uses++;
                        if(ItemOrigins.Potion(route,history,acquired,battle,use) is {} gain)AddOrigin(gain);
                        string when=use.Round>0?ModText.Get("potions.usedInRound",use.Round):ModText.Get("potions.usedInCombat");
                        lines.Add(new(CardEventGroups.Join(GameLabels.Floor(battle.Floor),when),UtilityArt([battle],source),use.TargetName));
                    }
            var origins=names.Distinct().ToList();
            label=uses>names.Count?ModText.Get(uses==1?"origin.uses.one":"origin.uses.other",uses):origins.Count switch
            {
                0 when acquired.Count==1 && isRelic=>ModText.Get("origin.acquired",acquired[0].Floor),
                0=>"",
                1=>origins[0],
                _=>ModText.Get("origin.sourceCount",origins.Count)
            };
        }
        else if(kind is "power" or "orb")
        {
            var providers=kind=="power"
                ?matches.SelectMany(s=>s.OriginCardIds.Concat(s.OriginRelicIds)).Select(item=>new UtilitySource(owner,item))
                :battles.SelectMany(b=>b.Orbs).Where(o=>o.PlayerId==owner && o.ModelId==id && o.Generator!=null)
                    .Select(o=>new UtilitySource(o.Generator!.PlayerId,o.Generator.Source));
            foreach(var from in providers.Where(s=>SourceIdentity.Known(s.Id) && s!=source).Distinct())
                lines.Add(new(Display(battles,from.Owner,from.Id),UtilityArt(battles,from)));
            if(row.ReceivedBy==null && lines.Count==1 && !matches.Any(s=>s.HasOtherPowerOrigin))
            {
                label=lines[0].Name;
                lines.Clear();
            }
            else if(lines.Count>1)label=ModText.Get("origin.sourceCount",lines.Count);
        }
        PlayerReport? teammate=null;
        if(row.ReceivedBy is {} recipient)
        {
            var players=battles.SelectMany(b=>b.Players).DistinctBy(p=>p.Id).ToList();
            teammate=players.Find(p=>p.Id==owner);
            var name=RoomPage.RoomPlayerName(players,owner);
            label=name;
            lines.Insert(0,new(name+" → "+RoomPage.RoomPlayerName(players,recipient),overlay.CharacterPortrait(teammate?.CharacterId??"")));
        }
        if(label.Length==0)return null;
        return ProviderSubtitle(label,teammate,row.ReceivedBy!=null?"team":"created",pick:pick,lines:lines);
    }
}
