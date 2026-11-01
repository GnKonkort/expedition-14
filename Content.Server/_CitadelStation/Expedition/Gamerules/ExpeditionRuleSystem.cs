using Content.Server._CitadelStation.Expedition.Components;
using Content.Server._NF.Bank;
using Content.Server.GameTicking.Rules;
using Content.Shared._NF.Bank.Components;
using Content.Shared._NF.Bank.Events;
using Content.Shared.GameTicking.Components;
using Content.Shared.Storage;
using Robust.Shared.Timing;

namespace Content.Server._CitadelStation.Expedition.Gamerules;
public sealed partial class ExpeditionRuleSystem : GameRuleSystem<ExpeditionRuleComponent> {

    [Dependency] private readonly BankSystem _bankSystem = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    private readonly ISawmill _sawmill;

    public ExpeditionRuleSystem() {
        _sawmill = Logger.GetSawmill("expedition");
    }

    // Adding objectives
    protected override void Started(EntityUid uid,
        ExpeditionRuleComponent component,
        GameRuleComponent gameRule,
        GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        AssignTasks(component);
    }

    private void AssignTasks(ExpeditionRuleComponent comp)
    {
        var picked = EntitySpawnCollection.GetSpawns(comp.RulesToSpawn, RobustRandom);

        foreach (var rule in picked)
        {
            if (GameTicker.AddGameRule(rule) is { } ruleEnt) {
                GameTicker.StartGameRule(ruleEnt);
            }
        }
    }

}
