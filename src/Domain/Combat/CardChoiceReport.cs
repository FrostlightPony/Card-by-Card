using System.Collections.Generic;

namespace CombatStatistics.Core;

public sealed class CardChoiceReport
{
    public string PlayerId { get; set; }="";
    public string RecipientId { get; set; }="";
    public string Source { get; set; }="";
    public string SourceInstanceId { get; set; }="";
    public string PlayId { get; set; }="";
    public int Round { get; set; }
    public List<DeckCardSnapshot> Candidates { get; set; }=[];
    public int? SelectedIndex { get; set; }
    public List<int>? SelectedIndices { get; set; }
    public List<int>? BundleSizes { get; set; }
    public bool Selected(int index)=>SelectedIndices?.Contains(index)??SelectedIndex==index;
}

public sealed class PotionGainReport
{
    public string PlayerId { get; set; }="";
    public string RecipientId { get; set; }="";
    public string Source { get; set; }="";
    public int Round { get; set; }
    public PotionSnapshot Potion { get; set; }=new("","","");
}
