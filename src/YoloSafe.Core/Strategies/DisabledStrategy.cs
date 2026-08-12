using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Models;

namespace YoloSafe.Core.Strategies;

/// <summary>
/// Represents an explicitly disabled behavior profile.
/// </summary>
public sealed class DisabledStrategy : IBehaviorStrategy
{
    public string StrategyType => "Disabled";

    public BehaviorEvidence Evaluate(BehaviorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new BehaviorEvidence(EvidenceState.Clear, 1, context.Profile.StrategyType, "Behavior strategy is disabled.");
    }
}
