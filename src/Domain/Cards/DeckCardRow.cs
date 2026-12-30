using System.Collections.Generic;

namespace CombatStatistics.Core;

public sealed class DeckCardRow : DeckCardSnapshot
{
    internal static DeckCardRow FromFace(DeckCardSnapshot card)=>new()
    {
        CardId=card.CardId, Name=card.Name, Type=card.Type, VariantKey=card.VariantKey,
        NameLanguage=card.NameLanguage, ExternalModel=card.ExternalModel, DescriptionText=card.DescriptionText,
        RecordedEnergyCost=card.RecordedEnergyCost,DisplayLevel=card.DisplayLevel,
        DefinitionId=card.DefinitionId, SourceMod=card.SourceMod, PortraitPath=card.PortraitPath,
        PortraitHash=card.PortraitHash, UpgradeLevel=card.UpgradeLevel, NativeCardJson=card.NativeCardJson,
        RunInstanceId=card.RunInstanceId, FloorAddedToDeck=card.FloorAddedToDeck, ConsoleCommand=card.ConsoleCommand,CommandAction=card.CommandAction
    };
    public string BattleId { get; set; } = "";
    public string Origin { get; set; } = "";
    internal bool IsTemporary=>Origin is "generated" or "combatTransform" or "combatAdded";
    internal bool TracksTurns=>Origin=="deck" || IsTemporary;
    internal string GeneratedCreator { get; set; } = "";
    internal string GenerationSource { get; set; } = "";
    public int Count { get; set; }
    public int Plays { get; set; }
    public decimal Damage { get; set; }
    public decimal BlockGained { get; set; }
    public decimal BlockAbsorbed { get; set; }
    public decimal GeneratedCards { get; set; }
    public decimal ExhaustedCards { get; set; }
    public bool ExhaustKnown { get; set; } = true;
    public bool HistoricalOnly { get; set; }
    internal enum Departure { Unknown, Removed, Transformed }
    internal Departure LeftDeck;
    internal bool FamilyOnly;
    internal CardIdentity.FaceKey? UpgradeFamily;
    public bool IsFallback { get; set; }
    public bool CountKnown { get; set; } = true;
    internal readonly List<(BattleReport Battle,GeneratedCardReport Event,decimal Count,DeckCardSnapshot Face)> CreationDetails=new();
    internal List<(BattleReport Battle,CardChangeReport Change)>? Modifications;
    internal List<(BattleReport Battle,CardChangeReport Change)>? PlayProviders;
    internal bool AllPlaysAttributed=>PlayProviders is {Count:>0} && PlayProviders.Count==Plays;
    public List<(BattleReport Battle,GeneratedCardReport Event)> GeneratedDetails { get; } = new();
    public List<(BattleReport Battle,ExhaustReport Event)> ExhaustDetails { get; } = new();
    public List<(BattleReport Battle,StatEntry Entry)> BlockDetails { get; } = new();
    public List<(BattleReport Battle,HitReport Hit,decimal Amount)> DamageDetails { get; } = new();
    internal readonly List<(BattleReport Battle,decimal Amount)> UnlocatedDamage=new();
    internal readonly record struct ExtraTrigger(decimal? AllyDamage);
    internal readonly record struct DamageCredit(BattleReport Battle,HitReport? Hit,string Play,string Metric,decimal Amount,bool Ally,
        ExtraTrigger? Extra=null);
    internal List<DamageCredit>? DamageCredits;
    internal delegate DeckCardRow? SourceLookup(string source,string play,string instance,CardIdentity.FaceKey? variant);
    internal readonly Dictionary<BattleReport,SourceLookup> SourceIndices=new();
    internal readonly Dictionary<BattleReport,List<TurnSpan>> Turns=new();
    // All played faces share one lifetime. Previous only records where this
    // card came from. Its turns and results belong to the preceding instance.
    internal sealed class TemporaryCopy(BattleReport battle,List<TurnSpan>? turns,int amount=1,
        GeneratedCardReport? creation=null,CardChangeReport? change=null,TemporaryCopy? previous=null)
    {
        internal BattleReport Battle=>battle;
        internal List<TurnSpan>? Turns {get;}=turns;
        internal int? HeldTurns {get;}=turns==null?null:TurnSpan.Count(turns)*amount;
        internal GeneratedCardReport? Creation=>creation;
        internal CardChangeReport? Change=>change;
        internal TemporaryCopy? Previous=>previous;
        internal DeckCardSnapshot? Face=>creation?.Card??change?.Card;
    }
    internal HashSet<TemporaryCopy>? TemporaryCopies;
    internal bool TurnsUncertain;
    internal int CopyTurns;
    internal readonly List<(BattleReport Battle,CardPlayReport Play)> Played=[];
    internal readonly record struct Visit(BattleReport Battle,DeckCardSnapshot Face,DeckCardSnapshot? Copy);
    internal readonly List<Visit> Visits=[];
    // Owner shares can refer to different plays of the same model in one hit.
    internal Dictionary<int,string>? SharePlays;
    internal void AddDamage(BattleReport battle,HitReport hit,decimal amount,string play)
    {
        if(play!=hit.PlayId)(SharePlays??=[])[DamageDetails.Count]=play;
        DamageDetails.Add((battle,hit,amount));
        Damage+=amount;
    }

    // A stable creation face can group several changing combat previews. Keep the exact rows for drill-down.
    internal CardIdentity.FaceKey? OriginalFace;
    internal bool AmbiguousFace;
    internal void ObserveOrigin(DeckCardSnapshot? card)
    {
        if(!ExternalModel || card==null || card.CardId!=CardId || !card.ExternalModel)return;
        var key=CardIdentity.Definition(card);
        if(OriginalFace is {} first && first!=key)AmbiguousFace=true;
        OriginalFace??=key;
    }
    internal bool Matches(BattleReport battle,string source,string play="",string instance="",CardIdentity.FaceKey? variant=null)
    {
        if(!SourceIndices.TryGetValue(battle,out var resolve))return false;
        if(resolve(source,play,instance,variant) is {} row)return ReferenceEquals(this,row);
        // Only an observed row in this battle can show an ambiguous hit.
        return Origin=="observed" && UpgradeLevel<0 && CardId==source && instance.Length==0 && variant==null;
    }
}
