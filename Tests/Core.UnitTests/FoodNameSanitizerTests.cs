using App.Core.FoodCatalog;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class FoodNameSanitizerTests
{
    [TestMethod]
    [DataRow(null, false)]
    [DataRow("", false)]
    [DataRow("   ", false)]
    [DataRow("null", false)]
    [DataRow("NULL", false)]
    [DataRow("Null", false)]
    [DataRow("none", false)]
    [DataRow("None", false)]
    [DataRow("n/a", false)]
    [DataRow("N/A", false)]
    [DataRow("na", false)]
    [DataRow("undefined", false)]
    [DataRow("unknown", false)]
    [DataRow("nil", false)]
    [DataRow("empty", false)]
    [DataRow("ingredient", false)]
    [DataRow("ingredients", false)]
    [DataRow("food", false)]
    [DataRow("food item", false)]
    [DataRow("item", false)]
    [DataRow("-", false)]
    [DataRow("--", false)]
    [DataRow("???", false)]
    [DataRow("optional", false)]
    [DataRow("various", false)]
    [DataRow("Garlic", true)]
    [DataRow("Kosher Salt", true)]
    [DataRow("extra virgin olive oil", true)]
    [DataRow("Egg", true)]
    [DataRow("a", true)]
    public void IsValidFoodName_ValidatesCorrectly(string? input, bool expected)
    {
        var result = FoodNameSanitizer.IsValidFoodName(input);
        Assert.AreEqual(expected, result);
    }

    [TestMethod]
    public void SanitizeFoodName_DisallowedOrInvalid_ReturnsNull()
    {
        Assert.IsNull(FoodNameSanitizer.SanitizeFoodName(null));
        Assert.IsNull(FoodNameSanitizer.SanitizeFoodName("   "));
        Assert.IsNull(FoodNameSanitizer.SanitizeFoodName("null"));
        Assert.IsNull(FoodNameSanitizer.SanitizeFoodName("NULL"));
        Assert.IsNull(FoodNameSanitizer.SanitizeFoodName("none"));
        Assert.IsNull(FoodNameSanitizer.SanitizeFoodName("N/A"));
        Assert.IsNull(FoodNameSanitizer.SanitizeFoodName("--"));
    }

    [TestMethod]
    public void SanitizeFoodName_Valid_ReturnsTrimmedName()
    {
        Assert.AreEqual("Garlic", FoodNameSanitizer.SanitizeFoodName("  Garlic  "));
        Assert.AreEqual("Kosher Salt", FoodNameSanitizer.SanitizeFoodName("Kosher Salt"));
    }

    [TestMethod]
    [DataRow("cold water", "water")]
    [DataRow("Warm Water", "water")]
    [DataRow("boiling water", "water")]
    [DataRow("hot sauce", "hot sauce")]
    [DataRow("large egg", "egg")]
    [DataRow("extra-large eggs", "egg")]
    [DataRow("garlic clove", "garlic")]
    [DataRow("garlic cloves", "garlic")]
    [DataRow("frozen chopped spinach", "frozen spinach")]
    [DataRow("table salt", "salt")]
    [DataRow("Fine Salt", "salt")]
    [DataRow("ground black pepper", "black pepper")]
    [DataRow("freshly ground black pepper", "black pepper")]
    [DataRow("ground pepper", "black pepper")]
    [DataRow("freshly ground pepper", "black pepper")]
    [DataRow("cracked pepper", "black pepper")]
    [DataRow("peppercorns", "peppercorns")]
    [DataRow("cayenne pepper", "cayenne pepper")]
    [DataRow("peanut or vegetable oil", "peanut oil")]
    [DataRow("olive oil or vegetable oil", "olive oil")]
    [DataRow("butter or vegetable oil", "butter")]
    public void NormalizeCanonicalFoodName_StripsSafeModifiersOnly(string input, string expected)
    {
        Assert.AreEqual(expected, FoodNameSanitizer.NormalizeCanonicalFoodName(input));
    }

    [TestMethod]
    [DataRow("heavy cream", null, null, "sour cream", false)]
    [DataRow("Thai green chile", null, "sliced", "jalapeño chile", false)]
    [DataRow("diced tomatoes", "can", "drained", "tomato", false)]
    [DataRow("crushed tomatoes", "can", null, "tomato", false)]
    [DataRow("thin-sliced cooked deli ham", "slice", "thin-sliced", "smoked ham", false)]
    [DataRow("table salt", null, null, "kosher salt", false)]
    [DataRow("Yukon Gold potatoes", null, "unpeeled", "potato", false)]
    [DataRow("mango", null, "peeled", "ataulfo mango", false)]
    [DataRow("egg yolks", null, null, "egg", false)]
    [DataRow("butter", null, null, "unsalted butter", true)]
    [DataRow("butter", null, "unsalted, divided", "unsalted butter", true)]
    [DataRow("thyme", "tsp", "dried", "dried thyme", true)]
    [DataRow("thyme", "tsp", "minced fresh", "dried thyme", false)]
    [DataRow("chopped onion", null, null, "onion", true)]
    [DataRow("garlic cloves", "clove", null, "garlic", true)]
    [DataRow("scallions", null, "sliced", "green onion", true)]
    [DataRow("strawberries", "cup", "hulled", "strawberry", true)]
    [DataRow("skiness chicken breast", null, null, "chicken breast", true)]
    [DataRow("boneless, skinless chicken breasts", null, null, "chicken breast", true)]
    [DataRow("bone-in, skin-on chicken thighs", null, null, "chicken thigh", true)]
    [DataRow("85% lean ground beef", null, null, "ground beef", true)]
    [DataRow("90/10 ground beef", null, null, "ground beef", true)]
    [DataRow("chicken thigh", null, null, "chicken breast", false)]
    public void IsCompatibleFoodItemMatch_BlocksCrossSkuCollisionsAndAllowsTrueSynonyms(
        string rawName,
        string? rawUnit,
        string? rawPrepNote,
        string candidateFoodName,
        bool expected
    )
    {
        Assert.AreEqual(
            expected,
            FoodNameSanitizer.IsCompatibleFoodItemMatch(
                rawName,
                rawUnit,
                rawPrepNote,
                candidateFoodName
            )
        );
    }

    [TestMethod]
    [DataRow("heavy cream", null, null, "heavy cream")]
    [DataRow("diced tomatoes", "can", "drained", "diced tomato")]
    [DataRow("crushed tomatoes", "can", null, "crushed tomato")]
    [DataRow("thin-sliced cooked deli ham", "slice", "thin-sliced", "deli ham")]
    [DataRow("Yukon Gold potatoes", null, "unpeeled", "Yukon Gold potato")]
    [DataRow("thyme", "tsp", "dried", "dried thyme")]
    public void NormalizeRejectedFallbackFoodName_PreservesIdentityModifiersAndSingularizes(
        string rawName,
        string? rawUnit,
        string? rawPrepNote,
        string expected
    )
    {
        Assert.AreEqual(
            expected,
            FoodNameSanitizer.NormalizeRejectedFallbackFoodName(rawName, rawUnit, rawPrepNote)
        );
    }

    [TestMethod]
    public void ExtractCanonicalFoodAndModifiers_ExtractsTrimsFatRatiosAndPrep_AndPreservesGroceryIdentity()
    {
        var chicken = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers(
            "boneless, skinless chicken breasts",
            null,
            "trimmed"
        );
        Assert.AreEqual("chicken breast", chicken.CanonicalFoodName);
        Assert.AreEqual("chicken breasts", chicken.CleanDisplayName);
        Assert.AreEqual("boneless, skinless, trimmed", chicken.MergedPreparationNote);

        var typoChicken = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers(
            "skiness chicken breast",
            null,
            "pounded thin"
        );
        Assert.AreEqual("chicken breast", typoChicken.CanonicalFoodName);
        Assert.AreEqual("chicken breast", typoChicken.CleanDisplayName);
        Assert.AreEqual("skinless, pounded thin", typoChicken.MergedPreparationNote);

        var boneInThighs = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers(
            "bone-in, skin-on chicken thighs",
            null,
            null
        );
        Assert.AreEqual("chicken thigh", boneInThighs.CanonicalFoodName);
        Assert.AreEqual("chicken thighs", boneInThighs.CleanDisplayName);
        Assert.AreEqual("bone-in, skin-on", boneInThighs.MergedPreparationNote);

        var beef = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers("85% lean ground beef");
        Assert.AreEqual("ground beef", beef.CanonicalFoodName);
        Assert.AreEqual("ground beef", beef.CleanDisplayName);
        Assert.AreEqual("85% lean", beef.MergedPreparationNote);

        var slashBeef = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers("80/20 ground beef");
        Assert.AreEqual("ground beef", slashBeef.CanonicalFoodName);
        Assert.AreEqual("ground beef", slashBeef.CleanDisplayName);
        Assert.AreEqual("80/20", slashBeef.MergedPreparationNote);

        var pecans = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers("finely chopped pecans");
        Assert.AreEqual("pecan", pecans.CanonicalFoodName);
        Assert.AreEqual("pecans", pecans.CleanDisplayName);
        Assert.AreEqual("finely chopped", pecans.MergedPreparationNote);

        var driedHerb = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers("dried rosemary");
        Assert.AreEqual("dried rosemary", driedHerb.CanonicalFoodName);
        Assert.AreEqual("dried rosemary", driedHerb.CleanDisplayName);
        Assert.IsNull(driedHerb.MergedPreparationNote);

        var cannedTomatoes = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers(
            "diced tomatoes",
            "can",
            "drained"
        );
        Assert.AreEqual("diced tomato", cannedTomatoes.CanonicalFoodName);
        Assert.AreEqual("diced tomatoes", cannedTomatoes.CleanDisplayName);
        Assert.AreEqual("drained", cannedTomatoes.MergedPreparationNote);

        var sesame = FoodNameSanitizer.ExtractCanonicalFoodAndModifiers("toasted sesame oil");
        Assert.AreEqual("toasted sesame oil", sesame.CanonicalFoodName);
        Assert.AreEqual("toasted sesame oil", sesame.CleanDisplayName);
        Assert.IsNull(sesame.MergedPreparationNote);
    }

    [TestMethod]
    [DataRow("scallion", "green onion", true)]
    [DataRow("garbanzo bean", "chickpea", true)]
    [DataRow("confectioners' sugar", "powdered sugar", true)]
    [DataRow("skiness chicken breast", "chicken breast", false)]
    [DataRow("boneless, skinless chicken breasts", "chicken breast", false)]
    [DataRow("chopped pecans", "pecan", false)]
    [DataRow("85% lean ground beef", "ground beef", false)]
    [DataRow("chicken breasts", "chicken breast", false)]
    public void IsTrueSynonymCandidate_DistinguishesTrueSynonymsFromPrepAndTypoVariants(
        string candidateAlias,
        string canonicalTarget,
        bool expected
    )
    {
        Assert.AreEqual(
            expected,
            FoodNameSanitizer.IsTrueSynonymCandidate(candidateAlias, canonicalTarget)
        );
    }

    [TestMethod]
    public void PlanIngredientCleanupForMerge_BackfillsSourceModifiersAndRespectsConflicts()
    {
        var fromTypoSource = FoodNameSanitizer.PlanIngredientCleanupForMerge(
            currentDisplayName: "skiness chicken breasts",
            currentPrepNote: "pounded thin",
            originalRawText: "1 1/2 lb skiness chicken breasts, pounded thin",
            sourceFoodName: "skiness chicken breast",
            targetCanonicalName: "chicken breast"
        );
        Assert.AreEqual("chicken breasts", fromTypoSource.ProposedDisplayName);
        Assert.AreEqual("skinless, pounded thin", fromTypoSource.ProposedPreparationNote);
        Assert.IsTrue(fromTypoSource.HasChanges);

        var fromBeefSource = FoodNameSanitizer.PlanIngredientCleanupForMerge(
            currentDisplayName: "ground beef",
            currentPrepNote: null,
            originalRawText: "1 lb 85% lean ground beef",
            sourceFoodName: "85% lean ground beef",
            targetCanonicalName: "ground beef"
        );
        Assert.AreEqual("ground beef", fromBeefSource.ProposedDisplayName);
        Assert.AreEqual("85% lean", fromBeefSource.ProposedPreparationNote);
        Assert.IsTrue(fromBeefSource.HasChanges);

        var conflictSkipped = FoodNameSanitizer.PlanIngredientCleanupForMerge(
            currentDisplayName: "chicken thighs",
            currentPrepNote: "bone-in",
            originalRawText: "4 bone-in chicken thighs",
            sourceFoodName: "boneless chicken thighs",
            targetCanonicalName: "chicken thigh"
        );
        Assert.AreEqual("bone-in", conflictSkipped.ProposedPreparationNote);
    }
}
