using App.Core.Recipes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class RecipeDurationEstimatorTests
{
    [TestMethod]
    public void Estimate_ReturnsNullTimes_WhenNoTimersAndNoExistingTimes()
    {
        var estimate = RecipeDurationEstimator.Estimate(
            [new RecipeDurationStepInput("Toss greens with dressing and serve immediately.")],
            ingredientCount: 4
        );

        Assert.IsNull(estimate.ActiveTimeMinutes);
        Assert.IsNull(estimate.PassiveTimeMinutes);
        Assert.IsNull(estimate.TotalTimeMinutes);
    }

    [TestMethod]
    public void Estimate_DistinguishesActiveAndPassiveTimersFromVerbsAndInlineTokens()
    {
        var steps = new List<RecipeDurationStepInput>
        {
            new(
                "WhiskMarinade and marinate chicken in refrigerator.",
                [new RecipeDurationTimerInput(7200, "Marinate chicken")]
            ),
            new(
                "Sear chicken skins in skillet ||{\"type\":\"timer\",\"seconds\":300,\"label\":\"Sear skins\"}|| until crisp."
            ),
            new("Simmer covered until tender, about 25 minutes."),
        };

        var estimate = RecipeDurationEstimator.Estimate(steps, ingredientCount: 6);

        // Prep baseline = Round(6 * 1.5) = 9 min; active timer = 300s = 5 min -> Active = 14 min
        // Passive timers = 7200s (120m) + 1500s (25m) = 145 min
        Assert.AreEqual(14, estimate.ActiveTimeMinutes);
        Assert.AreEqual(145, estimate.PassiveTimeMinutes);
        Assert.AreEqual(159, estimate.TotalTimeMinutes);
    }

    [TestMethod]
    public void Estimate_RespectsExistingTotalTimeAndClampsOverflow()
    {
        var steps = new List<RecipeDurationStepInput>
        {
            new("Stir constantly.", [new RecipeDurationTimerInput(600, "Stir sauce")]),
            new("Bake until golden.", [new RecipeDurationTimerInput(2400, "Bake casserole")]),
        };

        var estimate = RecipeDurationEstimator.Estimate(
            steps,
            ingredientCount: 8,
            existingPrepTimeMinutes: 10,
            existingCookTimeMinutes: null,
            existingTotalTimeMinutes: 45
        );

        // active = 10 + 10 = 20; passive would be 40, but total is capped at 45 -> passive = 25
        Assert.AreEqual(20, estimate.ActiveTimeMinutes);
        Assert.AreEqual(25, estimate.PassiveTimeMinutes);
        Assert.AreEqual(45, estimate.TotalTimeMinutes);
    }

    [TestMethod]
    public void Estimate_UsesFallbackThreshold_WhenNoKnownCookingVerbsPresent()
    {
        var steps = new List<RecipeDurationStepInput>
        {
            new("Step one.", [new RecipeDurationTimerInput(300, "Wait")]),
            new("Step two.", [new RecipeDurationTimerInput(3600, "Hold")]),
        };

        var estimate = RecipeDurationEstimator.Estimate(steps, ingredientCount: 0);

        Assert.AreEqual(5, estimate.ActiveTimeMinutes);
        Assert.AreEqual(60, estimate.PassiveTimeMinutes);
        Assert.AreEqual(65, estimate.TotalTimeMinutes);
    }
}
