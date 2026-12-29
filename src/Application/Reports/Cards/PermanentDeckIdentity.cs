using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CombatStatistics.Core;

internal static class PermanentDeckIdentity
{
    // Only an individual destination can also identify the copy in a detail view.
    internal readonly record struct Destination(DeckCardSnapshot Face,DeckCardRow.Departure? Departure,bool Individual);

    private static int? AcquisitionFloor(DeckCardSnapshot card)
    {
        if (card.FloorAddedToDeck.HasValue || card.RunInstanceId.Length>0 || !card.NativeCardJson.StartsWith("{",StringComparison.Ordinal))
            return card.FloorAddedToDeck;
        try
        {
            using var data=JsonDocument.Parse(card.NativeCardJson);
            if(data.RootElement.TryGetProperty("floor_added_to_deck",out var value) && value.ValueKind==JsonValueKind.Number &&
                value.TryGetInt32(out var floor)) return floor;
        }
        catch(JsonException) { }
        return null;
    }

    private static string Session(string instance)
    {
        int split=instance.IndexOf(':');
        return split>0 ? instance[..split] : "";
    }

    internal static bool SameAcquisition(DeckCardSnapshot a,DeckCardSnapshot b)=>
        AcquisitionFloor(a) is not int floor || AcquisitionFloor(b) is not int other || floor==other;

    // Only the native grade and enchantment can explain changed rendered rules.
    // Never strip mod data or override an opaque definition fingerprint.
    internal static bool SameTemplate(DeckCardSnapshot a,DeckCardSnapshot b)
    {
        if(a.CardId!=b.CardId || a.ExternalModel!=b.ExternalModel || a.SourceMod!=b.SourceMod)return false;
        if(CardIdentity.SameDefinition(a,b))return true;
        if(a.DefinitionId!=null || b.DefinitionId!=null)return false;
        if(!a.ExternalModel)return true;
        if(a.VariantKey.Length==0 || b.VariantKey.Length==0)return false;
        if(a.VariantKey==b.VariantKey)return a.UpgradeLevel!=b.UpgradeLevel;
        try
        {
            static JsonObject? Template(DeckCardSnapshot face)
            {
                if(JsonNode.Parse(face.VariantKey) is not JsonObject obj || obj["id"]?.ToString()!=face.CardId ||
                    (obj["current_upgrade_level"]?.ToString()??"0")!=face.UpgradeLevel.ToString())return null;
                obj.Remove("current_upgrade_level");
                return obj;
            }
            if(Template(a) is not {} left || Template(b) is not {} right)return false;
            if(a.UpgradeLevel==b.UpgradeLevel && JsonNode.DeepEquals(left["enchantment"],right["enchantment"]))return false;
            left.Remove("enchantment");
            right.Remove("enchantment");
            return JsonNode.DeepEquals(left,right);
        }
        catch(Exception e) when(e is JsonException or ArgumentException){return false;}
    }

    internal static (string Id,decimal? Amount) Enchantment(DeckCardSnapshot face)
    {
        string json=face.VariantKey.Length>0?face.VariantKey:face.NativeCardJson;
        if(!json.Contains("\"enchantment\"",StringComparison.Ordinal))return ("",null);
        try
        {
            using var doc=JsonDocument.Parse(json);
            if(doc.RootElement.ValueKind==JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("enchantment",out var value) && value.ValueKind==JsonValueKind.Object &&
                value.TryGetProperty("id",out var id) && id.ValueKind==JsonValueKind.String)
                return (id.GetString()??"",value.TryGetProperty("amount",out var amount) &&
                    amount.ValueKind==JsonValueKind.Number && amount.TryGetDecimal(out var stacks)?stacks:null);
        }
        catch(JsonException) { }
        return ("",null);
    }

    private sealed class Deck
    {
        internal readonly IReadOnlyList<DeckCardSnapshot> Cards;
        private readonly ILookup<string,DeckCardSnapshot> runs,locals;
        private readonly ILookup<(string,string?,bool,int?),DeckCardSnapshot> acquisitions;
        private readonly string session;

        internal Deck(IReadOnlyList<DeckCardSnapshot> cards)
        {
            Cards=cards;
            runs=cards.ToLookup(c=>c.RunInstanceId);
            locals=cards.ToLookup(c=>c.InstanceId);
            acquisitions=cards.ToLookup(Key);
            session=cards.Count>0?Session(cards[0].RunInstanceId):"";
            if(cards.Any(c=>Session(c.RunInstanceId)!=session))session="";
        }

