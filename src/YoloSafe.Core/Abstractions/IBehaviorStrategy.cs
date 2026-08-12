using YoloSafe.Core.Models;

namespace YoloSafe.Core.Abstractions;

public interface IBehaviorStrategy
{
    string StrategyType { get; }

    BehaviorEvidence Evaluate(BehaviorContext context);
}
