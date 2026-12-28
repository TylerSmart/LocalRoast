import { describe, expect, it } from 'vitest';
import {
  computeSubRecipeBatchMultiplier,
  convertDimension,
  formatAmount,
  formatCountdown,
  formatDimensionToken,
  formatDuration,
  formatIngredientReplacement,
  formatMinutes,
  formatNumber,
  formatTimerDisplay,
  getUnitLabel,
  parseYieldMeasurements,
  scaleAndConvert,
  scaleIngredient,
  scaleStepIngredient,
  stripOuterParentheses,
  IngredientMeasurements,
} from './culinary-math';

describe('culinary-math', () => {
  describe('recipe-specific equivalents and step portions', () => {
    const flour: IngredientMeasurements & { displayName: string } = {
      displayName: 'Bread flour',
      quantity: 5,
      unit: 'Cup',
      alternativeMeasurement: { quantity: 25, unit: 'Oz' },
      preferAlternativeMeasurement: true,
    };
    it.each([
      [0.5, '71'],
      [1, '142'],
      [2, '283'],
    ])('scales a one-cup step by %s using the authored weight ratio', (factor, grams) => {
      expect(
        scaleStepIngredient(flour, { quantity: 1, unit: 'Cup' }, Number(factor), 'Metric')
          .formattedMeasurement,
      ).toBe(`${grams} g`);
    });
    it('keeps whole-recipe totals separate from step portions', () => {
      expect(scaleIngredient(flour, 1, 'Original').quantity).toBe(25);
      expect(scaleStepIngredient(flour, { quantity: 1, unit: 'Cup' }, 1, 'Original').quantity).toBe(
        5,
      );
      expect(scaleStepIngredient(flour, null, 2, 'Metric').formattedMeasurement).toBe('');
    });
    it('converts same-dimension units and the reverse source ratio', () => {
      expect(
        scaleStepIngredient(flour, { quantity: 16, unit: 'Tbsp' }, 1, 'Original').quantity,
      ).toBeCloseTo(5, 4);
      expect(
        scaleStepIngredient(
          { ...flour, preferAlternativeMeasurement: false },
          { quantity: 5, unit: 'Oz' },
          1,
          'Original',
        ).quantity,
      ).toBe(1);
    });
    it('does not invent density conversions or reinterpret incompatible amounts', () => {
      expect(
        scaleStepIngredient(
          { ...flour, alternativeMeasurement: null },
          { quantity: 1, unit: 'Cup' },
          1,
          'Metric',
        ).unit,
      ).toBe('Ml');
      expect(scaleStepIngredient(flour, { quantity: 1, unit: 'Pinch' }, 2, 'Metric').unit).toBe(
        'Pinch',
      );
    });
    it('honors authored cup equivalents without changing an amount already on the metric side', () => {
      const ingredient: IngredientMeasurements = {
        quantity: 1,
        unit: 'Cup',
        alternativeMeasurement: { quantity: 250, unit: 'Ml' },
        preferAlternativeMeasurement: true,
      };
      expect(
        scaleStepIngredient(ingredient, { quantity: 1, unit: 'Cup' }, 1, 'Metric').quantity,
      ).toBe(250);
      expect(
        scaleStepIngredient(ingredient, { quantity: 1, unit: 'L' }, 1, 'Original').quantity,
      ).toBe(1);
    });
  });
  describe('formatNumber & fractions', () => {
    it('should format whole numbers without fractional decimals', () => {
      expect(formatNumber(2, false)).toBe('2');
      expect(formatNumber(0, false)).toBe('0');
    });

    it('should snap near-fractions to standard culinary fractions', () => {
      expect(formatNumber(0.0625, false)).toBe('1/16');
      expect(formatNumber(0.5, false)).toBe('1/2');
      expect(formatNumber(0.24, false)).toBe('1/4');
      expect(formatNumber(0.33, false)).toBe('1/3');
      expect(formatNumber(0.75, false)).toBe('3/4');
      expect(formatNumber(1.5, false)).toBe('1 1/2');
      expect(formatNumber(2.25, false)).toBe('2 1/4');
    });

    it('should carry over fractions >= 0.96 to the next integer', () => {
      expect(formatNumber(0.97, false)).toBe('1');
      expect(formatNumber(2.98, false)).toBe('3');
    });

    it('should format small non-zero amounts without rounding to 0', () => {
      expect(formatNumber(0.01, false)).toBe('0.01');
      expect(formatNumber(0.02, false)).toBe('0.02');
    });

    it('should format metric numbers with rounding >= 10 and decimals < 10', () => {
      expect(formatNumber(250.3, true)).toBe('250');
      expect(formatNumber(15.7, true)).toBe('16');
      expect(formatNumber(1.5, true)).toBe('1.5');
      expect(formatNumber(2.25, true)).toBe('2.25');
    });
  });

  describe('formatAmount with ranges', () => {
    it('should format single values', () => {
      expect(formatAmount(2, null, false)).toBe('2');
    });

    it('should format range when max is greater than min', () => {
      expect(formatAmount(1, 2, false)).toBe('1–2');
      expect(formatAmount(0.5, 1, false)).toBe('1/2–1');
    });
  });

  describe('formatDuration', () => {
    it('should format seconds', () => {
      expect(formatDuration(45)).toBe('45 sec');
    });

    it('should format minutes', () => {
      expect(formatDuration(60)).toBe('1 min');
      expect(formatDuration(90)).toBe('1 min 30 sec');
      expect(formatDuration(900)).toBe('15 min');
    });

    it('should format hours and minutes', () => {
      expect(formatDuration(3600)).toBe('1 hr');
      expect(formatDuration(5400)).toBe('1 hr 30 min');
      expect(formatDuration(7200)).toBe('2 hr');
    });
  });

  describe('formatMinutes', () => {
    it('should return empty string for null, undefined, or negative values', () => {
      expect(formatMinutes(null)).toBe('');
      expect(formatMinutes(undefined)).toBe('');
      expect(formatMinutes(-5)).toBe('');
    });

    it('should format minutes under 1 hour', () => {
      expect(formatMinutes(0)).toBe('0 min');
      expect(formatMinutes(15)).toBe('15 min');
      expect(formatMinutes(45)).toBe('45 min');
      expect(formatMinutes(59)).toBe('59 min');
    });

    it('should format times of 1 hour or more into hours and minutes', () => {
      expect(formatMinutes(60)).toBe('1 hr');
      expect(formatMinutes(90)).toBe('1 hr 30 min');
      expect(formatMinutes(120)).toBe('2 hr');
      expect(formatMinutes(140)).toBe('2 hr 20 min');
      expect(formatMinutes(465)).toBe('7 hr 45 min');
    });
  });

  describe('getUnitLabel', () => {
    it('should pluralize cups, pinches, etc. when qty > 1.05', () => {
      expect(getUnitLabel('Cup', null, 1)).toBe('cup');
      expect(getUnitLabel('Cup', null, 2)).toBe('cups');
      expect(getUnitLabel('Pinch', null, 1)).toBe('pinch');
      expect(getUnitLabel('Pinch', null, 2)).toBe('pinches');
      expect(getUnitLabel('Whole', null, 2)).toBe('');
      expect(getUnitLabel('Custom', 'heaping scoop', 1)).toBe('heaping scoop');
    });

    it('should suppress placeholder custom unit names like null, none, n/a', () => {
      expect(getUnitLabel('Custom', 'null', null)).toBe('');
      expect(getUnitLabel('Custom', 'none', null)).toBe('');
      expect(getUnitLabel('Custom', 'N/A', null)).toBe('');
      expect(getUnitLabel('Custom', 'undefined', null)).toBe('');
    });
  });

  describe('scaleAndConvert', () => {
    it('preserves every quarter-teaspoon amount through eight cups using the minimum scoop count', () => {
      const sizes = [192, 96, 64, 48, 12, 4, 2, 1];
      const minimum = [0];
      for (let ticks = 1; ticks <= 1536; ticks++) {
        minimum[ticks] = Math.min(
          ...sizes.filter((size) => size <= ticks).map((size) => minimum[ticks - size] + 1),
        );
      }
      for (let ticks = 1; ticks <= 1536; ticks++) {
        const result = scaleAndConvert(ticks / 8, null, 'Tsp', null, 2, 'Original');
        let total = 0;
        let scoops = 0;
        for (const part of result.formattedMeasurement.split(' + ')) {
          const words = part.split(' ');
          const unit = words.pop();
          const amount = words.reduce((sum, word) => {
            const [numerator, denominator] = word.split('/').map(Number);
            return sum + numerator / (denominator ?? 1);
          }, 0);
          const partTicks = Math.round(amount * (unit === 'tsp' ? 4 : unit === 'tbsp' ? 12 : 192));
          total += partTicks;
          scoops += minimum[partTicks];
        }
        expect(total, result.formattedMeasurement).toBe(ticks);
        expect(scoops, result.formattedMeasurement).toBe(minimum[ticks]);
      }
    });

    it.each([
      [1 / 3, 0.5, '2 tbsp + 2 tsp'],
      [1 / 3, 2, '2/3 cup'],
      [1 / 4, 0.5, '2 tbsp'],
      [1, 1.5, '1 1/2 cups'],
      [1 / 2, 1.5, '3/4 cup'],
      [1 / 3, 2.5, '1/2 cup + 1/3 cup'],
    ])('uses minimum standard scoops for %s cup at %sx', (quantity, factor, display) => {
      expect(
        scaleAndConvert(Number(quantity), null, 'Cup', null, Number(factor), 'Original')
          .formattedMeasurement,
      ).toBe(display);
    });

    it('preserves numeric quantities, ranges, small amounts, metric and original units', () => {
      const halfThird = scaleAndConvert(1 / 3, null, 'Cup', null, 0.5, 'Original');
      expect(halfThird.quantity).toBe(8);
      expect(halfThird.unit).toBe('Tsp');
      expect(scaleAndConvert(1 / 3, null, 'Cup', null, 1, 'Original').formattedMeasurement).toBe(
        '1/3 cup',
      );
      expect(scaleAndConvert(1 / 3, null, 'Cup', null, 0.5, 'Metric').formattedMeasurement).toBe(
        '39 ml',
      );
      expect(scaleAndConvert(1, 2, 'Tbsp', null, 2, 'Original').formattedMeasurement).toBe(
        '2–4 tbsp',
      );
      expect(scaleAndConvert(0.01, null, 'Tsp', null, 0.5, 'Original').formattedMeasurement).toBe(
        '0.01 tsp',
      );
      expect(scaleAndConvert(1, null, 'Tbsp', null, 0.5, 'Original').formattedMeasurement).toBe(
        '1 1/2 tsp',
      );
      expect(scaleAndConvert(8, null, 'Tsp', null, 1, 'UsCustomary').formattedMeasurement).toBe(
        '2 tbsp + 2 tsp',
      );
    });

    it('should double quantities when scaling 2x with Original unit system', () => {
      const res = scaleAndConvert(1, null, 'Cup', null, 2, 'Original');
      expect(res.quantity).toBe(2);
      expect(res.unit).toBe('Cup');
      expect(res.unitLabel).toBe('cups');
      expect(res.formattedAmount).toBe('2');
    });

    it('should convert Cups to Metric ml/l', () => {
      const res = scaleAndConvert(1, null, 'Cup', null, 1, 'Metric');
      expect(res.unit).toBe('Ml');
      expect(res.unitLabel).toBe('ml');
      // 1 cup is ~236.6 ml -> rounded >= 10 is 237
      expect(res.formattedAmount).toBe('237');
    });

    it('should convert Grams to US Oz/Lb', () => {
      const res = scaleAndConvert(500, null, 'G', null, 1, 'UsCustomary');
      expect(res.unit).toBe('Lb');
      expect(res.unitLabel).toBe('lb');
      // 500g is ~1.1 lb -> snaps near 1 1/8 lb or formatted
      expect(res.quantity).toBeCloseTo(1.102, 2);
    });

    it('should preserve count/culinary units without converting system', () => {
      const res = scaleAndConvert(2, null, 'Clove', null, 2, 'Metric');
      expect(res.quantity).toBe(4);
      expect(res.unit).toBe('Clove');
      expect(res.unitLabel).toBe('cloves');
      expect(res.formattedAmount).toBe('4');
    });

    describe('unit simplification during scaling', () => {
      it('should simplify 1 tbsp * 4 to 1/4 cup', () => {
        const res = scaleAndConvert(1, null, 'Tbsp', null, 4, 'Original');
        expect(res.unit).toBe('Cup');
        expect(res.unitLabel).toBe('cup');
        expect(res.formattedAmount).toBe('1/4');
      });

      it('should simplify 2 tbsp * 4 to 1/2 cup', () => {
        const res = scaleAndConvert(2, null, 'Tbsp', null, 4, 'Original');
        expect(res.unit).toBe('Cup');
        expect(res.unitLabel).toBe('cup');
        expect(res.formattedAmount).toBe('1/2');
      });

      it('should simplify 3 tsp to 1 tbsp when scaling 1 tsp * 3', () => {
        const res = scaleAndConvert(1, null, 'Tsp', null, 3, 'Original');
        expect(res.unit).toBe('Tbsp');
        expect(res.unitLabel).toBe('tbsp');
        expect(res.formattedAmount).toBe('1');
      });

      it('should simplify 16 oz to 1 lb when scaling 8 oz * 2', () => {
        const res = scaleAndConvert(8, null, 'Oz', null, 2, 'Original');
        expect(res.unit).toBe('Lb');
        expect(res.unitLabel).toBe('lb');
        expect(res.formattedAmount).toBe('1');
      });

      it('should simplify 1/4 cup * 0.5 to 2 tbsp', () => {
        const res = scaleAndConvert(0.25, null, 'Cup', null, 0.5, 'Original');
        expect(res.unit).toBe('Tbsp');
        expect(res.unitLabel).toBe('tbsp');
        expect(res.formattedAmount).toBe('2');
      });

      it('should simplify 1 tbsp * 0.5 to 1 1/2 tsp', () => {
        const res = scaleAndConvert(1, null, 'Tbsp', null, 0.5, 'Original');
        expect(res.unit).toBe('Tsp');
        expect(res.unitLabel).toBe('tsp');
        expect(res.formattedAmount).toBe('1 1/2');
      });

      it('should simplify 1/4 lb * 0.5 to 2 oz', () => {
        const res = scaleAndConvert(0.25, null, 'Lb', null, 0.5, 'Original');
        expect(res.unit).toBe('Oz');
        expect(res.unitLabel).toBe('oz');
        expect(res.formattedAmount).toBe('2');
      });

      it('should preserve original unit when scale factor is 1', () => {
        const res = scaleAndConvert(4, null, 'Tbsp', null, 1, 'Original');
        expect(res.unit).toBe('Tbsp');
        expect(res.unitLabel).toBe('tbsp');
        expect(res.formattedAmount).toBe('4');
      });
    });
  });

  describe('formatCountdown', () => {
    it('should format seconds into MM:SS', () => {
      expect(formatCountdown(900)).toBe('15:00');
      expect(formatCountdown(65)).toBe('01:05');
      expect(formatCountdown(9)).toBe('00:09');
      expect(formatCountdown(0)).toBe('00:00');
      expect(formatCountdown(-5)).toBe('00:00');
    });

    it('should format hours into H:MM:SS', () => {
      expect(formatCountdown(3600)).toBe('1:00:00');
      expect(formatCountdown(3905)).toBe('1:05:05');
      expect(formatCountdown(7322)).toBe('2:02:02');
    });
  });

  describe('dimensions and ingredient replacements', () => {
    it('converts dimensions between imperial and metric units without scaling', () => {
      const metric = convertDimension(9, 13, 'inch', 'Metric');
      expect(metric.unit).toBe('cm');
      expect(metric.converted).toBe(true);
      expect(metric.value).toBeCloseTo(22.9, 1);
      expect(metric.maxValue).toBeCloseTo(33, 1);

      const imperial = convertDimension(30, null, 'cm', 'UsCustomary');
      expect(imperial.unit).toBe('inch');
      expect(imperial.converted).toBe(true);
      expect(imperial.value).toBeCloseTo(11.81, 1);
    });

    it('formats hyphenated and non-hyphenated dimensions and ranges', () => {
      expect(formatDimensionToken(9, null, 'inch', true, 'Original')).toEqual({
        text: '9-inch',
        scaled: false,
      });
      expect(formatDimensionToken(9, 13, 'inch', true, 'Metric').text).toBe('23–33-cm');
      expect(formatDimensionToken(2, null, 'inch', false, 'Original').text).toBe('2 inches');
    });

    it('scales and formats ingredient replacements including preparation note', () => {
      const text = formatIngredientReplacement(
        {
          displayName: 'ground turkey',
          quantity: 1,
          maxQuantity: 1.5,
          unit: 'Lb',
          customUnitName: null,
          preparationNote: 'lean',
        },
        2,
        'Original',
      );
      expect(text).toBe('2–3 lb ground turkey (lean)');

      const metricText = formatIngredientReplacement(
        {
          displayName: 'butter',
          quantity: 4,
          maxQuantity: null,
          unit: 'Oz',
          customUnitName: null,
          preparationNote: null,
        },
        1,
        'Metric',
      );
      expect(metricText).toBe('113 g butter');
    });
  });

  describe('sub-recipe servings and yield batch multiplier', () => {
    it('parses yield counts, volumes, weights, and serving ranges', () => {
      expect(parseYieldMeasurements('MAKES 24 puffs SEASON 26')).toEqual([
        { quantity: 24, unit: null, countNoun: 'puff', isServingYield: false },
      ]);
      expect(parseYieldMeasurements('Makes about 9 cups (42 ounces)')).toEqual([
        { quantity: 9, unit: 'Cup', countNoun: null, isServingYield: false },
        { quantity: 42, unit: 'Oz', countNoun: null, isServingYield: false },
      ]);
      expect(parseYieldMeasurements('SERVES 4 to 6')).toEqual([
        { quantity: 4, unit: null, countNoun: null, isServingYield: true },
      ]);
    });

    it('normalizes servings, volume/weight yields, and item counts instead of blind multiplication', () => {
      // "4 servings" against baseServings=4 -> 1x (not 4x)
      expect(
        computeSubRecipeBatchMultiplier(
          {
            quantity: 4,
            unit: 'Custom',
            customUnitName: 'servings',
            originalRawText: '4 servings Spiced Beef',
          },
          { baseServings: 4, yieldDisplay: 'Serves 4' },
        ),
      ).toBe(1);

      // "4 cups" against "MAKES 2 quarts" (8 cups) -> 0.5x
      expect(
        computeSubRecipeBatchMultiplier(
          { quantity: 4, unit: 'Cup' },
          { baseServings: 8, yieldDisplay: 'MAKES 2 quarts' },
        ),
      ).toBe(0.5);

      // "3 eggs" against "MAKES 6 eggs" -> 0.5x
      expect(
        computeSubRecipeBatchMultiplier(
          { quantity: 3, unit: null },
          { baseServings: 6, yieldDisplay: 'MAKES 6 eggs' },
        ),
      ).toBe(0.5);

      // "1 recipe" against "MAKES 6 eggs" -> 1x full batch
      expect(
        computeSubRecipeBatchMultiplier(
          { quantity: 1, unit: 'Whole', originalRawText: '1 recipe Easy-Peel Hard-Cooked Eggs' },
          { baseServings: 6, yieldDisplay: 'MAKES 6 eggs' },
        ),
      ).toBe(1);

      // Persisted Whole unit without originalRawText (UI DTO path) against "MAKES 6 eggs" -> 1x full batch
      expect(
        computeSubRecipeBatchMultiplier(
          { quantity: 1, unit: 'Whole', originalRawText: null },
          { baseServings: 6, yieldDisplay: 'MAKES 6 eggs' },
        ),
      ).toBe(1);

      // "4 Pan-Seared Brined Salmon" (Whole count == baseServings on "Serves 4") -> 1x (not 4x)
      expect(
        computeSubRecipeBatchMultiplier(
          { quantity: 4, unit: 'Whole', originalRawText: '4 Pan-Seared Brined Salmon' },
          { baseServings: 4, yieldDisplay: 'Serves 4' },
        ),
      ).toBe(1);

      // Explicit "2 recipes Herb Dressing" -> still 2x
      expect(
        computeSubRecipeBatchMultiplier(
          { quantity: 2, unit: 'Whole', originalRawText: '2 recipes Herb Dressing' },
          { baseServings: 4, yieldDisplay: 'Serves 4' },
        ),
      ).toBe(2);

      // "1 crust" fallback when sub-recipe has no yieldDisplay
      expect(
        computeSubRecipeBatchMultiplier(
          { quantity: 1, unit: 'Custom', customUnitName: 'crust' },
          { baseServings: 1, yieldDisplay: null },
        ),
      ).toBe(1);
    });
  });

  describe('stripOuterParentheses', () => {
    it('strips redundant outer parens while preserving internal and prefix parens', () => {
      expect(stripOuterParentheses('(8-inch square)')).toBe('8-inch square');
      expect(stripOuterParentheses('((8-inch square))')).toBe('8-inch square');
      expect(stripOuterParentheses('minced (about 1 tbsp)')).toBe('minced (about 1 tbsp)');
      expect(stripOuterParentheses('(8-inch) square')).toBe('(8-inch) square');
      expect(stripOuterParentheses('((   ))')).toBeNull();
    });
  });

  describe('formatTimerDisplay', () => {
    it('formats running and paused timers as MM:SS and completed timers with +MM:SS overtime', () => {
      expect(
        formatTimerDisplay({ state: 'running', remainingSeconds: 95, overtimeSeconds: 0 }),
      ).toBe('01:35');
      expect(formatTimerDisplay({ state: 'paused', remainingSeconds: 42 })).toBe('00:42');
      expect(
        formatTimerDisplay({ state: 'completed', remainingSeconds: 0, overtimeSeconds: 0 }),
      ).toBe('+00:00');
      expect(
        formatTimerDisplay({ state: 'completed', remainingSeconds: 0, overtimeSeconds: 65 }),
      ).toBe('+01:05');
    });
  });

  describe('scaleYieldDisplay', () => {
    it('scales cookie, loaf, and range counts while preserving container dimensions', async () => {
      const { scaleYieldDisplay } = await import('./culinary-math');
      expect(scaleYieldDisplay('Makes 12 cookies', 2)).toBe('Makes 24 cookies');
      expect(scaleYieldDisplay('2 loaves', 0.5)).toBe('1 loaf');
      expect(scaleYieldDisplay('2 (9-inch) loaves', 0.5)).toBe('1 (9-inch) loaves');
      expect(scaleYieldDisplay('12–16 brownies', 1.5)).toBe('18–24 brownies');
      expect(scaleYieldDisplay('Serves 4', 1)).toBe('Serves 4');
      expect(scaleYieldDisplay(null, 2)).toBeNull();
    });
  });
});