        private static (string Id,string? Mod,bool External,int? Floor) Key(DeckCardSnapshot face)=>
            (face.CardId,face.SourceMod,face.ExternalModel,AcquisitionFloor(face));

        internal bool Unique(DeckCardSnapshot face)=>
            (face.InstanceId.Length==0 || locals[face.InstanceId].Count()==1) &&
            (face.RunInstanceId.Length==0 || runs[face.RunInstanceId].Count()==1);

        // Some peers rebuild their whole deck in the same session. A single
        // replacement cannot establish that all identities have been recreated.
        internal bool Rebuilt(Deck previous)=>previous.Cards.Count>1 && session.Length>0 && previous.session==session &&
            !previous.Cards.Any(c=>runs.Contains(c.RunInstanceId));

        internal (DeckCardSnapshot? Card,bool Certain) Find(DeckCardSnapshot face,Deck? previous,bool within=false,
            bool rebuilt=false,RoomEntryDeck? entry=null,DeckCardSnapshot? before=null)
        {
            if(previous!=null && !previous.Unique(face))return (null,false);
            var run=face.RunInstanceId;
            if(run.Length>0 && runs.Contains(run))
            {
                var exact=runs[run].First();
                return Unique(exact)?(exact,true):(null,false);
            }
            if(Cards.Count==0)return (null,true);
            if(within)
            {
                if(run.Length==0 && face.InstanceId.Length>0 && locals[face.InstanceId].FirstOrDefault() is {} local && Unique(local))
                    return (local,true);
                return (null,session.Length>0 && Session(run)==session);
            }
            string old=Session(run);
            if(old.Length==0 || session.Length==0)return (null,false);
            var key=Key(face);
            var candidates=acquisitions[key];
            if(old==session && !rebuilt)
                return (null,!candidates.Any() || previous!=null && previous.Cards.Any(c=>runs.Contains(c.RunInstanceId)));
            if(key.Floor is not >0 || !candidates.Any())return (null,false);
            if(previous!=null)
            {
                if(previous.session!=old)return (null,false);
                var prior=previous.acquisitions[key];
                if(prior.Count()>1 || candidates.Count()>1)
                {
                    // Copies bought together may now have different grades or
                    // enchantments. An unchanged face must be unique on both sides.
                    if(prior.Count(c=>CardIdentity.SameDefinition(c,face))!=1)return (null,false);
                    candidates=candidates.Where(c=>CardIdentity.SameDefinition(c,face));
                }
            }
            else
            {
                // Only the full room entry deck can exclude another copy absent from a picker.
                var copies=entry?.Cards.Where(c=>Key(c.Face)==key).ToList();
                if(copies is not [{Count:1} copy])return (null,false);
                if(before!=null && !CardIdentity.SameDefinition(copy.Face,before))return (null,false);
                if(before==null && (!SameTemplate(copy.Face,face) || copy.Face.UpgradeLevel!=face.UpgradeLevel))return (null,false);
            }
            if(candidates.Count()!=1)return (null,false);
            var next=candidates.First();
            return Unique(next) && SameTemplate(face,next)?(next,true):(null,false);
        }

        internal Destination? CommonFace(DeckCardSnapshot face,Deck previous,bool rebuilt,
            Dictionary<DeckCardSnapshot,Destination> resolved)
        {
            if(!previous.Unique(face))return null;
            if(face.RunInstanceId.Length>0 && (runs.Contains(face.RunInstanceId) || session.Length==0 ||
                previous.session.Length==0 || session==previous.session && !rebuilt))return null;
            var key=Key(face);
            var copies=previous.acquisitions[key];
            var candidates=acquisitions[key].ToList();
            if(candidates.Count==0 || candidates.Any(c=>!Unique(c)))return null;
            int identical=copies.Count(c=>CardIdentity.SameDefinition(c,face));
            var unchanged=candidates.Where(c=>CardIdentity.SameDefinition(c,face)).ToList();
            if(identical==unchanged.Count)candidates=unchanged;
            else if(candidates.Count<copies.Count() || !(key.Floor>0) || candidates.Any(c=>!SameTemplate(c,face)))return null;
            var first=resolved[candidates[0]];
            return candidates.All(c=>resolved[c].Departure==first.Departure && resolved[c].Face.FromConsole==face.FromConsole &&
                CardIdentity.SameDefinition(first.Face,resolved[c].Face))?first with {Individual=false}:null;
        }
    }

