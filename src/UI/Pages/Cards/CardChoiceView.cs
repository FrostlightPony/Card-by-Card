using System;
using CombatStatistics.Core;
using Godot;
using static CombatStatistics.UI.CombatReportOverlay;

namespace CombatStatistics.UI;

internal sealed partial class CardDetails
{
    internal static void DrawCardChoice(VBoxContainer host,CardChoiceReport choice,Action<VBoxContainer,DeckCardSnapshot>? selectedDetail=null)
    {
        HFlowContainer? shelf=null;
        int bundle=0,next=0;
        for(int i=0;i<choice.Candidates.Count;i++)
        {
            if(i==next && choice.BundleSizes is {} sizes && bundle<sizes.Count)
            {
                next+=sizes[bundle++];
                Text(host,ModText.Get("choice.bundle",bundle),true);
                shelf=null;
            }
            shelf??=OverviewPage.RewardShelf(host,"CardChoiceCandidates");
            var tile=DrawCardResult(shelf,choice.Candidates[i],choice.Selected(i));
            if(choice.Selected(i))selectedDetail?.Invoke(tile,choice.Candidates[i]);
        }
    }
}
