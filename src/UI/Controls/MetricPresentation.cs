using MegaCrit.Sts2.Core.Entities.Cards;
using CombatStatistics.Application.Reports;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using static CombatStatistics.UI.CombatReportOverlay;
using static CombatStatistics.UI.ReportLabels;

namespace CombatStatistics.UI;

internal static class MetricPresentation
{
    internal static string MetricNodeKey(string metric) =>
        new(metric.Select(c=>char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());

    internal static string StackAmount(decimal amount)=>
        N(amount)+ModText.Get(amount==1?"common.stack":"common.stacks");

    internal static string MetricAmount(string metric,decimal amount)=>
        metric=="buff" || EffectMetrics.IsAppliedStacks(GeneratedOutcomes.OriginalMetric(metric)??metric)
            ?StackAmount(amount):N(amount);

    internal static string UtilitySign(string metric) => (GeneratedOutcomes.OriginalMetric(metric)??metric) switch
    {
        var key when EffectMetrics.IsPayment(key)=>"−",
        var key when EffectMetrics.IsResource(key)=>"+",
        "energySurcharge" or "starsSurcharge"=>"+",
        "energySaved" or "starsSaved" or "summonLost" or "goldLost" or "maxHpLost" or "potionSlotsLost" or "deckRemoved" or "drawReduced"=>"−",
        _=>""
    };

    internal static string UtilityAmount(string metric,decimal value) =>
        value>0 && UtilitySign(metric) is {Length:>0} sign?sign+N(value):MetricAmount(metric,value);

    internal static string UtilityMetricName(string kind,List<BattleReport> battles,UtilitySource source)
    {
        if(EffectMetrics.IsResource(kind))return ResourceMetricName(kind,battles);
        if(kind=="damage")return ModText.Get("chart.directDamage");
        if(GeneratedOutcomes.OriginalMetric(kind) is {} original)
            return ContributionPage.CardOutcomeLabel(kind,original,original=="damage"?GameLabels.Damage:UtilityMetricName(original,battles,source));
        if(EffectMetrics.IsDebuff(kind))return BuffStacksLabel(Display(battles,source.Owner,kind["debuff:".Length..]));
        if(EffectMetrics.IsBuff(kind))return BuffStacksLabel(Display(battles,source.Owner,kind["buff:".Length..]));
        if(OrbChannels.IsMetric(kind))
        {
            string orb=OrbChannels.Subject(kind);
            // A teammate's queue can hold an orb supplied by this source.
            var recorded=battles.SelectMany(b=>b.Sources).FirstOrDefault(s=>s.Id==orb && s.Kind=="orb");
            return GameLabels.OrbsChanneledOfType(Display(battles,recorded?.PlayerId??source.Owner,orb));
        }
        return MetricName(kind);
    }

    internal static string ResourceMetricName(string metric,List<BattleReport> battles)=>
        ModText.Get(EffectMetrics.IsPayment(metric)?"metric.resourceSpent":"metric.resourceGained",ResourceName(metric,battles));

    internal static string ResourceName(string metric,List<BattleReport> battles)
    {
        string id=metric[(metric.IndexOf(':')+1)..];
        return CombatStatistics.Game.LiveResources.Name(id) ??
            battles.Select(b=>b.ResourceNames?.GetValueOrDefault(id)).FirstOrDefault(n=>!string.IsNullOrWhiteSpace(n)) ??
            id[(id.LastIndexOf('/')+1)..];
    }

    internal static string EffectNameForChart(string metric)=>EffectName(metric[(metric.IndexOf(':')+1)..]);
    internal static string BuffStacksLabel(string power) => ModText.Get("utility.stacksAppliedFormat", power);

    internal static IEnumerable<DeckCardSnapshot> UtilityFaces(List<BattleReport> battles,UtilitySource source) =>
        battles.SelectMany(b=>b.Plays.Where(p=>p.PlayerId==source.Owner && p.CardId==source.Id).Select(p=>p.Card)
                .Concat(b.Players.Where(p=>p.Id==source.Owner).SelectMany(p=>(p.Deck??[]).Concat(p.StartingDeck??[])))
                .Concat(b.GeneratedCards.Where(g=>(g.RecipientId.Length>0?g.RecipientId:g.PlayerId)==source.Owner).Select(g=>g.Card))
                .Concat(b.TeamSupport.Where(e=>e.RecipientId==source.Owner && e.Subject==source.Id).Select(e=>e.Card))
                .Concat(b.TeamSupport.Where(e=>e.GiverId==source.Owner && e.Source==source.Id).Select(e=>e.SourceCard))
                .Concat(b.CardChanges.Where(e=>e.PlayerId==source.Owner && e.Source==source.Id).Select(e=>e.SourceCard))
                .Concat(b.Exhausts.Where(e=>e.PlayerId==source.Owner).Select(e=>e.Card)))
                .OfType<DeckCardSnapshot>().Where(s=>s.CardId==source.Id && (source.Variant==null ||
                    CardIdentity.Definition(s)==source.Variant));

    internal static bool ConflictingUtilityFaces(IEnumerable<DeckCardSnapshot> faces) =>
        faces.Where(f=>f.ExternalModel).Select(CardIdentity.Definition).Distinct().Skip(1).Any();

    internal static bool UnknownCardOrigin(DeckCardRow row) =>
        row is {Origin:"observed",GeneratedCreator:"",UpgradeLevel:>=0,Plays:>0,FamilyOnly:false,AllPlaysAttributed:false};

    internal static Texture2D? UtilityArt(List<BattleReport> battles,UtilitySource source)
    {
        if(source.Id==CommandSource.Id)return ReportIcons.Metric("command");
        if(SourceIdentity.ModId(source.Id)!=null)return ReportIcons.Metric("effects");
        if(!SourceIdentity.Known(source.Id))return ReportIcons.Metric("unknownSource");
        if(source.Id.StartsWith("CARD.",StringComparison.Ordinal))
        {
            var faces=UtilityFaces(battles,source).ToList();
            if(source.Variant==null && ConflictingUtilityFaces(faces) && !CardIdentity.SharedPortrait(faces))return null;
            var found=faces.FirstOrDefault(f=>f.PortraitHash.Length>0 || f.PortraitPath.Length>0)??faces.FirstOrDefault();
            return RecordedCardArt(found,source.Id);
        }
        try
        {
            var model=RoomPage.RoomModel(source.Id);
            if(model is PowerModel power && power.Icon is {} icon && GodotObject.IsInstanceValid(icon))
            {
                // The atlas loader returns a valid red placeholder when an external
                // power provides no artwork. Let the caller show the title instead.
                if(icon.ResourcePath.EndsWith("/missing_power.png",StringComparison.Ordinal) ||
                    (icon is not AtlasTexture && icon.ResourcePath==power.PackedIconPath &&
                     !MegaCrit.Sts2.Core.Assets.AtlasManager.HasSprite("power_atlas",power.Id.Entry.ToLowerInvariant())))
                    return null;
                return icon;
            }
            if(model is OrbModel orb && GodotObject.IsInstanceValid(orb.Icon))return orb.Icon;
        }
        catch(Exception e){GD.PushWarning("[CombatStatistics] Utility icon "+source.Id+": "+e.Message);}
        if(source.Id.StartsWith("POWER.",StringComparison.Ordinal))
        {
            string entry=source.Id["POWER.".Length..];
            if(entry.Length>0 && entry.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_'))
                return UiTexture("images/atlases/power_atlas.sprites/"+entry.ToLowerInvariant()+".tres");
        }
        string character=battles.SelectMany(b=>b.Players).FirstOrDefault(p=>p.Id==source.Owner)?.CharacterId??"";
        return RoomPage.ItemTexture("",source.Id,character);
    }

    internal static Texture2D? UtilityMetricIcon(string metric,List<BattleReport> battles,string owner,string? provider=null,CharacterModel? character=null)
    {
        if(metric=="cardCopied")metric="generated";
        metric=GeneratedOutcomes.OriginalMetric(metric)??metric;
        if(metric=="extraTriggers")return ReportIcons.Metric("triggeredDamage");
        if(metric=="extraTargets")return ReportIcons.Metric("targets");
        if(metric=="extraTargetDamage")return ReportIcons.Metric("indirectDamage");
        if(metric=="allyTriggerDamage")return ReportIcons.Metric("teammates");
        if(metric=="hp")return RoomPage.HealthIcon();
        if(metric=="gold")return UiTexture(OverviewPage.GoldIcon);
        if(metric=="starsUnit")return UiTexture(OverviewPage.StarIcon)??ReportIcons.Metric("starsUnit");
        if(metric=="starsSpent")return ReportIcons.Resource(UiTexture(OverviewPage.StarIcon)??ReportIcons.Metric("starsUnit"),true);
        if(EffectMetrics.IsResource(metric))
            return ReportIcons.Resource(CombatStatistics.Game.LiveResources.Icon(metric[(metric.IndexOf(':')+1)..]),
                EffectMetrics.IsPayment(metric));
        if(metric=="enemyBlock")return ReportIcons.Metric("blockGained");
        if(metric is "heal" or "enemyHeal")return ReportIcons.Health("heal");
        if(metric is "maxHpGained" or "maxHpLost")return ReportIcons.Health(metric);
        if(metric is "selfHpLoss" or "selfDamage" or "selfDamageUnblocked" or TeamSupportEvent.ExtraHpLoss)
            return ReportIcons.Health("loss");
        if(metric=="energy" && character!=null && ResourceLoader.Exists(character.CardPool.EnergyIconPath))
            return GD.Load<Texture2D>(character.CardPool.EnergyIconPath);
        if(metric.StartsWith("POWER.",StringComparison.Ordinal) || metric.StartsWith("ORB.",StringComparison.Ordinal) ||
            metric.StartsWith("RELIC.",StringComparison.Ordinal) || metric.StartsWith("CARD.",StringComparison.Ordinal) ||
            metric.StartsWith("POTION.",StringComparison.Ordinal) || metric.StartsWith("ENCHANTMENT.",StringComparison.Ordinal))
        {
            if(UtilityArt(battles,new UtilitySource(owner,metric)) is {} sourceIcon)return sourceIcon;
        }
        if(EffectMetrics.IsBuff(metric) || EffectMetrics.IsDebuff(metric))
        {
            string id=metric[(metric.IndexOf(':')+1)..];
            if(UtilityArt(battles,new UtilitySource(owner,id)) is {} power)return power;
        }
        if(OrbChannels.IsMetric(metric) &&
            UtilityArt(battles,new UtilitySource(owner,OrbChannels.Subject(metric))) is {} orb)return orb;

        // A replay or keyword may have an identifiable native or modded
        // ability. Keep that identity ahead of the generic action glyph.
        bool keyword=EffectMetrics.IsKeyword(metric);
        bool specific=keyword || metric is "cardReplay" or "cardReplayDecrease" or "cardReplayed";
        if(specific && !string.IsNullOrEmpty(provider) &&
            ProviderPowerIcon(provider,battles,owner) is {} abilityIcon)return abilityIcon;
        if(keyword)metric=metric[..metric.IndexOf(':')];
        if(metric.StartsWith("type",StringComparison.Ordinal) && metric is not ("typeSkill" or "typePower" or "typeAttack"))
            metric="typeOther";
        if(ReportIcons.Metric(metric) is {} icon)return icon;
        if(!specific && !string.IsNullOrEmpty(provider) && ProviderPowerIcon(provider,battles,owner) is {} powerIcon)return powerIcon;
        return ReportIcons.Metric("statistics");
    }

    private static Texture2D? ProviderPowerIcon(string provider,List<BattleReport> battles,string owner)
    {
        if(provider.StartsWith("POWER.",StringComparison.Ordinal))
            return UtilityArt(battles,new UtilitySource(owner,provider));
        if(!provider.StartsWith("CARD.",StringComparison.Ordinal) ||
            RoomPage.RoomModel(provider) is not CardModel {Type:CardType.Power})return null;

        string id=provider["CARD.".Length..];
        var native=UtilityArt(battles,new UtilitySource(owner,"POWER."+id+"_POWER"));
        if(native!=null)return native;

        // External or native abilities can register a differently named power.
        // Only use a recorded origin when it identifies one unambiguous power.
        var recorded=battles.SelectMany(b=>b.Sources)
            .Where(s=>s.PlayerId==owner && s.Kind=="power" &&
                s.OriginCardIds.Count==1 && s.OriginCardIds[0]==provider &&
                s.OriginRelicIds.Count==0 && !s.HasOtherPowerOrigin)
            .Select(s=>s.Id).Distinct().Take(2).ToList();
        return recorded.Count==1?UtilityArt(battles,new UtilitySource(owner,recorded[0])):null;
    }

    internal static string UtilityCardName(DeckCardSnapshot? face,string id,int level)
    {
        if(face is {ExternalModel:true,Name.Length:>0})return face.Name;
        if(face?.Name is {Length:>0} && (face.ExternalModel || RoomPage.RoomModel(id) is CardModel known && !GameCard(known)))
        {
            if (face.NameLanguage==LocManager.Instance?.Language || face.NameLanguage.Length==0 ||
                face.PortraitHash.Length==0 && face.PortraitPath.Length==0 || RoomPage.RoomModel(id) is not CardModel current ||
                GameLabels.HasPortraitConflict(face,current.Portrait)) return face.Name;
        }
        string name=ModelLabel("CARD",id,face?.Name??id);
        if(face?.DisplayLevel>0)return name+"+"+face.DisplayLevel;
        return level>0 && !name.Contains('+')?name+(level==1?"+":"+"+level):name;
    }

    internal static void AddUtilityCardArt(HBoxContainer row,DeckCardSnapshot? face,string id)
    {
        var portrait=RecordedCardArt(face,id);
        if(portrait==null)return;
        var image=RoomPage.RoomImage("CardArt",portrait,new Vector2(56,42));
        row.AddChild(image);
        ReportInspection.BindSourceInspection(image,id,face,art:portrait);
    }

    internal static bool GameCard(CardModel model) => model.GetType().Assembly==typeof(CardModel).Assembly;

    private static readonly ConditionalWeakTable<Texture2D,AtlasTexture> thumbnails=new();

    // The top of a tall portrait contains the subject. Only crop the view used
    // by lists. Native faces and inspection still read the original texture.
    internal static Texture2D? RecordedCardArt(DeckCardSnapshot? face,string id)
    {
        var art=CardPortrait(face,id);
        if(art==null || art.GetWidth()>=art.GetHeight())return art;
        return thumbnails.GetValue(art,static texture=>
        {
            int width=texture.GetWidth();
            // The game's landscape portraits are 250 × 190.
            return new AtlasTexture {Atlas=texture,Region=new Rect2(0,0,width,width*190f/250),FilterClip=true};
        });
    }

    internal static Texture2D? CardPortrait(DeckCardSnapshot? face,string id)
    {
        if(face?.DisplayLevel>0)return GameLabels.ArchivedPortrait(face)??RoomPage.ItemTexture("card",id);
        if(face!=null && (face.ExternalModel || face.PortraitHash.Length>0 || face.PortraitPath.Length>0))
            return GameLabels.ArchivedPortrait(face);
        // An older record can lack both an instance and its external-model flag.
        // Only built-in models have a known seed-independent default portrait.
        return RoomPage.ItemTexture("card",id);
    }
}
