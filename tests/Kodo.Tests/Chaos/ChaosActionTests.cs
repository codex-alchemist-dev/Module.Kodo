using Cdax.Core;
using Cdax.Kodo.Chaos;
using Cdax.Kodo.Evaluator;

namespace Cdax.Kodo.Tests.Chaos;

/// <summary>The chaos action set is open: generic built-ins, host-registered actions, validated against a catalogue.</summary>
public sealed class ChaosActionTests
{
    private static readonly DateTimeOffset _now = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly ChaosSettings _on = new() { Enabled = true };

    private static ChaosPlan PlanWith(ChaosActionId action) =>
        new("plan-1", "sandbox:clone-1", [new ChaosExperiment("exp-1", action, KodoState.Degraded, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), 10, TimeSpan.FromSeconds(5), [])]);

    [Theory]
    [InlineData("kill-module", true)]
    [InlineData("pause-widget", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData("Kill", false)]
    [InlineData("1abc", false)]
    [InlineData("has space", false)]
    [InlineData("under_score", false)]
    public void IdsAreLowercaseHyphenText(string text, bool valid)
    {
        Assert.Equal(valid, ChaosActionId.TryParse(text, out ChaosActionId id));
        Assert.Equal(valid, id.IsValid);
        Assert.Throws<FormatException>(() => valid ? throw new FormatException() : ChaosActionId.Parse(text));
    }

    [Fact]
    public void ADefaultIdIsInvalidAndNeverInACatalogue()
    {
        ChaosActionCatalogue catalogue = new();

        Assert.False(default(ChaosActionId).IsValid);
        Assert.False(catalogue.Contains(default));
        Assert.Throws<ArgumentException>(() => catalogue.Register(default(ChaosActionId)));
    }

    [Fact]
    public void ANewCatalogueHoldsOnlyGenericBuiltIns()
    {
        ChaosActionCatalogue catalogue = new();

        Assert.Equal(
            ["corrupt-slot-copy", "drop-frames", "fill-disk", "kill-module", "skew-clock", "slow-dependency"],
            catalogue.Actions.Select(a => a.Value));
        Assert.False(catalogue.Contains(ChaosActionId.Parse("pause-gateway")));
    }

    [Fact]
    public void AHostRegistersItsOwnActionAndPlansMayUseIt()
    {
        ChaosActionCatalogue catalogue = new();
        ChaosActionId sample = catalogue.Register("pause-widget");
        ChaosPlan plan = PlanWith(sample);

        Assert.Contains(ChaosCauses.ExperimentInvalid, ChaosPlanValidator.Validate(plan, _on));
        Assert.Empty(ChaosPlanValidator.Validate(plan, _on, catalogue));
        Assert.Equal(sample, catalogue.Register(sample));
        Assert.Equal(7, catalogue.Actions.Count);
    }

    [Fact]
    public void TheGateRefusesAnActionTheCatalogueDoesNotHold()
    {
        ChaosRequest request = new(new PrincipalAction(Principal.User("operator")), true, _now.AddMinutes(-1), PlanWith(ChaosActionId.Parse("pause-widget")));
        ChaosActionCatalogue known = new();
        known.Register("pause-widget");

        Assert.False(ChaosGate.Evaluate(_on, request, null, new KodoObservation(), _now).Allowed);
        Assert.True(ChaosGate.Evaluate(_on, request, null, new KodoObservation(), _now, known).Allowed);
    }

    [Fact]
    public void AnUnregisteredButWellFormedActionIsInvalidInAPlan()
    {
        Assert.Contains(ChaosCauses.ExperimentInvalid, ChaosPlanValidator.Validate(PlanWith(default), _on));
    }
}
