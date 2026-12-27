using System;
using System.Collections.Generic;

namespace CombatStatistics.Core;

internal static class CardIdentity
{
    internal readonly record struct FaceKey(string Card,int Grade,string Variant,string Name,string Language,string Rules,string Art,int DisplayLevel=0);

    internal static FaceKey Face(DeckCardSnapshot card) => new(card.CardId,card.UpgradeLevel,
        card.VariantKey.Length > 0 ? card.VariantKey : card.NativeCardJson,
        card.ExternalModel ? card.Name : "",card.ExternalModel ? card.NameLanguage : "",
        card.ExternalModel ? card.DescriptionText : "",card.ExternalModel ? (card.PortraitHash.Length>0?card.PortraitHash:card.PortraitPath) : "",
        card.DisplayLevel);

    public static bool SameFace(DeckCardSnapshot first,DeckCardSnapshot second) => Face(first)==Face(second);
    internal static FaceKey Definition(DeckCardSnapshot card) =>
        card.DefinitionId is {Length:>0} id
            ? new(card.CardId,card.UpgradeLevel,id,"","","","")
            : Face(card);
    internal static bool SameDefinition(DeckCardSnapshot first,DeckCardSnapshot second) => Definition(first)==Definition(second);

    internal static bool SharedPortrait(IEnumerable<DeckCardSnapshot> faces)
    {
        string? hash=null;
        foreach(var face in faces)
        {
            string current=face.PortraitHash;
            if(current.Length!=64 || hash!=null && !current.Equals(hash,StringComparison.OrdinalIgnoreCase))return false;
            hash=current;
        }
        return hash!=null;
    }
}
