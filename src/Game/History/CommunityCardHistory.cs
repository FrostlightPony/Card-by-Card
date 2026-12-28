using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CombatStatistics.Core;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Runs;

namespace CombatStatistics.Game;

internal static class CommunityCardHistory
{
    private const BindingFlags Static = BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
    private static readonly Lazy<Assembly?> Anthony = new(()=>AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a=>a.GetName().Name=="AutoAnthony"));

    public static Texture2D? ActualPortrait(CardModel card)
    {
        if (NCard.FindOnTable(card)?.GetNodeOrNull<TextureRect>("%Portrait")?.Texture is {} live) return live;
        if (card.GetType().Assembly.GetName().Name=="AutoAnthony")
        {
            // AutoAnthony can redirect the final NCard portrait to a texture
            // provided by a third-party registry, independently of CardModel.Portrait.
            try
            {
                var def=card.GetType().GetProperty("EffectivePortraitDefinition",BindingFlags.Instance|
                    BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(card);
                if (def!=null && DirectTexture(card.GetType().Assembly,def) is {} direct) return direct;
            }
            catch(Exception) { }
        }
        return card.Portrait;
    }

    private static Texture2D? DirectTexture(Assembly mod,object definition)
    {
        var args=new object?[]{definition,null};
        return mod.GetType("AutoAnthony.ChaosPortraitCompatibility")?.GetMethod("TryResolveDirectTexture",Static)?
            .Invoke(null,args) is true ? args[1] as Texture2D : null;
    }

    public static void Restore(RunArchiveData run,Func<RunHistory?> getNative)
    {
        var shopOffers=run.Route.SelectMany(n=>n.Rooms).Where(r=>r.Shop!=null)
            .SelectMany(r=>r.Shop!.Visitors).SelectMany(v=>v.Shelves.SelectMany(s=>s.Offers).Concat(v.Purchases))
            .Where(o=>o.Kind=="card" && o.ModelId.Length>0);
        IEnumerable<DeckCardSnapshot> ShopFaces()
        {
            foreach(var offer in shopOffers)
            {
                if(offer.Card==null && offer.ModelId.StartsWith("CARD.CHAOS_",StringComparison.Ordinal))
                    offer.Card=new DeckCardSnapshot{CardId=offer.ModelId,Name=offer.Name,UpgradeLevel=offer.UpgradeLevel,ExternalModel=true};
                if(offer.Card!=null) yield return offer.Card;
            }
        }
        var faces=run.Battles.SelectMany(b=>b.Players.SelectMany(p=>(p.Deck??[]).Concat(p.StartingDeck??[])
                .Concat((p.DeckTurns?.Values.AsEnumerable()??[]).SelectMany(h=>h.Definitions??[]).Select(d=>d.Face)))
            .Concat(b.Plays.Select(p=>p.Card).OfType<DeckCardSnapshot>())
            .Concat(b.GeneratedCards.Select(g=>g.Card).OfType<DeckCardSnapshot>())
            .Concat(b.GeneratedCards.Select(g=>g.FinalCard).OfType<DeckCardSnapshot>())
            .Concat(b.CardChanges.SelectMany(c=>new[]{c.SourceCard,c.BeforeCard,c.Card}).OfType<DeckCardSnapshot>())
            .Concat(b.Exhausts.Select(e=>e.Card).OfType<DeckCardSnapshot>())).Concat(ShopFaces())
            .Concat(run.Route.SelectMany(n=>n.Rooms).Where(r=>r.EntryDecks!=null)
                .SelectMany(r=>r.EntryDecks!.Values).SelectMany(d=>d.Cards).Select(c=>c.Face))
            .Where(c=>c.PortraitPath.Length==0 && c.PortraitHash.Length==0 &&
                (c.ExternalModel || c.CardId.StartsWith("CARD.CHAOS_",StringComparison.Ordinal))).ToList();
        if(faces.Count==0)return;
        try
        {
            string file=Path.Combine(ModRuntime.ProfileDirectory,"runs",Hash(run.RunKey),"portrait-recovery.json");
            var recovered=File.Exists(file)?JsonSerializer.Deserialize<Dictionary<string,DeckCardSnapshot>>(File.ReadAllText(file)):null;
            recovered??=new();
            foreach(var face in faces)
                if(recovered.TryGetValue(FaceKey(face),out var old)) CopyArt(old,face);
            var missing=faces.Where(c=>c.PortraitHash.Length==0 && c.PortraitPath.Length==0).ToList();
            if(missing.Count==0 || Anthony.Value is not {} mod || getNative() is not {} native)return;
            RestoreDefinitions(mod,native,missing.ToLookup(c=>c.CardId));
            bool changed=false;
            foreach(var face in missing.Where(c=>c.PortraitHash.Length!=0 || c.PortraitPath.Length!=0))
            {
                var picture=new DeckCardSnapshot();
                CopyArt(face,picture);
                recovered[FaceKey(face)]=picture;
                changed=true;
            }
            if(!changed)return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {File.WriteAllText(tmp,JsonSerializer.Serialize(recovered));File.Move(tmp,file,true);}
            finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        catch(Exception ex) { GD.PushWarning("[CombatStatistics] Historical community artwork: "+ex.GetBaseException().Message); }
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string FaceKey(DeckCardSnapshot face)=>Hash(face.CardId+"\n"+face.UpgradeLevel+"\n"+face.Name+"\n"+face.NativeCardJson);

    private static void CopyArt(DeckCardSnapshot from,DeckCardSnapshot to)
    {
        to.ExternalModel=from.ExternalModel;
        to.PortraitPath=from.PortraitPath;
        to.PortraitHash=from.PortraitHash;
        if(to.NameLanguage.Length==0)to.NameLanguage=from.NameLanguage;
        if(to.DescriptionText.Length==0)to.DescriptionText=from.DescriptionText;
    }

    private static void RestoreDefinitions(Assembly mod,RunHistory native,ILookup<string,DeckCardSnapshot> faces)
    {
            // Read the per-run definitions; never activate the old pool in a
            // live session. Older releases without this optional API still
            // use all portraits already captured by CombatStatistics.
            var codec=mod.GetType("AutoAnthony.ChaosPoolSnapshot");
            var payload=codec?.GetMethod("ReadFrom",Static,null,[typeof(RunHistory)],null)?.Invoke(null,[native]) as string;
            var characters=mod.GetType("AutoAnthony.Patches.ChaosCharacterMapping")?.
                GetMethod("From",Static,null,[typeof(RunHistory)],null)?.Invoke(null,[native]);
            if(string.IsNullOrWhiteSpace(payload) || characters==null)return;
            var args=new object?[]{payload,characters,native.Seed,null,null};
            if(codec?.GetMethod("TryRestoreForHistory",Static)?.Invoke(null,args) is not true || args[3]==null)return;
            var families=args[3]!.GetType().GetProperty("Cards")?.GetValue(args[3]) as IEnumerable;
            var typesFor=mod.GetType("AutoAnthony.ChaosCardRegistry")?.GetMethod("TypesFor",Static);
            var textureFor=mod.GetType("AutoAnthony.ChaosPortraitCompatibility")?.GetMethod("ResolveTexture",Static);
            if(families==null || typesFor==null || textureFor==null)return;
            foreach(var family in families)
            {
                var character=Get(family,"Key");
                var types=(typesFor.Invoke(null,[character]) as IEnumerable)?.Cast<Type>().ToArray();
                if(types==null || Get(family,"Value") is not IEnumerable cards)continue;
                foreach(var pair in cards)
                {
                    if(Get(pair,"Key") is not int slot || (uint)slot>=types.Length || Get(pair,"Value") is not {} def)continue;
                    var matches=faces[ModelDb.GetId(types[slot]).ToString()].ToList();
                    if(matches.Count==0)continue;
                    var generated=Get(def,"Card");
                    var name=Get(generated,"Name");
                    Texture2D? original=null;
                    foreach(var face in matches)
                    {
                        face.ExternalModel=true;
                        string title=face.Name.Split('+')[0];
                        if(face.NameLanguage.Length==0 && title.Length>0)
                        {
                            if(Equals(Get(name,"Chinese"),title))face.NameLanguage="zhs";
                            else if(Equals(Get(name,"English"),title))face.NameLanguage="eng";
                        }
                        if(face.DescriptionText.Length==0 && face.UpgradeLevel==0 && face.NameLanguage is "eng" or "zhs")
                            face.DescriptionText=Get(generated,face.NameLanguage=="eng"?"EnglishDescription":"ChineseDescription") as string??"";
                        // An edited instance can carry its own explicit picture.
                        // Use that evidence, or leave its unavailable image empty.
                        if(InstancePortrait(face,out var individual))
                        { if(individual!=null)GameLabels.SavePortrait(face,individual); continue; }
                        original??=DirectTexture(mod,def)??textureFor.Invoke(null,[def]) as Texture2D;
                        if(original!=null) GameLabels.SavePortrait(face,original);
                    }
                }
            }
    }

    private static object? Get(object? obj,string field) => obj?.GetType().GetProperty(field)?.GetValue(obj);

    private static bool InstancePortrait(DeckCardSnapshot card,out Texture2D? texture)
    {
        texture=null;
        if(card.NativeCardJson.Length==0)return false;
        using var data=JsonDocument.Parse(card.NativeCardJson);
        if(!data.RootElement.TryGetProperty("props",out var props) || !props.TryGetProperty("strings",out var values))return false;
        bool custom=false;
        foreach(var pair in values.EnumerateArray())
        {
            string key=pair.GetProperty("name").GetString()??"", value=pair.GetProperty("value").GetString()??"";
            if(value.Length==0)continue;
            if(key.Contains("Portrait",StringComparison.Ordinal)||key.EndsWith("DefinitionPayload",StringComparison.Ordinal))custom=true;
            if(key.EndsWith("PortraitPath",StringComparison.Ordinal)||key.EndsWith("PortraitVariantPath",StringComparison.Ordinal))
                if(value.StartsWith("res://",StringComparison.Ordinal) && !value.Contains("..",StringComparison.Ordinal) && ResourceLoader.Exists(value))
                    texture=GD.Load<Texture2D>(value);
        }
        return custom;
    }
}