    internal static Dictionary<DeckCardSnapshot,Destination> Resolve(IReadOnlyList<PlayerReport> players,bool exact)
    {
        var result=new Dictionary<DeckCardSnapshot,Destination>();
        Deck? following=null;
        for(int i=players.Count-1;i>=0;i--)
        {
            var player=players[i];
            var end=new Deck(player.Deck??[]);
            Connect(end,following,false);
            following=end;
            if(player.StartingDeck is {} start)
            {
                following=new Deck(start);
                Connect(following,end,true);
            }

            void Connect(Deck current,Deck? next,bool within)
            {
                bool rebuilt=!within && next?.Rebuilt(current)==true;
                foreach(var face in current.Cards)
                {
                    if(result.ContainsKey(face))continue;
                    bool individual=face.RunInstanceId.Length>0 && current.Unique(face);
                    if(next==null)
                    {
                        result[face]=new(face,null,individual);
                        continue;
                    }
                    var (match,certain)=next.Find(face,current,within,rebuilt);
                    if(match!=null && face.FromConsole==match.FromConsole &&
                        (!exact || SameAcquisition(face,match) && SameTemplate(face,match)))
                    {
                        result[face]=result[match];
                        continue;
                    }
                    if(!within && match==null && !certain && next.CommonFace(face,current,rebuilt,result) is {} group)
                    {
                        result[face]=group;
                        continue;
                    }
                    var reason=DeckCardRow.Departure.Unknown;
                    if(match!=null && face.CardId!=match.CardId)reason=DeckCardRow.Departure.Transformed;
                    else if(match==null && (within?player.DeckTurns?.GetValueOrDefault(face.RunInstanceId)?.RemovedFace!=null:
                        certain && players[i+1].StartingDeck!=null))reason=DeckCardRow.Departure.Removed;
                    result[face]=new(face,reason,individual);
                }
            }
        }
        return result;
    }

    internal readonly record struct Visit(BattleReport Battle,DeckCardSnapshot? Start,DeckCardSnapshot? End,bool Complete);

    internal static IEnumerable<Visit> Follow(IReadOnlyList<BattleReport> battles,string owner,int floor,
        DeckCardSnapshot tracked,RoomEntryDeck? entry=null,DeckCardSnapshot? before=null)
    {
        // Entry decks group identical faces and can lose an acquisition floor.
        // A prior full deck is evidence only if the room action names that exact instance.
        var prior=battles.Where(b=>b.Floor<floor).OrderBy(b=>b.Floor).LastOrDefault()?
            .Players.Find(p=>p.Id==owner)?.Deck;
        Deck? previous=null;
        if(prior?.FindAll(c=>c.RunInstanceId==tracked.RunInstanceId) is [var original] &&
            SameAcquisition(original,tracked) && SameTemplate(original,tracked))
        {
            previous=new Deck(prior);
            tracked=original;
        }
        foreach(var battle in battles.Distinct().Where(b=>b.Floor>floor).OrderBy(b=>b.Floor))
        {
            var player=battle.Players.Find(p=>p.Id==owner);
            if((player?.StartingDeck??player?.Deck) is not {} deck)
            {
                yield return new(battle,null,null,false);
                yield break;
            }
            var current=new Deck(deck);
            var (start,certain)=current.Find(tracked,previous,rebuilt:previous!=null && current.Rebuilt(previous),entry:entry,before:before);
            bool complete=player!.StartingDeck!=null && player.Deck!=null && certain;
            if(start==null || !SameAcquisition(tracked,start) || !SameTemplate(tracked,start))
            {
                yield return new(battle,null,null,complete);
                yield break;
            }
            previous=new Deck(player.Deck??[]);
            var (end,known)=previous.Find(start,current,within:true);
            if(end!=null && (!SameAcquisition(start,end) || !SameTemplate(start,end)))end=null;
            yield return new(battle,start,end,complete && known);
            if(end==null)yield break;
            tracked=end;
        }
    }
}
