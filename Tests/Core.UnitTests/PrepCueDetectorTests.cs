using App.Core.MealPlans;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class PrepCueDetectorTests
{
    [TestMethod]
    public void DetectPrepCues_OvernightMarinateStep_DetectsAdvancePrepCue()
    {
        var cues = PrepCueDetector.DetectPrepCues(
            "Bulgogi Beef",
            ["Marinate the sliced beef overnight in the refrigerator before grilling."],
            []
        );

        Assert.HasCount(1, cues);
        StringAssert.Contains(cues[0], "Marinate");
        StringAssert.Contains(cues[0], "overnight");
    }

    [TestMethod]
    public void DetectPrepCues_LongPassivePrepTimer_DetectsTimerCueAndTruncatesAt80Chars()
    {
        var longLabel =
            "Cold ferment sourdough dough in the refrigerator with autolyse flour and levain overnight";

        var cues = PrepCueDetector.DetectPrepCues(
            "Country Sourdough",
            ["Mix dough and let chill for 12 hours.", "Brine starter overnight."],
            [(14400, longLabel)]
        );

        Assert.HasCount(2, cues);

        var timerOnlyCues = PrepCueDetector.DetectPrepCues(
            "Country Sourdough",
            ["Fold every 30 minutes before cold retard."],
            [(43200, longLabel)]
        );
        Assert.HasCount(1, timerOnlyCues);
        Assert.IsLessThanOrEqualTo(80, timerOnlyCues[0].Length);
        Assert.EndsWith("…", timerOnlyCues[0]);
    }

    [TestMethod]
    public void DetectPrepCues_IngredientNotesSoakOvernight_DetectsIngredientCue()
    {
        var cues = PrepCueDetector.DetectPrepCues(
            "Black Bean Stew",
            ["Drain beans and rinse well.", "Simmer aromatics until tender."],
            [],
            ["soaked overnight in salted water"]
        );

        Assert.HasCount(1, cues);
        Assert.AreEqual("Soaked overnight", cues[0]);
    }

    [TestMethod]
    public void DetectPrepCues_LongSlowCookOrBraiseWithoutAdvancePrep_ReturnsEmpty()
    {
        var cues = PrepCueDetector.DetectPrepCues(
            "Sunday Pot Roast",
            [
                "Slow cook on low for 6 hours until fork tender.",
                "Roast gently in a 300F oven for 4 hours, resting 15 minutes before slicing.",
            ],
            [(21600, "Slow cook beef")]
        );

        Assert.IsEmpty(cues);
    }

    [TestMethod]
    public void DetectPrepCues_CapsAtTwoCuesEvenWithMultipleSignals()
    {
        var cues = PrepCueDetector.DetectPrepCues(
            "Deluxe Feast",
            [
                "Brine chicken overnight.",
                "Thaw stock the night before.",
                "Soak dried chiles for 5 hours before blending.",
            ],
            [(18000, "Chill custard overnight")],
            ["soaked overnight"]
        );

        Assert.HasCount(2, cues);
    }
}
