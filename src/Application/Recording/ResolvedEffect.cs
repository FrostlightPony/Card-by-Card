using CombatStatistics.Core;

namespace CombatStatistics.Application.Recording;

internal readonly record struct ResolvedEffect(EffectOrigin Origin, CardEffect Effect, decimal Amount, string? RecipientId = null);
