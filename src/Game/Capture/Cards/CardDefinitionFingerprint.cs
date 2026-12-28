using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Models;

namespace CombatStatistics.Game;

internal static class CardDefinitionFingerprint
{
    private sealed record Accessors(PropertyInfo? Payload, PropertyInfo? Definition);
    private static readonly ConditionalWeakTable<Type, Accessors> AccessorsByType = new();

    // A generated card can publish an edited definition or a serializable original definition.
    // Walk the declaring types because the concrete slot may inherit a non-public getter.
    private static Accessors Discover(Type type)
    {
        const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Instance |
            BindingFlags.Public | BindingFlags.NonPublic;
        PropertyInfo? payload = null, definition = null;
        for (Type? current = type; current != null && current != typeof(CardModel); current = current.BaseType)
        {
            payload ??= current.GetProperty("EffectiveDefinitionPayload", flags);
            definition ??= current.GetProperty("Generated", flags);
        }
        if (payload?.PropertyType != typeof(string) || payload.GetIndexParameters().Length != 0)
            return new(null, null);
        return new(payload, definition?.GetIndexParameters().Length == 0 ? definition : null);
    }

    internal static string? Read(CardModel card, string variant)
    {
        var getters = AccessorsByType.GetValue(card.GetType(), Discover);
        if (getters.Payload == null) return null;
        try
        {
            var payload = getters.Payload.GetValue(card) as string;
            if (string.IsNullOrEmpty(payload) && getters.Definition?.GetValue(card) is {} definition)
                payload = JsonSerializer.Serialize(definition, definition.GetType());
            if (string.IsNullOrEmpty(payload)) return null;
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload + "\n" + variant)));
        }
        catch (Exception e) when (e is TargetInvocationException or JsonException or NotSupportedException)
        {
            return null; // The common card identity still contains the captured native variant.
        }
    }
}
