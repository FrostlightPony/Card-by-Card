using System;

namespace CombatStatistics.Core;

// Keep the issuer for navigation, but settle the command separately even when
// the issuer is also the beneficiary. This key never enters the player roster.
internal static class CommandSource
{
    internal const string Id="CONSOLE";
    private const string Prefix="console/";
    internal static string Account(string issuer)=>Prefix+issuer;
    internal static bool IsAccount(string? id)=>id?.StartsWith(Prefix,StringComparison.Ordinal)==true;
    internal static string Issuer(string id)=>IsAccount(id)?id[Prefix.Length..]:id;
}
