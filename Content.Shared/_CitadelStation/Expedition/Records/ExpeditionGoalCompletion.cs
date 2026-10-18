
using Robust.Shared.Serialization;

namespace Content.Shared._CitadelStation.Expedition.Records;

[NetSerializable, Serializable]
public record ExpeditionGoalCompletion(string Goal, string Description, float Completion);
