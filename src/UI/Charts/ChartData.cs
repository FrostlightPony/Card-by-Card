using System;
using System.Collections.Generic;
using System.Linq;

namespace CombatStatistics.Charts;

internal enum ChartKind { Line, Bars, Pie, Boxplot, Horizontal }
internal sealed record ChartPart(string Key,string Label,decimal Amount);
internal sealed record ChartPoint(string Key,string Label,decimal? Value,string Detail="",decimal? Comparison=null,int? Weight=null,
    string Group="",string Caption="",IReadOnlyList<ChartPart>? Parts=null);
internal sealed record ChartData(IReadOnlyList<ChartPoint> Points,string? ComparisonName=null,string Note="",bool Weighted=false,
    bool Complete=true,string ValueSuffix="",bool ShowBarIcons=false,bool FitLabels=false,bool ComparisonLabels=false)
{
    internal BoxSummary? Box(bool comparison)=>BoxSummary.From(Points.Select(p=>comparison?p.Comparison:p.Value));
    internal bool Grouped=>Points.Count>0 && Points[0].Group.Length>0;
    internal bool CanUsePie=>!Grouped && Complete && ComparisonName==null && Points.Any(p=>p.Value>0) && Points.All(p=>p.Value is >=0);
    internal ChartData ForDisplay(bool cumulative)
    {
        // Positive stacks would overstate a total that includes a deduction.
        if(Points.Any(p=>p.Parts?.Any(part=>part.Amount<0)==true))
            return (this with {Points=Points.Select(p=>p with {Parts=null}).ToList()}).ForDisplay(cumulative);
        if(!Weighted && !cumulative)return this;
        decimal? sum=0,comparison=0;
        var running=new Dictionary<string,decimal>();
        int? weight=0;
        return this with { Points=Points.Select(p=>
        {
            // A room before the card entered the deck adds no eligible turns.
            if(Weighted && p.Weight==0 && (p.Value??0)==0 && (p.Comparison??0)==0)
                return p with {Value=null,Comparison=null};
            if(cumulative)
            {
                sum+=p.Value;
                comparison+=p.Comparison;
                weight+=p.Weight;
            }
            decimal? divisor=Weighted?(cumulative?weight:p.Weight):1;
            if(divisor is not >0 || Weighted && p.Weight is not >0)return p with {Value=null,Comparison=null};
            var parts=p.Parts?.Select(part=>
            {
                decimal value=part.Amount;
                if(cumulative)running[part.Key]=value+=running.GetValueOrDefault(part.Key);
                return part with {Amount=value/divisor.Value};
            }).ToArray();
            return p with {Value=(cumulative?sum:p.Value)/divisor,Comparison=(cumulative?comparison:p.Comparison)/divisor,Parts=parts};
        }).ToArray() };
    }
}

internal sealed record BoxSummary(int Count,decimal Lower,decimal Q1,decimal Median,decimal Q3,decimal Upper,decimal[] Outliers)
{
    internal static BoxSummary? From(IEnumerable<decimal?> observations)
    {
        var sample=observations.OfType<decimal>().Order().ToArray();
        if(sample.Length==0)return null;
        decimal Quantile(decimal q)
        {
            decimal pos=(sample.Length-1)*q;
            int low=(int)pos;
            return sample[low]+(pos-low)*(sample[(int)Math.Ceiling(pos)]-sample[low]);
        }
        decimal q1=Quantile(.25m),q3=Quantile(.75m),fence=1.5m*(q3-q1);
        decimal lower=sample.First(v=>v>=q1-fence),upper=sample.Last(v=>v<=q3+fence);
        return new(sample.Length,lower,q1,Quantile(.5m),q3,upper,sample.Where(v=>v<lower || v>upper).ToArray());
    }
}
