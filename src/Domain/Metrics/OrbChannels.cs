using System;

namespace CombatStatistics.Core;

public static class OrbChannels
{
    public const string Kind="orbChanneled";
    private const string Prefix=Kind+":";

    public static string Metric(string orbId)=>Prefix+orbId;
    public static bool IsMetric(string metric)=>metric.StartsWith(Prefix,StringComparison.Ordinal);
    public static string Subject(string metric)=>metric[Prefix.Length..];
}
