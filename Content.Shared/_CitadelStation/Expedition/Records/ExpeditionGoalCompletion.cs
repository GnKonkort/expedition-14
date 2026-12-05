
using Robust.Shared.Serialization;
using Robust.Shared.Utility;  

namespace Content.Shared._CitadelStation.Expedition.Records;

[NetSerializable, Serializable]
public record ExpeditionGoalCompletion(string Goal, string Description, float Completion, SpriteSpecifier Icon);
